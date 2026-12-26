using UnityEngine;

namespace MeadMastery
{
    public static class StarRoller
    {
        public const int MaxStars = StarMath.MaxStars;

        // Кеш розібраних списків із конфігу: розбір рядка на кожну пляшку зайвий
        private static string _milestonesCsv, _capsCsv;
        private static double[] _milestones = StarMath.DefaultMilestones;
        private static double[] _caps = StarMath.DefaultCaps;

        /// <summary>
        /// Шанси кроків на 2★, 3★, 4★, 5★ для заданої навички за поточним конфігом.
        /// Формула та її параметри описані в StarMath.
        /// </summary>
        public static double[] StepChances(float skillLevel)
        {
            RefreshConfigLists();
            return StarMath.StepChances(skillLevel, _milestones, _caps,
                MeadMasteryPlugin.StarCurveExponent.Value, MeadMasteryPlugin.StarChanceScale.Value);
        }

        /// <summary>Каскадний кидок зірок для однієї пляшки.</summary>
        public static int Roll(float skillLevel)
        {
            return StarMath.Roll(StepChances(skillLevel), () => UnityEngine.Random.value);
        }

        private static void RefreshConfigLists()
        {
            string milestonesCsv = MeadMasteryPlugin.StarThresholds.Value;
            if (milestonesCsv != _milestonesCsv)
            {
                _milestonesCsv = milestonesCsv;
                if (!StarMath.TryParseList(milestonesCsv, StarMath.StepCount, out _milestones))
                {
                    _milestones = StarMath.DefaultMilestones;
                    Jotunn.Logger.LogWarning($"MeadMastery: StarThresholds '{milestonesCsv}' could not be parsed " +
                        $"({StarMath.StepCount} comma separated numbers expected), using {StarMath.DefaultMilestonesCsv}");
                }
            }

            string capsCsv = MeadMasteryPlugin.StarCaps.Value;
            if (capsCsv != _capsCsv)
            {
                _capsCsv = capsCsv;
                if (!StarMath.TryParseList(capsCsv, StarMath.StepCount, out _caps))
                {
                    _caps = StarMath.DefaultCaps;
                    Jotunn.Logger.LogWarning($"MeadMastery: StarCaps '{capsCsv}' could not be parsed " +
                        $"({StarMath.StepCount} comma separated numbers expected, use a dot for decimals), using {StarMath.DefaultCapsCsv}");
                }
            }
        }

        public static float DurationMultiplier(int quality)
            => 1f + MeadMasteryPlugin.DurationBonusPerStar.Value * Mathf.Max(0, quality - 1);

        public static float AmountMultiplier(int quality)
            => 1f + MeadMasteryPlugin.AmountBonusPerStar.Value * Mathf.Max(0, quality - 1);

        // -------------------------------------------------------------------------------------
        //  Масштабування ефекту під зірки
        //
        //  Два шляхи:
        //   • Вживання — ScaleActiveEffect: масштабуємо вже активний КЛОН ефекту після
        //     SEMan.AddStatusEffect (він клонує shared-шаблон і синхронно викликає Setup()).
        //     Setup() прекешує приватні пер-тікові значення, тому їх перераховуємо вручну.
        //     Шаблон при вживанні не чіпаємо: за нього воюють інші моди (AllInOneMod/Herbalist).
        //   • Тултіпи — ApplyScaling/RestoreScaling: тимчасово масштабуємо shared-шаблон
        //     на час генерації тексту і одразу відновлюємо.
        //
        //  Семантика полів SE_Stats (звірено з UpdateStatusEffect, не змінилась у Valheim 1.0):
        //   • m_*OverTime  — СУМАРНА величина за весь ефект (розмазується по m_*OverTimeDuration).
        //     Множимо на amt → +кількість. Негативні поля (штрафи) не чіпаємо.
        //   • m_*OverTimeDuration — час, за який видається відновлення.
        //     ШВИДКЕ відновлення (лікувальні медовухи: 50 HP за 10 с при кулдауні 120 с) —
        //     НЕ розтягуємо: інакше кількість росте на amt, а час на dur, і за секунду краща
        //     пляшка лікує слабше (5★ давало 70 за 18 с = 3.9/с проти 5/с у 1★).
        //     ДОВГЕ відновлення на весь час дії (див. IsLongRestore) — це по суті баф регенерації:
        //     і час, і сумарну кількість множимо на dur, тобто сила за секунду та сама, а діє довше
        //     (Goði's Brew 5★: 1080 HP за 1080 с замість 600 за 600 с).
        //   • m_ttl — тривалість бафа АБО кулдаун повторного пиття, див. TtlIsDuration.
        //   • m_*RegenMultiplier (baseline 1) — підсилюємо лише бонус понад 1: 1 + (v-1)*amt.
        //   • m_*UpFront — миттєве відновлення в момент вживання (здоров'я, витривалість, ейтр,
        //     адреналін). Множимо на amt. Для зіль, уся користь яких миттєва (напр. Dvergr Tonic
        //     із ValheimCuisine), це ЄДИНИЙ важіль зірок, тож воно мусить бути і в тултіпі.
        //   • SE_Shield — запас поглинання щита (m_totalAbsorbDamage) множимо на amt, ttl на dur.
        // -------------------------------------------------------------------------------------

        public struct MeadScaleState
        {
            public StatusEffect se; // SE_Stats або будь-який кастомний StatusEffect (тоді масштабується лише ttl)
            public bool active;
            public float ttl, hOT, hOTd, sOT, sOTd, eOT, eOTd, hRegen, sRegen, eRegen;
            public float hUp, sUp, eUp, aUp;
        }

        // Ефект від такої тривалості вважаємо «довгим»; коротші — разове відновлення без кулдауна.
        private const float LongRestoreMinTtl = 30f;

        /// <summary>
        /// Довге відновлення: розмазане на весь час дії ефекту (тривалість не задана або не менша
        /// за ttl) і сам ефект довгий. Приклад — Goði's Brew із ValheimCuisine: 600 HP за 600 с.
        /// Усе інше — швидке відновлення, його час видачі зірки не змінюють.
        /// </summary>
        private static bool IsLongRestore(float overTimeDuration, float ttl)
            => ttl >= LongRestoreMinTtl && (overTimeDuration <= 0f || overTimeDuration >= ttl);

        /// <summary>Масштабована кількість, округлена до десятих (тултіп друкує число як є).</summary>
        private static float ScaleAmount(float value, float amt) => Mathf.Round(value * amt * 10f) / 10f;

        /// <summary>
        /// Чи дає ефект користь самою своєю ПРИСУТНІСТЮ (резисти, реген-мультиплікатори, швидкість,
        /// вага, скіли тощо). Для таких m_ttl = тривалість бенефіту → масштабуємо.
        /// Для «кількісних» медовух (уся користь — over-time відновлення) m_ttl — це фактично
        /// КУЛДАУН повторного пиття → за спекою не чіпаємо.
        /// </summary>
        public static bool HasPresenceBenefit(SE_Stats se)
        {
            if (se.m_mods != null && se.m_mods.Count > 0) return true; // резисти (мороз, отрута...)
            if (se.m_healthRegenMultiplier != 1f || se.m_staminaRegenMultiplier != 1f || se.m_eitrRegenMultiplier != 1f) return true;
            if (se.m_healthPerTick != 0f) return true;
            if (se.m_runStaminaDrainModifier != 0f || se.m_jumpStaminaUseModifier != 0f || se.m_attackStaminaUseModifier != 0f
                || se.m_blockStaminaUseModifier != 0f || se.m_dodgeStaminaUseModifier != 0f || se.m_swimStaminaUseModifier != 0f
                || se.m_homeItemStaminaUseModifier != 0f || se.m_sneakStaminaUseModifier != 0f || se.m_runStaminaUseModifier != 0f) return true;
            if (se.m_speedModifier != 0f || se.m_swimSpeedModifier != 0f || se.m_jumpModifier != Vector3.zero) return true;
            if (se.m_addMaxCarryWeight != 0f) return true;                       // Mead of Strength
            if (se.m_noiseModifier != 0f || se.m_stealthModifier != 0f) return true;
            if (se.m_maxMaxFallSpeed != 0f || se.m_fallDamageModifier != 0f) return true; // Lightfoot
            if (se.m_addArmor != 0f || se.m_armorMultiplier != 0f) return true;
            if (se.m_damageModifier != 1f) return true;                          // Bzerker
            var p = se.m_percentigeDamageModifiers;
            if (p.m_blunt != 0f || p.m_slash != 0f || p.m_pierce != 0f || p.m_chop != 0f || p.m_pickaxe != 0f
                || p.m_fire != 0f || p.m_frost != 0f || p.m_lightning != 0f || p.m_poison != 0f || p.m_spirit != 0f) return true;
            if (se.m_skillLevel != Skills.SkillType.None || se.m_raiseSkill != Skills.SkillType.None) return true;
            if (se.m_timedBlockBonus != 0f || se.m_staggerModifier != 0f || se.m_adrenalineModifier != 0f) return true;
            if (se.m_windMovementModifier != 0f || se.m_windRunStaminaModifier != 0f) return true;
            // Феромони: BugRepellent (відлякує комах), TrollPheromones (приманює тролів) —
            // користь від самої присутності бафа
            if (se.m_pheromoneTarget != null || se.m_pheromoneFlee) return true;
            if (se.m_pheromoneSpawnChanceOverride != 0f || se.m_pheromoneMaxInstanceOverride != 0
                || se.m_pheromoneSpawnMinLevel != 0 || se.m_pheromoneLevelUpMultiplier != 1f) return true;
            return false;
        }

        /// <summary>
        /// Фінальне рішення «чи масштабувати ttl»: явні presence-поля АБО «порожній» ефект
        /// (без over-time і без upfront) — такий, як MeadTamer: гра перевіряє сам факт
        /// наявності бафа деінде в коді, тож ttl — єдиний важіль зірок.
        /// </summary>
        public static bool TtlIsDuration(SE_Stats se)
        {
            if (HasPresenceBenefit(se)) return true;
            bool hasOverTime = se.m_healthOverTime > 0f || se.m_staminaOverTime > 0f || se.m_eitrOverTime > 0f;
            bool hasUpfront = se.m_healthUpFront > 0f || se.m_staminaUpFront > 0f
                              || se.m_eitrUpFront > 0f || se.m_adrenalineUpFront > 0f;
            return !hasOverTime && !hasUpfront;
        }

        /// <summary>
        /// Правило для m_ttl після масштабування over-time тривалостей:
        ///  • presence-ефект → ttl × dur (це тривалість бенефіту);
        ///  • кількісний → ttl НЕ масштабуємо (це кулдаун), але піднімаємо до найдовшої
        ///    over-time тривалості, щоб ефект не обрізав розтягнуте відновлення
        ///    (lingering-медовухи: ttl == тривалість відновлення).
        /// </summary>
        private static float ScaledTtl(SE_Stats se, bool presence, float dur)
        {
            if (se.m_ttl <= 0f) return se.m_ttl;
            if (presence) return se.m_ttl * dur;
            return Mathf.Max(Mathf.Max(se.m_ttl, se.m_healthOverTimeDuration),
                             Mathf.Max(se.m_staminaOverTimeDuration, se.m_eitrOverTimeDuration));
        }

        /// <summary>
        /// Масштабує шаблон ефекту (для тултіпів; відновлюється через RestoreScaling).
        /// Не-SE_Stats (кастомні класи модових медів) — масштабуємо лише m_ttl:
        /// їхня логіка невідома, але тривалість ефекту — універсальна семантика зірок.
        /// </summary>
        public static MeadScaleState ApplyScaling(StatusEffect anySe, int quality)
        {
            var s = new MeadScaleState();
            if (anySe == null || quality <= 1) return s;

            if (!(anySe is SE_Stats se))
            {
                s.se = anySe;
                s.active = true;
                s.ttl = anySe.m_ttl;
                if (anySe.m_ttl > 0f) anySe.m_ttl *= DurationMultiplier(quality);
                return s;
            }

            float dur = DurationMultiplier(quality);
            float amt = AmountMultiplier(quality);

            s.se = se;
            s.active = true;
            s.ttl = se.m_ttl;
            s.hOT = se.m_healthOverTime;
            s.hOTd = se.m_healthOverTimeDuration;
            s.sOT = se.m_staminaOverTime;
            s.sOTd = se.m_staminaOverTimeDuration;
            s.eOT = se.m_eitrOverTime;
            s.eOTd = se.m_eitrOverTimeDuration;
            s.hRegen = se.m_healthRegenMultiplier;
            s.sRegen = se.m_staminaRegenMultiplier;
            s.eRegen = se.m_eitrRegenMultiplier;
            s.hUp = se.m_healthUpFront;
            s.sUp = se.m_staminaUpFront;
            s.eUp = se.m_eitrUpFront;
            s.aUp = se.m_adrenalineUpFront;

            bool presence = TtlIsDuration(se);

            if (se.m_healthUpFront > 0f) se.m_healthUpFront = ScaleAmount(se.m_healthUpFront, amt);
            if (se.m_staminaUpFront > 0f) se.m_staminaUpFront = ScaleAmount(se.m_staminaUpFront, amt);
            if (se.m_eitrUpFront > 0f) se.m_eitrUpFront = ScaleAmount(se.m_eitrUpFront, amt);
            if (se.m_adrenalineUpFront > 0f) se.m_adrenalineUpFront = ScaleAmount(se.m_adrenalineUpFront, amt);

            // Матеріалізуємо дефолти так само, як SE_Stats.Setup(): OT без власної тривалості = весь ttl
            if (se.m_healthOverTime > 0f && se.m_healthOverTimeDuration <= 0f) se.m_healthOverTimeDuration = se.m_ttl;
            if (se.m_staminaOverTime > 0f && se.m_staminaOverTimeDuration <= 0f) se.m_staminaOverTimeDuration = se.m_ttl;
            if (se.m_eitrOverTime > 0f && se.m_eitrOverTimeDuration <= 0f) se.m_eitrOverTimeDuration = se.m_ttl;

            // se.m_ttl тут ще базовий: він масштабується останнім
            if (se.m_healthOverTime > 0f)
            {
                if (IsLongRestore(se.m_healthOverTimeDuration, se.m_ttl))
                {
                    se.m_healthOverTimeDuration *= dur;
                    se.m_healthOverTime *= dur;
                }
                else
                {
                    se.m_healthOverTime *= amt;
                }
            }

            if (se.m_staminaOverTime > 0f)
            {
                if (IsLongRestore(se.m_staminaOverTimeDuration, se.m_ttl))
                {
                    se.m_staminaOverTimeDuration *= dur;
                    se.m_staminaOverTime *= dur;
                }
                else
                {
                    se.m_staminaOverTime *= amt;
                }
            }

            if (se.m_eitrOverTime > 0f)
            {
                if (IsLongRestore(se.m_eitrOverTimeDuration, se.m_ttl))
                {
                    se.m_eitrOverTimeDuration *= dur;
                    se.m_eitrOverTime *= dur;
                }
                else
                {
                    se.m_eitrOverTime *= amt;
                }
            }

            if (se.m_healthRegenMultiplier > 1f) se.m_healthRegenMultiplier = 1f + (se.m_healthRegenMultiplier - 1f) * amt;
            if (se.m_staminaRegenMultiplier > 1f) se.m_staminaRegenMultiplier = 1f + (se.m_staminaRegenMultiplier - 1f) * amt;
            if (se.m_eitrRegenMultiplier > 1f) se.m_eitrRegenMultiplier = 1f + (se.m_eitrRegenMultiplier - 1f) * amt;

            se.m_ttl = ScaledTtl(se, presence, dur);

            return s;
        }

        public static void RestoreScaling(MeadScaleState s)
        {
            if (!s.active || s.se == null) return;
            s.se.m_ttl = s.ttl;
            if (!(s.se is SE_Stats stats)) return;
            stats.m_healthOverTime = s.hOT;
            stats.m_healthOverTimeDuration = s.hOTd;
            stats.m_staminaOverTime = s.sOT;
            stats.m_staminaOverTimeDuration = s.sOTd;
            stats.m_eitrOverTime = s.eOT;
            stats.m_eitrOverTimeDuration = s.eOTd;
            stats.m_healthRegenMultiplier = s.hRegen;
            stats.m_staminaRegenMultiplier = s.sRegen;
            stats.m_eitrRegenMultiplier = s.eRegen;
            stats.m_healthUpFront = s.hUp;
            stats.m_staminaUpFront = s.sUp;
            stats.m_eitrUpFront = s.eUp;
            stats.m_adrenalineUpFront = s.aUp;
        }

        // ---- Автоперевірка: що саме зірки змінюють у конкретному ефекті ----

        private static readonly string[] AuditLabels =
        {
            "ttl", "HP now", "stamina now", "eitr now", "adrenaline now",
            "HP over time", "HP OT dur", "stamina over time", "stamina OT dur", "eitr over time", "eitr OT dur",
            "HP regen", "stamina regen", "eitr regen"
        };

        private static float[] AuditSnapshot(StatusEffect se)
        {
            var v = new float[AuditLabels.Length];
            v[0] = se.m_ttl;
            if (se is SE_Stats st)
            {
                v[1] = st.m_healthUpFront; v[2] = st.m_staminaUpFront; v[3] = st.m_eitrUpFront; v[4] = st.m_adrenalineUpFront;
                v[5] = st.m_healthOverTime; v[6] = st.m_healthOverTimeDuration;
                v[7] = st.m_staminaOverTime; v[8] = st.m_staminaOverTimeDuration;
                v[9] = st.m_eitrOverTime; v[10] = st.m_eitrOverTimeDuration;
                v[11] = st.m_healthRegenMultiplier; v[12] = st.m_staminaRegenMultiplier; v[13] = st.m_eitrRegenMultiplier;
            }
            return v;
        }

        /// <summary>
        /// Перелік того, що зірки змінюють у шаблоні ефекту («HP now 40→56, ...»), або порожній рядок,
        /// якщо не змінюють нічого. Працює тим самим кодом, що й тултіпи (ApplyScaling/RestoreScaling),
        /// тож показує рівно те, що побачить гравець. Викликається при скані для кожної медовухи —
        /// так напій, якому зірки нічого не дають, видно в журналі без ручного перебору.
        /// </summary>
        public static string DescribeStarEffect(StatusEffect template, int quality)
        {
            if (template == null || quality <= 1) return "";

            float[] before = AuditSnapshot(template);
            float[] after;
            MeadScaleState state = ApplyScaling(template, quality);
            try
            {
                after = AuditSnapshot(template);
            }
            finally
            {
                RestoreScaling(state);
            }

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < before.Length; i++)
            {
                if (Mathf.Approximately(before[i], after[i])) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(AuditLabels[i]).Append(' ')
                  .Append(before[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append('→')
                  .Append(after[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            }

            if (template is SE_Shield shield && shield.m_absorbDamage > 0f && AmountMultiplier(quality) > 1f)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("shield ").Append(shield.m_absorbDamage.ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append('→')
                  .Append((shield.m_absorbDamage * AmountMultiplier(quality)).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Щит на активному клоні: запас поглинання уже виставив SetLevel() — множимо його.</summary>
        public static void ScaleActiveShield(SE_Shield shield, int quality)
        {
            if (shield == null || quality <= 1) return;
            float amt = AmountMultiplier(quality);
            if (amt <= 1f) return;
            var total = HarmonyLib.Traverse.Create(shield).Field<float>("m_totalAbsorbDamage");
            if (total.Value > 0f) total.Value *= amt;
        }

        /// <summary>
        /// Масштабує ВЖЕ АКТИВНИЙ клон ефекту (після SEMan.AddStatusEffect → Clone() → Setup()).
        /// Клон — приватний об'єкт гравця, за нього не воюють інші моди (на відміну від shared-шаблону,
        /// який force-відновлює AllInOneMod у своєму префіксі ConsumeItem).
        ///
        /// Setup() уже прекешував приватні m_healthOverTimeTicks/m_healthOverTimeTickHP і підставив
        /// m_*OverTimeDuration = m_ttl там, де вони були 0 — тому після масштабування полів-джерел
        /// перераховуємо кеш так само, як це робить Setup().
        /// Upfront-значення (m_healthUpFront тощо) Setup() уже видав у базовому розмірі,
        /// тому доливаємо лише різницю до масштабованого.
        /// </summary>
        public static void ScaleActiveEffect(SE_Stats se, int quality)
        {
            if (se == null || quality <= 1) return;

            float dur = DurationMultiplier(quality);
            float amt = AmountMultiplier(quality);
            bool presence = TtlIsDuration(se);

            // Upfront-значення вже застосовані в Setup() з базовою величиною —
            // доливаємо різницю до масштабованої (характер дістаємо з ефекту)
            if (amt > 1f)
            {
                Character ch = HarmonyLib.Traverse.Create(se).Field<Character>("m_character").Value;
                if (ch != null)
                {
                    if (se.m_healthUpFront > 0f) ch.Heal(se.m_healthUpFront * (amt - 1f));
                    if (se.m_staminaUpFront > 0f) ch.AddStamina(se.m_staminaUpFront * (amt - 1f));
                    if (se.m_eitrUpFront > 0f) ch.AddEitr(se.m_eitrUpFront * (amt - 1f));
                    if (se.m_adrenalineUpFront > 0f) ch.AddAdrenaline(se.m_adrenalineUpFront * (amt - 1f));
                }
            }

            if (se.m_healthOverTime > 0f)
            {
                if (se.m_healthOverTimeDuration > 0f && IsLongRestore(se.m_healthOverTimeDuration, se.m_ttl))
                {
                    se.m_healthOverTimeDuration *= dur;
                    se.m_healthOverTime *= dur;
                }
                else
                {
                    se.m_healthOverTime *= amt;
                }
                if (se.m_healthOverTimeInterval > 0f && se.m_healthOverTimeDuration > 0f)
                {
                    float ticks = se.m_healthOverTimeDuration / se.m_healthOverTimeInterval;
                    var tr = HarmonyLib.Traverse.Create(se);
                    tr.Field<float>("m_healthOverTimeTicks").Value = ticks;
                    tr.Field<float>("m_healthOverTimeTickHP").Value = se.m_healthOverTime / ticks;
                }
            }

            if (se.m_staminaOverTime > 0f)
            {
                if (se.m_staminaOverTimeDuration > 0f && IsLongRestore(se.m_staminaOverTimeDuration, se.m_ttl))
                {
                    se.m_staminaOverTimeDuration *= dur;
                    se.m_staminaOverTime *= dur;
                }
                else
                {
                    se.m_staminaOverTime *= amt;
                }
            }

            if (se.m_eitrOverTime > 0f)
            {
                if (se.m_eitrOverTimeDuration > 0f && IsLongRestore(se.m_eitrOverTimeDuration, se.m_ttl))
                {
                    se.m_eitrOverTimeDuration *= dur;
                    se.m_eitrOverTime *= dur;
                }
                else
                {
                    se.m_eitrOverTime *= amt;
                }
            }

            if (se.m_healthRegenMultiplier > 1f) se.m_healthRegenMultiplier = 1f + (se.m_healthRegenMultiplier - 1f) * amt;
            if (se.m_staminaRegenMultiplier > 1f) se.m_staminaRegenMultiplier = 1f + (se.m_staminaRegenMultiplier - 1f) * amt;
            if (se.m_eitrRegenMultiplier > 1f) se.m_eitrRegenMultiplier = 1f + (se.m_eitrRegenMultiplier - 1f) * amt;

            // ttl наприкінці: правило залежить від типу бенефіту, а OT-тривалості вже масштабовані
            se.m_ttl = ScaledTtl(se, presence, dur);
        }
    }
}

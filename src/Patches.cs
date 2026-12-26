using System;
using HarmonyLib;
using UnityEngine;

namespace MeadMastery
{
    internal static class ZdoKeys
    {
        public const string FermenterSkill = "MM_Skill"; // скіл закладальника ×10 (int), 0 = не задано
        public const string FermenterSkillBatch = "MM_SkillBatch"; // s_startTime партії, для якої записано скіл (long)
        public const string RpcSetSkill = "MM_SetSkill";
    }

    /// <summary>
    /// Реєструємо власний RPC на ферментері: запис у ZDO мусить робити ВЛАСНИК об'єкта
    /// (ванільний ферментер так само працює через RPC_AddItem/RPC_Tap).
    /// Зберігаємо СКІЛ (а не готовий результат), щоб кидати зірки окремо на кожну пляшку.
    /// </summary>
    [HarmonyPatch(typeof(Fermenter), "Awake")]
    internal static class Fermenter_Awake_Patch
    {
        private static void Postfix(Fermenter __instance)
        {
            ZNetView nview = __instance.GetComponent<ZNetView>();
            if (nview == null || nview.GetZDO() == null) return;

            nview.Register<int>(ZdoKeys.RpcSetSkill, (sender, skillX10) =>
            {
                if (!nview.IsValid() || !nview.IsOwner()) return;
                ZDO zdo = nview.GetZDO();

                // Скіл належить ПАРТІЇ (її позначає час старту бродіння). Якщо двоє гравців закладають
                // одночасно, гра приймає лише першого (RPC_AddItem), але наш RPC приходить від обох:
                // для вже позначеної партії другий запис ігноруємо, інакше скіл був би від гравця,
                // чию основу бочка не взяла.
                long batch = zdo.GetLong(ZDOVars.s_startTime, 0L);
                if (batch != 0L && zdo.GetLong(ZdoKeys.FermenterSkillBatch, 0L) == batch) return;

                zdo.Set(ZdoKeys.FermenterSkill, skillX10);
                zdo.Set(ZdoKeys.FermenterSkillBatch, batch);
            });
        }
    }

    /// <summary>
    /// Закладання основи у ферментер: запам'ятовуємо скіл гравця (через RPC на власника) + XP.
    /// AddItem виконується на клієнті-інтеракторі.
    /// Сигнатура (звірено): private bool AddItem(Humanoid user, ItemDrop.ItemData item).
    /// </summary>
    [HarmonyPatch(typeof(Fermenter), "AddItem")]
    internal static class Fermenter_AddItem_Patch
    {
        private static void Postfix(Fermenter __instance, bool __result, Humanoid user)
        {
            if (!__result || user == null) return;

            ZNetView nview = __instance.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return;

            // GetSkillFactor — public virtual на Character (0..1), надійніше за GetSkillLevel для Humanoid
            float skill = user.GetSkillFactor(MeadMasteryPlugin.FermentingSkill) * 100f;
            nview.InvokeRPC(ZdoKeys.RpcSetSkill, Mathf.RoundToInt(skill * 10f));

            user.RaiseSkill(MeadMasteryPlugin.FermentingSkill, MeadMasteryPlugin.XpFermenter.Value);

            if (MeadMasteryPlugin.Diag)
            {
                double[] steps = StarRoller.StepChances(skill);
                Jotunn.Logger.LogInfo($"MeadMastery: fermenter loaded at skill {skill:F1}; step chances " +
                    $"2★ {steps[0] * 100:F1}%, 3★ {steps[1] * 100:F1}%, 4★ {steps[2] * 100:F1}%, 5★ {steps[3] * 100:F1}%");
            }
        }
    }

    /// <summary>
    /// Скіл партії забираємо в момент, коли власник ПРИЙНЯВ тап, а не коли з'являються пляшки.
    /// Гра спорожнює ферментер одразу в RPC_Tap, а пляшки видає через m_tapDelay (1.5 с) у DelayedTap.
    /// У цьому вікні ферментер уже порожній, і його можна закласти знову: новий закладальник
    /// записав би свій скіл, стара партія отримала б його, а запис після цього стирався — і нова
    /// партія через 40 хвилин виходила б уся 1★. Тому: тап прийнято → скіл у пам'ять і геть із ZDO.
    /// </summary>
    [HarmonyPatch(typeof(Fermenter), "RPC_Tap")]
    internal static class Fermenter_RpcTap_Patch
    {
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Fermenter, System.Runtime.CompilerServices.StrongBox<float>> TapSkill
            = new System.Runtime.CompilerServices.ConditionalWeakTable<Fermenter, System.Runtime.CompilerServices.StrongBox<float>>();

        private static void Prefix(Fermenter __instance, ref bool __state)
        {
            ZNetView nview = __instance.GetComponent<ZNetView>();
            __state = nview != null && nview.IsValid() && nview.IsOwner()
                      && nview.GetZDO().GetInt(ZDOVars.s_content, 0) != 0;
        }

        private static void Postfix(Fermenter __instance, bool __state)
        {
            if (!__state) return;
            ZNetView nview = __instance.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return;

            ZDO zdo = nview.GetZDO();
            if (zdo.GetInt(ZDOVars.s_content, 0) != 0) return; // тап не прийнято (ще бродить)

            float skill = zdo.GetInt(ZdoKeys.FermenterSkill, 0) / 10f;
            zdo.Set(ZdoKeys.FermenterSkill, 0);
            zdo.Set(ZdoKeys.FermenterSkillBatch, 0L);

            TapSkill.Remove(__instance);
            TapSkill.Add(__instance, new System.Runtime.CompilerServices.StrongBox<float>(skill));
        }
    }

    /// <summary>
    /// Проставляння якості на предмети, які випльовує ферментер.
    /// DelayedTap виконується ТІЛЬКИ на власнику (Invoke з RPC_Tap під IsOwner) — якраз там,
    /// де і треба писати ZDO предметів. Спавн: Instantiate(conversion.m_to) біля m_outputPoint.
    /// Зірки кидаються ОКРЕМО на кожну пляшку від збереженого скіла закладальника.
    /// Фільтр дропів: правильний префаб + якість 1 + щойно створений (m_spawnTime) + радіус.
    /// Квалі виставляємо через public SetQuality; ItemDrop.Start() сам збереже в ZDO.
    /// </summary>
    [HarmonyPatch(typeof(Fermenter), "DelayedTap")]
    internal static class Fermenter_DelayedTap_Patch
    {
        private static void Postfix(Fermenter __instance)
        {
            // Скіл цієї партії відкладено в момент тапу (Fermenter_RpcTap_Patch); ZDO тут уже не чіпаємо —
            // у ньому може лежати скіл НАСТУПНОЇ партії, якщо ферментер устигли закласти знову.
            if (!Fermenter_RpcTap_Patch.TapSkill.TryGetValue(__instance, out var stash)) return;
            float skill = stash.Value;
            Fermenter_RpcTap_Patch.TapSkill.Remove(__instance);

            if (skill <= 0f) return;

            // З Valheim 1.0 ферментер зберігає вміст як стабільний хеш назви вхідного префаба (int),
            // а не як рядок; конверсію гра шукає тим самим порівнянням хешів (GetItemConversion).
            int tapItemHash = Traverse.Create(__instance).Field<int>("m_delayedTapItem").Value;
            if (tapItemHash == 0) return;

            // Вихідний префаб конверсії (m_conversion — public)
            ItemDrop output = null;
            int maxCount = 0;
            foreach (Fermenter.ItemConversion conv in __instance.m_conversion)
            {
                if (conv.m_from != null && conv.m_from.gameObject.name.GetStableHashCode() == tapItemHash)
                {
                    output = conv.m_to;
                    maxCount = conv.m_producedItems;
                    break;
                }
            }
            if (output == null) return;

            string outputPrefab = output.gameObject.name;

            // Зірки лише для зареєстрованих медовух. Моди додають ферментери й для їжі (квашення,
            // сири): такий вихід не в реєстрі, його m_maxQuality лишається 1, і якість понад 1 зробила б
            // предмет «невидимо іншим» — не стакається зі звичайним (Inventory.FindFreeStackItem
            // порівнює m_quality) і не рахується як інгредієнт (Player.HaveRequirementItems
            // перебирає якості лише до m_maxQuality).
            if (!MeadRegistry.IsMeadPrefab(outputPrefab))
            {
                if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo($"MeadMastery: tap of '{outputPrefab}' — not a registered mead, no stars");
                return;
            }

            Vector3 origin = __instance.m_outputPoint != null
                ? __instance.m_outputPoint.position
                : __instance.transform.position;

            int processed = 0;
            var rolls = new System.Text.StringBuilder();
            foreach (ItemDrop drop in UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None))
            {
                if (processed >= maxCount) break;
                if (drop == null || drop.m_itemData?.m_dropPrefab == null) continue;
                if (drop.m_itemData.m_dropPrefab.name != outputPrefab) continue;
                if (drop.m_itemData.m_quality != 1) continue;
                if (Vector3.Distance(drop.transform.position, origin) > 2.5f) continue;

                // Тільки щойно заспавнені цим тапом — захист від апгрейду чужих дропів поруч
                float spawnTime = Traverse.Create(drop).Field<float>("m_spawnTime").Value;
                if (Time.time - spawnTime > 0.5f) continue;

                int stars = StarRoller.Roll(skill); // окремий кидок на кожну пляшку
                if (stars > 1)
                {
                    drop.SetQuality(stars); // ItemDrop.Start() (наступний кадр) збереже в ZDO через Save()
                }
                processed++;
                rolls.Append(stars).Append("★ ");
            }

            if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo($"MeadMastery: tap at skill {skill:F1} → {processed}/{maxCount} rolls: {rolls}");
        }
    }

    /// <summary>
    /// XP за крафт основи медовухи в котлі.
    /// m_craftRecipe читаємо в Prefix, успіх визначаємо за фактичним приростом предмета в інвентарі
    /// (DoCrafting має багато ранніх виходів: реквізити, повний інвентар, DLC).
    /// </summary>
    [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
    internal static class InventoryGui_DoCrafting_Patch
    {
        private struct CraftState
        {
            public string prefabName;
            public string sharedName;
            public int countBefore;
        }

        private static void Prefix(InventoryGui __instance, Player player, ref CraftState __state)
        {
            __state = default;
            if (player == null) return;

            Recipe recipe = Traverse.Create(__instance).Field<Recipe>("m_craftRecipe").Value;
            if (recipe?.m_item == null) return;

            string prefab = recipe.m_item.gameObject.name;
            if (!IsFermentingCraft(prefab)) return;

            __state.prefabName = prefab;
            __state.sharedName = recipe.m_item.m_itemData.m_shared.m_name;
            __state.countBefore = player.GetInventory().CountItems(__state.sharedName);
        }

        private static void Postfix(Player player, CraftState __state)
        {
            if (player == null || string.IsNullOrEmpty(__state.prefabName)) return;
            if (player.GetInventory().CountItems(__state.sharedName) <= __state.countBefore) return;

            player.RaiseSkill(MeadMasteryPlugin.FermentingSkill, MeadMasteryPlugin.XpCauldron.Value);
        }

        // Основи медовух: за ванільним патерном назви ("MeadBase*") АБО за фактом — усе, що якийсь
        // ферментер перетворює на зареєстровану медовуху (модові основи називаються як завгодно,
        // напр. VC_HunterMeadBase у ValheimCuisine) + наші основи конвертації
        private static bool IsFermentingCraft(string prefab)
            => prefab.StartsWith("MeadBase")
               || MeadRegistry.IsMeadBasePrefab(prefab)
               || prefab == ModItems.ThickenerBase
               || prefab == ModItems.DiluterBase;
    }

    /// <summary>
    /// Масштабування ефекту при вживанні медовухи.
    ///
    /// ЧОМУ САМЕ POSTFIX ПО АКТИВНОМУ КЛОНУ: за shared-шаблон ефекту воюють інші моди —
    /// Herbalist множить m_ttl у своєму префіксі, а AllInOneMod (Patch_..._FixHerbalistDurationBug)
    /// двома префіксами (пріоритети 800 і 0) захоплює і force-відновлює ttl шаблону ДО тіла методу,
    /// затираючи будь-яке наше префіксне масштабування. Натомість клон, який створює
    /// SEMan.AddStatusEffect у тілі методу, — приватний об'єкт гравця: масштабуємо його ПІСЛЯ
    /// тіла (Postfix), і жоден шаблонний трюк інших модів нас більше не стосується.
    /// Приватні кеші Setup() (тіки HoT) перераховує StarRoller.ScaleActiveEffect.
    /// </summary>
    [HarmonyPatch(typeof(Player), "ConsumeItem")]
    internal static class Player_ConsumeItem_Patch
    {
        // Маркер уже масштабованих клонів: якщо якийсь мод дозволяє пити при активному ефекті,
        // AddStatusEffect лише скидає таймер СТАРОГО клона — його не можна масштабувати вдруге.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StatusEffect, object> Scaled
            = new System.Runtime.CompilerServices.ConditionalWeakTable<StatusEffect, object>();

        private static void Postfix(Player __instance, ItemDrop.ItemData item, bool __result)
        {
            if (!__result || item == null || item.m_quality <= 1) return;

            if (!MeadRegistry.IsMead(item))
            {
                if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo($"MeadMastery: consumed '{item.m_shared?.m_name}' q{item.m_quality} — NOT in mead registry, no scaling");
                return;
            }

            StatusEffect template = item.m_shared.m_consumeStatusEffect;
            if (template == null) return;

            StatusEffect activeAny = __instance.GetSEMan().GetStatusEffect(template.NameHash());
            if (activeAny == null)
            {
                if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo($"MeadMastery: {item.m_shared.m_name} q{item.m_quality} — active SE not found, no scaling");
                return;
            }

            if (Scaled.TryGetValue(activeAny, out _)) return; // повторний ковток по вже масштабованому клону
            Scaled.Add(activeAny, null);

            string mode;
            if (activeAny is SE_Stats active)
            {
                float ttlBefore = active.m_ttl, hotBefore = active.m_healthOverTime,
                      sotBefore = active.m_staminaOverTime, eotBefore = active.m_eitrOverTime;
                float amtBonus = StarRoller.AmountMultiplier(item.m_quality) - 1f;
                string upfront =
                    (active.m_healthUpFront > 0f ? $", HP now {active.m_healthUpFront:F0}+{active.m_healthUpFront * amtBonus:F1}" : "") +
                    (active.m_staminaUpFront > 0f ? $", stamina now {active.m_staminaUpFront:F0}+{active.m_staminaUpFront * amtBonus:F1}" : "") +
                    (active.m_eitrUpFront > 0f ? $", eitr now {active.m_eitrUpFront:F0}+{active.m_eitrUpFront * amtBonus:F1}" : "") +
                    (active.m_adrenalineUpFront > 0f ? $", adrenaline now {active.m_adrenalineUpFront:F0}+{active.m_adrenalineUpFront * amtBonus:F1}" : "");

                StarRoller.ScaleActiveEffect(active, item.m_quality);

                mode = StarRoller.TtlIsDuration(active) ? "duration-scaled" : "cooldown-preserved";
                if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo(
                    $"MeadMastery: consumed {item.m_shared.m_name} {item.m_quality}★ [{mode}] — " +
                    $"dur x{StarRoller.DurationMultiplier(item.m_quality):F2}, amt x{StarRoller.AmountMultiplier(item.m_quality):F2}; " +
                    $"ACTIVE ttl {ttlBefore:F0}→{active.m_ttl:F0}, healthOT {hotBefore:F0}→{active.m_healthOverTime:F0}, " +
                    $"staminaOT {sotBefore:F0}→{active.m_staminaOverTime:F0}, eitrOT {eotBefore:F0}→{active.m_eitrOverTime:F0}{upfront}");
            }
            else
            {
                // Кастомний клас ефекту (модові меди): логіка невідома, масштабуємо тривалість
                float ttlBefore = activeAny.m_ttl;
                if (activeAny.m_ttl > 0f) activeAny.m_ttl *= StarRoller.DurationMultiplier(item.m_quality);
                if (activeAny is SE_Shield shield) StarRoller.ScaleActiveShield(shield, item.m_quality);
                mode = activeAny is SE_Shield ? "shield (ttl + absorb)" : $"ttl-only ({activeAny.GetType().Name})";
                if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo(
                    $"MeadMastery: consumed {item.m_shared.m_name} {item.m_quality}★ [{mode}] — ACTIVE ttl {ttlBefore:F0}→{activeAny.m_ttl:F0}");
            }

            __instance.Message(MessageHud.MessageType.TopLeft,
                $"{Localization.instance.Localize(item.m_shared.m_name)} {new string('★', item.m_quality)}");
        }
    }

    /// <summary>
    /// Тултіп медовухи показує масштабовані під її зірки значення ефекту.
    /// Той самий трюк: тимчасово масштабуємо shared-шаблон на час генерації тултіпа
    /// (GetTooltip читає m_consumeStatusEffect.GetTooltipString(), який бере поля шаблону).
    /// crafting=true (вікно крафту) показує базові значення — і це правильно.
    /// </summary>
    [HarmonyPatch]
    internal static class ItemData_GetTooltip_Patch
    {
        // Статичний GetTooltip(ItemData item, int qualityLevel, bool crafting, ...): хвіст параметрів
        // гра міняє між версіями (1.0 додала "appending"), тому шукаємо перевантаження за іменем
        // і першими трьома параметрами, а не за повним списком типів.
        private static System.Reflection.MethodBase TargetMethod()
        {
            foreach (System.Reflection.MethodInfo method in AccessTools.GetDeclaredMethods(typeof(ItemDrop.ItemData)))
            {
                if (method.Name != nameof(ItemDrop.ItemData.GetTooltip) || !method.IsStatic) continue;

                System.Reflection.ParameterInfo[] p = method.GetParameters();
                if (p.Length >= 3
                    && p[0].ParameterType == typeof(ItemDrop.ItemData) && p[0].Name == "item"
                    && p[1].ParameterType == typeof(int) && p[1].Name == "qualityLevel"
                    && p[2].ParameterType == typeof(bool) && p[2].Name == "crafting")
                {
                    return method;
                }
            }
            return null; // Harmony кине виняток, його перехопить поштучне застосування патчів у плагіні
        }

        private static void Prefix(ItemDrop.ItemData item, int qualityLevel, bool crafting, ref StarRoller.MeadScaleState __state)
        {
            __state = default;
            if (crafting || item == null || qualityLevel <= 1) return;
            if (!MeadRegistry.IsMead(item)) return;

            StatusEffect template = item.m_shared.m_consumeStatusEffect;
            if (template != null)
            {
                __state = StarRoller.ApplyScaling(template, qualityLevel);
            }
        }

        private static void Finalizer(StarRoller.MeadScaleState __state)
        {
            StarRoller.RestoreScaling(__state);
        }
    }

    /// <summary>
    /// Зареєстровані медовухи мають m_maxQuality 5, і для гри це «предмет, який можна покращити».
    /// Якщо в медовухи чи зілля є прямий рецепт (зілля з казанів інших модів), вкладка «Покращити»
    /// на станції пропонувала б підняти зірку: ціна покращення — m_amountPerLevel, а в рецептах
    /// питва це 0, тобто задарма. Зірки дають лише ферментер і бочки, тому такі рядки не показуємо.
    /// item != null буває тільки у вкладці покращення (у вкладці крафту гра передає null).
    /// </summary>
    [HarmonyPatch(typeof(InventoryGui), "AddRecipeToList")]
    internal static class InventoryGui_AddRecipeToList_Patch
    {
        private static bool Prefix(ItemDrop.ItemData item)
        {
            return item == null || !MeadRegistry.IsMead(item);
        }
    }

    /// <summary>
    /// Медовухи як ІНГРЕДІЄНТИ чужих рецептів (у ValheimCuisine таких багато).
    ///
    /// Гра рахує інгредієнт окремо по кожній якості й бере найбільшу купку
    /// (Player.HaveRequirementItems: цикл j = 1..m_maxQuality, CountItems(name, j)), тож 3×1★ + 2×2★
    /// не закривають рецепт на 5 штук. А списує потім без огляду на якість, у порядку слотів
    /// (Inventory.RemoveItem(name, amount, -1)) — може спалити 5★, коли поруч лежить 1★.
    ///
    /// Виправляємо обидва боки, і тільки для зареєстрованих медовух:
    ///  • під час перевірки рецепта підрахунок «за якістю» повертає суму по всіх зірках;
    ///  • під час списання ресурсів спершу йдуть найнижчі зірки.
    /// Лічильники-області вмикаються лише на час відповідного методу гри, тож решта викликів
    /// CountItems / RemoveItem (торговці, інші моди, наші бочки) працює як завжди.
    /// </summary>
    internal static class IngredientScope
    {
        public static int Checking;  // усередині Player.HaveRequirementItems
        public static int Consuming; // усередині Player.ConsumeResources
    }

    [HarmonyPatch(typeof(Player), "HaveRequirementItems")]
    internal static class Player_HaveRequirementItems_Patch
    {
        private static void Prefix(Recipe piece, ref bool __state)
        {
            // Рецепти «досить одного з інгредієнтів» не чіпаємо: далі гра сама шукає купку однієї
            // якості (Player.GetFirstRequiredItem) і без неї падає з помилкою, тож і перевірка
            // має лишатись погодженою з нею — по одній якості.
            if (piece != null && piece.m_requireOnlyOneIngredient) return;
            __state = true;
            IngredientScope.Checking++;
        }

        private static void Finalizer(bool __state)
        {
            if (__state && IngredientScope.Checking > 0) IngredientScope.Checking--;
        }
    }

    [HarmonyPatch(typeof(Inventory), nameof(Inventory.CountItems))]
    internal static class Inventory_CountItems_Patch
    {
        private static void Postfix(Inventory __instance, string name, int quality, bool matchWorldLevel, ref int __result)
        {
            if (IngredientScope.Checking <= 0 || quality < 1 || name == null) return;
            if (!MeadRegistry.IsMeadSharedName(name)) return;

            int total = 0;
            foreach (ItemDrop.ItemData item in __instance.GetAllItems())
            {
                if (item.m_shared.m_name == name && (!matchWorldLevel || item.m_worldLevel >= Game.m_worldLevel))
                {
                    total += item.m_stack;
                }
            }
            __result = total;
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ConsumeResources))]
    internal static class Player_ConsumeResources_Patch
    {
        private static void Prefix(ref bool __state)
        {
            __state = true;
            IngredientScope.Consuming++;
        }

        private static void Finalizer(bool __state)
        {
            if (__state && IngredientScope.Consuming > 0) IngredientScope.Consuming--;
        }
    }

    [HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(string), typeof(int), typeof(int), typeof(bool) })]
    internal static class Inventory_RemoveItemByName_Patch
    {
        private static readonly System.Collections.Generic.List<ItemDrop.ItemData> Matches
            = new System.Collections.Generic.List<ItemDrop.ItemData>();

        private static bool Prefix(Inventory __instance, string name, int amount, int itemQuality, bool worldLevelBased)
        {
            if (IngredientScope.Consuming <= 0 || itemQuality >= 0 || amount <= 0) return true;
            if (!MeadRegistry.IsMeadSharedName(name)) return true;

            Matches.Clear();
            bool mixedStars = false;
            foreach (ItemDrop.ItemData item in __instance.GetAllItems())
            {
                if (item.m_shared.m_name != name) continue;
                if (worldLevelBased && item.m_worldLevel < Game.m_worldLevel) continue;
                if (Matches.Count > 0 && item.m_quality != Matches[0].m_quality) mixedStars = true;

                // вставка зі збереженням порядку слотів усередині однієї зірковості
                int at = Matches.Count;
                while (at > 0 && Matches[at - 1].m_quality > item.m_quality) at--;
                Matches.Insert(at, item);
            }

            if (!mixedStars)
            {
                Matches.Clear();
                return true; // одна зірковість — гра впорається сама
            }

            foreach (ItemDrop.ItemData item in Matches)
            {
                int take = Mathf.Min(item.m_stack, amount);
                __instance.RemoveItem(item, take);
                amount -= take;
                if (amount <= 0) break;
            }
            Matches.Clear();
            return false;
        }
    }

    /// <summary>
    /// М'який патч ZenUI: його TooltipSummary.GetTooltipSummary читає m_ttl шаблону НАПРЯМУ
    /// (іконка ⏱), повз ItemData.GetTooltip — тому окремо обгортаємо і його тим самим
    /// scale/restore. Патчиться вручну з Awake лише якщо ZenUI присутній.
    /// Клас навмисно БЕЗ [HarmonyPatch], щоб PatchAll його не чіпав.
    /// </summary>
    internal static class ZenUiTooltip_Patch
    {
        public static void TryPatch(Harmony harmony)
        {
            Type t = Type.GetType("ZenUI.Section.TooltipSummary, ZenUI");
            var target = t != null ? AccessTools.Method(t, "GetTooltipSummary") : null;
            if (target == null) return;

            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(ZenUiTooltip_Patch), nameof(Prefix)),
                finalizer: new HarmonyMethod(typeof(ZenUiTooltip_Patch), nameof(Finalizer)));
            Jotunn.Logger.LogInfo("MeadMastery: ZenUI detected — TooltipSummary patched for star-scaled ⏱/values");
        }

        private static void Prefix(ItemDrop.ItemData item, ref StarRoller.MeadScaleState __state)
        {
            __state = default;
            if (item == null || item.m_quality <= 1) return;
            if (!MeadRegistry.IsMead(item)) return;

            StatusEffect template = item.m_shared.m_consumeStatusEffect;
            if (template != null)
            {
                __state = StarRoller.ApplyScaling(template, item.m_quality);
            }
        }

        private static void Finalizer(StarRoller.MeadScaleState __state)
        {
            StarRoller.RestoreScaling(__state);
        }
    }
}

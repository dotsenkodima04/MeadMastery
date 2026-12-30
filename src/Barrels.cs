using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace MeadMastery
{
    /// <summary>Реєстрація двох нових бочок як будівельних елементів (клони ферментера).</summary>
    public static class Barrels
    {
        public static void RegisterPieces()
        {
            if (MeadMasteryPlugin.Diag) ModelStats.DumpVanillaReferences();

            RegisterBarrel("MM_BarrelThickener", "$mm_barrel_thickener", "$mm_barrel_thickener_desc",
                ConverterBarrel.Mode.Thicken, "Reducer", new Color(0.55f, 0.35f, 0.15f),
                Cost("FineWood", 20), Cost("Bronze", 3), Cost("Copper", 4), Cost("Resin", 5));
            RegisterBarrel("MM_BarrelDiluter", "$mm_barrel_diluter", "$mm_barrel_diluter_desc",
                ConverterBarrel.Mode.Dilute, "Diluter", new Color(0.35f, 0.45f, 0.65f),
                Cost("FineWood", 15), Cost("Bronze", 2), Cost("Tin", 2), Cost("Resin", 5));

            PrefabManager.OnVanillaPrefabsAvailable -= RegisterPieces;
            MeadMasteryPlugin.ApplySkillIcon();
        }

        // Запасний вигляд, якщо моделі з теки Assets не завантажились: перефарбована ванільна бочка цього розміру
        private const float FallbackScale = 0.7f;
        // Ванільні ефекти завантаження й видачі розраховані на бочку бродіння, а нові моделі менші
        private const float VanillaEffectScale = 0.7f;

        /// <summary>Ресурс будівництва; при розбиранні повертається повністю, як у ванільних споруд.</summary>
        private static RequirementConfig Cost(string prefab, int amount) => new RequirementConfig(prefab, amount, 0, true);

        private static void RegisterBarrel(string name, string token, string descToken, ConverterBarrel.Mode mode,
            string modelName, Color fallbackTint, params RequirementConfig[] cost)
        {
            PieceConfig cfg = new PieceConfig
            {
                Name = token,
                Description = descToken,
                PieceTable = PieceTables.Hammer,
                CraftingStation = CraftingStations.Workbench,
                Category = "Crafting"
            };
            foreach (RequirementConfig requirement in cost) cfg.AddRequirement(requirement);

            CustomPiece piece = new CustomPiece(name, "fermenter", cfg);
            GameObject prefab = piece.PiecePrefab;

            ConverterBarrel barrel = prefab.AddComponent<ConverterBarrel>();
            barrel.m_mode = mode;
            barrel.m_nameToken = token;

            // Ванільну логіку ферментера прибираємо, лишаємо модель, колайдери, WearNTear.
            // Його візуальні об'єкти та ефекти перед цим переносимо у «гнізда» нашої бочки.
            Fermenter vanilla = prefab.GetComponent<Fermenter>();
            if (vanilla != null)
            {
                barrel.m_processingObject = vanilla.m_fermentingObject; // бульбашки бродіння
                barrel.m_readyObject = vanilla.m_readyObject;           // індикатор готовності
                barrel.m_loadedObject = vanilla.m_topObject;            // кришка
                barrel.m_loadEffects = vanilla.m_addedEffects;
                barrel.m_collectEffects = vanilla.m_tapEffects;
                barrel.m_outputEffects = vanilla.m_spawnEffects;
                barrel.m_outputPoint = vanilla.m_outputPoint;
                barrel.m_collectDelay = vanilla.m_tapDelay;
                barrel.m_hoverOffset = vanilla.m_hoverOffset;
                barrel.m_roofCheckPoint = vanilla.m_roofCheckPoint;
                UnityEngine.Object.DestroyImmediate(vanilla);
            }

            // Switch — власний Interactable на дочірніх колайдерах ферментера; без видалення
            // він перехоплюватиме [E] замість ConverterBarrel.
            foreach (Switch sw in prefab.GetComponentsInChildren<Switch>(true))
            {
                UnityEngine.Object.DestroyImmediate(sw);
            }

            float modelScale = Mathf.Clamp(MeadMasteryPlugin.BarrelModelScale.Value, 0.5f, 1.5f);
            if (CustomVisuals.TryApplyBarrelModel(prefab, barrel, modelName, modelScale))
            {
                barrel.m_effectScale = VanillaEffectScale * modelScale;
            }
            else
            {
                // Запасний вигляд: ванільна бочка з відтінком, щоб дві бочки хоч якось відрізнялись.
                // Фарбування — лише там, де є графіка, і воно не має зірвати реєстрацію споруди.
                if (!CustomVisuals.Headless)
                {
                    try
                    {
                        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>())
                        {
                            foreach (Material m in r.materials)
                            {
                                if (m != null && m.HasProperty("_Color")) m.color = fallbackTint;
                            }
                        }
                    }
                    catch (System.Exception e)
                    {
                        Jotunn.Logger.LogWarning($"MeadMastery: fallback tint for '{name}' not applied: {e.GetBaseException().Message}");
                    }
                }
                prefab.transform.localScale *= FallbackScale;
                barrel.m_effectScale = FallbackScale;
            }

            // Гнізда можна задати й дочірніми об'єктами з іменами mm_*
            barrel.BindNamedSlots();

            // Вигляд за замовчуванням (його ж бачить «привид» під час розміщення)
            barrel.ShowState(ConverterBarrel.VisualState.Empty);
            barrel.ApplySmokeMode();

            PieceManager.Instance.AddPiece(piece);
        }
    }

    /// <summary>
    /// Кастомна бочка-конвертер. Стан повністю в ZDO ⇒ мультиплеєр і збереження світу.
    /// Загущення: ThickenInputCount × N★ (однакові) + 1 основа загущення → 1 × (N+1)★
    /// Розбавлення: 1 × N★ (N≥2) + 1 основа розбавлення → DiluteOutputCount × (N-1)★
    ///
    /// МУЛЬТИПЛЕЄР: писати ZDO може лише власник об'єкта.
    ///  • Завантаження: предмети знімаються з інвентаря гравця локально, тому гравець
    ///    клеймить власність (ClaimOwnership) і пише сам — патерн Player.RemovePiece.
    ///  • Видача: запит іде RPC до власника, який перевіряє готовність, скидає стан і спавнить
    ///    продукт — патерн Fermenter.RPC_Tap. Два гравці, що натиснули одночасно, не подвоять продукт.
    /// Час старту — DateTime.Ticks від ZNet.GetTime(), як у ванільного Fermenter (s_startTime).
    ///
    /// ВИГЛЯД відокремлений від логіки через «гнізда» (m_processingObject, m_readyObject,
    /// m_loadedObject, m_outputPoint, три списки ефектів). Зараз їх заповнює клон ферментера;
    /// власна модель підставляє свої об'єкти з іменами mm_processing / mm_ready / mm_loaded / mm_output.
    ///
    /// UX завантаження:
    ///  • [E] на бочці — автозабір з інвентаря: медовухи (до потрібної кількості) + основа за одне натискання;
    ///  • UseItem (предмет з хотбара, дивлячись на бочку) — точкове завантаження, якщо
    ///    в інвентарі кілька видів медовух і треба вибрати явно.
    /// </summary>
    public class ConverterBarrel : MonoBehaviour, Interactable, Hoverable
    {
        public enum Mode { Thicken, Dilute }
        public enum VisualState { Unknown = -1, Empty, Loading, Processing, Ready }

        public Mode m_mode;
        public string m_nameToken = "$mm_barrel_thickener";
        public float m_hoverOffset;

        // ---- Гнізда вигляду (заповнюються при реєстрації префаба, копіюються в кожен екземпляр) ----
        public GameObject m_processingObject;   // видно, поки йде обробка
        public GameObject m_readyObject;        // видно, коли продукт готовий
        public GameObject m_loadedObject;       // видно, коли в бочці щось є (у ферментера — кришка)
        public Transform m_outputPoint;         // де з'являється продукт
        public Transform m_roofCheckPoint;      // звідки перевіряється дах і укриття (як у ферментера)
        public GameObject m_realSmokeObject;    // справжній дим від жару (лежить у гнізді «працює»)
        public GameObject m_softSmokeObject;    // легкий димок замість нього, коли справжній вимкнено
        public EffectList m_loadEffects = new EffectList();     // при завантаженні
        public EffectList m_collectEffects = new EffectList();  // при відкритті крана
        public EffectList m_outputEffects = new EffectList();   // у точці появи продукту
        public float m_collectDelay = 1.5f;     // пауза між краном і появою продукту (у власних моделей 0)
        public float m_effectScale = 1f;

        public const string SlotProcessing = "mm_processing";
        public const string SlotReady = "mm_ready";
        public const string SlotLoaded = "mm_loaded";
        public const string SlotOutput = "mm_output";

        private const string KeyPrefab = "MM_B_Prefab";
        private const string KeyQuality = "MM_B_Quality";
        private const string KeyCount = "MM_B_Count";
        private const string KeyBase = "MM_B_Base";
        private const string KeyStart = "MM_B_Start"; // DateTime.Ticks (long), 0 = не запущено
        private const string KeyCheated = "MM_B_Cheated"; // 1 = серед завантаженого був «читерський» предмет

        private const string RpcCollect = "MM_BarrelCollect";     // будь-хто → власнику: видай продукт
        private const string RpcCollected = "MM_BarrelCollected"; // власник → тому, хто просив: видано

        // Значення ZDOVars.s_cheated, яким гра позначає об'єкт, збудований читами (CheatUtils.c_CheatRevision)
        private const int VanillaCheatRevision = 2;

        private const float VisualUpdateInterval = 2f; // як Fermenter.SlowUpdate

        private ZNetView _nview;
        private VisualState _shownState = VisualState.Unknown;

        // Дах і укриття — як у ванільного Fermenter: кожен клієнт рахує сам раз на 10 секунд,
        // а таймер обробки скидає лише власник об'єкта.
        private const float CoverCheckInterval = 10f;   // Fermenter.UpdateCover
        private const float MinCover = 0.7f;            // Fermenter: m_exposed = coverPercentage < 0.7
        private float _coverTimer;
        private bool _exposed;
        private bool _hasRoof = true;

        /// <summary>Вид медовухи в інвентарі гравця: префаб + зірковість.</summary>
        private sealed class MeadKind
        {
            public string Prefab;
            public int Quality;
            public string SharedName;
            public int Total;
            public string Key => Prefab + "#" + Quality;
        }

        // Який вид медовухи забере [E] з інвентаря. Це суто локальний вибір гравця на цьому клієнті:
        // він не пишеться в ZDO і не передається мережею, а при кожному натисканні звіряється з тим,
        // що реально лежить в інвентарі. Тому розсинхронізуватись тут нічому.
        private string _selectedKindKey;

        // Підказка малюється щокадру, а інвентар міняється рідко — список видів для неї кешується
        private const float HoverRefreshInterval = 0.25f;
        private List<MeadKind> _hoverKinds;
        private bool _hoverHasBase;
        private float _hoverTime = -1f;

        private int NeedMead => m_mode == Mode.Thicken ? MeadMasteryPlugin.ThickenInputCount.Value : 1;
        private string NeedBasePrefab => m_mode == Mode.Thicken ? ModItems.ThickenerBase : ModItems.DiluterBase;

        private void Awake()
        {
            _nview = GetComponent<ZNetView>();
            if (_nview == null || _nview.GetZDO() == null) return; // «привид» розміщення: без мережі й оновлень

            _nview.Register(RpcCollect, RPC_Collect);
            _nview.Register(RpcCollected, RPC_Collected);

            // Зруйновану бочку не можна залишити з предметами всередині: вміст випадає, як зі скрині
            WearNTear wearNTear = GetComponent<WearNTear>();
            if (wearNTear != null) wearNTear.m_onDestroyed += OnDestroyed;

            // Першу перевірку даху відкладаємо на кілька секунд: одразу після завантаження зони сусідні
            // споруди (той самий дах) можуть ще не з'явитись, і бочка даремно скинула б свій таймер.
            _coverTimer = 4f;
            RefreshVisuals();
            // Випадковий зсув, щоб бочки однієї бази не оновлювались в одному кадрі
            InvokeRepeating(nameof(UpdateVisuals), UnityEngine.Random.Range(0.5f, VisualUpdateInterval), VisualUpdateInterval);
        }

        private bool Ready => _nview != null && _nview.IsValid() && ZNet.instance != null;

        /// <summary>Перед записом у ZDO мусимо бути власником об'єкта, інакше запис загубиться при синхронізації.</summary>
        private void ClaimOwnership()
        {
            if (!_nview.IsOwner()) _nview.ClaimOwnership();
        }

        // ---------- Вигляд ----------

        /// <summary>Перевизначає гнізда дочірніми об'єктами з іменами mm_* (якщо власна модель їх має).</summary>
        public void BindNamedSlots()
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case SlotProcessing: m_processingObject = t.gameObject; break;
                    case SlotReady: m_readyObject = t.gameObject; break;
                    case SlotLoaded: m_loadedObject = t.gameObject; break;
                    case SlotOutput: m_outputPoint = t; break;
                }
            }
        }

        public void ShowState(VisualState state)
        {
            _shownState = state;
            if (m_processingObject != null) m_processingObject.SetActive(state == VisualState.Processing);
            if (m_readyObject != null) m_readyObject.SetActive(state == VisualState.Ready);
            if (m_loadedObject != null) m_loadedObject.SetActive(state != VisualState.Empty);
        }

        private VisualState CurrentState()
        {
            if (IsReady()) return VisualState.Ready;
            if (IsProcessing()) return VisualState.Processing;
            ZDO zdo = _nview.GetZDO();
            return zdo.GetInt(KeyCount, 0) > 0 || zdo.GetInt(KeyBase, 0) > 0 ? VisualState.Loading : VisualState.Empty;
        }

        /// <summary>Стан читається з ZDO, тому всі гравці бачать однакове. Об'єкти перемикаються лише при зміні стану.</summary>
        private void UpdateVisuals()
        {
            if (!Ready) return;
            UpdateCover(VisualUpdateInterval);
            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            VisualState state = CurrentState();
            // Без даху обробка стоїть: жар, пара і краплі зникають (у ферментера так само гаснуть бульбашки)
            if (state == VisualState.Processing && Unsheltered) state = VisualState.Loading;
            if (state != _shownState) ShowState(state);
            ApplySmokeMode();
        }

        /// <summary>Який дим показувати — справжній чи легкий. Налаштування може змінитись під час гри (синхронізація з сервером).</summary>
        public void ApplySmokeMode()
        {
            bool real = m_realSmokeObject != null && MeadMasteryPlugin.BarrelRealSmoke.Value;
            if (m_realSmokeObject != null && m_realSmokeObject.activeSelf != real) m_realSmokeObject.SetActive(real);
            if (m_softSmokeObject != null && m_softSmokeObject.activeSelf == real) m_softSmokeObject.SetActive(!real);
        }

        // ---------- Дах і укриття ----------

        private bool Unsheltered => !_hasRoof || _exposed;

        /// <summary>Ванільний текст причини: «потрібен дах» або «надто відкрите місце».</summary>
        // «Готово! [E] Забрати». Клавіша стоїть тут, а не в перекладі: токени всередині перекладу гра не розгортає.
        private const string ReadyText = "$mm_barrel_ready [<color=yellow><b>$KEY_Use</b></color>] $mm_barrel_collect";

        private string ShelterProblem => !_hasRoof ? "$piece_fermenter_needroof" : "$piece_fermenter_exposed";

        /// <summary>
        /// Копія Fermenter.UpdateCover. Поки бочка без даху або в надто відкритому місці, власник
        /// раз на перевірку переносить час старту на «зараз», тож обробка не просувається.
        /// Готовий продукт забрати можна завжди.
        /// </summary>
        private void UpdateCover(float dt, bool force = false)
        {
            _coverTimer -= dt;
            if (_coverTimer > 0f && !force) return;
            _coverTimer = CoverCheckInterval;

            if (!MeadMasteryPlugin.BarrelRequireRoof.Value || m_roofCheckPoint == null)
            {
                _exposed = false;
                _hasRoof = true;
                return;
            }

            Cover.GetCoverForPoint(m_roofCheckPoint.position, out float coverPercentage, out bool underRoof);
            _exposed = coverPercentage < MinCover;
            _hasRoof = underRoof;

            if (Unsheltered && _nview.IsOwner() && IsProcessing())
            {
                _nview.GetZDO().Set(KeyStart, ZNet.instance.GetTime().Ticks);
            }
        }

        private void PlayEffects(EffectList effects, Vector3 position, Quaternion rotation)
        {
            if (effects != null) effects.Create(position, rotation, null, m_effectScale);
        }

        // ---------- Interactable ----------

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !Ready) return false;
            UpdateCover(0f, force: true);
            if (!PrivateArea.CheckAccess(transform.position)) return true;

            if (IsReady())
            {
                // Запит іде власникові об'єкта. Якщо власника зараз немає, стаємо ним самі —
                // інакше запит не мав би кому виконати.
                if (!_nview.HasOwner()) _nview.ClaimOwnership();
                _nview.InvokeRPC(RpcCollect);
                return true;
            }
            if (IsProcessing())
            {
                user.Message(MessageHud.MessageType.Center, Unsheltered ? ShelterProblem : "$mm_barrel_busy");
                RefreshVisuals();
                return true;
            }
            if (Unsheltered)
            {
                user.Message(MessageHud.MessageType.Center, ShelterProblem);
                return false;
            }
            if (alt)
            {
                CycleKind(user);
                return false; // лише зміна вибору: без анімації взаємодії
            }
            return AutoLoad(user);
        }

        /// <summary>Alt + E на порожній бочці: наступний вид медовухи з тих, яких вистачає на партію.</summary>
        private void CycleKind(Humanoid user)
        {
            if (_nview.GetZDO().GetInt(KeyCount, 0) > 0) return; // вид уже визначено вмістом бочки

            List<MeadKind> kinds = FindCandidateKinds(user.GetInventory());
            if (kinds.Count == 0)
            {
                user.Message(MessageHud.MessageType.Center, $"$mm_barrel_need_same ({NeedMead})");
                return;
            }

            int index = (IndexOfSelected(kinds) + 1) % kinds.Count;
            _selectedKindKey = kinds[index].Key;
            _hoverTime = -1f; // підказка має оновитись одразу

            user.Message(MessageHud.MessageType.Center,
                $"$mm_barrel_selected: {kinds[index].SharedName} {new string('★', kinds[index].Quality)} ({index + 1}/{kinds.Count})");
        }

        /// <summary>Позиція вибраного виду у списку; 0, якщо вибору немає або вибраного вже бракує.</summary>
        private int IndexOfSelected(List<MeadKind> kinds)
        {
            if (_selectedKindKey != null)
            {
                for (int i = 0; i < kinds.Count; i++)
                {
                    if (kinds[i].Key == _selectedKindKey) return i;
                }
            }
            return 0;
        }

        /// <summary>
        /// Одне натискання E: тягне з інвентаря медовухи й основу разом.
        ///
        /// У порожню бочку береться лише той вид медовухи (префаб + зірковість), якого в інвентарі
        /// вистачає на ВСЮ партію. Інакше гравець міг покласти одну медовуху не того виду, якого хотів,
        /// і бочка застрягала б із неповним вмістом. Основа без медовух теж не береться.
        /// Якщо підходить кілька видів, береться вибраний через Alt + E (за замовчуванням перший
        /// в інвентарі); підказка бочки заздалегідь показує, що саме буде взято.
        /// </summary>
        private bool AutoLoad(Humanoid user)
        {
            ZDO zdo = _nview.GetZDO();
            Inventory inv = user.GetInventory();
            bool loadedAnything = false;
            bool notEnoughMeads = false;

            // 1) Медовухи
            int count = zdo.GetInt(KeyCount, 0);
            if (count < NeedMead)
            {
                string kindPrefab = zdo.GetString(KeyPrefab);
                int kindQuality = zdo.GetInt(KeyQuality, 0);

                // У бочці вже щось лежить — довантажуємо лише той самий вид, скільки є
                bool kindChosen = count > 0;
                if (!kindChosen)
                {
                    List<MeadKind> kinds = FindCandidateKinds(inv);
                    if (kinds.Count > 0)
                    {
                        MeadKind kind = kinds[IndexOfSelected(kinds)];
                        kindPrefab = kind.Prefab;
                        kindQuality = kind.Quality;
                        kindChosen = true;
                    }
                    notEnoughMeads = !kindChosen;
                }

                if (kindChosen)
                {
                    foreach (ItemDrop.ItemData item in inv.GetAllItems().ToArray())
                    {
                        if (count >= NeedMead) break;
                        if (!IsKind(item, kindPrefab, kindQuality)) continue;

                        int take = Mathf.Min(NeedMead - count, item.m_stack);

                        ClaimOwnership();
                        MarkCheated(zdo, item);
                        inv.RemoveItem(item, take);
                        count += take;
                        zdo.Set(KeyPrefab, kindPrefab);
                        zdo.Set(KeyQuality, kindQuality);
                        zdo.Set(KeyCount, count);
                        loadedAnything = true;
                        user.Message(MessageHud.MessageType.TopLeft,
                            $"$msg_added {item.m_shared.m_name} ({count}/{NeedMead})");
                    }
                }
            }

            // 2) Основа — лише до медовух, які вже в бочці
            if (count > 0 && zdo.GetInt(KeyBase, 0) < 1)
            {
                ItemDrop.ItemData baseItem = FindByPrefab(inv, NeedBasePrefab);
                if (baseItem != null)
                {
                    ClaimOwnership();
                    MarkCheated(zdo, baseItem);
                    inv.RemoveItem(baseItem, 1);
                    zdo.Set(KeyBase, 1);
                    loadedAnything = true;
                    user.Message(MessageHud.MessageType.TopLeft, $"$msg_added {baseItem.m_shared.m_name}");
                }
            }

            if (!loadedAnything)
            {
                user.Message(MessageHud.MessageType.Center,
                    notEnoughMeads ? $"$mm_barrel_need_same ({NeedMead})" : "$mm_barrel_nothing");
                return false;
            }

            _hoverTime = -1f;
            OnLoaded(zdo);
            return true;
        }

        /// <summary>
        /// Види медовух з інвентаря, яких вистачає на повну партію, у порядку появи в інвентарі
        /// (стаки одного виду сумуються).
        /// </summary>
        private List<MeadKind> FindCandidateKinds(Inventory inv)
        {
            var all = new List<MeadKind>();
            var byKey = new Dictionary<string, MeadKind>();

            foreach (ItemDrop.ItemData item in inv.GetAllItems())
            {
                if (item?.m_dropPrefab == null || !MeadRegistry.IsMead(item)) continue;
                int q = Mathf.Max(1, item.m_quality);
                if (!QualityOk(q)) continue;

                string key = item.m_dropPrefab.name + "#" + q;
                if (!byKey.TryGetValue(key, out MeadKind kind))
                {
                    kind = new MeadKind { Prefab = item.m_dropPrefab.name, Quality = q, SharedName = item.m_shared.m_name };
                    byKey[key] = kind;
                    all.Add(kind);
                }
                kind.Total += item.m_stack;
            }

            all.RemoveAll(kind => kind.Total < NeedMead);
            return all;
        }

        private bool IsKind(ItemDrop.ItemData item, string prefabName, int quality)
        {
            return item?.m_dropPrefab != null
                   && item.m_dropPrefab.name == prefabName
                   && Mathf.Max(1, item.m_quality) == quality
                   && MeadRegistry.IsMead(item)
                   && QualityOk(quality);
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item)
        {
            if (!Ready) return false;
            if (!PrivateArea.CheckAccess(transform.position)) return true;
            ZDO zdo = _nview.GetZDO();

            if (IsProcessing()) { user.Message(MessageHud.MessageType.Center, "$mm_barrel_busy"); return true; }
            if (IsReady()) { user.Message(MessageHud.MessageType.Center, ReadyText); return true; }

            UpdateCover(0f, force: true);
            if (Unsheltered) { user.Message(MessageHud.MessageType.Center, ShelterProblem); return true; }

            string prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
            if (string.IsNullOrEmpty(prefabName)) return false;

            // 1) Основа конвертації
            if (prefabName == NeedBasePrefab)
            {
                if (zdo.GetInt(KeyBase, 0) >= 1)
                {
                    user.Message(MessageHud.MessageType.Center, "$mm_barrel_full");
                    return true;
                }
                ClaimOwnership();
                MarkCheated(zdo, item);
                user.GetInventory().RemoveItem(item, 1);
                zdo.Set(KeyBase, 1);
                user.Message(MessageHud.MessageType.TopLeft, $"$msg_added {item.m_shared.m_name}");
                OnLoaded(zdo);
                return true;
            }
            if (prefabName == ModItems.ThickenerBase || prefabName == ModItems.DiluterBase)
            {
                user.Message(MessageHud.MessageType.Center, "$msg_wrongitem"); // основа не від тієї бочки
                return true;
            }

            // 2) Медовуха
            if (!MeadRegistry.IsMead(item))
            {
                user.Message(MessageHud.MessageType.Center, "$msg_wrongitem");
                return true;
            }

            int qMead = Mathf.Max(1, item.m_quality);
            if (!QualityOk(qMead))
            {
                user.Message(MessageHud.MessageType.Center, "$mm_barrel_wrong_quality");
                return true;
            }

            string stored = zdo.GetString(KeyPrefab);
            int storedQ = zdo.GetInt(KeyQuality, 0);
            int cnt = zdo.GetInt(KeyCount, 0);

            if (cnt > 0 && (stored != prefabName || storedQ != qMead))
            {
                user.Message(MessageHud.MessageType.Center, "$mm_barrel_mismatch");
                return true;
            }
            if (cnt >= NeedMead)
            {
                user.Message(MessageHud.MessageType.Center, "$mm_barrel_full");
                return true;
            }

            ClaimOwnership();
            MarkCheated(zdo, item);
            user.GetInventory().RemoveItem(item, 1);
            zdo.Set(KeyPrefab, prefabName);
            zdo.Set(KeyQuality, qMead);
            zdo.Set(KeyCount, cnt + 1);
            user.Message(MessageHud.MessageType.TopLeft,
                $"$msg_added {item.m_shared.m_name} ({cnt + 1}/{NeedMead})");
            OnLoaded(zdo);
            return true;
        }

        /// <summary>Після будь-якого вдалого завантаження: ефект, спроба старту, оновлення вигляду.</summary>
        private void OnLoaded(ZDO zdo)
        {
            PlayEffects(m_loadEffects, transform.position, transform.rotation);
            TryStart(zdo);
            UpdateVisuals();
        }

        // ---------- Допоміжні ----------

        private bool QualityOk(int q) => m_mode == Mode.Thicken ? q < StarRoller.MaxStars : q > 1;

        /// <summary>
        /// Valheim 1.0 позначає предмети, отримані читами (m_cheated), і ванільний ферментер
        /// переносить цю позначку на продукт. Бочка робить так само: якщо хоч один завантажений
        /// предмет був позначений — продукт теж буде, інакше бочка «відмивала» б такі предмети.
        /// Викликати під власністю над ZDO.
        /// </summary>
        private static void MarkCheated(ZDO zdo, ItemDrop.ItemData item)
        {
            if (item != null && item.m_cheated) zdo.Set(KeyCheated, 1);
        }

        private static ItemDrop.ItemData FindByPrefab(Inventory inv, string prefabName)
        {
            foreach (ItemDrop.ItemData item in inv.GetAllItems())
            {
                if (item?.m_dropPrefab != null && item.m_dropPrefab.name == prefabName) return item;
            }
            return null;
        }

        // ---------- Логіка процесу ----------

        private void TryStart(ZDO zdo)
        {
            if (zdo.GetInt(KeyCount) >= NeedMead && zdo.GetInt(KeyBase) >= 1)
            {
                ClaimOwnership();
                zdo.Set(KeyStart, ZNet.instance.GetTime().Ticks);
            }
        }

        /// <summary>Секунди з моменту старту; -1, якщо не запущено. Патерн ванільного Fermenter.GetFermentationTime.</summary>
        private double Elapsed()
        {
            long ticks = _nview.GetZDO().GetLong(KeyStart, 0L);
            if (ticks == 0L) return -1.0;
            return (ZNet.instance.GetTime() - new DateTime(ticks)).TotalSeconds;
        }

        private bool IsProcessing()
        {
            double e = Elapsed();
            return e >= 0 && e < MeadMasteryPlugin.BarrelProcessTime.Value;
        }

        private bool IsReady()
        {
            return Elapsed() >= MeadMasteryPlugin.BarrelProcessTime.Value;
        }

        /// <summary>
        /// Виконується лише у власника об'єкта (як Fermenter.RPC_Tap). Стан скидається ОДРАЗУ,
        /// тому повторний запит (другий гравець, подвійне натискання) уже не пройде перевірку готовності.
        /// </summary>
        private void RPC_Collect(long sender)
        {
            if (!Ready || !_nview.IsOwner() || !IsReady()) return;

            ZDO zdo = _nview.GetZDO();
            string prefabName = zdo.GetString(KeyPrefab);
            int quality = zdo.GetInt(KeyQuality, 1);

            // Та сама умова, що у Fermenter.DelayedTap: позначений вміст або сама бочка збудована читами
            bool cheated = (zdo.GetInt(KeyCheated, 0) == 1 || zdo.GetInt(ZDOVars.s_cheated) == VanillaCheatRevision)
                           && !PlayerProfile.s_bypassCheatChecks;

            ResetState(zdo);
            UpdateVisuals();

            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                Jotunn.Logger.LogWarning($"MeadMastery: barrel content prefab '{prefabName}' not found, nothing to give out");
                return;
            }

            int outQuality = Mathf.Clamp(m_mode == Mode.Thicken ? quality + 1 : quality - 1, 1, StarRoller.MaxStars);
            int outCount = m_mode == Mode.Thicken ? 1 : MeadMasteryPlugin.DiluteOutputCount.Value;

            PlayEffects(m_collectEffects, transform.position, transform.rotation);
            StartCoroutine(SpawnAfterDelay(prefab, outQuality, outCount, cheated));

            _nview.InvokeRPC(sender, RpcCollected); // досвід отримує той, хто забрав

            if (MeadMasteryPlugin.Diag)
            {
                Jotunn.Logger.LogInfo($"MeadMastery: barrel {m_mode} collected: {prefabName} {quality}★ → {outCount} × {outQuality}★");
            }
        }

        /// <summary>
        /// Продукт з'являється після паузи, як у ферментера. Параметри передаються в корутину,
        /// тому наступна видача не затре цю. Якщо бочку знищити під час паузи, продукт пропаде —
        /// так само поводиться ванільний ферментер.
        /// </summary>
        private IEnumerator SpawnAfterDelay(GameObject prefab, int quality, int count, bool cheated)
        {
            if (m_collectDelay > 0f) yield return new WaitForSeconds(m_collectDelay);

            Vector3 origin = m_outputPoint != null
                ? m_outputPoint.position
                : transform.position + (Vector3.up * 1.2f + transform.forward * 0.6f) * m_effectScale;

            PlayEffects(m_outputEffects, origin, Quaternion.identity);

            for (int i = 0; i < count; i++)
            {
                SpawnItem(prefab, quality, cheated, origin + Vector3.up * 0.3f + UnityEngine.Random.insideUnitSphere * 0.1f);
            }
        }

        private static void SpawnItem(GameObject prefab, int quality, bool cheated, Vector3 position)
        {
            GameObject go = Instantiate(prefab, position, Quaternion.identity);
            ItemDrop drop = go.GetComponent<ItemDrop>();
            if (drop == null) return;
            ItemDrop.OnCreateNew(drop, cheated);  // ванільний патерн: world level + позначка cheated
            drop.m_itemData.m_stack = 1;
            drop.SetQuality(quality);             // public; ItemDrop.Start() збереже все в ZDO
        }

        /// <summary>
        /// Бочку зруйновано: вміст випадає на землю. Готовий продукт — як продукт; усе, що не встигло
        /// обробитись, — тими самими медовухами й основою, які туди поклали.
        /// Викликається з WearNTear у власника об'єкта, до видалення самого об'єкта.
        /// </summary>
        private void OnDestroyed()
        {
            if (!Ready || !_nview.IsOwner() || ZNetScene.instance == null) return;

            ZDO zdo = _nview.GetZDO();
            int count = zdo.GetInt(KeyCount, 0);
            bool hasBase = zdo.GetInt(KeyBase, 0) >= 1;
            if (count <= 0 && !hasBase) return;

            int quality = Mathf.Max(1, zdo.GetInt(KeyQuality, 1));
            bool cheated = (zdo.GetInt(KeyCheated, 0) == 1 || zdo.GetInt(ZDOVars.s_cheated) == VanillaCheatRevision)
                           && !PlayerProfile.s_bypassCheatChecks;
            bool finished = IsReady();
            GameObject meadPrefab = count > 0 ? ZNetScene.instance.GetPrefab(zdo.GetString(KeyPrefab)) : null;
            ResetState(zdo);

            Vector3 center = transform.position + Vector3.up;
            if (finished && meadPrefab != null)
            {
                int outQuality = Mathf.Clamp(m_mode == Mode.Thicken ? quality + 1 : quality - 1, 1, StarRoller.MaxStars);
                int outCount = m_mode == Mode.Thicken ? 1 : MeadMasteryPlugin.DiluteOutputCount.Value;
                for (int i = 0; i < outCount; i++) SpawnItem(meadPrefab, outQuality, cheated, center + UnityEngine.Random.insideUnitSphere * 0.3f);
                return;
            }

            if (meadPrefab != null)
            {
                for (int i = 0; i < count; i++) SpawnItem(meadPrefab, quality, cheated, center + UnityEngine.Random.insideUnitSphere * 0.3f);
            }
            if (hasBase)
            {
                GameObject basePrefab = ZNetScene.instance.GetPrefab(NeedBasePrefab);
                if (basePrefab != null) SpawnItem(basePrefab, 1, cheated, center + UnityEngine.Random.insideUnitSphere * 0.3f);
            }
        }

        /// <summary>Приходить тому, хто натиснув [E] на готовій бочці.</summary>
        private void RPC_Collected(long sender)
        {
            Player player = Player.m_localPlayer;
            if (player != null)
            {
                player.RaiseSkill(MeadMasteryPlugin.FermentingSkill, MeadMasteryPlugin.XpBarrel.Value);
            }
        }

        private void ResetState(ZDO zdo)
        {
            ClaimOwnership();
            zdo.Set(KeyPrefab, "");
            zdo.Set(KeyQuality, 0);
            zdo.Set(KeyCount, 0);
            zdo.Set(KeyBase, 0);
            zdo.Set(KeyStart, 0L);
            zdo.Set(KeyCheated, 0);
        }

        // ---------- Hoverable ----------

        /// <summary>Підказка порожньої бочки: що саме забере [E] і чи є з чого вибирати.</summary>
        private string EmptyHoverText()
        {
            Player player = Player.m_localPlayer;
            if (player == null) return "$mm_barrel_empty";

            if (_hoverKinds == null || Time.time - _hoverTime > HoverRefreshInterval || Time.time < _hoverTime)
            {
                Inventory inv = player.GetInventory();
                _hoverKinds = FindCandidateKinds(inv);
                _hoverHasBase = FindByPrefab(inv, NeedBasePrefab) != null;
                _hoverTime = Time.time;
            }

            if (_hoverKinds.Count == 0)
            {
                return $"$mm_barrel_empty\n$mm_barrel_need_same ({NeedMead})";
            }

            int index = IndexOfSelected(_hoverKinds);
            MeadKind kind = _hoverKinds[index];
            string text = $"[<color=yellow><b>$KEY_Use</b></color>] $mm_barrel_load: {kind.SharedName} {new string('★', kind.Quality)} x{NeedMead}"
                          + (_hoverHasBase ? " + $mm_barrel_base" : " (<color=orange>$mm_barrel_no_base</color>)");

            if (_hoverKinds.Count > 1)
            {
                string keys = ZInput.IsNonClassicFunctionality() && ZInput.IsGamepadActive()
                    ? "$KEY_AltKeys + $KEY_Use"
                    : "$KEY_AltPlace + $KEY_Use";
                text += $"\n[<color=yellow><b>{keys}</b></color>] $mm_barrel_other_kind ({index + 1}/{_hoverKinds.Count})";
            }
            return text;
        }

        public string GetHoverName() => Localization.instance.Localize(m_nameToken);

        // Додано до Hoverable у Valheim 1.0: надбавка до дистанції взаємодії
        public float GetHoverOffset() => m_hoverOffset;

        public string GetHoverText()
        {
            if (!Ready) return GetHoverName();
            if (!PrivateArea.CheckAccess(transform.position, 0f, flash: false))
                return Localization.instance.Localize(m_nameToken + "\n$piece_noaccess");

            ZDO zdo = _nview.GetZDO();
            string header = Localization.instance.Localize(m_nameToken) + "\n";

            if (IsReady()) return Localization.instance.Localize(header + ReadyText);

            if (IsProcessing())
            {
                if (Unsheltered) return Localization.instance.Localize(header + $"<color=orange>{ShelterProblem}</color>");
                float pct = (float)(Elapsed() / MeadMasteryPlugin.BarrelProcessTime.Value) * 100f;
                return Localization.instance.Localize(header + $"$mm_barrel_processing: {pct:F0}%");
            }

            int count = zdo.GetInt(KeyCount);
            int hasBase = zdo.GetInt(KeyBase);
            if (Unsheltered)
            {
                string content = count == 0 && hasBase == 0 ? "$mm_barrel_empty" : $"{count}/{NeedMead}, $mm_barrel_base {hasBase}/1";
                return Localization.instance.Localize(header + $"{content}\n<color=orange>{ShelterProblem}</color>");
            }
            if (count == 0 && hasBase == 0)
                return Localization.instance.Localize(header + EmptyHoverText());

            string meadName = "?";
            GameObject prefab = ZNetScene.instance.GetPrefab(zdo.GetString(KeyPrefab));
            if (prefab != null)
                meadName = Localization.instance.Localize(prefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_name)
                           + " " + new string('★', zdo.GetInt(KeyQuality, 1));

            return Localization.instance.Localize(header +
                $"$mm_barrel_needs: {meadName} {count}/{NeedMead}, $mm_barrel_base {hasBase}/1\n" +
                "[<color=yellow><b>$KEY_Use</b></color>] $mm_barrel_load");
        }
    }
}

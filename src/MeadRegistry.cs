using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MeadMastery
{
    /// <summary>
    /// Реєстр медовух: автосканування ObjectDB + ручні списки з конфігу + публічний API.
    ///
    /// СТІЙКІСТЬ: у великих модпаках трапляються предмети з битим m_shared — один NRE
    /// не має вбивати весь скан, тому кожен предмет обробляється у власному try/catch.
    /// Додатково: лінивий рескан, якщо ObjectDB змінився з часу останнього скану
    /// (страховка від порядку подій завантаження).
    /// </summary>
    public static class MeadRegistry
    {
        private static readonly HashSet<string> PrefabNames = new HashSet<string>();
        private static readonly HashSet<string> SharedNames = new HashSet<string>(); // m_shared.m_name для швидкої перевірки ItemData
        private static readonly HashSet<string> ManualAdds = new HashSet<string>();
        private static int _lastScanItemCount = -1;
        private static bool _scannedWithScene;
        private static string _lastLoggedSet;

        // Початкові m_maxQuality предметів, яким ми підняли її до 5: предмет, що випав із реєстру
        // (виключили в конфігу, інший мод прибрав перетворення, зняли через API), отримує своє назад.
        // Інакше він лишався б «покращуваним» на станції, вже не будучи схованим від вкладки покращення.
        private static readonly Dictionary<ItemDrop.ItemData.SharedData, int> OriginalMaxQuality
            = new Dictionary<ItemDrop.ItemData.SharedData, int>();

        // Основи: входи конверсій, що дають зареєстровану медовуху (для досвіду за варіння в казані).
        private static readonly HashSet<string> BaseNames = new HashSet<string>();

        // Ферментери-префаби останнього скану у світі та «відбиток» їхніх конверсій. Інші моди
        // переписують m_conversion ПІСЛЯ нашого скану (ValheimCuisine — у власному постфіксі
        // ZNetScene.Awake і щоразу, коли з сервера приходить конфіг), тож список медовух
        // треба вміти оновити без перезаходу у світ.
        private static readonly List<Fermenter> SceneFermenters = new List<Fermenter>();
        private static int _conversionSignature;
        private static float _nextSignatureCheck;
        private const float SignatureCheckInterval = 2f;

        public static bool IsMead(ItemDrop.ItemData item)
        {
            string sharedName = item?.m_shared?.m_name;
            if (string.IsNullOrEmpty(sharedName)) return false;
            EnsureScanned();
            return SharedNames.Contains(sharedName);
        }

        public static bool IsMeadPrefab(string prefabName)
        {
            EnsureScanned();
            return PrefabNames.Contains(prefabName);
        }

        /// <summary>Перевірка за m_shared.m_name (так гра називає інгредієнти в інвентарі).</summary>
        public static bool IsMeadSharedName(string sharedName)
        {
            if (string.IsNullOrEmpty(sharedName)) return false;
            EnsureScanned();
            return SharedNames.Contains(sharedName);
        }

        /// <summary>Чи є предмет основою, з якої ферментер робить зареєстровану медовуху.</summary>
        public static bool IsMeadBasePrefab(string prefabName)
        {
            EnsureScanned();
            return BaseNames.Contains(prefabName);
        }

        /// <summary>
        /// Примусовий рескан при наступному зверненні: списки сумісності змінились
        /// (адмін відредагував конфіг або з сервера прийшли його значення — уже після скану при вході).
        /// </summary>
        public static void Invalidate()
        {
            _lastScanItemCount = -1;
        }

        /// <summary>Лінивий рескан: якщо кількість предметів у ObjectDB змінилася — скануємо знову.</summary>
        private static void EnsureScanned()
        {
            if (ObjectDB.instance == null) return;
            bool sceneAppeared = ZNetScene.instance != null && !_scannedWithScene;
            bool conversionsChanged = false;
            if (_scannedWithScene && Time.realtimeSinceStartup >= _nextSignatureCheck)
            {
                // Дешева перевірка раз на кілька секунд: кілька префабів, без алокацій.
                _nextSignatureCheck = Time.realtimeSinceStartup + SignatureCheckInterval;
                conversionsChanged = ConversionSignature(SceneFermenters) != _conversionSignature;
            }
            if (ObjectDB.instance.m_items.Count != _lastScanItemCount || sceneAppeared || conversionsChanged)
            {
                ScanObjectDb();
            }
        }

        private static int ConversionSignature(List<Fermenter> fermenters)
        {
            int hash = 17;
            foreach (Fermenter f in fermenters)
            {
                if (f == null || f.m_conversion == null) continue;
                hash = unchecked(hash * 31 + f.m_conversion.Count);
                foreach (Fermenter.ItemConversion conv in f.m_conversion)
                {
                    hash = unchecked(hash * 31 + (conv?.m_from != null ? conv.m_from.GetInstanceID() : 0));
                    hash = unchecked(hash * 31 + (conv?.m_to != null ? conv.m_to.GetInstanceID() : 0));
                }
            }
            return hash;
        }

        /// <summary>
        /// Викликається після реєстрації всіх префабів (ванільних і модових).
        ///
        /// КРИТЕРІЙ (за спекою): медовуха — це предмет, який ВИХОДИТЬ із ферментера,
        /// тобто фігурує як m_to у m_conversion будь-якого префаба з компонентом Fermenter.
        /// Сигнатурний підхід (Consumable + SE + без їжі) ловив зілля/сувої/книжки інших модів.
        /// Додаткова перевірка: Consumable зі статус-ефектом (без SE зірки все одно нічого не масштабують).
        /// </summary>
        public static void ScanObjectDb()
        {
            if (ObjectDB.instance == null || ObjectDB.instance.m_items.Count == 0)
            {
                return; // бази предметів ще немає
            }

            // Скан має відбутись ЯКНАЙРАНІШЕ, ще до входу у світ: поки m_maxQuality медовух дорівнює 1,
            // гра не показує їхній рівень в інвентарі й вважає медовухи різних зірок однаковим предметом
            // (ItemData.IsSameType), тобто може злити їх в один стак. Тому джерело ферментерів подвійне:
            // у світі — префаби ZNetScene, до нього — усі завантажені в пам'ять префаби з Fermenter.
            bool haveScene = ZNetScene.instance != null;
            _scannedWithScene = haveScene;
            var fermenterComponents = new List<Fermenter>();
            if (haveScene)
            {
                foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
                {
                    Fermenter f = prefab != null ? prefab.GetComponent<Fermenter>() : null;
                    if (f != null) fermenterComponents.Add(f);
                }
            }
            else
            {
                fermenterComponents.AddRange(Resources.FindObjectsOfTypeAll<Fermenter>());
            }

            SceneFermenters.Clear();
            if (haveScene) SceneFermenters.AddRange(fermenterComponents);
            _conversionSignature = ConversionSignature(SceneFermenters);
            _nextSignatureCheck = Time.realtimeSinceStartup + SignatureCheckInterval;

            PrefabNames.Clear();
            SharedNames.Clear();
            BaseNames.Clear();
            _lastScanItemCount = ObjectDB.instance.m_items.Count;

            var excluded = SplitList(MeadMasteryPlugin.ExcludedPrefabs.Value);
            var extra = SplitList(MeadMasteryPlugin.ExtraMeadPrefabs.Value);
            var starPotions = SplitList(MeadMasteryPlugin.StarPotionPrefabs.Value);
            int potions = 0;
            var potionSkips = new List<string>();
            var registeredShared = new HashSet<ItemDrop.ItemData.SharedData>();
            int broken = 0;
            var classify = new List<string>();
            var noStarBonus = new List<string>();

            // 1) Виходи конверсій усіх ферментерів (ванільний "fermenter" + модові клони)
            var fermenterOutputs = new HashSet<string>();
            var conversionPairs = new List<KeyValuePair<string, string>>(); // вхід → вихід
            int fermenters = 0;
            foreach (Fermenter f in fermenterComponents)
            {
                GameObject prefab = f != null ? f.gameObject : null;
                try
                {
                    if (f == null || f.m_conversion == null) continue;
                    fermenters++;
                    foreach (Fermenter.ItemConversion conv in f.m_conversion)
                    {
                        if (conv?.m_to == null) continue;
                        fermenterOutputs.Add(conv.m_to.gameObject.name);
                        if (conv.m_from != null)
                        {
                            conversionPairs.Add(new KeyValuePair<string, string>(conv.m_from.gameObject.name, conv.m_to.gameObject.name));
                        }
                    }
                }
                catch (Exception e)
                {
                    broken++;
                    Jotunn.Logger.LogWarning($"MeadRegistry: skipped broken fermenter prefab '{(prefab != null ? prefab.name : "<null>")}': {e.GetType().Name}: {e.Message}");
                }
            }

            // 2) Реєструємо: (вихід ферментера АБО ручний список) − виключення
            foreach (GameObject go in ObjectDB.instance.m_items)
            {
                try
                {
                    if (go == null) continue;
                    ItemDrop drop = go.GetComponent<ItemDrop>();
                    var shared = drop?.m_itemData?.m_shared;
                    if (shared == null || string.IsNullOrEmpty(shared.m_name)) continue;
                    string name = go.name;

                    bool manual = extra.Contains(name) || ManualAdds.Contains(name);

                    // Питво з ефектом, а не їжа: зірки масштабують лише статус-ефект, тож на їжі
                    // (навіть ферментованій — квашене, сири) вони були б порожньою позначкою.
                    bool drinkable =
                        shared.m_itemType == ItemDrop.ItemData.ItemType.Consumable
                        && shared.m_consumeStatusEffect != null
                        && shared.m_food <= 0f && shared.m_foodStamina <= 0f && shared.m_foodEitr <= 0f;

                    bool autoDetected = fermenterOutputs.Contains(name) && drinkable;

                    // Зілля зі списку сумісності: не ферментуються, зірки отримують лише в бочках
                    bool listedPotion = starPotions.Contains(name);
                    if (listedPotion && !drinkable && !autoDetected && !manual) potionSkips.Add(name);
                    bool starPotion = listedPotion && drinkable;

                    if (excluded.Contains(name) || (!manual && !autoDetected && !starPotion)) continue;
                    if (starPotion && !autoDetected && !manual) potions++;

                    PrefabNames.Add(name);
                    SharedNames.Add(shared.m_name);

                    // Піднімаємо максимальну якість, щоб гра показувала зірки та дозволяла m_quality до 5
                    registeredShared.Add(shared);
                    if (shared.m_maxQuality < StarRoller.MaxStars)
                    {
                        if (!OriginalMaxQuality.ContainsKey(shared)) OriginalMaxQuality[shared] = shared.m_maxQuality;
                        shared.m_maxQuality = StarRoller.MaxStars;
                    }

                    // Класифікація для лога: як зірки вплинуть на цю медовуху
                    StatusEffect cse = shared.m_consumeStatusEffect;
                    string mode = cse == null ? "no status effect (stars and barrels only, nothing to scale)"
                        : cse is SE_Stats st
                            ? (StarRoller.TtlIsDuration(st) ? "duration-scaled" : "cooldown-preserved")
                            : $"ttl-only ({cse.GetType().Name})";
                    // Автоперевірка: що зірки реально змінюють у цьому ефекті (тим самим кодом, що й тултіп)
                    string starEffect;
                    try { starEffect = StarRoller.DescribeStarEffect(cse, StarRoller.MaxStars); }
                    catch (Exception e) { starEffect = $"<check failed: {e.GetType().Name}>"; }
                    if (starEffect.Length == 0) noStarBonus.Add(name);

                    classify.Add($"  {name}: {mode}, ttl {(cse != null ? cse.m_ttl : 0f):F0}s; " +
                                 (starEffect.Length > 0 ? $"{StarRoller.MaxStars}★: {starEffect}" : "STARS CHANGE NOTHING"));
                }
                catch (Exception e)
                {
                    broken++;
                    Jotunn.Logger.LogWarning($"MeadRegistry: skipped broken item '{(go != null ? go.name : "<null>")}': {e.GetType().Name}: {e.Message}");
                }
            }

            // Що випало з реєстру — повертає свою початкову максимальну якість
            if (OriginalMaxQuality.Count > registeredShared.Count || OriginalMaxQuality.Keys.Any(k => !registeredShared.Contains(k)))
            {
                foreach (ItemDrop.ItemData.SharedData dropped in OriginalMaxQuality.Keys.Where(k => !registeredShared.Contains(k)).ToList())
                {
                    dropped.m_maxQuality = OriginalMaxQuality[dropped];
                    OriginalMaxQuality.Remove(dropped);
                }
            }

            // 3) Основи — входи конверсій, вихід яких зареєстровано як медовуху
            foreach (KeyValuePair<string, string> pair in conversionPairs)
            {
                if (PrefabNames.Contains(pair.Value)) BaseNames.Add(pair.Key);
            }

            string registeredSet = string.Join(",", PrefabNames.OrderBy(n => n));
            if (registeredSet != _lastLoggedSet)
            {
                _lastLoggedSet = registeredSet;
                Jotunn.Logger.LogInfo(
                    $"MeadRegistry: {fermenters} fermenter types, {fermenterOutputs.Count} conversion outputs, " +
                    $"registered {PrefabNames.Count} meads from {BaseNames.Count} bases" +
                    (potions > 0 ? $", incl. {potions} listed potions (stars via barrels only)" : "") + $" ({(haveScene ? "in world" : "before entering a world")})" +
                    (broken > 0 ? $", {broken} broken prefabs skipped" : ""));
                if (MeadMasteryPlugin.Diag) Jotunn.Logger.LogInfo("MeadRegistry classification:\n" + string.Join("\n", classify.OrderBy(l => l)));
                if (noStarBonus.Count > 0)
                {
                    Jotunn.Logger.LogWarning($"MeadRegistry: stars give no bonus to {noStarBonus.Count} registered drinks " +
                        "(effect has no duration and no restore amounts): " + string.Join(", ", noStarBonus.OrderBy(n => n)));
                }
                if (MeadMasteryPlugin.Diag && potionSkips.Count > 0)
                {
                    Jotunn.Logger.LogInfo("MeadRegistry: listed potions skipped (food or no status effect): " + string.Join(", ", potionSkips.OrderBy(n => n)));
                }
            }
        }

        internal static void ApiRegister(string prefabName)
        {
            ManualAdds.Add(prefabName);
            _lastScanItemCount = -1; // форс-рескан при наступному зверненні
            ScanObjectDb();
        }

        internal static void ApiUnregister(string prefabName)
        {
            ManualAdds.Remove(prefabName);
            PrefabNames.Remove(prefabName);
            var go = ObjectDB.instance?.GetItemPrefab(prefabName);
            var shared = go?.GetComponent<ItemDrop>()?.m_itemData.m_shared;
            if (shared == null) return;
            SharedNames.Remove(shared.m_name);
            if (OriginalMaxQuality.TryGetValue(shared, out int original))
            {
                shared.m_maxQuality = original;
                OriginalMaxQuality.Remove(shared);
            }
        }

        private static HashSet<string> SplitList(string csv)
        {
            return new HashSet<string>((csv ?? "")
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0));
        }
    }

    /// <summary>
    /// Публічний API для інших модів.
    /// Приклад: MeadMastery.API.RegisterMead("MyCustomMead");
    /// </summary>
    public static class API
    {
        public static void RegisterMead(string prefabName) => MeadRegistry.ApiRegister(prefabName);
        public static void UnregisterMead(string prefabName) => MeadRegistry.ApiUnregister(prefabName);
        public static bool IsMead(string prefabName) => MeadRegistry.IsMeadPrefab(prefabName);
    }
}

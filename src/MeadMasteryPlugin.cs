using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using UnityEngine;

namespace MeadMastery
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
    public class MeadMasteryPlugin : BaseUnityPlugin
    {
        public const string PluginGUID = "com.valmods.meadmastery";
        public const string PluginName = "MeadMastery";
        public const string PluginVersion = "1.0.0";

        public static MeadMasteryPlugin Instance { get; private set; }
        public static Skills.SkillType FermentingSkill { get; private set; }

        // ---- Config (admin-only ⇒ Jotunn синхронізує з сервера) ----
        public static ConfigEntry<float> DurationBonusPerStar;
        public static ConfigEntry<float> AmountBonusPerStar;
        public static ConfigEntry<string> StarThresholds;
        public static ConfigEntry<string> StarCaps;
        public static ConfigEntry<float> StarCurveExponent;
        public static ConfigEntry<float> StarChanceScale;

        public static ConfigEntry<int> ThickenInputCount;
        public static ConfigEntry<int> DiluteOutputCount;
        public static ConfigEntry<string> ThickenBaseRecipe;
        public static ConfigEntry<string> DiluteBaseRecipe;
        public static ConfigEntry<float> BarrelProcessTime;
        public static ConfigEntry<bool> BarrelRequireRoof;
        public static ConfigEntry<bool> BarrelRealSmoke;

        public static ConfigEntry<float> XpCauldron;
        public static ConfigEntry<float> XpFermenter;
        public static ConfigEntry<float> XpBarrel;

        public static ConfigEntry<string> ExtraMeadPrefabs;
        public static ConfigEntry<string> ExcludedPrefabs;
        public static ConfigEntry<string> StarPotionPrefabs;

        // Зілля ValheimCuisine (Xutz), які крафтяться миттєво, купуються або випадають, а не ферментуються.
        // Назви з офіційного списку префабів мода; чого у грі немає або що виявиться їжею — тихо пропускається.
        internal const string DefaultStarPotions =
            // Казан вьольви
            // (VC_VolvaInfusion, VC_VolvaBrew, VC_RunemasterBrew, VC_ElivagarTea у грі виявились їжею — їх тут немає)
            "VC_HerbalRemedy,VC_JofurrMixture,VC_GodiBrew,VC_GhostExtract,VC_MinerInfusion," +
            "VC_WoodcutterInfusion,VC_Wraithward,VC_BatRepellent,VC_LupineExtract,VC_UlfhednarMixture," +
            "VC_BerserkerMixture,VC_SpiceTea," +
            // Напої богів
            "VC_VidarrDraught,VC_SkadiDraught,VC_FreyrDraught,VC_NjordrDraught,VC_GullveigDraught," +
            "VC_FreyjaDraught,VC_TorrDraught,VC_IdunnDraught,VC_BaldrDraught," +
            // Ельдхрімнір
            "VC_AndysGift,VC_FriggTea,VC_BloodmoonHorn,VC_VaettirTears,VC_HermodrWaterskin,VC_GlodsBrew," +
            "VC_EirGlogg,VC_TorrablotHorn,VC_TyrBoozyMead,VC_SvadilfariWater,VC_VorEggnog,VC_EinherjarMixture," +
            "VC_GroaElixir,VC_HrungnirGrog,VC_Bragafull,VC_RanEmbrace,VC_AegirBlessing," +
            // Казан фулінгів
            "VC_FulingBeer,VC_FulingBlaand,VC_FulingInfusion,VC_FulingShieldPotion,VC_FulingTrollPotion," +
            "VC_FulingGutfireBrew,VC_FulingBerserkerElixir,VC_FulingMedicine," +
            // Гальдор, відьма, здобич
            "VC_AbyssalPhilter,VC_ArtisanPhilter,VC_FarmerPhilter,VC_FishermanPhilter,VC_LumberjackPhilter," +
            "VC_MinerPhilter,VC_ShadowPhilter,VC_UrdrDrops,VC_HvergelmirDrops,VC_MimirDrops";

        public static ConfigEntry<float> BarrelModelScale;
        public static ConfigEntry<bool> DiagnosticLog;

        /// <summary>Чи писати в журнал діагностику (кидки зірок, вживання, статистику моделей).</summary>
        public static bool Diag => DiagnosticLog != null && DiagnosticLog.Value;

        private Harmony _harmony;
        private static SkillConfig _skillConfig;

        private void Awake()
        {
            Instance = this;
            BindConfig();
            RegisterSkill();
            ModLocalization.Register();

            PrefabManager.OnVanillaPrefabsAvailable += ModItems.Register;
            PrefabManager.OnVanillaPrefabsAvailable += Barrels.RegisterPieces;
            PrefabManager.OnPrefabsRegistered += MeadRegistry.ScanObjectDb;
            ItemManager.OnItemsRegistered += MeadRegistry.ScanObjectDb; // база предметів готова — і в меню, і у світі
            if (Diag) PieceManager.OnPiecesRegistered += ModelStats.DumpServingTray;

            // Списки сумісності діють лише під час скану, а значення з сервера Jotunn надсилає вже після
            // входу у світ — тому будь-яка їх зміна (синхронізація чи правка адміна) замовляє рескан.
            ExtraMeadPrefabs.SettingChanged += (s, e) => MeadRegistry.Invalidate();
            ExcludedPrefabs.SettingChanged += (s, e) => MeadRegistry.Invalidate();
            StarPotionPrefabs.SettingChanged += (s, e) => MeadRegistry.Invalidate();
            SynchronizationManager.OnConfigurationSynchronized += (s, e) => MeadRegistry.Invalidate();
            ThickenBaseRecipe.SettingChanged += (s, e) => ModItems.RefreshRecipe(ModItems.ThickenerBase, ThickenBaseRecipe.Value);
            DiluteBaseRecipe.SettingChanged += (s, e) => ModItems.RefreshRecipe(ModItems.DiluterBase, DiluteBaseRecipe.Value);

            _harmony = new Harmony(PluginGUID);
            ApplyPatches();

            Jotunn.Logger.LogInfo($"{PluginName} {PluginVersion} loaded");
        }

        /// <summary>
        /// Патчі застосовуємо по одному класу: гра міняє сигнатури між версіями (так було з 1.0),
        /// і зламаний патч не має забирати з собою решту мода, як це робить Harmony.PatchAll.
        /// </summary>
        private void ApplyPatches()
        {
            int applied = 0, failed = 0;
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(MeadMasteryPlugin).Assembly))
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                try
                {
                    _harmony.CreateClassProcessor(type).Patch();
                    applied++;
                }
                catch (Exception e)
                {
                    failed++;
                    Jotunn.Logger.LogError($"MeadMastery: patch {type.Name} FAILED, its feature is disabled: {e.GetBaseException().Message}");
                }
            }

            try
            {
                ZenUiTooltip_Patch.TryPatch(_harmony); // м'яка інтеграція, тільки якщо ZenUI встановлений
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery: ZenUI tooltip integration skipped: {e.GetBaseException().Message}");
            }

            if (failed == 0) Jotunn.Logger.LogInfo($"MeadMastery: {applied} patches applied");
            else Jotunn.Logger.LogError($"MeadMastery: {applied} patches applied, {failed} FAILED — see errors above");
        }

        private void BindConfig()
        {
            // Описи англійською: файл конфігу та Configuration Manager бачать гравці з усього світу.
            ConfigurationManagerAttributes admin = new ConfigurationManagerAttributes { IsAdminOnly = true };

            DurationBonusPerStar = Config.Bind("Stars", "DurationBonusPerStar", 0.20f,
                new ConfigDescription("Effect duration bonus for every star above 1★ (0.2 = +20% per star).", new AcceptableValueRange<float>(0f, 1f), admin));
            AmountBonusPerStar = Config.Bind("Stars", "AmountBonusPerStar", 0.10f,
                new ConfigDescription("Bonus to restored amounts (health, stamina, eitr, adrenaline, shield) for every star above 1★ (0.1 = +10% per star).", new AcceptableValueRange<float>(0f, 1f), admin));
            StarThresholds = Config.Bind("Stars", "StarThresholds", StarMath.DefaultMilestonesCsv,
                new ConfigDescription("Fermenting skill levels at which 2★, 3★, 4★ and 5★ become possible (four numbers, comma separated).", null, admin));
            StarCaps = Config.Bind("Stars", "StarCaps", StarMath.DefaultCapsCsv,
                new ConfigDescription("Chance of each step (to 2★, 3★, 4★, 5★) at skill 100: four numbers from 0 to 1, comma separated, use a dot for decimals.", null, admin));
            StarCurveExponent = Config.Bind("Stars", "StarCurveExponent", (float)StarMath.DefaultExponent,
                new ConfigDescription("Shape of the chance curve between a threshold and skill 100: 1 = straight line, below 1 = fast gain right after the threshold, above 1 = most of the gain close to 100.",
                    new AcceptableValueRange<float>(0.2f, 3f), admin));
            StarChanceScale = Config.Bind("Stars", "StarChanceScale", 1.0f,
                new ConfigDescription("Global multiplier for all star chances.", new AcceptableValueRange<float>(0f, 2f), admin));

            ThickenInputCount = Config.Bind("Barrels", "ThickenInputCount", 3,
                new ConfigDescription("How many N★ drinks the evaporator needs to make one (N+1)★.", new AcceptableValueRange<int>(2, 10), admin));
            DiluteOutputCount = Config.Bind("Barrels", "DiluteOutputCount", 2,
                new ConfigDescription("How many N★ drinks the bottling cask makes from one (N+1)★. Keep it below ThickenInputCount, otherwise thickening and then diluting multiplies drinks.", new AcceptableValueRange<int>(2, 10), admin));
            ThickenBaseRecipe = Config.Bind("Barrels", "ThickenBaseRecipe", "Honey:5,Dandelion:2,Thistle:2",
                new ConfigDescription("Mead Ketill recipe of the thickening base (Prefab:amount, comma separated).", null, admin));
            DiluteBaseRecipe = Config.Bind("Barrels", "DiluteBaseRecipe", "Honey:5,Blueberries:3,Raspberry:3",
                new ConfigDescription("Mead Ketill recipe of the dilution base (Prefab:amount, comma separated).", null, admin));
            BarrelProcessTime = Config.Bind("Barrels", "BarrelProcessTimeSeconds", 600f,
                new ConfigDescription("Processing time of the evaporator and the bottling cask, in seconds.", new AcceptableValueRange<float>(1f, 7200f), admin));
            BarrelRequireRoof = Config.Bind("Barrels", "RequireRoof", true,
                new ConfigDescription("The evaporator and the bottling cask work only under a roof and in shelter, like the vanilla fermenter.", null, admin));
            BarrelRealSmoke = Config.Bind("Barrels", "RealSmoke", true,
                new ConfigDescription("The embers under the evaporator give real game smoke: it is blocked by walls and roofs, " +
                                      "builds up in a room without a vent, and can choke you. false = only a light wisp over the coals.", null, admin));

            XpCauldron = Config.Bind("Skill", "XpCauldron", 0.5f,
                new ConfigDescription("Fermenting XP for crafting a mead base.", null, admin));
            XpFermenter = Config.Bind("Skill", "XpFermenter", 1.5f,
                new ConfigDescription("Fermenting XP for loading a base into a fermenter.", null, admin));
            XpBarrel = Config.Bind("Skill", "XpBarrel", 1.0f,
                new ConfigDescription("Fermenting XP for a finished evaporator or bottling cask operation.", null, admin));

            ExtraMeadPrefabs = Config.Bind("Compatibility", "ExtraMeadPrefabs", "",
                new ConfigDescription("Extra item prefabs to treat as meads, comma separated (for mods that are not picked up automatically).", null, admin));
            ExcludedPrefabs = Config.Bind("Compatibility", "ExcludedPrefabs", "",
                new ConfigDescription("Item prefabs that must NOT be treated as meads, comma separated.", null, admin));
            StarPotionPrefabs = Config.Bind("Compatibility", "StarPotionPrefabs", DefaultStarPotions,
                new ConfigDescription("Potions that are not fermented (crafted in a cauldron, bought, dropped) but may carry stars. " +
                                      "They always appear as 1★; only the evaporator raises them and the bottling cask lowers them. " +
                                      "Comma separated prefab names. Only names that exist in the game and are drinks with a status effect and no food value are used, " +
                                      "so without the matching mod this list does nothing. Default: potions of the ValheimCuisine mod. Empty = off.", null, admin));

            // Локальні параметри (не синхронізуються з сервером)
            BarrelModelScale = Config.Bind("Visual", "BarrelModelScale", 1f,
                new ConfigDescription("Size multiplier of the two station models (1 = as modelled: evaporator 1.6 m tall, bottling cask 1.4 m). " +
                    "Applied at game start (restart needed). In multiplayer everyone should use the same value.",
                    new AcceptableValueRange<float>(0.5f, 1.5f)));
            DiagnosticLog = Config.Bind("Debug", "DiagnosticLog", false,
                new ConfigDescription("Write diagnostics to the log: star chances and rolls, effect values on drinking, " +
                    "the list of registered drinks with what stars change for each, and model statistics once at start. Does not affect gameplay."));
        }

        private void RegisterSkill()
        {
            _skillConfig = new SkillConfig
            {
                Identifier = PluginGUID + ".fermenting",
                Name = "$mm_skill_fermenting",
                Description = "$mm_skill_fermenting_desc",
                IncreaseStep = 1f,
                Icon = null // ставиться в ApplySkillIcon, коли доступні ванільні префаби
            };
            FermentingSkill = SkillManager.Instance.AddSkill(_skillConfig);
        }

        /// <summary>
        /// Іконка навички — значок ванільної бочки бродіння з меню будівництва.
        /// Jotunn створює SkillDef із SkillConfig заново для кожного гравця (Skills.Awake),
        /// тож досить виставити Icon до появи гравця; уже створеному гравцеві оновлюємо на місці.
        /// </summary>
        internal static void ApplySkillIcon()
        {
            try
            {
                GameObject fermenter = PrefabManager.Instance.GetPrefab("fermenter");
                Piece piece = fermenter != null ? fermenter.GetComponent<Piece>() : null;
                Sprite icon = piece != null ? piece.m_icon : null;
                if (icon == null || _skillConfig == null) return;

                _skillConfig.Icon = icon;
                Skills skills = Player.m_localPlayer != null ? Player.m_localPlayer.GetSkills() : null;
                if (skills?.m_skills != null)
                {
                    foreach (Skills.SkillDef def in skills.m_skills)
                    {
                        if (def != null && def.m_skill == FermentingSkill) def.m_icon = icon;
                    }
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery: skill icon not applied: {e.GetBaseException().Message}");
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;

namespace MeadMastery
{
    /// <summary>
    /// Нові предмети: основа загущення та основа розбавлення.
    /// Крафтяться в котлі для медовух (Mead Ketill), є обов'язковим інгредієнтом для відповідної бочки.
    /// </summary>
    public static class ModItems
    {
        public const string ThickenerBase = "MM_ThickenerBase";
        public const string DiluterBase = "MM_DiluterBase";
        private const int BaseStackSize = 10;

        public static void Register()
        {
            Add(ThickenerBase, "$mm_item_thickenerbase", "$mm_item_thickenerbase_desc",
                MeadMasteryPlugin.ThickenBaseRecipe.Value, "ReductionBase");
            Add(DiluterBase, "$mm_item_diluterbase", "$mm_item_diluterbase_desc",
                MeadMasteryPlugin.DiluteBaseRecipe.Value, "DilutionBase");

            PrefabManager.OnVanillaPrefabsAvailable -= Register;
        }

        private static void Add(string prefabName, string token, string descToken, string recipeCsv, string modelName)
        {
            ItemConfig cfg = new ItemConfig
            {
                Name = token,
                Description = descToken,
                CraftingStation = CraftingStations.MeadKetill, // котел для медовух, не звичайний котел
                Amount = 1
            };
            foreach (var req in ParseRecipe(recipeCsv))
            {
                cfg.AddRequirement(new RequirementConfig(req.Key, req.Value));
            }

            // Клон ванільної основи медовухи дає всю поведінку предмета; вигляд та іконку
            // підміняємо моделлю з арт-пакета (якщо вона не завантажиться, лишиться ванільний глечик)
            CustomItem item = new CustomItem(prefabName, "MeadBaseHealthMinor", cfg);
            item.ItemDrop.m_itemData.m_shared.m_consumeStatusEffect = null; // це не напій
            item.ItemDrop.m_itemData.m_shared.m_itemType = ItemDrop.ItemData.ItemType.Material;
            item.ItemDrop.m_itemData.m_shared.m_maxStackSize = BaseStackSize;
            CustomVisuals.TryApplyItemModel(item, modelName);
            ItemManager.Instance.AddItem(item);
        }

        /// <summary>
        /// Рецепт основи зібрано при старті з ЛОКАЛЬНОГО конфігу, а значення з сервера приходить пізніше.
        /// При зміні параметра (синхронізація, правка адміна, повернення локальних значень після виходу)
        /// переписуємо інгредієнти вже зареєстрованого рецепта, щоб у всіх гравців він збігався з сервером.
        /// </summary>
        public static void RefreshRecipe(string prefabName, string recipeCsv)
        {
            try
            {
                ObjectDB db = ObjectDB.instance;
                if (db == null || db.m_recipes == null) return;

                Recipe recipe = db.m_recipes.Find(r => r != null && r.m_item != null && r.m_item.gameObject.name == prefabName);
                if (recipe == null) return;

                var resources = new List<Piece.Requirement>();
                foreach (var req in ParseRecipe(recipeCsv))
                {
                    UnityEngine.GameObject prefab = db.GetItemPrefab(req.Key);
                    ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                    if (drop == null)
                    {
                        Jotunn.Logger.LogWarning($"MeadMastery: recipe of {prefabName}: unknown item '{req.Key}', skipped");
                        continue;
                    }
                    resources.Add(new Piece.Requirement { m_resItem = drop, m_amount = req.Value, m_amountPerLevel = 0, m_recover = true });
                }
                if (resources.Count == 0) return; // краще старий рецепт, ніж безкоштовний крафт

                recipe.m_resources = resources.ToArray();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery: recipe of {prefabName} not updated: {e.GetBaseException().Message}");
            }
        }

        /// <summary>Парсер рецепта з конфігу: "Honey:10,Blueberries:5,Thistle:3"</summary>
        public static Dictionary<string, int> ParseRecipe(string csv)
        {
            var result = new Dictionary<string, int>();
            foreach (string part in (csv ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = part.Split(':');
                if (kv.Length != 2) continue;
                string prefab = kv[0].Trim();
                if (int.TryParse(kv[1].Trim(), out int amount) && prefab.Length > 0 && amount > 0)
                {
                    result[prefab] = amount;
                }
            }
            if (result.Count == 0) result["Honey"] = 5; // страховка від битого конфігу
            return result;
        }
    }
}

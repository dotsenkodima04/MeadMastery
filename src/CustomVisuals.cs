using System;
using System.Collections.Generic;
using Jotunn.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MeadMastery
{
    /// <summary>
    /// Підміна вигляду ванільних клонів моделями арт-пакета (тека Assets поруч із DLL).
    ///
    /// Принцип: «скелет» клона (ZNetView, Piece, WearNTear, ефекти, логіка) лишається, міняється
    /// лише те, що видно, і колайдер. Матеріал — копія ванільного (той самий шейдер гри, тож
    /// освітлення, намокання й підсвітка працюють як у рідних об'єктів) з атласом із пакета.
    ///
    /// Будова ванільних префабів, на яку спирається код (журнал ModelStats, Valheim 1.0.32):
    ///   fermenter:  New/barrel — сітка + MeshCollider + BoxCollider, шейдер Custom/Piece;
    ///               _top — кришка; _fermenting — SFX, bubbles, smoke; _ready — smoke, SFX;
    ///               output — точка видачі; floor_2x2_snow — снігова шапка (WearNTear.m_snow).
    ///   MeadBaseHealthMinor: дочірній об'єкт зі сіткою, MeshCollider і LODGroup, шейдер Standard.
    /// Об'єкти шукаються за ознаками (найбільша сітка, імена частинок), а не за жорсткими шляхами.
    ///
    /// Усе, що може не вдатись (файли, текстури, пошук ванільних деталей), виконується ДО першої
    /// зміни префаба: якщо щось пішло не так, префаб лишається цілим і мод показує ванільний вигляд.
    /// </summary>
    internal static class CustomVisuals
    {
        public const string VisualRootName = "mm_visual";

        /// <summary>
        /// Виділений сервер працює без графіки (-nographics): шейдери там — порожні заглушки без властивостей,
        /// тому будь-яка робота з матеріалами падає («shader has no _MainTex»), і мод раніше відкочувався
        /// до ванільної бочки з її розмірами, точкою видачі й ефектами. Це не лише попередження в журналі:
        /// сервер буває власником об'єктів, і тоді в гравців продукт з'являвся б не там і з чужими ефектами.
        ///
        /// Тому на сервері береться все, що впливає на гру (габарити й колайдер, точка даху, точка видачі,
        /// списки ефектів, затримка видачі, гнізда станів), і пропускається все, що лише малюється
        /// (текстури, матеріали, сітки, частинки, світло, значки).
        /// </summary>
        internal static bool Headless => SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;

        private const string WorkingPrefix = "Working_";
        private const string ReadyPrefix = "Ready_";
        private const string EffectPrefix = "FX_";
        private const string OutputPrefix = "Output_";

        // Сила світіння з арт-пакета: жар під випарником і готова медовуха в глеку
        private const float EmberGlow = 4f;       // понад 1: жар потрапляє в ореол (bloom), як вогонь у грі
        private const float AmberGlow = 0.45f;

        // ------------------------------------------------------------------ бочки

        public static bool TryApplyBarrelModel(GameObject prefab, ConverterBarrel barrel, string modelName, float scale)
        {
            try
            {
                // 1) Завантаження і пошук — без змін у префабі
                bool headless = Headless;
                ModelFile model = ModelBuilder.LoadModel(modelName);
                Texture2D texture = headless ? null : ModelBuilder.LoadTexture(modelName + ".png");

                MeshRenderer body = FindLargestMeshRenderer(prefab);
                if (body == null) throw new InvalidOperationException("vanilla body renderer not found");

                Material material = null;
                bool metal = false;
                if (!headless)
                {
                    if (body.sharedMaterial == null) throw new InvalidOperationException("vanilla body material not found");
                    Material sourceMaterial = body.sharedMaterial;
                    material = CloneMaterial(sourceMaterial, texture, "MM_" + modelName);
                    metal = ApplyMetalMask(material, sourceMaterial, modelName + ".metal.png");
                }
                int layer = body.gameObject.layer;
                Transform visualParent = body.transform.parent != null ? body.transform.parent : prefab.transform;

                GameObject vanillaProcessing = barrel.m_processingObject;
                GameObject vanillaReady = barrel.m_readyObject;
                // Без графіки джерел частинок не шукаємо: цикл ефектів нижче тоді нічого не створює
                ParticleSystemRenderer steamSource = headless ? null : FindParticles(vanillaProcessing, "smoke");
                ParticleSystemRenderer dripSource = headless ? null : FindParticles(vanillaProcessing, "bubbles");

                // 2) Прибираємо ванільний вигляд
                foreach (Collider collider in body.GetComponents<Collider>())
                {
                    UnityEngine.Object.DestroyImmediate(collider);
                }
                MeshFilter bodyFilter = body.GetComponent<MeshFilter>();
                UnityEngine.Object.DestroyImmediate(body);
                if (bodyFilter != null) UnityEngine.Object.DestroyImmediate(bodyFilter);

                // LODGroup посилався на ванільні рендерери; наші малі сітки рівнів деталізації не потребують
                LODGroup lodGroup = prefab.GetComponent<LODGroup>();
                if (lodGroup != null) UnityEngine.Object.DestroyImmediate(lodGroup);

                // Снігова шапка підігнана під ванільну бочку і висіла б у повітрі
                WearNTear wearNTear = prefab.GetComponent<WearNTear>();
                if (wearNTear != null)
                {
                    wearNTear.m_snow = null;
                    wearNTear.m_snowWorn = null;
                    wearNTear.m_snowBroken = null;
                }

                // Кришки в нових моделей немає
                if (barrel.m_loadedObject != null)
                {
                    barrel.m_loadedObject.SetActive(false);
                    barrel.m_loadedObject = null;
                }

                // 3) Новий вигляд
                BuiltModel built = ModelBuilder.Build(model, material, visualParent, VisualRootName, withMeshes: !headless);
                Transform root = built.Root.transform;
                root.localScale = Vector3.one * scale;

                bool glow = !headless && ApplyGlow(built, material, texture, modelName);

                // Точка перевірки даху у ферментера стоїть на 2 м — вище за наші моделі; опускаємо під їхній верх,
                // щоб низька стеля над бочкою теж рахувалась дахом.
                if (barrel.m_roofCheckPoint != null)
                {
                    barrel.m_roofCheckPoint.localPosition = new Vector3(0f, model.BoundsMax[1] * scale * 0.9f, 0f);
                }

                AddBoundsCollider(root, model);

                // 4) Гнізда станів: «працює» і «готово»
                GameObject processing = NewChild(ConverterBarrel.SlotProcessing, root);
                GameObject ready = NewChild(ConverterBarrel.SlotReady, root);
                foreach (GameObject part in built.PartsWithPrefix(WorkingPrefix)) part.transform.SetParent(processing.transform, false);
                foreach (GameObject part in built.PartsWithPrefix(ReadyPrefix)) part.transform.SetParent(ready.transform, false);

                // Звуки ферментера переїжджають у нові гнізда, його частинки (підігнані під стару бочку) вимикаються
                bool processingSound = MoveChildByName(vanillaProcessing, "SFX", processing.transform);
                bool readySound = MoveChildByName(vanillaReady, "SFX", ready.transform);

                // Жар не лише світиться сам, а й підсвічує вугілля, раму та підлогу довкола
                int emberLights = headless ? 0 : AddEmberLights(built, processing.transform);

                int particles = 0;
                string smokeInfo = "none";
                var dripHeights = new List<string>();
                foreach (Transform anchor in built.AnchorsWithPrefix(EffectPrefix))
                {
                    bool steam = anchor.name.IndexOf("Steam", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool coal = steam && anchor.name.IndexOf("Coal", StringComparison.OrdinalIgnoreCase) >= 0;
                    // Пари над ковпаком немає (рішення автора): з точок *Steam* працює лише та, що над жаром
                    if (steam && !coal) continue;
                    ParticleSystemRenderer source = steam ? steamSource : dripSource;
                    if (source == null) continue;

                    GameObject fx = UnityEngine.Object.Instantiate(source.gameObject, processing.transform, false);
                    fx.name = "mm_" + anchor.name;
                    fx.SetActive(true);
                    fx.transform.localPosition = anchor.localPosition;
                    fx.transform.localScale = Vector3.one;
                    // Частинки летять уздовж локальної осі Z: пара вгору, краплі вниз
                    fx.transform.localRotation = Quaternion.LookRotation(steam ? Vector3.up : Vector3.down);

                    ParticleSystem system = fx.GetComponent<ParticleSystem>();
                    if (system == null) continue;
                    if (coal)
                    {
                        // Жар: справжній ігровий дим довкола бочки, а цей легкий димок — запасний варіант
                        ConfigureCoalWisp(system);
                        barrel.m_softSmokeObject = fx;
                        barrel.m_realSmokeObject = AddRealSmoke(model, anchor, root, processing.transform, out smokeInfo);
                    }
                    else
                    {
                        // Крапля живе рівно стільки, скільки летить до посудини під краном, і не проходить крізь неї.
                        float fall = DripFallHeight(model, anchor.localPosition);
                        ConfigureDrip(system, warm: modelName == "Reducer", fallHeight: fall);
                        AddDripStop(system, processing.transform, anchor, fall);
                        dripHeights.Add($"{anchor.name} {fall:F2} m");
                    }
                    particles++;
                }

                // Ванільні ефекти мають зашиті зсуви під форму бочки бродіння, тому їхні частинки не беремо.
                //  • завантаження — лише звук;
                //  • видача — без струменя, без звуку крана і без паузи: продукт просто з'являється
                //    зі звичним для гри звуком і хмаринкою випадання предмета (вони створюються в точці
                //    видачі, тож зсувів не мають). Стан бочки видно з крапель під час роботи
                //    і з повного глека чи кухлів після неї.
                string loadNames = EffectNames(barrel.m_loadEffects), collectNames = EffectNames(barrel.m_collectEffects),
                       outputNames = EffectNames(barrel.m_outputEffects);
                barrel.m_loadEffects = SoundOnly(barrel.m_loadEffects);
                barrel.m_collectEffects = new EffectList();
                barrel.m_collectDelay = 0f;

                if (vanillaProcessing != null) vanillaProcessing.SetActive(false);
                if (vanillaReady != null) vanillaReady.SetActive(false);

                barrel.m_processingObject = processing;
                barrel.m_readyObject = ready;

                List<Transform> outputs = built.AnchorsWithPrefix(OutputPrefix);
                if (outputs.Count > 0) barrel.m_outputPoint = outputs[0];

                SetLayerRecursively(built.Root, layer);

                // Значок у меню будівництва: без нього обидві бочки показували б значок ванільної бочки бродіння.
                bool pieceIcon = !headless && ApplyPieceIcon(prefab, modelName + ".icon.png");

                if (headless)
                {
                    Jotunn.Logger.LogInfo($"MeadMastery: no graphics device (dedicated server), '{prefab.name}' set up without visuals: " +
                                          $"collider, roof point, output {(outputs.Count > 0 ? outputs[0].name : "vanilla")}, effects");
                }
                else if (MeadMasteryPlugin.Diag)
                {
                    Jotunn.Logger.LogInfo(
                        $"MeadMastery visuals: {modelName} applied to '{prefab.name}': {model.Parts.Count} meshes, {particles} particle effects, drip fall [{string.Join(", ", dripHeights)}], " +
                        $"load effects [{loadNames}] → [{EffectNames(barrel.m_loadEffects)}], collect effects [{collectNames}] → [{EffectNames(barrel.m_collectEffects)}], " +
                        $"output effects [{outputNames}] → [{EffectNames(barrel.m_outputEffects)}], " +
                        $"glow {(glow ? "yes" : "no")}, ember lights {emberLights}, real smoke [{smokeInfo}], metal mask {(metal ? "yes" : "no")}, build icon {(pieceIcon ? "yes" : "vanilla")}, sounds processing/ready {processingSound}/{readySound}, " +
                        $"output {(outputs.Count > 0 ? outputs[0].name : "vanilla")}, base material '{material.shader.name}', scale {scale:F2}");
                }
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery visuals: custom model '{modelName}' not applied, using the vanilla look: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>Необов'язковий значок бочки для меню будівництва. Якщо файла немає, лишається ванільний.</summary>
        private static bool ApplyPieceIcon(GameObject prefab, string fileName)
        {
            try
            {
                Piece piece = prefab.GetComponent<Piece>();
                if (piece == null || !ModelBuilder.AssetExists(fileName)) return false;
                piece.m_icon = ModelBuilder.LoadSprite(fileName);
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery visuals: build icon '{fileName}' not applied: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        // ------------------------------------------------------------------ предмети

        public static bool TryApplyItemModel(CustomItem item, string modelName)
        {
            try
            {
                bool headless = Headless;
                ModelFile model = ModelBuilder.LoadModel(modelName);
                Texture2D texture = headless ? null : ModelBuilder.LoadTexture(modelName + ".png");
                Sprite icon = headless ? null : ModelBuilder.LoadSprite(modelName + ".icon.png");

                ModelFile.Part bodyPart = model.FindPart(ModelFile.BodyPartName);
                if (bodyPart == null) throw new InvalidOperationException("model has no Body part");

                GameObject prefab = item.ItemPrefab;
                MeshRenderer renderer = FindLargestMeshRenderer(prefab);
                MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
                if (renderer == null || filter == null)
                {
                    throw new InvalidOperationException("vanilla item mesh not found");
                }

                // Модель зроблена в метрах з опорою в центрі дна; ванільна сітка мала власний масштаб і зсув
                Transform visual = renderer.transform;
                Material material = null;
                if (!headless)
                {
                    if (renderer.sharedMaterial == null) throw new InvalidOperationException("vanilla item material not found");
                    material = CloneMaterial(renderer.sharedMaterial, texture, "MM_" + modelName);
                    filter.sharedMesh = ModelBuilder.CreateMesh(bodyPart);
                    renderer.sharedMaterial = material;
                }
                if (visual != prefab.transform)
                {
                    visual.localPosition = Vector3.zero;
                    visual.localRotation = Quaternion.identity;
                    visual.localScale = Vector3.one;
                }

                // Колайдер ванільної основи збудований з її сітки; новий — коробка за габаритами моделі
                foreach (Collider collider in visual.GetComponents<Collider>())
                {
                    UnityEngine.Object.DestroyImmediate(collider);
                }
                BoxCollider box = visual.gameObject.AddComponent<BoxCollider>();
                SetBounds(box, model);

                // На сервері лишається ванільний значок: там його ніхто не бачить, а колайдер уже свій
                if (headless) return true;

                item.ItemDrop.m_itemData.m_shared.m_icons = new[] { icon };

                if (MeadMasteryPlugin.Diag)
                {
                    Jotunn.Logger.LogInfo($"MeadMastery visuals: {modelName} applied to item '{prefab.name}': {bodyPart.TriangleCount} tris, " +
                                          $"base material '{material.shader.name}', icon {icon.texture.width}x{icon.texture.height}");
                }
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery visuals: custom item model '{modelName}' not applied, using the vanilla look: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        // ------------------------------------------------------------------ матеріали

        // Карти, прив'язані до розгортки ванільної моделі: з нашою розгорткою дали б випадковий рельєф чи блиск
        private static readonly string[] UvBoundTextureHints = { "Bump", "Normal", "Metal", "Gloss", "Emission", "Emissive", "Occlusion", "Spec", "Detail" };

        private static Material CloneMaterial(Material source, Texture2D texture, string name)
        {
            var material = new Material(source) { name = name };
            if (!material.HasProperty("_MainTex"))
            {
                throw new InvalidOperationException($"shader '{material.shader.name}' has no _MainTex");
            }

            Shader shader = material.shader;
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                if (shader.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                string property = shader.GetPropertyName(i);
                if (property == "_MainTex" || !IsUvBound(property)) continue;
                if (material.GetTexture(property) != null) material.SetTexture(property, null);
            }
            // Як Custom/Piece рахує блиск (перевірено за скомпільованим кодом шейдера, Valheim 1.0.32):
            //   метал     = _MetallicTex.r * _Metallic              (альфа-канал карти не читається)
            //   гладкість = lerp(_Glossiness * (R + G + B + 1) основної текстури, _MetallicAlphaGloss, метал)
            //   у дощ просто неба гладкість тягнеться до 0.7, якщо властивість _AddRain > 0.5 (як у всіх ванільних споруд)
            // Альфа-канал основної текстури на блиск не впливає, лише на відсікання за _Cutoff.
            // Шейдер не оголошує жодного перемикача матеріалу: _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A,
            // _ADDRAIN_ON, _METALLICGLOSSMAP, _NORMALMAP, _SPECGLOSSMAP у ванільному матеріалі — залишки
            // стандартного шейдера і нічого не роблять. Рядки нижче для Custom/Piece теж нічого не змінюють;
            // вони лишаються на випадок іншого шейдера (наприклад Standard у предметів).
            material.DisableKeyword("_NORMALMAP");
            material.DisableKeyword("_METALLICGLOSSMAP");
            material.DisableKeyword("_EMISSION");

            // Без карти металу порожня _MetallicTex читається як біла, і при _Metallic = 1 (так у Custom/Piece)
            // блищало б усе, включно з дошками. Тому без карти матеріал робимо матовим.
            SetFloatIfPresent(material, "_Metallic", 0f);
            SetFloatIfPresent(material, "_MetallicAlphaGloss", 0f);
            SetFloatIfPresent(material, "_MetalGloss", 0f);
            SetFloatIfPresent(material, "_GlossMapScale", 0f);
            SetFloatIfPresent(material, "_Glossiness", 0.05f);

            material.SetTexture("_MainTex", texture);
            return material;
        }

        /// <summary>
        /// Необов'язкова карта металу (Assets/<Модель>.metal.png, та сама розгортка: біле — метал).
        /// З нею блищать лише мідь і бронза, як обручі ванільної бочки; без неї модель матова.
        /// Параметри блиску (_Glossiness, _MetallicAlphaGloss) беруться з ванільного матеріалу.
        /// Custom/Piece читає з карти тільки червоний канал. Альфа виставляється такою ж, як яскравість,
        /// про запас: на Custom/Piece це нічого не змінює.
        /// </summary>
        private static bool ApplyMetalMask(Material material, Material source, string fileName)
        {
            try
            {
                if (!ModelBuilder.AssetExists(fileName) || !material.HasProperty("_MetallicTex")) return false;

                Texture2D mask = ModelBuilder.LoadTexture(fileName);
                Color32[] pixels = mask.GetPixels32();
                for (int i = 0; i < pixels.Length; i++) pixels[i].a = pixels[i].r;
                mask.SetPixels32(pixels);
                mask.Apply(false, false);

                material.SetTexture("_MetallicTex", mask);
                material.SetFloat("_Metallic", 1f);
                CopyFloatIfPresent(source, material, "_MetallicAlphaGloss");
                CopyFloatIfPresent(source, material, "_Glossiness");
                material.EnableKeyword("_METALLICGLOSSMAP");
                return true;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery visuals: metal mask '{fileName}' not applied: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static void CopyFloatIfPresent(Material from, Material to, string property)
        {
            if (from.HasProperty(property) && to.HasProperty(property)) to.SetFloat(property, from.GetFloat(property));
        }

        private static void SetFloatIfPresent(Material material, string property, float value)
        {
            if (material.HasProperty(property)) material.SetFloat(property, value);
        }

        private static bool IsUvBound(string property)
        {
            foreach (string hint in UvBoundTextureHints)
            {
                if (property.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// <summary>Світні деталі отримують власну копію матеріалу з емісією, якщо шейдер її підтримує.</summary>
        private static bool ApplyGlow(BuiltModel built, Material material, Texture2D texture, string modelName)
        {
            if (!material.HasProperty("_EmissionColor")) return false;

            bool any = false;
            foreach (KeyValuePair<string, GameObject> pair in built.Parts)
            {
                float strength = pair.Key.IndexOf("Embers", StringComparison.OrdinalIgnoreCase) >= 0 ? EmberGlow
                               : pair.Key.IndexOf("Amber", StringComparison.OrdinalIgnoreCase) >= 0 ? AmberGlow
                               : 0f;
                if (strength <= 0f) continue;

                var glowing = new Material(material) { name = $"MM_{modelName}_{pair.Key}" };
                glowing.EnableKeyword("_EMISSION");
                glowing.SetColor("_EmissionColor", Color.white * strength);
                if (glowing.HasProperty("_EmissionMap")) glowing.SetTexture("_EmissionMap", texture);

                MeshRenderer renderer = pair.Value.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = glowing;
                    any = true;
                }
            }
            return any;
        }

        /// <summary>
        /// Маленьке тепле світло в центрі кожної деталі жару (ім'я містить Embers). Лежить у гнізді
        /// «працює», тож горить лише під час обробки. Без тіней і без мерехтіння: майже нічого не коштує.
        /// </summary>
        private static int AddEmberLights(BuiltModel built, Transform parent)
        {
            int count = 0;
            foreach (KeyValuePair<string, GameObject> pair in built.Parts)
            {
                if (pair.Key.IndexOf("Embers", StringComparison.OrdinalIgnoreCase) < 0) continue;
                MeshFilter filter = pair.Value.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;

                Bounds bounds = filter.sharedMesh.bounds;
                GameObject holder = NewChild("mm_light_" + pair.Key, parent);
                holder.transform.localPosition = pair.Value.transform.localPosition + bounds.center + Vector3.up * (bounds.extents.y + 0.05f);

                Light light = holder.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 0.5f, 0.18f);
                light.intensity = 1.6f;
                light.range = 1.6f;
                light.shadows = LightShadows.None;
                count++;
            }
            return count;
        }

        // ------------------------------------------------------------------ частинки

        private static void ConfigureSteam(ParticleSystem system)
        {
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = true;
            main.prewarm = false;
            main.maxParticles = 16;
            main.startSpeed = 0.23f;
            main.startLifetime = 1.35f;
            main.startSize = 0.2f;
            main.gravityModifier = 0f;
            main.startColor = new Color(0.87f, 0.85f, 0.79f, 0.35f);
            main.startDelay = 0f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = true;
            emission.rateOverTime = 5f;

            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.radius = 0.03f;
            shape.angle = 14f;
            shape.position = Vector3.zero;
            shape.rotation = Vector3.zero;
            shape.scale = Vector3.one;

            DisableMotionModules(system);
        }

        /// <summary>Легкий димок біля самого вугілля: піднімається сантиметрів на п'ятнадцять і тане, не доходячи до діжки.</summary>
        private static void ConfigureCoalWisp(ParticleSystem system)
        {
            ConfigureSteam(system);
            ParticleSystem.MainModule main = system.main;
            main.maxParticles = 8;
            main.startSpeed = 0.12f;
            main.startLifetime = 1.2f;
            main.startSize = 0.14f;
            main.startColor = new Color(0.45f, 0.43f, 0.4f, 0.3f);

            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = 3f;

            ParticleSystem.ShapeModule shape = system.shape;
            shape.radius = 0.1f;
            shape.angle = 25f;

            // плавно зникає до кінця життя
            ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0f, 1f) });
            color.color = new ParticleSystem.MinMaxGradient(gradient);
        }

        private const string VanillaSmokeSource = "fire_pit"; // звичайне вогнище: його дим і беремо
        private const float SmokePointGap = 0.14f;            // відстань точки диму від краю моделі
        private const float SmokePointHeight = 0.3f;
        private const float SmokeTestRadius = 0.12f;
        private const float SmokeIntervalFactor = 4.5f;       // у стільки разів рідше за вогнище

        /// <summary>
        /// Справжній дим: клуби ванільного вогнища виходять з-під бочки збоку або ззаду (спереду стоїть гравець).
        /// Якщо у грі не знайдено вогнища чи його диму, повертає null — тоді лишається легкий димок.
        /// </summary>
        private static GameObject AddRealSmoke(ModelFile model, Transform coalAnchor, Transform root, Transform processing, out string info)
        {
            info = "none";
            try
            {
                GameObject source = Jotunn.Managers.PrefabManager.Instance.GetPrefab(VanillaSmokeSource);
                SmokeSpawner vanilla = source != null ? source.GetComponentInChildren<SmokeSpawner>(true) : null;
                if (vanilla == null || vanilla.m_smokePrefab == null)
                {
                    info = "vanilla smoke not found";
                    return null;
                }

                Vector3 coal = coalAnchor.localPosition;
                float minX = model.BoundsMin[0], maxX = model.BoundsMax[0], minZ = model.BoundsMin[2];
                // Бік: той край моделі, до якого жар ближчий (з іншого боку стоять поличка і глек)
                float sideX = maxX - coal.x < coal.x - minX ? maxX + SmokePointGap : minX - SmokePointGap;

                GameObject holder = NewChild("mm_smoke", processing);
                Transform side = NewChild("mm_smoke_side", root).transform;
                side.localPosition = new Vector3(sideX, SmokePointHeight, coal.z);
                Transform back = NewChild("mm_smoke_back", root).transform;
                back.localPosition = new Vector3(coal.x, SmokePointHeight, minZ - SmokePointGap);

                BarrelSmoke smoke = holder.AddComponent<BarrelSmoke>();
                smoke.m_smokePrefab = vanilla.m_smokePrefab;
                smoke.m_testMask = vanilla.m_testMask;
                smoke.m_testRadius = SmokeTestRadius;
                // Купка жару мала: диму в чотири-п'ять разів менше, ніж від вогнища
                smoke.m_interval = Mathf.Max(1f, vanilla.m_interval * SmokeIntervalFactor);
                smoke.m_points = new[] { side, back };

                info = $"prefab '{vanilla.m_smokePrefab.name}', interval {smoke.m_interval:F1}s (vanilla {vanilla.m_interval:F1}s, test radius {vanilla.m_testRadius:F2}, " +
                       $"mask {vanilla.m_testMask.value}), points side {side.localPosition} back {back.localPosition}";
                return holder;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery visuals: real smoke not added: {e.GetType().Name}: {e.Message}");
                info = "failed";
                return null;
            }
        }

        private const float DripStartSpeed = 0.2f;
        private const float DripGravity = 0.5f;      // частка ігрової сили тяжіння: краплю видно довше
        private const float DripFallbackHeight = 0.15f;

        /// <summary>
        /// Скільки метрів крапля летить від точки FX_Drip* до посудини під нею. Ціль — поверхня рідини,
        /// тобто верх деталі Ready_*, над якою стоїть точка. Якщо такої деталі немає, крапля летить
        /// недалеко і в жодному разі не нижче основи моделі.
        /// </summary>
        private static float DripFallHeight(ModelFile model, Vector3 anchor)
        {
            const float margin = 0.03f;
            float best = float.NegativeInfinity;
            foreach (ModelFile.Part part in model.Parts)
            {
                if (!part.Name.StartsWith(ReadyPrefix, StringComparison.Ordinal) || part.VertexCount == 0) continue;
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue, maxY = float.MinValue;
                for (int i = 0; i < part.Positions.Length; i += 3)
                {
                    float x = part.Positions[i], y = part.Positions[i + 1], z = part.Positions[i + 2];
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                    if (y > maxY) maxY = y;
                }
                bool under = anchor.x >= minX - margin && anchor.x <= maxX + margin && anchor.z >= minZ - margin && anchor.z <= maxZ + margin;
                if (under && maxY < anchor.y && maxY > best) best = maxY;
            }

            float toFloor = Mathf.Max(0.02f, anchor.y - model.BoundsMin[1]);
            if (float.IsNegativeInfinity(best)) return Mathf.Min(DripFallbackHeight, toFloor);
            return Mathf.Clamp(anchor.y - best, 0.02f, toFloor);
        }

        /// <summary>Час падіння з висоти height при початковій швидкості speed і прискоренні gravity.</summary>
        internal static float FallTime(float height, float speed, float gravity)
        {
            if (height <= 0f) return 0f;
            if (gravity <= 0.0001f) return speed > 0.0001f ? height / speed : 0f;
            return (-speed + Mathf.Sqrt(speed * speed + 2f * gravity * height)) / gravity;
        }

        private static void ConfigureDrip(ParticleSystem system, bool warm, float fallHeight)
        {
            float gravity = Mathf.Abs(Physics.gravity.y) * DripGravity;

            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = true;
            main.prewarm = false;
            main.maxParticles = 8;
            main.startSpeed = DripStartSpeed;
            main.startLifetime = Mathf.Max(0.05f, FallTime(fallHeight, DripStartSpeed, gravity));
            main.startSize = 0.05f;
            main.gravityModifier = DripGravity;
            main.startColor = warm ? AmberColor : WaterColor;
            main.startDelay = 0f; // обидва крани капають одночасно
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = true;
            emission.rateOverTime = 1.5f;

            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false; // краплі з однієї точки

            ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
            size.enabled = false;
            ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
            color.enabled = false;

            DisableMotionModules(system);
        }

        /// <summary>
        /// Страховка до розрахованого часу життя: невидима площина на рівні рідини, на якій крапля зникає.
        /// Потрібна, якщо масштаб моделі чи сила тяжіння відрізняються від розрахункових. Якщо не вдасться
        /// її додати, краплі однаково обмежені часом життя.
        /// </summary>
        private static void AddDripStop(ParticleSystem system, Transform parent, Transform anchor, float fallHeight)
        {
            try
            {
                GameObject stop = NewChild("mm_stop_" + anchor.name, parent);
                stop.transform.localPosition = anchor.localPosition + Vector3.down * fallHeight;
                stop.transform.localRotation = Quaternion.identity; // нормаль площини — вгору

                ParticleSystem.CollisionModule collision = system.collision;
                collision.enabled = true;
                collision.type = ParticleSystemCollisionType.Planes;
                collision.mode = ParticleSystemCollisionMode.Collision3D;
                for (int i = collision.planeCount - 1; i >= 0; i--) collision.RemovePlane(i);
                collision.AddPlane(stop.transform);
                collision.dampen = 1f;
                collision.bounce = 0f;
                collision.lifetimeLoss = 1f;
                collision.minKillSpeed = 1000f; // після дотику зникає будь-яка крапля
                collision.radiusScale = 0.01f;
                collision.sendCollisionMessages = false;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery visuals: drip stop for '{anchor.name}' not added: {e.GetType().Name}: {e.Message}");
            }
        }

        private static readonly Color AmberColor = new Color(1f, 0.65f, 0.15f, 1f);
        private static readonly Color WaterColor = new Color(0.6f, 0.81f, 0.91f, 1f);

        // ------------------------------------------------------------------ ванільні ефекти

        /// <summary>Залишає у списку ефектів лише звуки (у грі їхні префаби називаються sfx_*).</summary>
        private static EffectList SoundOnly(EffectList source)
        {
            var result = new EffectList();
            if (source == null || source.m_effectPrefabs == null) return result;

            var kept = new List<EffectList.EffectData>();
            foreach (EffectList.EffectData data in source.m_effectPrefabs)
            {
                if (data != null && data.m_prefab != null
                    && data.m_prefab.name.StartsWith("sfx", StringComparison.OrdinalIgnoreCase))
                {
                    kept.Add(data);
                }
            }
            result.m_effectPrefabs = kept.ToArray();
            return result;
        }

        private static string EffectNames(EffectList list)
        {
            if (list == null || list.m_effectPrefabs == null) return "";
            var names = new List<string>();
            foreach (EffectList.EffectData data in list.m_effectPrefabs)
            {
                if (data != null && data.m_prefab != null) names.Add(data.m_prefab.name);
            }
            return string.Join(", ", names);
        }

        /// <summary>Клон ванільних частинок міг мати власний рух, розрахований на велику бочку.</summary>
        private static void DisableMotionModules(ParticleSystem system)
        {
            ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
            velocity.enabled = false;
            ParticleSystem.ForceOverLifetimeModule force = system.forceOverLifetime;
            force.enabled = false;
            ParticleSystem.LimitVelocityOverLifetimeModule limit = system.limitVelocityOverLifetime;
            limit.enabled = false;
            ParticleSystem.NoiseModule noise = system.noise;
            noise.enabled = false;
            ParticleSystem.CollisionModule collision = system.collision;
            collision.enabled = false;
        }

        private static ParticleSystemRenderer FindParticles(GameObject parent, string nameStart)
        {
            if (parent == null) return null;
            ParticleSystemRenderer fallback = null;
            foreach (ParticleSystemRenderer renderer in parent.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (!renderer.name.StartsWith(nameStart, StringComparison.OrdinalIgnoreCase)) continue;
                if (renderer.gameObject.activeSelf) return renderer; // у ферментера є й вимкнені запасні варіанти
                if (fallback == null) fallback = renderer;
            }
            return fallback;
        }

        // ------------------------------------------------------------------ допоміжне

        /// <summary>Рендерер із найбільшою сіткою серед увімкнених дочірніх об'єктів — тіло ванільної моделі.</summary>
        private static MeshRenderer FindLargestMeshRenderer(GameObject prefab)
        {
            MeshRenderer best = null;
            long bestIndices = -1;
            foreach (MeshRenderer renderer in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!IsActiveUpTo(renderer.transform, prefab.transform)) continue;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;

                long indices = 0;
                for (int i = 0; i < mesh.subMeshCount; i++) indices += mesh.GetIndexCount(i);
                if (indices > bestIndices)
                {
                    bestIndices = indices;
                    best = renderer;
                }
            }
            return best;
        }

        /// <summary>Префаб лежить у вимкненому контейнері, тому activeInHierarchy тут не допоможе.</summary>
        private static bool IsActiveUpTo(Transform t, Transform root)
        {
            for (Transform current = t; current != null && current != root; current = current.parent)
            {
                if (!current.gameObject.activeSelf) return false;
            }
            return true;
        }

        private static bool MoveChildByName(GameObject from, string childName, Transform to)
        {
            if (from == null) return false;
            Transform child = from.transform.Find(childName);
            if (child == null) return false;
            child.SetParent(to, false);
            return true;
        }

        // Габарити моделі включають виступи (трубку, поличку, відро); коробка на всю ширину
        // давала б невидиму стіну навколо бочки, тому по горизонталі вона трохи вужча
        private const float BarrelColliderInset = 0.85f;

        private static void AddBoundsCollider(Transform root, ModelFile model)
        {
            GameObject colliderObject = NewChild("mm_collider", root);
            BoxCollider box = colliderObject.AddComponent<BoxCollider>();
            SetBounds(box, model);
            Vector3 size = box.size;
            box.size = new Vector3(size.x * BarrelColliderInset, size.y, size.z * BarrelColliderInset);
        }

        private static void SetBounds(BoxCollider box, ModelFile model)
        {
            var min = new Vector3(model.BoundsMin[0], model.BoundsMin[1], model.BoundsMin[2]);
            var max = new Vector3(model.BoundsMax[0], model.BoundsMax[1], model.BoundsMax[2]);
            box.center = (min + max) * 0.5f;
            box.size = max - min;
        }

        private static GameObject NewChild(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = layer;
            }
        }
    }
}

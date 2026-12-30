using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MeadMastery
{
    /// <summary>Результат ModelBuilder.Build: об'єкти деталей і якорів моделі, доступні за іменем.</summary>
    public sealed class BuiltModel
    {
        public GameObject Root;
        public readonly Dictionary<string, GameObject> Parts = new Dictionary<string, GameObject>();
        public readonly Dictionary<string, Transform> Anchors = new Dictionary<string, Transform>();

        public GameObject GetPart(string name)
            => Parts.TryGetValue(name, out GameObject part) ? part : null;

        public Transform GetAnchor(string name)
            => Anchors.TryGetValue(name, out Transform anchor) ? anchor : null;

        /// <summary>Деталі, чиє ім'я починається з префікса (наприклад "Working_" або "Ready_").</summary>
        public List<GameObject> PartsWithPrefix(string prefix)
        {
            var result = new List<GameObject>();
            foreach (KeyValuePair<string, GameObject> pair in Parts)
            {
                if (pair.Key.StartsWith(prefix, StringComparison.Ordinal)) result.Add(pair.Value);
            }
            return result;
        }

        /// <summary>Якорі, чиє ім'я починається з префікса (наприклад "FX_" або "Output_").</summary>
        public List<Transform> AnchorsWithPrefix(string prefix)
        {
            var result = new List<Transform>();
            foreach (KeyValuePair<string, Transform> pair in Anchors)
            {
                if (pair.Key.StartsWith(prefix, StringComparison.Ordinal)) result.Add(pair.Value);
            }
            return result;
        }
    }

    /// <summary>
    /// Збирає ігрові об'єкти з моделей арт-пакета (.mmodel поруч із DLL, тека Assets).
    /// Це лише вигляд: сітки, рендерери та порожні точки-якорі. Колайдери, мережа, логіка
    /// лишаються на об'єкті, до якого вигляд прикріплюють.
    /// Поки ні звідки не викликається — підключення залежить від даних із журналу гри.
    /// </summary>
    public static class ModelBuilder
    {
        public const string DefaultRootName = "mm_visual";

        /// <summary>Тека Assets поруч із DLL мода.</summary>
        public static string AssetsDirectory
            => Path.Combine(Path.GetDirectoryName(typeof(ModelBuilder).Assembly.Location) ?? ".", "Assets");

        public static string AssetPath(string fileName) => Path.Combine(AssetsDirectory, fileName);

        public static bool AssetExists(string fileName) => File.Exists(AssetPath(fileName));

        /// <summary>Завантажує модель за іменем без розширення, наприклад "Reducer".</summary>
        public static ModelFile LoadModel(string modelName) => ModelFile.Load(AssetPath(modelName + ".mmodel"));

        /// <summary>
        /// PNG з теки Assets як текстура з різкими пікселями: без згладжування і без mip-рівнів.
        /// Декодування робить Jotunn (AssetUtils.LoadTexture): модуль Unity ImageConversion зібраний
        /// проти netstandard 2.1 і напряму з проєкту net48 не підключається. Jotunn створює текстуру
        /// з mip-рівнями, тому пікселі переносяться в нову текстуру без них.
        /// </summary>
        public static Texture2D LoadTexture(string fileName)
        {
            string path = AssetPath(fileName);
            if (!File.Exists(path)) throw new FileNotFoundException("asset not found", path);

            Texture2D decoded = Jotunn.Utils.AssetUtils.LoadTexture(path, false);
            if (decoded == null) throw new InvalidDataException($"cannot decode image '{fileName}'");

            var texture = new Texture2D(decoded.width, decoded.height, TextureFormat.RGBA32, false)
            {
                name = Path.GetFileNameWithoutExtension(fileName),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0
            };
            texture.SetPixels32(decoded.GetPixels32());
            texture.Apply(false, false);
            UnityEngine.Object.Destroy(decoded);
            return texture;
        }

        /// <summary>PNG з теки Assets як спрайт (іконка інвентаря).</summary>
        public static Sprite LoadSprite(string fileName)
        {
            Texture2D texture = LoadTexture(fileName);
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = texture.name;
            return sprite;
        }

        public static Mesh CreateMesh(ModelFile.Part part)
        {
            int vertexCount = part.VertexCount;
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var uvs = new Vector2[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                vertices[i] = new Vector3(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]);
                normals[i] = new Vector3(part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]);
                uvs[i] = new Vector2(part.Uvs[i * 2], part.Uvs[i * 2 + 1]);
            }

            var mesh = new Mesh { name = part.Name };
            mesh.vertices = vertices; // моделі малі, 16-бітних індексів (до 65535 вершин) достатньо
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = part.Indices;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents(); // шейдери гри з картою нормалей очікують дотичні
            return mesh;
        }

        /// <summary>
        /// Створює під <paramref name="parent"/> корінь вигляду з дочірніми об'єктами: по одному
        /// на кожну деталь моделі (MeshFilter + MeshRenderer зі спільним матеріалом) і по порожньому
        /// Transform на кожен якір. Шар об'єктів береться від батька.
        /// З withMeshes = false (сервер без графіки) деталі — порожні об'єкти: та сама ієрархія
        /// й ті самі якорі, але без сіток і матеріалів.
        /// </summary>
        public static BuiltModel Build(ModelFile model, Material material, Transform parent, string rootName = DefaultRootName, bool withMeshes = true)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (parent == null) throw new ArgumentNullException(nameof(parent));

            int layer = parent.gameObject.layer;
            var built = new BuiltModel { Root = NewChild(rootName, parent, layer) };

            foreach (ModelFile.Part part in model.Parts)
            {
                GameObject go = NewChild(part.Name, built.Root.transform, layer);
                if (withMeshes)
                {
                    go.AddComponent<MeshFilter>().sharedMesh = CreateMesh(part);
                    go.AddComponent<MeshRenderer>().sharedMaterial = material;
                }
                built.Parts[part.Name] = go;
            }

            foreach (ModelFile.Anchor anchor in model.Anchors)
            {
                GameObject go = NewChild(anchor.Name, built.Root.transform, layer);
                go.transform.localPosition = new Vector3(anchor.X, anchor.Y, anchor.Z);
                built.Anchors[anchor.Name] = go.transform;
            }

            return built;
        }

        private static GameObject NewChild(string name, Transform parent, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            return go;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using Jotunn.Configs;
using Jotunn.Managers;
using UnityEngine;

namespace MeadMastery
{
    /// <summary>
    /// Діагностика для художника: одноразово (при старті гри, якщо увімкнено DiagnosticLog)
    /// виводить у журнал параметри ванільних моделей, на які треба орієнтуватись, роблячи власні:
    /// габарити, кількість трикутників, роздільність текстур, шейдери, ієрархію та колайдери.
    /// Нічого в грі не змінює. Будь-яка помилка тут лише пишеться в журнал.
    /// </summary>
    internal static class ModelStats
    {
        private static bool _dumped;

        public static void DumpVanillaReferences()
        {
            if (_dumped) return;
            _dumped = true;

            // Бочка бродіння — еталон для бочок; глечик основи та пляшка медовухи — еталон для основ
            foreach (string prefabName in new[] { "fermenter", "MeadBaseHealthMinor", "MeadHealthMinor" })
            {
                try
                {
                    GameObject prefab = PrefabManager.Instance.GetPrefab(prefabName);
                    if (prefab == null)
                    {
                        Jotunn.Logger.LogInfo($"MeadMastery model stats: prefab '{prefabName}' not found");
                        continue;
                    }
                    Jotunn.Logger.LogInfo(Describe(prefab));
                }
                catch (Exception e)
                {
                    Jotunn.Logger.LogWarning($"MeadMastery model stats: '{prefabName}' failed: {e.GetType().Name}: {e.Message}");
                }
            }

        }

        private static bool _trayDumped;

        /// <summary>
        /// Що гра дозволяє ставити на стіл тацею. Викликається з PieceManager.OnPiecesRegistered:
        /// раніше (коли доступні лише префаби) таблиць елементів Jotunn ще не знає.
        /// </summary>
        public static void DumpServingTray()
        {
            if (_trayDumped) return;
            _trayDumped = true;
            PieceManager.OnPiecesRegistered -= DumpServingTray;

            try
            {
                PieceTable tray = PieceManager.Instance.GetPieceTable(PieceTables.ServingTray);
                if (tray == null)
                {
                    Jotunn.Logger.LogInfo("MeadMastery model stats: serving tray piece table not found");
                    return;
                }

                var names = new List<string>();
                foreach (GameObject piece in tray.m_pieces)
                {
                    if (piece == null) continue;
                    Piece component = piece.GetComponent<Piece>();
                    names.Add(component != null ? $"{piece.name} [{component.m_category}]" : piece.name);
                }
                names.Sort(StringComparer.Ordinal);
                Jotunn.Logger.LogInfo($"MeadMastery model stats: serving tray table '{tray.name}' has {names.Count} pieces " +
                    $"(canRemoveFeasts={tray.m_canRemoveFeasts}): {string.Join(", ", names)}");
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogWarning($"MeadMastery model stats: serving tray table failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static string Describe(GameObject prefab)
        {
            var sb = new StringBuilder();
            Transform root = prefab.transform;

            int totalVertices = 0, totalTriangles = 0;
            bool hasBounds = false;
            Bounds total = default;
            var meshLines = new List<string>();
            var materials = new List<Material>();

            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = null;
                if (renderer is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
                else
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter != null) mesh = filter.sharedMesh;
                }

                var line = new StringBuilder();
                line.Append("    ").Append(PathOf(renderer.transform, root))
                    .Append(" [").Append(renderer.GetType().Name).Append(renderer.gameObject.activeSelf ? "" : ", inactive").Append("]");

                if (mesh != null)
                {
                    long indices = 0;
                    for (int i = 0; i < mesh.subMeshCount; i++) indices += mesh.GetIndexCount(i);
                    int triangles = (int)(indices / 3);
                    totalVertices += mesh.vertexCount;
                    totalTriangles += triangles;

                    line.Append($" mesh '{mesh.name}': {mesh.vertexCount} verts, {triangles} tris, size {Fmt(mesh.bounds.size)}");

                    // Габарити в системі координат кореня префаба (враховує зсуви, повороти й масштаб дочірніх)
                    Matrix4x4 toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                    Vector3 c = mesh.bounds.center, e = mesh.bounds.extents;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var p = new Vector3(
                            c.x + ((corner & 1) == 0 ? -e.x : e.x),
                            c.y + ((corner & 2) == 0 ? -e.y : e.y),
                            c.z + ((corner & 4) == 0 ? -e.z : e.z));
                        Vector3 inRoot = toRoot.MultiplyPoint3x4(p);
                        if (!hasBounds) { total = new Bounds(inRoot, Vector3.zero); hasBounds = true; }
                        else total.Encapsulate(inRoot);
                    }
                }

                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null) continue;
                    if (!materials.Contains(material)) materials.Add(material);
                    line.Append($"; material '{material.name}' shader '{(material.shader != null ? material.shader.name : "?")}'");
                    if (material.HasProperty("_MainTex"))
                    {
                        Texture tex = material.GetTexture("_MainTex");
                        if (tex != null) line.Append($" texture '{tex.name}' {tex.width}x{tex.height} filter {tex.filterMode}");
                    }
                }
                meshLines.Add(line.ToString());
            }

            sb.AppendLine($"MeadMastery model stats: '{prefab.name}'");
            sb.AppendLine($"  totals: {totalVertices} verts, {totalTriangles} tris" +
                          (hasBounds ? $", overall size (x width, y height, z depth) {Fmt(total.size)}, center {Fmt(total.center)}" : ", no meshes"));
            sb.AppendLine("  renderers:");
            foreach (string line in meshLines) sb.AppendLine(line);

            sb.AppendLine("  materials (texture slots, colors, numbers):");
            foreach (Material material in materials) sb.AppendLine("    " + DescribeMaterial(material));

            sb.AppendLine("  hierarchy (name [components] pos / scale):");
            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                var components = new List<string>();
                foreach (Component component in t.GetComponents<Component>())
                {
                    if (component == null || component is Transform) continue;
                    components.Add(DescribeComponent(component));
                }
                sb.AppendLine($"    {PathOf(t, root)}{(t.gameObject.activeSelf ? "" : " (inactive)")} " +
                              $"[{string.Join(", ", components)}] pos {Fmt(t.localPosition)} / scale {Fmt(t.localScale)}");
            }

            return sb.ToString().TrimEnd();
        }

        private static string DescribeComponent(Component component)
        {
            switch (component)
            {
                case BoxCollider box:
                    return $"BoxCollider(center {Fmt(box.center)}, size {Fmt(box.size)}{(box.isTrigger ? ", trigger" : "")})";
                case CapsuleCollider capsule:
                    return $"CapsuleCollider(r {capsule.radius:F2}, h {capsule.height:F2})";
                case SphereCollider sphere:
                    return $"SphereCollider(r {sphere.radius:F2})";
                case MeshCollider meshCollider:
                    return $"MeshCollider('{(meshCollider.sharedMesh != null ? meshCollider.sharedMesh.name : "none")}'{(meshCollider.convex ? ", convex" : "")})";
                case Piece piece:
                    return $"Piece(category {piece.m_category}, name '{piece.m_name}')";
                case ItemDrop itemDrop:
                    return $"ItemDrop(pieceEnableObj '{NameOf(itemDrop.m_pieceEnableObj)}', pieceDisabledObj '{NameOf(itemDrop.m_pieceDisabledObj)}')";
                case WearNTear wear:
                    return $"WearNTear(new '{NameOf(wear.m_new)}', worn '{NameOf(wear.m_worn)}', broken '{NameOf(wear.m_broken)}')";
                default:
                    return component.GetType().Name;
            }
        }

        private static string NameOf(GameObject go) => go != null ? go.name : "none";

        private static string DescribeMaterial(Material material)
        {
            var textures = new List<string>();
            var colors = new List<string>();
            var numbers = new List<string>();
            Shader shader = material.shader;
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                switch (shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        Texture tex = material.GetTexture(name);
                        textures.Add(name + "=" + (tex != null ? $"{tex.name} {tex.width}x{tex.height}" : "none"));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        Color c = material.GetColor(name);
                        colors.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "{0}=({1:F2},{2:F2},{3:F2},{4:F2})", name, c.r, c.g, c.b, c.a));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:
                        numbers.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "{0}={1:0.###}", name, material.GetFloat(name)));
                        break;
                }
            }
            return $"'{material.name}' shader '{shader.name}': textures [{string.Join(", ", textures)}]; " +
                   $"colors [{string.Join(", ", colors)}]; numbers [{string.Join(", ", numbers)}]; " +
                   $"keywords [{string.Join(" ", material.shaderKeywords)}]";
        }

        private static string PathOf(Transform t, Transform root)
        {
            if (t == root) return "<root>";
            var parts = new List<string>();
            for (Transform current = t; current != null && current != root; current = current.parent)
            {
                parts.Add(current.name);
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string Fmt(Vector3 v)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:F2}, {1:F2}, {2:F2})", v.x, v.y, v.z);
    }
}

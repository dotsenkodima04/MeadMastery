using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeadMastery
{
    /// <summary>
    /// Читач формату .mmodel (моделі арт-пакета, сконвертовані tools/convert_models.py).
    /// Навмисно без залежностей від Unity та гри — як StarMath, щоб його можна було перевірити
    /// окремою консольною програмою. Геометрія вже в системі координат Unity
    /// (ліва, +Y вгору, фасад на +Z), у метрах, відносно опорної точки моделі.
    ///
    /// Формат, версія 1 (little-endian):
    ///     char[4]  magic = "MMDL"
    ///     uint32   version = 1
    ///     float32  boundsMin[3], boundsMax[3]     — габарити сітки Body
    ///     uint32   partCount
    ///     partCount разів:
    ///         uint16   nameLength; byte[nameLength] name (UTF-8)
    ///         uint32   vertexCount
    ///         uint32   indexCount                 — кратне 3
    ///         float32  positions[vertexCount * 3]
    ///         float32  normals[vertexCount * 3]
    ///         float32  uvs[vertexCount * 2]
    ///         uint32   indices[indexCount]
    ///     uint32   anchorCount
    ///     anchorCount разів:
    ///         uint16   nameLength; byte[nameLength] name (UTF-8)
    ///         float32  position[3]
    /// Першою частиною завжди йде "Body" (усі завжди видимі деталі однією сіткою);
    /// далі — змінні деталі станів (Working_*, Ready_*).
    /// </summary>
    public sealed class ModelFile
    {
        public const string BodyPartName = "Body";
        public const int SupportedVersion = 1;

        // Запобіжники від зіпсованого файлу: реальні моделі на порядки менші
        private const int MaxParts = 256;
        private const int MaxAnchors = 256;
        private const int MaxVertices = 1000000;
        private const int MaxIndices = 3000000;

        public sealed class Part
        {
            public string Name;
            public float[] Positions; // x, y, z на вершину
            public float[] Normals;   // x, y, z на вершину
            public float[] Uvs;       // u, v на вершину
            public int[] Indices;     // по три на трикутник

            public int VertexCount => Positions.Length / 3;
            public int TriangleCount => Indices.Length / 3;
        }

        public sealed class Anchor
        {
            public string Name;
            public float X, Y, Z;
        }

        public float[] BoundsMin = new float[3];
        public float[] BoundsMax = new float[3];
        public readonly List<Part> Parts = new List<Part>();
        public readonly List<Anchor> Anchors = new List<Anchor>();

        public Part FindPart(string name)
        {
            foreach (Part part in Parts)
            {
                if (part.Name == name) return part;
            }
            return null;
        }

        public Anchor FindAnchor(string name)
        {
            foreach (Anchor anchor in Anchors)
            {
                if (anchor.Name == name) return anchor;
            }
            return null;
        }

        public static ModelFile Load(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            {
                return Read(stream);
            }
        }

        public static ModelFile Read(Stream stream)
        {
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                byte[] magic = reader.ReadBytes(4);
                if (magic.Length != 4 || magic[0] != (byte)'M' || magic[1] != (byte)'M' || magic[2] != (byte)'D' || magic[3] != (byte)'L')
                {
                    throw new InvalidDataException("not an .mmodel file (bad magic)");
                }

                uint version = reader.ReadUInt32();
                if (version != SupportedVersion)
                {
                    throw new InvalidDataException($"unsupported .mmodel version {version}, expected {SupportedVersion}");
                }

                var model = new ModelFile();
                for (int i = 0; i < 3; i++) model.BoundsMin[i] = reader.ReadSingle();
                for (int i = 0; i < 3; i++) model.BoundsMax[i] = reader.ReadSingle();

                int partCount = ReadCount(reader, MaxParts, "part count");
                for (int p = 0; p < partCount; p++)
                {
                    var part = new Part { Name = ReadName(reader) };
                    int vertexCount = ReadCount(reader, MaxVertices, "vertex count");
                    int indexCount = ReadCount(reader, MaxIndices, "index count");
                    if (indexCount % 3 != 0)
                    {
                        throw new InvalidDataException($"part '{part.Name}': index count {indexCount} is not a multiple of 3");
                    }

                    part.Positions = ReadFloats(reader, vertexCount * 3);
                    part.Normals = ReadFloats(reader, vertexCount * 3);
                    part.Uvs = ReadFloats(reader, vertexCount * 2);

                    part.Indices = new int[indexCount];
                    for (int i = 0; i < indexCount; i++)
                    {
                        uint index = reader.ReadUInt32();
                        if (index >= (uint)vertexCount)
                        {
                            throw new InvalidDataException($"part '{part.Name}': index {index} out of range (vertices: {vertexCount})");
                        }
                        part.Indices[i] = (int)index;
                    }
                    model.Parts.Add(part);
                }

                int anchorCount = ReadCount(reader, MaxAnchors, "anchor count");
                for (int a = 0; a < anchorCount; a++)
                {
                    var anchor = new Anchor { Name = ReadName(reader) };
                    anchor.X = reader.ReadSingle();
                    anchor.Y = reader.ReadSingle();
                    anchor.Z = reader.ReadSingle();
                    model.Anchors.Add(anchor);
                }

                return model;
            }
        }

        private static int ReadCount(BinaryReader reader, int max, string what)
        {
            uint value = reader.ReadUInt32();
            if (value > (uint)max)
            {
                throw new InvalidDataException($"{what} {value} exceeds the limit {max}");
            }
            return (int)value;
        }

        private static string ReadName(BinaryReader reader)
        {
            int length = reader.ReadUInt16();
            byte[] raw = reader.ReadBytes(length);
            if (raw.Length != length)
            {
                throw new EndOfStreamException("unexpected end of file inside a name");
            }
            return Encoding.UTF8.GetString(raw);
        }

        private static float[] ReadFloats(BinaryReader reader, int count)
        {
            byte[] raw = reader.ReadBytes(count * 4);
            if (raw.Length != count * 4)
            {
                throw new EndOfStreamException("unexpected end of file inside vertex data");
            }
            var values = new float[count];
            Buffer.BlockCopy(raw, 0, values, 0, raw.Length);
            return values;
        }
    }
}

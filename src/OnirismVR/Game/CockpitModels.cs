using System.IO;
using UnityEngine;

namespace OnirismVR.Game
{
    // Seat-relative fittings shared with the audit viewer. The socket stays fixed.
    sealed class CockpitModels
    {
        static readonly System.Collections.Generic.Dictionary<string,CockpitModels> Profiles = new();
        static readonly System.Collections.Generic.Dictionary<string,(Mesh,Material[])> Cache = new();
        public readonly string Style;
        public readonly Vector3 Offset;
        public readonly Quaternion Frame;
        readonly string tint;
        static readonly System.Collections.Generic.Dictionary<string,Vector2> Tiles = new();
        static Material finish;

        internal static Material Finish()
        {
            if (finish) return finish;
            var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit") ??
                Shader.Find("UBER - Metallic Setup/ Core") ?? Shader.Find("Unlit/Texture");
            if (!shader) return null;
            finish = new Material(shader) { name = "Cockpit surfaces", mainTexture = VRDashboard.Texture("SurfaceColor.png") };
            if (finish.HasProperty("_BumpMap"))
            {
                finish.SetTexture("_BumpMap", VRDashboard.Texture("SurfaceNormal.png", true));
                finish.EnableKeyword("_NORMALMAP");
            }
            if (finish.HasProperty("_MetallicGlossMap"))
            {
                finish.SetTexture("_MetallicGlossMap", VRDashboard.Texture("SurfaceMetal.png", true));
                finish.EnableKeyword("_METALLICGLOSSMAP");
                if (shader.name.Contains("Universal")) finish.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            return finish;
        }

        internal static Vector2 UV(string key, Vector2 uv) =>
            Tiles[key] + new Vector2(uv.x / 8, uv.y / 4);

        static CockpitModels()
        {
            using var keys = new StreamReader(typeof(CockpitModels).Assembly.GetManifestResourceStream("Surfaces.txt"));
            int i = 0;
            while (keys.ReadLine() is string key)
            {
                Tiles[key] = new Vector2((i % 8) / 8f, (3 - i / 8) / 4f);
                i++;
            }
            using var file = new StreamReader(typeof(CockpitModels).Assembly.GetManifestResourceStream("Fittings.csv"));
            while (file.ReadLine() is string line)
            {
                var row = line.Split(',');
                Profiles.Add(row[0], new CockpitModels(row));
            }
        }

        CockpitModels(string[] row)
        {
            float Read(int i) => float.Parse(row[i], System.Globalization.CultureInfo.InvariantCulture);
            Style = row[1];
            Offset = new Vector3(Read(2), Read(3), Read(4));
            tint = row[5].ToLowerInvariant();
            Frame = Quaternion.Euler(0, Read(6), 0);
        }

        public static CockpitModels Find(Transform root) =>
            Profiles.TryGetValue(root.name.Split('(')[0].Trim(), out var profile) ? profile : null;

        public MeshRenderer Install(Transform root, string name, Vector3 offset)
        {
            string key = name + tint;
            Cache.TryGetValue(key, out var data);
            var (mesh, materials) = data;
            if (!mesh)
            {
                if (!Finish()) return null;
                using var coords = new BinaryReader(typeof(CockpitModels).Assembly.GetManifestResourceStream(name + ".uv"));
                using var reader = new BinaryReader(typeof(CockpitModels).Assembly.GetManifestResourceStream(name + ".bin"));
                var vertices = new Vector3[reader.ReadInt32()];
                int groups = reader.ReadInt32();
                var solid = new System.Collections.Generic.List<int>();
                int[] trim = null;
                var uv = new Vector2[vertices.Length];
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    if (name != "EctoWheel") reader.BaseStream.Position += 8;
                    uv[i] = new Vector2(coords.ReadSingle(), coords.ReadSingle());
                }
                var mapped = new bool[uv.Length];
                for (int part = 0; part < groups; part++)
                {
                    string color = $"{reader.ReadByte():x2}{reader.ReadByte():x2}{reader.ReadByte():x2}";
                    if (color == "ff00ff") color = tint;
                    var indices = new int[reader.ReadInt32()];
                    for (int j = 0; j < indices.Length; j++) indices[j] = reader.ReadUInt16();
                    if (color == "ffffff") trim = indices;
                    else
                    {
                        foreach (int i in indices)
                        {
                            if (mapped[i]) continue;
                            uv[i] = UV(color, uv[i]);
                            mapped[i] = true;
                        }
                        solid.AddRange(indices);
                    }
                }

                materials = new Material[trim == null ? 1 : 2];
                mesh = new Mesh { name = name, vertices = vertices, uv = uv, subMeshCount = materials.Length };
                materials[0] = finish;
                mesh.SetTriangles(solid, 0);
                if (trim != null)
                {
                    var fabric = materials[1] = new Material(finish) { mainTexture = VRDashboard.Texture("EctoTrim.jpg") };
                    if (fabric.HasProperty("_BumpMap"))
                        fabric.SetTexture("_BumpMap", VRDashboard.Texture("SurfaceTrimNormal.png", true));
                    if (fabric.HasProperty("_MetallicGlossMap"))
                        fabric.SetTexture("_MetallicGlossMap", VRDashboard.Texture("SurfaceTrimMetal.png", true));
                    mesh.SetTriangles(trim, 1);
                }
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.UploadMeshData(true);
                Cache[key] = (mesh, materials);
            }
            var seat = VRGameplay.Player.transform.parent;
            if (!seat || !seat.IsChildOf(root)) return null;
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = root.gameObject.layer;
            var frame = root.rotation * Frame;
            go.transform.SetPositionAndRotation(seat.position + frame * offset,
                name == "EctoWheel" ? frame * Quaternion.Euler(14, 0, 0) : frame);
            go.transform.SetParent(root, true);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            return r;
        }
    }
}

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
        static readonly System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<(string mesh, bool turns, CockpitModels kit)>> Trims = new();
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
            // Extra parts per vehicle: "static" ones sit in the driver's seat frame, "wheel" ones on the wheel's hub.
            using var extra = new StreamReader(typeof(CockpitModels).Assembly.GetManifestResourceStream("Trims.csv"));
            while (extra.ReadLine() is string line)
            {
                var row = line.Trim().Split(',');
                if (row.Length < 4) continue;
                if (!Trims.TryGetValue(row[0], out var list)) Trims[row[0]] = list = new();
                list.Add((row[1], row[3] == "wheel", new CockpitModels(new[] { row[0], "Trim", "0", "0", "0", row[2], "0" })));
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
            Profiles.TryGetValue(CockpitControl.Id(root.name), out var profile) ? profile : null;

        /// <summary>Installs a vehicle's extra parts. Wheel parts still need placing by the caller.</summary>
        public static System.Collections.Generic.List<GameObject> Fit(Transform root, bool turns)
        {
            var fitted = new System.Collections.Generic.List<GameObject>();
            if (!Trims.TryGetValue(CockpitControl.Id(root.name), out var list)) return fitted;
            foreach (var (mesh, wheel, kit) in list)
            {
                if (wheel != turns) continue;
                var part = kit.Install(root, mesh, Vector3.zero);
                if (part) fitted.Add(part.gameObject);
            }
            return fitted;
        }

        /// <summary>The driver's direction in the cab: the BubbleJet's pilot faces its root's back.</summary>
        internal static Quaternion Facing(Transform root) => Find(root)?.Frame ?? Quaternion.identity;

        /// <summary>A pedal, hinged at the given point of the driver's seat frame.</summary>
        internal static GameObject Pedal(Transform root, string mesh, string tint, Vector3 at)
        {
            var part = new CockpitModels(new[] { "", "Pedal", "0", "0", "0", tint, Facing(root) == Quaternion.identity ? "0" : "180" }).Install(root, mesh, at);
            return part ? part.gameObject : null;
        }

        // The driver's seat, also when the player rides as a passenger.
        internal static Transform DriverSeat(Transform root)
        {
            var car = root.GetComponent<VehicleContainer>();
            var plane = car ? null : root.GetComponent<VehiclePlaneContainer>();
            var seats = car ? car.sitPoints : plane ? plane.sitPoints : null;
            return seats != null && seats.Count > 0 && seats[0] ? seats[0].transform : VRGameplay.Player.transform.parent;
        }

        /// <summary>
        /// Orientation of the cab around the driver. A walking mech swings its cab on an animated bone, which
        /// the seat follows; the seats of the crab and the exomech also lean at rest. A tank's seat hangs from its turret.
        /// </summary>
        internal static Quaternion Cab(Transform root, Transform seat)
        {
            var car = root.GetComponent<VehicleContainer>();
            if (!car) return root.rotation;
            if (car.weapon && seat.IsChildOf(car.weapon.transform)) return seat.rotation;
            if (!car.mech.isMech) return root.rotation;
            var rest = CockpitControl.Id(root.name) switch
            {
                "Crabmech" => Quaternion.Euler(8.97f, 0, 0),
                "Exomech" => Quaternion.Euler(9.94f, 0, 0),
                "BubbleJet" => Quaternion.Euler(0, 180, 0),
                _ => Quaternion.identity
            };
            return seat.rotation * Quaternion.Inverse(rest);
        }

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
            var seat = DriverSeat(root);
            if (!seat || !seat.IsChildOf(root)) return null;
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = root.gameObject.layer;
            var frame = Cab(root, seat) * Frame;
            go.transform.SetPositionAndRotation(seat.position + frame * offset,
                name == "EctoWheel" ? frame * Quaternion.Euler(14, 0, 0) : frame);
            // Beside the seat, never under it: the game counts a seat's children to see if it is taken.
            go.transform.SetParent(seat.parent, true);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            return r;
        }
    }
}

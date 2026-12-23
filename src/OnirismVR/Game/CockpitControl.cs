using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace OnirismVR.Game
{
    // Coordinates in the original mesh, shared with the offline viewer. End index is exclusive.
    sealed class CockpitControl : IDisposable
    {
        static readonly string[] Profiles = ReadProfiles();
        static string[] ReadProfiles()
        {
            using (var reader = new StreamReader(typeof(CockpitControl).Assembly.GetManifestResourceStream("Cockpits.csv")))
                return reader.ReadToEnd().Trim().Split('\n');
        }

        /// <summary>Model name without "(Clone)" and Unity's " Variant" suffix.</summary>
        internal static string Id(string name)
        {
            name = name.Split('(')[0].Trim();
            return name.EndsWith(" Variant") ? name.Substring(0, name.Length - 8) : name;
        }

        static string[] Profile(string name)
        {
            string id = Id(name);
            foreach (var row in Profiles)
                if (row.StartsWith(id + ",", StringComparison.OrdinalIgnoreCase)) return row.Trim().Split(',');
            return null;
        }

        internal static readonly Vector3 TankEye = new Vector3(0, .65f, .042f);

        /// <summary>The hull of a tank whose driver's seat turns with the gun, else null.</summary>
        internal static Transform Hull(Transform player)
        {
            var car = player.parent ? player.GetComponentInParent<VehicleContainer>() : null;
            return car && car.weapon && Id(car.name).StartsWith("Tank") && player.parent.IsChildOf(car.weapon.transform) ? car.transform : null;
        }

        /// <summary>The driver's eyes from the seat, in the yaw frame of a level vehicle.</summary>
        public static bool SeatEye(Transform player, out Vector3 eye)
        {
            eye = default;
            if (!player.parent) return false;
            Component owner = player.GetComponentInParent<VehiclePlaneContainer>();
            if (!owner) owner = player.GetComponentInParent<VehicleContainer>();
            var p = owner ? Profile(owner.name) : null;
            if (p == null)
            {
                // Tanks have no control to bind, but Carol's head is still hopping in when the view is placed.
                if (!owner || !Id(owner.name).StartsWith("Tank")) return false;
                eye = TankEye;
                return true;
            }
            // Look through a Manta pane instead of directly into the central canopy post.
            float lateral = p[0].StartsWith("Manta_Plane") ? .12f : 0f;
            eye = new Vector3(lateral, int.Parse(p[1]) * .01f, p[0] == "SeaScooter" ? .30f : .042f);
            return true;
        }

        public readonly VRVehicles.Style Style;
        readonly Transform root, part;
        readonly MeshRenderer renderer;
        readonly Quaternion rest;
        readonly Vector3 pivot, grip;
        readonly float pitch;
        readonly MeshFilter filter;
        public Quaternion Frame { get; private set; } = Quaternion.identity;
        bool custom;
        MeshRenderer support;
        System.Collections.Generic.List<GameObject> hub;   // extra parts that turn with the wheel
        Mesh original, copy;
        bool inPlace;
        GraphicsBuffer buffer;
        int stride, offset;
        sealed class Span
        {
            public int Start;
            public float[] Source, Output;
        }
        Span[] spans;
        Quaternion last = Quaternion.identity;
        public bool Available => renderer && renderer.enabled && part.gameObject.activeInHierarchy;
        public Vector3 Center => part.TransformPoint(pivot);
        public Vector3 Axis => root.rotation * Quaternion.Euler(Style == VRVehicles.Style.Wheel ? pitch : -pitch, 0, 0)
            * (Style == VRVehicles.Style.Wheel ? Vector3.back : Vector3.up);

        CockpitControl(Transform vehicle, MeshRenderer r, MeshFilter f, string[] p)
        {
            root = vehicle; renderer = r; part = r.transform; filter = f;
            rest = part.localRotation;
            Style = (VRVehicles.Style)Enum.Parse(typeof(VRVehicles.Style), p[2]);
            pitch = int.Parse(p[7]);
            float Read(int i) => float.Parse(p[i], CultureInfo.InvariantCulture);
            pivot = new Vector3(Read(8), Read(9), Read(10));
            grip = new Vector3(Read(11), Read(12), Read(13));
        }

        public static CockpitControl Bind(Transform root)
        {
            var p = Profile(root.name);
            if (p == null || p.Length < 14) return null;
            if (p[3] == "EctoWheel" || p[3] == "PilotGrip")
            {
                var kit = CockpitModels.Find(root);
                var moving = kit?.Install(root, p[3], kit.Offset);
                if (!moving) return null;
                bool cabin = kit.Style == "Cabin";
                return new CockpitControl(root, moving, moving.GetComponent<MeshFilter>(), p) {
                    custom = true, Frame = kit.Frame, support = kit.Install(root, cabin ? "EctoCabin" : p[0].StartsWith("Manta_Plane") ? "MantaSocket" : "JetSocket", cabin ? Vector3.zero : kit.Offset)
                };
            }
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.name != p[3] || !r.enabled || r.transform.IsChildOf(VRGameplay.Player.transform)) continue;
                var f = r.GetComponent<MeshFilter>();
                if (!f || !f.sharedMesh || (p[4] != "0" && int.Parse(p[4]) != f.sharedMesh.vertexCount)) continue;
                var control = new CockpitControl(root, r, f, p);
                try
                {
                    if (p[6] != "0") control.BindRanges(p);
                    if (control.Style == VRVehicles.Style.Wheel) { control.hub = CockpitModels.Fit(root, true); control.PlaceHub(Quaternion.identity); }
                    VRLog.Info($"Bound {root.name}/{r.name} ({control.Style})");
                    return control;
                }
                catch (Exception e)
                {
                    control.Dispose();
                    VRLog.Warn($"Cannot animate {root.name}/{r.name}: {e.Message}");
                    return null;
                }
            }
            return null;
        }

        // Some prefabs combine controls and bodywork, including non-readable player meshes.
        // Read the steering vertices once, then update only that span on a private mesh copy.
        void BindRanges(string[] p)
        {
            original = filter.sharedMesh;
            const VertexAttribute attr = VertexAttribute.Position;
            if (original.GetVertexAttributeFormat(attr) != VertexAttributeFormat.Float32 ||
                original.GetVertexAttributeDimension(attr) != 3) throw new InvalidOperationException("Unexpected position layout");
            copy = UnityEngine.Object.Instantiate(original);
            if (!HasIndices(copy))
            {
                // Copies of some player meshes come without triangles and are never drawn. Move the original's control
                // instead; Dispose puts it back.
                UnityEngine.Object.Destroy(copy);
                copy = original; inPlace = true;
                VRLog.Info($"{root.name}: the control moves in the original mesh");
            }
            int stream = copy.GetVertexAttributeStream(attr);
            stride = copy.GetVertexBufferStride(stream) / 4;
            offset = copy.GetVertexAttributeOffset(attr) / 4;
            buffer = copy.GetVertexBuffer(stream);
            // The snowmobile rim is stored in two disjoint spans of the body mesh.
            spans = new Span[1 + (p.Length - 14) / 2];
            for (int k = 0; k < spans.Length; k++)
            {
                int index = k == 0 ? 5 : 12 + 2 * k;
                int first = int.Parse(p[index]), end = int.Parse(p[index+1]);
                var source = new float[(end - first) * stride];
                buffer.GetData(source, 0, first * stride, source.Length);
                for (int i = offset; i < source.Length; i += stride)
                    if (!(part.TransformVector(Vertex(source, i) - pivot).sqrMagnitude < .36f))
                        throw new InvalidOperationException("Control vertices outside measured range");
                spans[k] = new Span { Start = first * stride, Source = source, Output = (float[])source.Clone() };
            }
            filter.sharedMesh = copy;
        }

        static bool HasIndices(Mesh mesh)
        {
            try { using var indices = mesh.GetIndexBuffer(); return indices != null && indices.count > 0; }
            catch (ArgumentException) { return false; }
        }

        static Vector3 Vertex(float[] data, int i) => new Vector3(data[i], data[i+1], data[i+2]);
        public Vector3 Handle(int hand)
        {
            Vector3 delta = part.TransformVector(grip - pivot);
            if (buffer != null) delta = root.rotation * last * Quaternion.Inverse(root.rotation) * delta;
            if (hand == 0 && Style != VRVehicles.Style.FlightStick)
            {
                var right = root.rotation * last * Vector3.right;
                delta -= 2 * Vector3.Dot(delta, right) * right;
            }
            return Center + delta;
        }

        void PlaceHub(Quaternion worldTurn)
        {
            if (hub == null) return;
            foreach (var part in hub)
                if (part) part.transform.SetPositionAndRotation(Center, worldTurn * root.rotation * Quaternion.Euler(pitch, 0, 0));
        }

        public void Turn(Quaternion worldTurn)
        {
            PlaceHub(worldTurn);
            var local = Quaternion.Inverse(root.rotation) * worldTurn * root.rotation;
            if (buffer == null)
            {
                var parent = part.parent.rotation;
                part.localRotation = Quaternion.Inverse(parent) * worldTurn * parent * rest;
            }
            else if (Quaternion.Angle(last, local) > .01f)
            {
                var rotation = part.worldToLocalMatrix * Matrix4x4.Rotate(worldTurn) * part.localToWorldMatrix;
                foreach (var span in spans)
                {
                    var output = span.Output;
                    for (int i = offset; i < output.Length; i += stride)
                    {
                        var v = pivot + rotation.MultiplyVector(Vertex(span.Source, i) - pivot);
                        output[i] = v.x; output[i+1] = v.y; output[i+2] = v.z;
                    }
                    buffer.SetData(output, 0, span.Start, output.Length);
                }
            }
            last = local;
        }

        public void Dispose()
        {
            if (hub != null) foreach (var part in hub) if (part) UnityEngine.Object.Destroy(part);
            if (support) UnityEngine.Object.Destroy(support.gameObject);
            if (custom && part) UnityEngine.Object.Destroy(part.gameObject);
            else if (inPlace)
            {
                if (buffer != null && spans != null) foreach (var span in spans) if (span != null) buffer.SetData(span.Source, 0, span.Start, span.Source.Length);
                buffer?.Dispose();
            }
            else if (copy)
            {
                if (filter && filter.sharedMesh == copy) filter.sharedMesh = original;
                buffer?.Dispose();
                UnityEngine.Object.Destroy(copy);
            }
            else if (part) part.localRotation = rest;
        }
    }
}

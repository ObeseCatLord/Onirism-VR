using OnirismVR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace OnirismVR.Game
{
    // Mount the instruments once per seat. Clear the window slots until dismount.
    static class VRDashboard
    {
        static Component _owner;
        sealed class Dial
        {
            public Renderer Surface;
            public RectTransform Panel, Needle, Slider;
            public Image Fill;
            public Text Value, Detail;
            public RawImage[] Digits;
            public string LastValue;
            public void Show(string value)
            {
                if (value == LastValue) return;
                LastValue = value;
                if (Digits == null) { Value.text = value; return; }
                bool numeric = value.Length > 0 && value.Length <= Digits.Length;
                foreach (char c in value) numeric &= (c >= '0' && c <= '9') || c == '°';
                Value.text = numeric ? "" : value;
                int count = numeric ? value.Length : 0;
                float width = Mathf.Min(Panel.sizeDelta.y * .29f, .87f*Panel.sizeDelta.x / Mathf.Max(1, count));
                for (int i = 0; i < Digits.Length; i++)
                {
                    var digit = Digits[i];
                    digit.enabled = i < count;
                    if (!digit.enabled) continue;
                    int index = value[i] == '°' ? 10 : value[i] - '0';
                    digit.uvRect = new Rect(index / 16f, 0, 1f / 16f, 1);
                    digit.rectTransform.sizeDelta = new Vector2(width, width * 1.5f);
                    digit.rectTransform.anchoredPosition = new Vector2((i - (count-1)*.5f)*width, -.01f*Panel.sizeDelta.y);
                }
            }
            public Color Color;
            public bool Speed, Compass, Heading, Weapon, Fascia, Digital;
            public int Gadget = -1;   // index of the extra attack this field shows
        }
        static readonly System.Collections.Generic.List<Dial> Dials = new();
        static readonly System.Collections.Generic.Dictionary<string, Texture2D> Faces = new();
        static Material _clear, _drill;
        static MeshRenderer _housing;
        static readonly System.Collections.Generic.List<(Renderer renderer, Material[] materials)> Windows = new();
        static readonly string[] Instruments = ReadInstruments();

        static string[] ReadInstruments()
        {
            using (var reader = new System.IO.StreamReader(typeof(VRDashboard).Assembly.GetManifestResourceStream("Instruments.csv")))
                return reader.ReadToEnd().Trim().Split('\n');
        }

        static void ClearWindows(Renderer r)
        {
            var slots = r.sharedMaterials;
            Material[] saved = null;
            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i]) continue;
                string n = slots[i].name.ToLowerInvariant();
                if (!r.name.StartsWith("Glass_") && !n.Contains("window") && !n.Contains("glass") &&
                    !n.Contains("pare_brise") && !n.Contains("windshield") && !n.Contains("vitre") && !(r.name == "Flap" && n == "material #53")) continue;
                if (!_clear)
                {
                    var shader = Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
                    if (!shader) return;
                    _clear = new Material(shader) { color = Color.clear };
                }
                saved ??= (Material[])slots.Clone();
                slots[i] = _clear;
            }
            if (saved == null) return;
            Windows.Add((r, saved));
            r.sharedMaterials = slots;
        }

        static Image Bar(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = parent.gameObject.layer;
            var image = go.GetComponent<Image>();
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            image.raycastTarget = false;
            return image;
        }

        static float _next;
        static int _bearing, _hp, _max, _cooldown, _secondary, _speed;

        // Mech FiringManager stores the last shot timestamp. Ordinary turrets count down.
        static int Cooldown(FiringManager gun)
        {
            if (gun == null || !gun.projectileExit) return -1;
            float t = gun.fireRateTimeMult > 0 ? gun.holdDownTimerFireRate / gun.fireRateTimeMult : 0;
            float delay = gun.fireTimer * Mathf.Lerp(gun.fireRateMinMult, gun.fireRateMaxMult, t);
            return Mathf.Max(0, Mathf.CeilToInt((gun.fireCooldown + delay - Time.time) * 10f));
        }

        // The Spycar console: switches and readouts in the order of the car's extra attacks.
        static readonly string[] Gadgets = { "rocket", "laser", "smoke", "emp" };
        static readonly int[] _gadgets = new int[4];

        static bool ReadGadgets(VehicleContainer car)
        {
            var guns = car ? car.mech?.extraAttack : null;
            bool changed = false;
            for (int i = 0; i < _gadgets.Length; i++)
            {
                int cd = guns != null && i < guns.Count ? Cooldown(guns[i]) : -1;
                changed |= cd != _gadgets[i];
                _gadgets[i] = cd;
            }
            return changed;
        }

        // Spycar controls in panel space: the console switches, the gear lever's button, headlights and jump. W is the reach.
        static readonly Vector4[] Pushers = {
            new(-.395f, .5f, .22f, .055f), new(-.335f, .5f, .22f, .055f), new(-.275f, .5f, .22f, .055f), new(-.215f, .5f, .22f, .055f),
            new(-.226f, .4555f, .165f, .045f), new(-.205f, .283f, .066f, .045f), new(-.205f, .275f, .012f, .045f)
        };
        public const int GunButton = 4, LightButton = 5, JumpButton = 6;
        static bool _pushers;
        static System.Collections.Generic.List<GameObject> _trims = new();
        public static int ButtonCount => _pushers && _housing ? Pushers.Length : 0;

        /// <summary>A cockpit button's place in the world and how close a fingertip has to come (metres, unscaled).</summary>
        public static Vector3 Button(int i, out float reach)
        {
            reach = Pushers[i].w;
            return _housing.transform.TransformPoint(Pushers[i]);
        }

        static string Status(int cd) => cd < 0 ? "" : cd == 0 ? "READY" : $"{cd * 0.1f:F1}s";
        public static string Anchor => Dials.Count > 0 && Dials[0].Surface ? Dials[0].Surface.name : "-";

        public static void Update(VRRig rig, VehicleContainer car, VehiclePlaneContainer plane)
        {
            Component owner = car ? (Component)car : plane;
            if (_owner != owner || (!owner && (Dials.Count > 0 || Windows.Count > 0)))
            {
                Release();
                _owner = owner;
                if (owner) Bind(owner.transform);
            }
            if (Dials.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.1f;
            int max = Mathf.CeilToInt(car ? car.healthMax : plane.healthMax);
            int hp = Mathf.Max(0, Mathf.CeilToInt(car ? car.health : plane.health));
            bool armed = car ? car.projectileExit != null : plane.projectileExit != null;
            int cd = armed ? Mathf.Max(0, Mathf.CeilToInt((car ? car.fireCooldown : plane.fireCooldown) * 10f)) : -1;
            int secondary = -1;
            if (VRVehicles.Current == VRVehicles.Mode.Mech)
            {
                cd = Cooldown(car ? car.mech?.primaryAttack : plane.mech?.primaryAttack);
                secondary = Cooldown(car ? car.mech?.secondaryAttack : plane.mech?.secondaryAttack);
                armed = cd >= 0 || secondary >= 0;
            }
            var rb = car ? car.rigidbody : plane.rigidbody;
            int speed = rb ? Mathf.RoundToInt(rb.linearVelocity.magnitude * 3.6f) : 0;
            int bearing = Mathf.RoundToInt(owner.transform.eulerAngles.y) % 360;
            bool changed = _bearing != bearing || _hp != hp || _max != max || _cooldown != cd || _secondary != secondary || _speed != speed;
            changed |= ReadGadgets(car);
            _bearing = bearing; _hp = hp; _max = max; _cooldown = cd; _secondary = secondary; _speed = speed;
            foreach (var dial in Dials)
            {
                if (!dial.Panel || !dial.Surface) continue;
                bool visible = dial.Surface.enabled && (dial.Fascia || dial.Heading || dial.Speed || max > 0 || armed);
                if (dial.Panel.gameObject.activeSelf != visible) dial.Panel.gameObject.SetActive(visible);
                if (!changed || dial.Fascia) continue;
                float ratio = Mathf.Clamp01(dial.Speed ? speed / 160f : max > 0 ? (float)hp / max : 0);
                if (dial.Weapon) ratio = armed ? 1f / (1f + Mathf.Max(0, Mathf.Max(cd, secondary)) * .1f) : 0;
                if (dial.Heading) ratio = bearing / 360f;
                int gadget = dial.Gadget >= 0 ? _gadgets[dial.Gadget] : -1;
                if (dial.Gadget >= 0) ratio = gadget < 0 ? 0 : 1f / (1f + gadget * .1f);
                if (dial.Slider)
                {
                    float t = Mathf.Clamp01(speed / 200f);
                    dial.Slider.anchoredPosition = new Vector2(554*t - 277, 3);
                }
                if (dial.Needle) dial.Needle.localRotation = Quaternion.Euler(0, 0, dial.Compass ? -bearing : 110 - ratio * 220);
                if (dial.Fill)
                {
                    dial.Fill.rectTransform.anchorMax = new Vector2(ratio, 1);
                    dial.Fill.color = !dial.Speed && !dial.Heading && !dial.Weapon && dial.Gadget < 0 && ratio <= .25f ? new Color(.82f,.08f,.035f) : dial.Color;
                }
                dial.Show(dial.Gadget >= 0 ? (gadget == 0 ? "READY" : gadget < 0 ? "—" : $"{gadget*.1f:F1}") : dial.Heading ? $"{bearing:000}°" :
                    dial.Weapon ? (!armed ? "—" : Mathf.Max(cd, secondary) == 0 ? "OK" : $"{Mathf.Max(cd, secondary)*.1f:F1}") :
                    dial.Speed ? speed.ToString() : max <= 0 ? Status(cd) :
                    (dial.Digital || dial.Needle) ? hp.ToString() : $"HP  {hp} / {max}");
                if (dial.Detail) dial.Detail.text = secondary >= 0 ? $"1 {Status(cd)}   2 {Status(secondary)}" :
                    cd >= 0 ? Status(cd) : dial.Surface.name == "EctoCabin" ? "READY" : $"{speed} KM/H";
            }
        }

        static Text Caption(Transform parent, Vector2 center, Vector2 size, int fontSize)
        {
            var go = new GameObject("Value", typeof(RectTransform), typeof(Text));
            go.layer = parent.gameObject.layer;
            var text = go.GetComponent<Text>();
            text.rectTransform.SetParent(parent, false);
            text.rectTransform.sizeDelta = size;
            text.rectTransform.anchoredPosition = center;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontStyle = FontStyle.Bold;
            text.resizeTextForBestFit = true;
            text.resizeTextMaxSize = text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            return text;
        }

        internal static Texture2D Texture(string key, bool linear = false)
        {
            if (Faces.TryGetValue(key, out var texture) && texture) return texture;
            using var stream = typeof(VRDashboard).Assembly.GetManifestResourceStream(key);
            if (stream == null) return null;
            using var reader = new System.IO.BinaryReader(stream);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { wrapMode = TextureWrapMode.Clamp };
            // The game's ImageConversion module targets netstandard 2.1. Resolve only the byte[] overload.
            var load = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule")?
                .GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });
            if (load == null || !(bool)load.Invoke(null, new object[] { texture, reader.ReadBytes((int)stream.Length), true }))
            {
                Object.Destroy(texture);
                return null;
            }
            Faces[key] = texture;
            return texture;
        }

        // A shallow cup bridges curved panels to each flat dial. Its back extends into the dashboard.
        static readonly System.Collections.Generic.Dictionary<string, Mesh> Cases = new();
        static void FitCase(RectTransform panel, float depth, string outline = "")
        {
            // One shared UV-mapped housing per profile. Positive local Z goes into the dashboard.
            bool digital = outline.Length != 0;
            Cases.TryGetValue(outline, out var mesh);
            if (!mesh)
            {
                string[] points = outline.Split(' ');
                int steps = digital ? points.Length : 32;
                var vertices = new Vector3[(steps+1)*2];
                var uv = new Vector2[vertices.Length];
                var indices = new int[steps*6];
                for (int i = 0; i <= steps; i++)
                {
                    int j = 2*i;
                    if (digital)
                    {
                        var point = points[(steps-i)%steps].Split(':');
                        vertices[j] = new Vector3(int.Parse(point[0])/640f-.5f, .5f-int.Parse(point[1])/panel.sizeDelta.y, 0);
                        vertices[j+1] = vertices[j] + Vector3.forward;
                    }
                    else
                    {
                        float angle = i * Mathf.PI * 2 / steps;
                        var edge = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                        vertices[j] = edge * .493f;
                        vertices[j+1] = edge * .46f + Vector3.forward;
                    }
                    float u = .06f + .88f * i / steps;
                    uv[j] = CockpitModels.UV("201f25", new Vector2(u,.1f));
                    uv[j+1] = CockpitModels.UV("201f25", new Vector2(u,.9f));
                    if (i == steps) break;
                    int k = 6*i;
                    indices[k] = j; indices[k+1] = j+2; indices[k+2] = j+1;
                    indices[k+3] = j+2; indices[k+4] = j+3; indices[k+5] = j+1;
                }
                mesh = new Mesh { name = "Instrument case", vertices = vertices, uv = uv, triangles = indices };
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.UploadMeshData(true);
                Cases[outline] = mesh;
            }
            var body = new GameObject("Bezel", typeof(MeshFilter), typeof(MeshRenderer));
            body.layer = panel.gameObject.layer;
            body.transform.SetParent(panel, false);
            body.transform.localScale = new Vector3(640, panel.sizeDelta.y, 640 * depth);
            body.GetComponent<MeshFilter>().sharedMesh = mesh;
            body.GetComponent<MeshRenderer>().sharedMaterial = CockpitModels.Finish();
        }

        // All telemetry belongs to one canvas. Field coordinates are authored in
        // pixels from the top-left of the glass, shared with the audit renderer.
        static void AddReadout(RectTransform glass, Renderer surface, string field, Color ink, Color accent)
        {
            var spec = field.Split(':');
            int x = int.Parse(spec[1]), y = int.Parse(spec[2]), w = int.Parse(spec[3]), h = int.Parse(spec[4]);
            var go = new GameObject(spec[0], typeof(RectTransform));
            go.layer = glass.gameObject.layer;
            var panel = (RectTransform)go.transform;
            panel.SetParent(glass, false);
            panel.sizeDelta = new Vector2(w,h);
            panel.anchoredPosition = new Vector2(x+w*.5f-320, glass.sizeDelta.y*.5f-y-h*.5f);
            var dial = new Dial {
                Surface = surface, Panel = panel, Digital = true, Speed = spec[0] == "speed",
                Heading = spec[0] == "heading", Weapon = spec[0] == "weapon", Gadget = System.Array.IndexOf(Gadgets, spec[0]),
                Color = spec[0] == "speed" ? ink : accent
            };
            var strip = Bar(panel, "Level", new Vector2(.1f,.134f), new Vector2(.9f,.22f));
            strip.color = new Color(.098f,.157f,.188f);
            dial.Fill = Bar(strip.transform, "Telemetry", Vector2.zero, Vector2.one);
            dial.Value = Caption(panel, new Vector2(0,-.01f*h), new Vector2(.9f*w,.46f*h), (int)(h*.42f));
            dial.Value.color = ink;
            var glyphs = Texture("Dials.digits.png");
            if (glyphs && !dial.Weapon && dial.Gadget < 0)
            {
                dial.Digits = new RawImage[4];
                for (int i = 0; i < dial.Digits.Length; i++)
                {
                    var cell = new GameObject("Digit", typeof(RectTransform), typeof(RawImage));
                    cell.layer = panel.gameObject.layer;
                    cell.transform.SetParent(panel, false);
                    var glyph = dial.Digits[i] = cell.GetComponent<RawImage>();
                    glyph.texture = glyphs;
                    glyph.color = ink;
                    glyph.raycastTarget = false;
                    glyph.enabled = false;
                }
            }
            Dials.Add(dial);
        }

        static void Mount(Transform root, Renderer r, string[] map)
        {
            float Read(int i) => float.Parse(map[i], System.Globalization.CultureInfo.InvariantCulture);
            bool fascia = map[14] == "fascia";
            bool digital = map.Length > 16 && map[16] == "digital";
            bool round = !digital && !fascia && map[14] != "panel";
            var texture = Texture("Dials." + map[10] + "-" + map[14] + ".png");
            if (!texture) return;
            var go = new GameObject("OnirismVR_" + map[14], typeof(RectTransform), typeof(Canvas), typeof(RawImage));
            go.layer = VRManager.VRLayer;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var bg = go.GetComponent<RawImage>();
            bg.raycastTarget = false; bg.texture = texture;
            var panel = bg.rectTransform;
            panel.sizeDelta = new Vector2(640, texture.height);
            panel.localScale = Vector3.one * (Read(3) / 640);
            var normal = root.TransformDirection(new Vector3(Read(7),Read(8),Read(9)));
            var up = Vector3.ProjectOnPlane(root.up, normal);
            if (up.sqrMagnitude < .01f) up = root.forward;
            panel.SetPositionAndRotation(r.transform.TransformPoint(new Vector3(Read(4),Read(5),Read(6))) - normal * Read(15),
                Quaternion.LookRotation(normal, up) * Quaternion.Euler(0, 0, map.Length > 17 ? Read(17) : 0));
            panel.SetParent(r.transform, true);
            ColorUtility.TryParseHtmlString("#" + map[12], out var color);
            var dial = new Dial {
                Surface = r, Panel = panel, Speed = map[14] == "speed", Color = color,
                Compass = map[14] == "heading" || map[10] == "brass", Heading = map[14] == "heading",
                Weapon = map[14] == "weapon", Fascia = fascia, Digital = digital
            };
            if (fascia) { Dials.Add(dial); return; }
            if (digital)
            {
                dial.Fascia = true;
                Dials.Add(dial);
                FitCase(panel, 2.5f * Read(15) / Read(3), map[19]);
                ColorUtility.TryParseHtmlString("#" + map[11], out var ink);
                foreach (var field in map[20].Split(' ')) AddReadout(panel, r, field, ink, color);
                return;
            }
            if (map[14] == "cadillac")
            {
                dial.Speed = true;
                var pointer = Bar(panel, "Speed pointer", Vector2.one*.5f, Vector2.one*.5f);
                pointer.color = new Color(1,.34f,.2f);
                dial.Slider = pointer.rectTransform;
                dial.Slider.sizeDelta = new Vector2(6,64);
                dial.Value = Caption(panel, new Vector2(0,-49), new Vector2(94,36), 28);
                dial.Value.color = new Color(1,.94f,.81f);
                Dials.Add(dial);
                return;
            }
            if (round)
            {
                if (Read(15) >= .002f) FitCase(panel, 2 * Read(15) / Read(3));
                var needle = Bar(panel, "Needle", new Vector2(.492f,.5f), new Vector2(.508f,.86f));
                needle.rectTransform.pivot = new Vector2(.5f,0);
                needle.rectTransform.offsetMin = needle.rectTransform.offsetMax = Vector2.zero;
                needle.color = new Color(1,.35f,.13f);
                dial.Needle = needle.rectTransform;
            }
            var track = Bar(panel, "Scale", round ? new Vector2(.29f,.21f) : new Vector2(.135f,.41f),
                round ? new Vector2(.71f,.39f) : new Vector2(.865f,.80f));
            track.color = new Color(.085f,.077f,.075f);
            if (!dial.Speed && !dial.Weapon && !dial.Heading) dial.Fill = Bar(track.transform, "HP", Vector2.zero, Vector2.one);
            dial.Value = Caption(track.transform, Vector2.zero, round ? new Vector2(255,112) : new Vector2(456,86), round ? 95 : 76);
            if (!round) dial.Detail = Caption(panel, new Vector2(119,-58), new Vector2(222,51), 40);
            Dials.Add(dial);
            VRLog.Info($"Instruments on {root.name}/{r.name} ({map[10]} {map[14]})");
        }

        static void Bind(Transform root)
        {
            string id = CockpitControl.Id(root.name);
            var kit = CockpitModels.Find(root);
            if (kit?.Style == "Binnacle" || kit?.Style == "SledPanel" || kit?.Style == "ReactorPanel" || kit?.Style == "ReaperPanel" || kit?.Style == "SpyPanel")
                _housing = kit.Install(root, kit.Style, kit.Offset);
            _pushers = kit?.Style == "SpyPanel";
            _trims = CockpitModels.Fit(root, false);
            VRFeet.Bind(root);
            var renderers = root.GetComponentsInChildren<Renderer>();
            foreach (var r in renderers)
                if (r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer) && !VRVehicles.IsOccupant(r.transform))
                    ClearWindows(r);
            foreach (var row in Instruments)
            {
                if (!row.StartsWith(id + ",", System.StringComparison.OrdinalIgnoreCase)) continue;
                var map = row.Trim().Split(',');
                foreach (var r in renderers)
                {
                    if (r.name != map[1] || !r.enabled || r.transform.IsChildOf(VRGameplay.Player.transform)) continue;
                    var mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                    if (!mesh || mesh.vertexCount != int.Parse(map[2])) continue;
                    if (id == "Mobile_Drill" && !_drill && r.sharedMaterial)
                    {
                        var face = Texture("Dials.drill.png");
                        if (face)
                        {
                            Windows.Add((r, r.sharedMaterials));
                            _drill = new Material(r.sharedMaterial) {
                                mainTexture = face, mainTextureScale = Vector2.one, mainTextureOffset = Vector2.zero
                            };
                            r.sharedMaterial = _drill;
                        }
                    }
                    Mount(root, r, map);
                    break;
                }
            }
            _hp = -1; _next = 0;
            for (int i = 0; i < _gadgets.Length; i++) _gadgets[i] = -2;
        }

        public static void Release()
        {
            foreach (var window in Windows)
                if (window.renderer) window.renderer.sharedMaterials = window.materials;
            Windows.Clear();
            if (_drill) Object.Destroy(_drill);
            if (_housing) Object.Destroy(_housing.gameObject);
            VRFeet.Release();
            foreach (var part in _trims) if (part) Object.Destroy(part);
            _trims.Clear();
            _drill = null;
            _housing = null;
            if (_clear) Object.Destroy(_clear);
            _clear = null;
            foreach (var dial in Dials) if (dial.Panel && (!dial.Digital || dial.Fascia)) Object.Destroy(dial.Panel.gameObject);
            Dials.Clear();
            _owner = null;
        }
    }
}

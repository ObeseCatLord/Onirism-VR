using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Pool;

namespace OnirismVR.VR
{
    /// <summary>
    /// World-space VR UI (crosshair, wrist HUD, weapon selector...) draws in the transparent queue like water, glass and
    /// particles, and UI doesn't write depth: anything transparent drawn after it (a water surface you stand in, a
    /// waterfall) painted over it. VR UI graphics get copies of their materials in the overlay queue so they always draw
    /// after the scene (still depth-tested against opaque geometry). Originals are kept for lifted game UI.
    /// </summary>
    public static class VRUiQueue
    {
        const int Queue = 4000;
        static readonly Dictionary<(Material, bool), Material> _copies = new Dictionary<(Material, bool), Material>();
        static readonly Dictionary<Graphic, Material> _original = new Dictionary<Graphic, Material>();

        static readonly List<(Material, bool)> _deadCopies = new List<(Material, bool)>();
        static readonly List<Graphic> _deadGraphics = new List<Graphic>();
        /// <summary>Copies of materials that no longer exist (scene changes), and graphics that are gone, are dropped.</summary>
        static void Purge()
        {
            _deadCopies.Clear();
            foreach (var kv in _copies) if (kv.Key.Item1 == null) { _deadCopies.Add(kv.Key); if (kv.Value != null) Object.Destroy(kv.Value); }
            foreach (var k in _deadCopies) _copies.Remove(k);
            _deadGraphics.Clear();
            foreach (var kv in _original) if (kv.Key == null) _deadGraphics.Add(kv.Key);
            foreach (var g in _deadGraphics) _original.Remove(g);
        }

        /// <param name="onTop">also skip the depth test (wrist panels, hand-held selector: never hidden by your own sleeves/hands)</param>
        public static Material Overlay(Material m, bool onTop = false)
        {
            if (m == null) m = Graphic.defaultGraphicMaterial;
            if (m.renderQueue >= Queue) return m;
            if (!_copies.TryGetValue((m, onTop), out var c) || c == null)
            {
                if (_copies.Count >= 64) Purge();
                c = new Material(m) { name = m.name + " (VR overlay)", renderQueue = Queue };
                if (onTop && c.HasProperty("unity_GUIZTestMode")) c.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
                _copies[(m, onTop)] = c;
            }
            return c;
        }

        /// <summary>Moves every graphic under <paramref name="root"/> (also ones added later: call again) to the overlay queue.</summary>
        public static void Apply(GameObject root, bool onTop = false)
        {
            if (root == null) return;
            using var buffer = ListPool<Graphic>.Get(out var graphics);
            root.GetComponentsInChildren(true, graphics);
            foreach (var g in graphics)
            {
                if (g == null) continue;
                var cur = g.material;
                if (cur != null && cur.renderQueue >= Queue) continue;
                if (!_original.ContainsKey(g)) _original[g] = g.material == g.defaultMaterial ? null : g.material;
                g.material = Overlay(cur, onTop);
            }
        }

        /// <summary>Gives lifted game UI its own materials back.</summary>
        public static void Restore(GameObject root)
        {
            if (root == null) return;
            using var buffer = ListPool<Graphic>.Get(out var graphics);
            root.GetComponentsInChildren(true, graphics);
            foreach (var g in graphics)
                if (g != null && _original.TryGetValue(g, out var m)) { g.material = m; _original.Remove(g); }
        }
    }
}

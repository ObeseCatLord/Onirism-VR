using System.Collections.Generic;
using UnityEngine;

namespace OnirismVR.XR
{
    /// <summary>
    /// Developer aid: scripted controller/head input layered over real tracking, so features that need
    /// hands and buttons (wheel, melee, steering, menus, IK) can be exercised against a simulated runtime.
    /// Hand poses are given relative to the head (position and yaw), in real-world meters/degrees.
    /// </summary>
    public static class VRDebugInput
    {
        class HandOverride
        {
            public bool Pose; public Vector3 Offset; public Vector3 Euler;
            public readonly Dictionary<string, float> Buttons = new Dictionary<string, float>();
            public readonly Dictionary<string, float> TapUntil = new Dictionary<string, float>();
            public Vector2? Stick;
            // swing animation
            public float SwingStart = -1, SwingDuration;
            public Vector3 SwingFrom, SwingTo;
        }

        static readonly HandOverride[] _hands = { new HandOverride(), new HandOverride() };
        static float? _headHeight, _headYaw, _headPitch;
        public static bool Any;
        public static bool HeadOverridden => _headHeight.HasValue || _headYaw.HasValue || _headPitch.HasValue;

        public static int HandIndex(string s) => s.ToUpperInvariant().StartsWith("L") ? 0 : 1;

        public static void SetHand(int h, Vector3 offset, Vector3 euler) { _lookAt[h] = null; _hands[h].Pose = true; _hands[h].Offset = offset; _hands[h].Euler = euler; Any = true; }
        static readonly Vector3?[] _lookAt = new Vector3?[2];
        /// <summary>Hand at a head-relative offset, aimed at a tracking-space point (e.g. a spot on the UI panel).</summary>
        public static void SetHandLookAt(int h, Vector3 offset, Vector3 targetTracking) { SetHand(h, offset, Vector3.zero); _lookAt[h] = targetTracking; }
        public static void FreeHand(int h) { _hands[h] = new HandOverride(); Refresh(); }
        public static void SetButton(int h, string name, float v) { _hands[h].Buttons[name.ToLowerInvariant()] = v; Any = true; }
        public static void Tap(int h, string name, float seconds = 0.15f) { _hands[h].TapUntil[name.ToLowerInvariant()] = Time.realtimeSinceStartup + seconds; Any = true; }
        public static void SetStick(int h, Vector2 v) { _hands[h].Stick = v; Any = true; }
        public static int HeadSetFrame = -10;
        /// <summary>Simulated runtime origin move: added to the head and controller heights (dev "floorjump").</summary>
        public static float FloorJump;
        public static void SetHead(float? height, float? yaw, float? pitch) { HeadSetFrame = Time.frameCount; _headHeight = height; _headYaw = yaw; _headPitch = pitch; Refresh(); Any |= height.HasValue || yaw.HasValue || pitch.HasValue; }

        /// <summary>Animate the hand from one head-relative offset to another (fast swing).</summary>
        public static void Swing(int h, Vector3 from, Vector3 to, float seconds)
        {
            var o = _hands[h]; o.Pose = true; o.SwingFrom = from; o.SwingTo = to; o.SwingDuration = seconds; o.SwingStart = Time.realtimeSinceStartup; Any = true;
        }

        public static void Clear() { _hands[0] = new HandOverride(); _hands[1] = new HandOverride(); _headHeight = _headYaw = _headPitch = null; Any = false; }

        static void Refresh() => Any = _hands[0].Pose || _hands[1].Pose || _hands[0].Buttons.Count > 0 || _hands[1].Buttons.Count > 0
                                       || _hands[0].Stick.HasValue || _hands[1].Stick.HasValue || _headHeight.HasValue || _headYaw.HasValue;

        /// <summary>Applied right after the runtime's input sync + tracking (main thread).</summary>
        public static void Apply(XrRuntime xr)
        {
            if (xr.Input == null) return;
            if (FloorJump != 0f)
            {
                var hp0 = xr.Head.position; hp0.y += FloorJump; xr.Head = new Pose(hp0, xr.Head.rotation);
                foreach (var hs in xr.Input.Hands) { hs.GripPosition.y += FloorJump; hs.AimPosition.y += FloorJump; }
            }
            if (!Any) return;
            float now = Time.realtimeSinceStartup;

            if (_headHeight.HasValue || _headYaw.HasValue || _headPitch.HasValue)
            {
                var hp = xr.Head.position;
                if (_headHeight.HasValue) hp.y = _headHeight.Value;
                var e = xr.Head.rotation.eulerAngles;
                var rot = Quaternion.Euler(_headPitch ?? e.x, _headYaw ?? e.y, 0);
                xr.Head = new Pose(hp, rot); xr.HeadValid = true;
            }
            var head = xr.Head;
            var headYaw = Quaternion.Euler(0, head.rotation.eulerAngles.y, 0);

            for (int i = 0; i < 2; i++)
            {
                var o = _hands[i]; var h = xr.Input.Hands[i];
                if (o.Pose)
                {
                    Vector3 off = o.Offset;
                    h.Velocity = Vector3.zero;
                    if (o.SwingStart >= 0)
                    {
                        h.Velocity = headYaw * ((o.SwingTo - o.SwingFrom) / Mathf.Max(o.SwingDuration, 1e-3f));
                        float t = (now - o.SwingStart) / Mathf.Max(o.SwingDuration, 1e-3f);
                        off = Vector3.Lerp(o.SwingFrom, o.SwingTo, Mathf.Clamp01(t));
                        if (t >= 1f) { o.Offset = o.SwingTo; o.SwingStart = -1; }
                    }
                    var rot = headYaw * Quaternion.Euler(o.Euler);
                    h.GripPosition = head.position + headYaw * off;
                    if (_lookAt[i].HasValue) rot = Quaternion.LookRotation(_lookAt[i].Value - (h.GripPosition + rot * new Vector3(0, 0.01f, 0.05f)), Vector3.up);
                    h.GripRotation = rot;
                    // OpenXR aim pose sits slightly ahead of grip, pitched down ~ (approximation of common controllers)
                    h.AimPosition = h.GripPosition + rot * new Vector3(0, 0.01f, 0.05f);
                    h.AimRotation = rot;
                    h.PoseValid = true;
                }
                foreach (var kv in o.Buttons) SetValue(h, kv.Key, kv.Value);
                foreach (var kv in o.TapUntil) if (now < kv.Value) SetValue(h, kv.Key, 1f);
                if (o.Stick.HasValue) h.Stick = o.Stick.Value;
            }
        }

        static void SetValue(XrHandState h, string name, float v)
        {
            bool b = v > 0.5f;
            switch (name)
            {
                case "trigger": h.Trigger = v; h.TriggerTouch = v > 0.05f; break;
                case "grip": h.Grip = v; break;
                case "primary": case "a": case "x": h.Primary = b; break;
                case "secondary": case "b": case "y": h.Secondary = b; break;
                case "menu": h.Menu = b; break;
                case "stickclick": h.StickClick = b; break;
            }
        }
    }
}

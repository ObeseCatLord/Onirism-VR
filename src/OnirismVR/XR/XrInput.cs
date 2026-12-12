using System;
using System.Collections.Generic;
using UnityEngine;

namespace OnirismVR.XR
{
    /// <summary>Per-hand controller state, already converted to Unity conventions (tracking space).</summary>
    public class XrHandState
    {
        public bool PoseValid;
        public Vector3 GripPosition; public Quaternion GripRotation = Quaternion.identity;
        public Vector3 AimPosition; public Quaternion AimRotation = Quaternion.identity;
        public Vector3 Velocity, AngularVelocity;
        public float Trigger, Grip;
        public Vector2 Stick;
        public bool StickClick, Primary, Secondary, Menu, TriggerTouch, ThumbTouch;
        // previous frame, for edge detection
        public float PrevTrigger, PrevGrip;
        public bool PrevStickClick, PrevPrimary, PrevSecondary, PrevMenu;

        public bool TriggerDown => Trigger > 0.7f && PrevTrigger <= 0.7f;
        public bool TriggerUp => Trigger < 0.5f && PrevTrigger >= 0.5f;
        public bool TriggerHeld => Trigger > 0.6f;
        public bool GripDown => Grip > 0.7f && PrevGrip <= 0.7f;
        public bool GripUp => Grip < 0.4f && PrevGrip >= 0.4f;
        public bool GripHeld => Grip > 0.55f;
        public bool PrimaryDown => Primary && !PrevPrimary;
        public bool SecondaryDown => Secondary && !PrevSecondary;
        public bool StickClickDown => StickClick && !PrevStickClick;
        public bool MenuDown => Menu && !PrevMenu;

        internal void Roll()
        {
            PrevTrigger = Trigger; PrevGrip = Grip; PrevStickClick = StickClick;
            PrevPrimary = Primary; PrevSecondary = Secondary; PrevMenu = Menu;
        }
    }

    public unsafe class XrInput
    {
        readonly ulong _instance;
        ulong _actionSet;
        ulong _gripPose, _aimPose, _trigger, _triggerTouch, _squeeze, _stick, _stickClick, _primary, _secondary, _menu, _haptic, _pad, _padClick, _thumbTouch;
        readonly ulong[] _hands = new ulong[2];
        public ulong[] GripSpaces = new ulong[2];
        public ulong[] AimSpaces = new ulong[2];
        public readonly XrHandState[] Hands = { new XrHandState(), new XrHandState() };
        public string[] InteractionProfile = { "", "" };

        readonly bool _hpProfile;
        readonly bool _eyeGaze;
        ulong _gazePose;
        public ulong GazeSpace;
        public bool GazeActive;

        public XrInput(ulong instance, bool hpProfile, bool eyeGaze = false)
        {
            _instance = instance;
            _hpProfile = hpProfile;
            _eyeGaze = eyeGaze;
            _hands[0] = XrNative.StringToPath(instance, "/user/hand/left");
            _hands[1] = XrNative.StringToPath(instance, "/user/hand/right");

            var setInfo = new XrActionSetCreateInfo { type = XrStructureType.ActionSetCreateInfo, priority = 0 };
            XrNative.WriteString(setInfo.actionSetName, 64, "gameplay");
            XrNative.WriteString(setInfo.localizedActionSetName, 128, "Gameplay");
            ulong set;
            XrNative.Check(XrNative.xrCreateActionSet(instance, &setInfo, &set), "xrCreateActionSet");
            _actionSet = set;

            _gripPose = Create("grip_pose", "Grip Pose", XrActionType.PoseInput);
            _aimPose = Create("aim_pose", "Aim Pose", XrActionType.PoseInput);
            _trigger = Create("trigger", "Trigger", XrActionType.FloatInput);
            _triggerTouch = Create("trigger_touch", "Trigger Touch", XrActionType.BooleanInput);
            _squeeze = Create("grip", "Grip", XrActionType.FloatInput);
            _stick = Create("thumbstick", "Thumbstick", XrActionType.Vector2fInput);
            _stickClick = Create("thumbstick_click", "Thumbstick Click", XrActionType.BooleanInput);
            _primary = Create("primary", "Primary Button (A/X)", XrActionType.BooleanInput);
            _secondary = Create("secondary", "Secondary Button (B/Y)", XrActionType.BooleanInput);
            _menu = Create("menu", "Menu", XrActionType.BooleanInput);
            _haptic = Create("haptic", "Haptics", XrActionType.VibrationOutput);
            _pad = Create("trackpad", "Trackpad (wands)", XrActionType.Vector2fInput);
            _padClick = Create("trackpad_click", "Trackpad click (wands)", XrActionType.BooleanInput);
            _thumbTouch = Create("thumb_touch", "Thumb resting on a button/stick (finger pose)", XrActionType.BooleanInput);

            if (_eyeGaze)
            {
                // eye gaze has no hand subaction paths
                var info = new XrActionCreateInfo { type = XrStructureType.ActionCreateInfo, actionType = XrActionType.PoseInput, countSubactionPaths = 0 };
                XrNative.WriteString(info.actionName, 64, "eye_gaze");
                XrNative.WriteString(info.localizedActionName, 128, "Eye Gaze");
                ulong a;
                if (XrNative.xrCreateAction(_actionSet, &info, &a) >= 0) _gazePose = a;
            }
            SuggestBindings();
        }

        ulong Create(string name, string localized, XrActionType type)
        {
            var info = new XrActionCreateInfo { type = XrStructureType.ActionCreateInfo, actionType = type, countSubactionPaths = 2 };
            XrNative.WriteString(info.actionName, 64, name);
            XrNative.WriteString(info.localizedActionName, 128, localized);
            ulong action;
            fixed (ulong* paths = _hands)
            {
                info.subactionPaths = paths;
                XrNative.Check(XrNative.xrCreateAction(_actionSet, &info, &action), "xrCreateAction " + name);
            }
            return action;
        }

        void SuggestBindings()
        {
            SuggestGaze();
            const string L = "/user/hand/left", R = "/user/hand/right";
            var both = new[] { L, R };

            // Valve Index
            Suggest("/interaction_profiles/valve/index_controller", b =>
            {
                foreach (var h in both)
                {
                    b(_gripPose, h + "/input/grip/pose"); b(_aimPose, h + "/input/aim/pose");
                    b(_trigger, h + "/input/trigger/value"); b(_triggerTouch, h + "/input/trigger/touch");
                    b(_squeeze, h + "/input/squeeze/value");
                    b(_stick, h + "/input/thumbstick"); b(_stickClick, h + "/input/thumbstick/click");
                    b(_primary, h + "/input/a/click"); b(_secondary, h + "/input/b/click");
                    b(_haptic, h + "/output/haptic");
                    b(_thumbTouch, h + "/input/thumbstick/touch"); b(_thumbTouch, h + "/input/a/touch"); b(_thumbTouch, h + "/input/b/touch"); b(_thumbTouch, h + "/input/trackpad/touch");
                }
                // Index has no menu button available to apps: a hard press on a trackpad acts as one (left: pause,
                // right: map)
                b(_menu, L + "/input/trackpad/force"); b(_menu, R + "/input/trackpad/force");
            });

            // Oculus Touch (also what most Quest/Pico/WiVRn streamers present)
            Suggest("/interaction_profiles/oculus/touch_controller", b =>
            {
                foreach (var h in both)
                {
                    b(_gripPose, h + "/input/grip/pose"); b(_aimPose, h + "/input/aim/pose");
                    b(_trigger, h + "/input/trigger/value"); b(_triggerTouch, h + "/input/trigger/touch");
                    b(_squeeze, h + "/input/squeeze/value");
                    b(_stick, h + "/input/thumbstick"); b(_stickClick, h + "/input/thumbstick/click");
                    b(_haptic, h + "/output/haptic");
                }
                b(_primary, L + "/input/x/click"); b(_secondary, L + "/input/y/click");
                b(_primary, R + "/input/a/click"); b(_secondary, R + "/input/b/click");
                b(_menu, L + "/input/menu/click");
                foreach (var h in both) { b(_thumbTouch, h + "/input/thumbstick/touch"); b(_thumbTouch, h + "/input/thumbrest/touch"); }
                b(_thumbTouch, L + "/input/x/touch"); b(_thumbTouch, L + "/input/y/touch"); b(_thumbTouch, R + "/input/a/touch"); b(_thumbTouch, R + "/input/b/touch");
            });

            // HP Reverb G2 / WMR-style with buttons
            // HP Reverb G2 profile only exists with XR_EXT_hp_mixed_reality_controller (otherwise it falls back to WMR below).
            if (_hpProfile) Suggest("/interaction_profiles/hp/mixed_reality_controller", b =>
            {
                foreach (var h in both)
                {
                    b(_gripPose, h + "/input/grip/pose"); b(_aimPose, h + "/input/aim/pose");
                    b(_trigger, h + "/input/trigger/value"); b(_squeeze, h + "/input/squeeze/value");
                    b(_stick, h + "/input/thumbstick"); b(_stickClick, h + "/input/thumbstick/click");
                    b(_menu, h + "/input/menu/click");
                    b(_haptic, h + "/output/haptic");
                }
                b(_primary, L + "/input/x/click"); b(_secondary, L + "/input/y/click");
                b(_primary, R + "/input/a/click"); b(_secondary, R + "/input/b/click");
            });

            // Classic WMR
            Suggest("/interaction_profiles/microsoft/motion_controller", b =>
            {
                foreach (var h in both)
                {
                    b(_gripPose, h + "/input/grip/pose"); b(_aimPose, h + "/input/aim/pose");
                    b(_trigger, h + "/input/trigger/value"); b(_squeeze, h + "/input/squeeze/click");
                    b(_stick, h + "/input/thumbstick"); b(_stickClick, h + "/input/thumbstick/click");
                    // no face buttons: trackpad click lower half = primary, upper half = secondary (see Sync)
                    b(_pad, h + "/input/trackpad"); b(_padClick, h + "/input/trackpad/click"); b(_menu, h + "/input/menu/click");
                    b(_haptic, h + "/output/haptic");
                }
            });

            // HTC Vive wands
            Suggest("/interaction_profiles/htc/vive_controller", b =>
            {
                foreach (var h in both)
                {
                    b(_gripPose, h + "/input/grip/pose"); b(_aimPose, h + "/input/aim/pose");
                    b(_trigger, h + "/input/trigger/value"); b(_squeeze, h + "/input/squeeze/click");
                    b(_stick, h + "/input/trackpad"); b(_pad, h + "/input/trackpad"); b(_padClick, h + "/input/trackpad/click");
                    b(_menu, h + "/input/menu/click");
                    b(_haptic, h + "/output/haptic");
                }
            });

            // Fallback
            Suggest("/interaction_profiles/khr/simple_controller", b =>
            {
                foreach (var h in both)
                {
                    b(_gripPose, h + "/input/grip/pose"); b(_aimPose, h + "/input/aim/pose");
                    b(_trigger, h + "/input/select/click"); b(_menu, h + "/input/menu/click");
                    b(_haptic, h + "/output/haptic");
                }
            });
        }

        void SuggestGaze()
        {
            if (_gazePose == 0) return;
            Suggest("/interaction_profiles/ext/eye_gaze_interaction", b => b(_gazePose, "/user/eyes_ext/input/gaze_ext/pose"));
        }

        void Suggest(string profile, Action<Action<ulong, string>> build)
        {
            var list = new List<XrActionSuggestedBinding>();
            build((action, path) => list.Add(new XrActionSuggestedBinding { action = action, binding = XrNative.StringToPath(_instance, path) }));
            var arr = list.ToArray();
            fixed (XrActionSuggestedBinding* p = arr)
            {
                var info = new XrInteractionProfileSuggestedBinding
                {
                    type = XrStructureType.InteractionProfileSuggestedBinding,
                    interactionProfile = XrNative.StringToPath(_instance, profile),
                    countSuggestedBindings = (uint)arr.Length,
                    suggestedBindings = p,
                };
                var r = XrNative.xrSuggestInteractionProfileBindings(_instance, &info);
                if (r < 0) VRLog.Warn($"Binding suggestion for {profile} rejected: {r}");
            }
        }

        public void AttachToSession(ulong session)
        {
            ulong set = _actionSet;
            var attach = new XrSessionActionSetsAttachInfo { type = XrStructureType.SessionActionSetsAttachInfo, countActionSets = 1, actionSets = &set };
            XrNative.Check(XrNative.xrAttachSessionActionSets(session, &attach), "xrAttachSessionActionSets");
            for (int i = 0; i < 2; i++)
            {
                var info = new XrActionSpaceCreateInfo { type = XrStructureType.ActionSpaceCreateInfo, action = _gripPose, subactionPath = _hands[i], poseInActionSpace = XrPosef.Identity };
                ulong s; XrNative.Check(XrNative.xrCreateActionSpace(session, &info, &s), "xrCreateActionSpace grip"); GripSpaces[i] = s;
                info.action = _aimPose;
                XrNative.Check(XrNative.xrCreateActionSpace(session, &info, &s), "xrCreateActionSpace aim"); AimSpaces[i] = s;
            }
            if (_gazePose != 0)
            {
                var gi = new XrActionSpaceCreateInfo { type = XrStructureType.ActionSpaceCreateInfo, action = _gazePose, subactionPath = 0, poseInActionSpace = XrPosef.Identity };
                ulong gs; if (XrNative.xrCreateActionSpace(session, &gi, &gs) >= 0) GazeSpace = gs;
            }
        }

        // Latch the Vive click region until release so the thumb can slide to sprint.
        readonly int[] _viveClick = new int[2];

        void ClearActions()
        {
            GazeActive = false;
            _viveClick[0] = _viveClick[1] = 0;
            foreach (var h in Hands)
            {
                h.Trigger = h.Grip = 0;
                h.Stick = Vector2.zero;
                h.StickClick = h.Primary = h.Secondary = h.Menu = h.TriggerTouch = h.ThumbTouch = false;
            }
        }

        /// <summary>Main thread: sync actions and read button/axis state. Poses are located separately.</summary>
        public void Sync(ulong session, bool focused)
        {
            for (int i = 0; i < 2; i++) Hands[i].Roll();
            if (!focused) { ClearActions(); return; }
            var active = new XrActiveActionSet { actionSet = _actionSet, subactionPath = 0 };
            var sync = new XrActionsSyncInfo { type = XrStructureType.ActionsSyncInfo, countActiveActionSets = 1, activeActionSets = &active };
            var r = XrNative.xrSyncActions(session, &sync);
            if (r != 0) { ClearActions(); return; }
            if (_gazePose != 0)
            {
                var ggi = new XrActionStateGetInfo { type = XrStructureType.ActionStateGetInfo, action = _gazePose, subactionPath = 0 };
                var gst = new XrActionStatePose { type = XrStructureType.ActionStatePose };
                GazeActive = XrNative.xrGetActionStatePose(session, &ggi, &gst) >= 0 && gst.isActive != 0;
            }
            for (int i = 0; i < 2; i++)
            {
                var h = Hands[i]; ulong sub = _hands[i];
                h.Trigger = GetFloat(session, _trigger, sub);
                h.Grip = GetFloat(session, _squeeze, sub);
                h.Stick = GetVec2(session, _stick, sub);
                h.StickClick = GetBool(session, _stickClick, sub);
                h.Primary = GetBool(session, _primary, sub);
                h.Secondary = GetBool(session, _secondary, sub);
                if (IsWand(i))
                {
                    bool click = GetBool(session, _padClick, sub);
                    var pad = GetVec2(session, _pad, sub);
                    if (InteractionProfile[i].Contains("htc/vive"))
                    {
                        if (!click) _viveClick[i] = 0;
                        else if (_viveClick[i] == 0)
                            _viveClick[i] = pad.sqrMagnitude < 0.09f ? 1 : pad.y < 0f ? 2 : 3;
                        h.StickClick = _viveClick[i] == 1;
                        h.Primary = _viveClick[i] == 2;
                        h.Secondary = _viveClick[i] == 3;
                        if (h.Primary || h.Secondary) h.Stick = Vector2.zero;
                    }
                    else
                    {
                        h.Primary |= click && pad.y < 0f;
                        h.Secondary |= click && pad.y >= 0f;
                    }
                }
                h.Menu = GetBool(session, _menu, sub);
                h.TriggerTouch = GetBool(session, _triggerTouch, sub);
                h.ThumbTouch = GetBool(session, _thumbTouch, sub) || h.Primary || h.Secondary || h.StickClick;
            }
        }

        public bool IsWand(int hand) => _wand[hand];
        readonly bool[] _wand = new bool[2];
        /// <summary>Touch-style controllers: a menu button on the left hand only.</summary>
        public bool SingleMenuButton;

        public void RefreshInteractionProfiles(ulong session)
        {
            for (int i = 0; i < 2; i++)
            {
                var st = new XrInteractionProfileState { type = XrStructureType.InteractionProfileState };
                if (XrNative.xrGetCurrentInteractionProfile(session, _hands[i], &st) < 0 || st.interactionProfile == 0) { InteractionProfile[i] = ""; continue; }
                byte* buf = stackalloc byte[256]; uint n;
                if (XrNative.xrPathToString(_instance, st.interactionProfile, 256, &n, buf) >= 0)
                    InteractionProfile[i] = XrNative.ReadString(buf, 256);
            }
            for (int i = 0; i < 2; i++) _wand[i] = InteractionProfile[i].Contains("microsoft/motion") || InteractionProfile[i].Contains("htc/vive");
            SingleMenuButton = InteractionProfile[0].Contains("oculus/touch_controller") || InteractionProfile[1].Contains("oculus/touch_controller");
            VRLog.Info($"Interaction profiles: left={InteractionProfile[0]} right={InteractionProfile[1]}" + (SingleMenuButton ? " (one menu button: tap = pause, hold = map)" : ""));
        }

        float GetFloat(ulong session, ulong action, ulong sub)
        {
            var gi = new XrActionStateGetInfo { type = XrStructureType.ActionStateGetInfo, action = action, subactionPath = sub };
            var st = new XrActionStateFloat { type = XrStructureType.ActionStateFloat };
            return XrNative.xrGetActionStateFloat(session, &gi, &st) >= 0 && st.isActive != 0 ? st.currentState : 0f;
        }

        bool GetBool(ulong session, ulong action, ulong sub)
        {
            var gi = new XrActionStateGetInfo { type = XrStructureType.ActionStateGetInfo, action = action, subactionPath = sub };
            var st = new XrActionStateBoolean { type = XrStructureType.ActionStateBoolean };
            return XrNative.xrGetActionStateBoolean(session, &gi, &st) >= 0 && st.isActive != 0 && st.currentState != 0;
        }

        Vector2 GetVec2(ulong session, ulong action, ulong sub)
        {
            var gi = new XrActionStateGetInfo { type = XrStructureType.ActionStateGetInfo, action = action, subactionPath = sub };
            var st = new XrActionStateVector2f { type = XrStructureType.ActionStateVector2f };
            return XrNative.xrGetActionStateVector2f(session, &gi, &st) >= 0 && st.isActive != 0 ? new Vector2(st.currentState.x, st.currentState.y) : Vector2.zero;
        }

        public void Haptic(ulong session, int hand, float amplitude, float seconds, float frequency = 0f)
        {
            if (session == 0) return;
            var info = new XrHapticActionInfo { type = XrStructureType.HapticActionInfo, action = _haptic, subactionPath = _hands[hand] };
            var vib = new XrHapticVibration { type = XrStructureType.HapticVibration, amplitude = Mathf.Clamp01(amplitude), duration = (long)(seconds * 1e9), frequency = frequency };
            XrNative.xrApplyHapticFeedback(session, &info, &vib);
        }
    }
}

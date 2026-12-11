using OnirismVR.VR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Main menu in 6DoF: you stand in the title scene in front of the save lamp at Carol's size (the menu Carol
    /// stands next to you), and the menu floats in front of you as the usual laser-pointer panel. You can walk
    /// around physically; hold Menu to re-place yourself in front of the lamp.
    /// </summary>
    public static class VRMainMenu
    {
        public static bool Active;
        static bool _placed;
        static int _sceneHandle = -1;
        static Vector3 _stand; static float _yaw, _floor, _scale = 0.5f;
        static float _nextSearch;

        public static void Reset() => _placed = false;

        /// <summary>Returns true while the main menu is shown as a 3D scene (rig placed by us).</summary>
        public static bool Update(VRRig rig, Camera target)
        {
            Active = false;
            if (!Plugin.Cfg.MainMenu3D.Value || target == null || VRGameplay.Player != null) { _placed = false; return false; }
            if (GameManager.manager != null && GameManager.manager.isInCutscene) return false;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.handle != _sceneHandle) { _sceneHandle = scene.handle; _placed = false; _found = false; _nextSearch = 0; }
            if (!_found)
            {
                if (Time.unscaledTime < _nextSearch) return false;
                _nextSearch = Time.unscaledTime + 1f;
                if (!FindStage(target)) return false;
            }
            if (_dummy == null || !_dummy.gameObject.activeInHierarchy) { _found = false; _placed = false; return false; }
            Active = true;

            float eye = VRGameplay.PlayerEyeHeight > 0 ? VRGameplay.PlayerEyeHeight : 1.65f;
            rig.Scale = _scale / eye * Plugin.Cfg.WorldScale.Value;
            if (!_placed && rig.Tracking)
            {
                _placed = true;
                rig.AlignHeadTo(_stand, _floor, _yaw - rig.HeadYawLocal);
                VRManager.Instance?.UI.Recenter();
            }
            else rig.SetOriginPose(rig.Origin.position, rig.Yaw);   // keep, but apply scale changes
            return true;
        }

        static bool _found;
        static Entity _dummy;

        static bool FindStage(Camera cam)
        {
            _dummy = null;
            foreach (var e in Object.FindObjectsByType<Entity>(FindObjectsSortMode.None))
                if (e != null && e.menuDummy && e.gameObject.activeInHierarchy) { _dummy = e; break; }
            if (_dummy == null) return false;

            Transform lamp = null;
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                var n = r.name.ToLowerInvariant();
                var pn = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
                if (n.Contains("savelamp") || pn.Contains("savelamp") || n.Contains("nightlamp")) { lamp = r.transform; break; }
            }
            Vector3 feet = _dummy.transform.position;
            Vector3 lampPos = lamp != null ? lamp.GetComponent<Renderer>().bounds.center : feet;
            Vector3 toCam = cam.transform.position - lampPos; toCam.y = 0;
            if (toCam.sqrMagnitude < 1e-4f) toCam = -_dummy.transform.forward;
            toCam.Normalize();

            // Carol's eye height from the dummy's head bone (she is the size you'll be)
            _scale = 0.84f;
            foreach (var t in _dummy.GetComponentsInChildren<Transform>(false))
                if (t.name == "Bn_CarolHead" || t.name.ToLowerInvariant().EndsWith("head")) { float h = t.position.y - feet.y + 0.06f; if (h > 0.3f && h < 3f) _scale = h; break; }

            _stand = lampPos + toCam * Mathf.Max(0.9f, _scale * 1.1f);
            _floor = feet.y;
            if (Physics.Raycast(new Vector3(_stand.x, lampPos.y + 2f, _stand.z), Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && Mathf.Abs(hit.point.y - feet.y) < 1.5f)
                _floor = hit.point.y;
            Vector3 face = lampPos - _stand; face.y = 0;
            _yaw = Quaternion.LookRotation(face.sqrMagnitude > 1e-4f ? face : Vector3.forward).eulerAngles.y;
            _found = true;
            VRLog.Info($"Main menu 3D: lamp={(lamp ? lamp.name : "-")} at {lampPos}, Carol eye {_scale:F2}, standing at {_stand} floor {_floor:F2} facing {_yaw:F0}");
            return true;
        }
    }
}

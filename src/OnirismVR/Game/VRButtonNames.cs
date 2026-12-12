using OnirismVR.VR;

namespace OnirismVR.Game
{
    /// <summary>Short, controller-accurate names for the VR buttons, used wherever the game prints button labels.</summary>
    public static class VRButtonNames
    {
        public enum Btn { Primary, Secondary, Trigger, Grip, StickClick, Menu }

        static string Profile(int hand)
        {
            var p = VRManager.Instance?.Xr?.Input?.InteractionProfile;
            return p != null && hand >= 0 && hand < p.Length ? p[hand] ?? "" : "";
        }

        public static string Name(int hand, Btn b)
        {
            string side = hand == 0 ? "L" : "R";
            var prof = Profile(hand);
            bool touchLike = prof.Contains("oculus") || prof.Contains("hp/") || prof.Contains("bytedance") || prof.Contains("pico") || prof == "";
            bool index = prof.Contains("valve/index");
            bool wands = prof.Contains("htc/vive") || prof.Contains("microsoft/motion") || prof.Contains("simple_controller");
            switch (b)
            {
                case Btn.Primary:
                    if (wands) return "PadDn";
                    if (index) return side + "-A";
                    return hand == 0 ? "X" : "A";                       // Touch / Reverb / Pico / Quest
                case Btn.Secondary:
                    if (wands) return "PadUp";
                    if (index) return side + "-B";
                    return hand == 0 ? "Y" : "B";
                case Btn.Trigger: return side + "T";
                case Btn.Grip: return side + " Grip";
                case Btn.StickClick: return prof.Contains("htc/vive") ? side + " Pad Center" : side + "3";
                case Btn.Menu: return index ? side + " Pad" : side + " Menu";
            }
            return "?";
        }

        public static int Move => VRInputBridge.MoveHand;
        public static int Weapon => VRInputBridge.WeaponHand;
    }
}

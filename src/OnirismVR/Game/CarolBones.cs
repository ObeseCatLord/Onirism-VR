using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Carol's bones, read from her current outfit model. The game keeps them behind CarolEquipment properties that throw
    /// without a model and write into it when a bone is missing (the head lookup overwrites the spine), so the model is read
    /// directly here. During an outfit swap the incoming model wins, like in the game.
    /// </summary>
    internal static class CarolBones
    {
        static GameObject Pick(Inventory inv, System.Func<ModelData, GameObject> bone, string fallback)
        {
            var p = inv != null ? inv.player : null;
            if (p == null) return null;
            if (p.transitioningModelData != null) { var b = bone(p.transitioningModelData); if (b != null) return b; }
            if (p.modelData != null) { var b = bone(p.modelData); if (b != null) return b; }
            return CarolEquipment.FindInHeirarchy(p.transform, fallback);
        }

        public static GameObject PalmR(this Inventory inv) => Pick(inv, m => m.handBoneRight, "CarolRPalm");
        public static GameObject PalmL(this Inventory inv) => Pick(inv, m => m.handBoneLeft, "CarolLPalm");
        public static GameObject Head(this Inventory inv) => Pick(inv, m => m.headBone, "Bn_CarolHead");
        public static GameObject Spine(this Inventory inv) => Pick(inv, m => m.spineBone, "CarolSpine3");
        public static GameObject Pelvis(this Inventory inv) => Pick(inv, m => m.pelvis, "CarolPelvis");
        // looked up by name every time: only for binding, not per frame
        public static GameObject UpperArmR(this Inventory inv) => inv != null && inv.player != null ? CarolEquipment.FindInHeirarchy(inv.player.transform, "CarolRUpperarm") : null;
        public static GameObject UpperArmL(this Inventory inv) => inv != null && inv.player != null ? CarolEquipment.FindInHeirarchy(inv.player.transform, "CarolLUpperarm") : null;
    }
}

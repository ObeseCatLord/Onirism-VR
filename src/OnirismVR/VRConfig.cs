using BepInEx.Configuration;

namespace OnirismVR
{
    public class VRConfig
    {
        // General
        public ConfigEntry<bool> Enabled, DebugLogging, DebugDumpEyes, DevCommands;
        // Rendering / performance
        public ConfigEntry<float> RenderScale, NearClip;
        public ConfigEntry<int> Msaa;
        public ConfigEntry<bool> VrShaders, ShareShadows, SymmetricProjection, FlipVertical, CompositorFlip, MirrorToDesktop, VrPerformancePreset, DisableBeautifyHeavy, DisableCameraFilters;
        public ConfigEntry<float> ShadowDistance, LodBias;
        public ConfigEntry<int> UiResolutionX, UiResolutionY;
        public ConfigEntry<string> AmbientOcclusion, Reflections, Volumetrics, FoveatedRendering, Upscaler;
        public ConfigEntry<int> DlssPreset;
        public ConfigEntry<float> FsrSharpness;
        public ConfigEntry<float> FoveationInsetDegrees;
        // Comfort / locomotion
        public ConfigEntry<bool> SnapTurn, RoomScale, HeadRelativeMovement, PhysicalCrouch, HapticsEnabled, HandClimbing, ClimbFling;
        public ConfigEntry<float> ClimbFlingStrength;
        public ConfigEntry<float> HapticStrength;
        public ConfigEntry<float> SnapTurnAngle, SmoothTurnSpeed, RoomScaleLeash, PlayerEyeHeight, WorldScale;
        public ConfigEntry<bool> LeftHanded, FingerTracking, WristHud;
        // Body
        public ConfigEntry<bool> ShowBody, HideHead;
        public ConfigEntry<float> BodyTurnThreshold, HeadForwardOffset, HandPitch;
        // Weapons
        public ConfigEntry<bool> DisableAimAssist, TriggerMeleeCombo, WorldCrosshair, Holsters, Scopes, TwoHandedGrip, ManualReload;
        public ConfigEntry<float> GadgetThrowStrength;
        public ConfigEntry<float> HipGrabRadius, MeleeSwingSpeed, MeleeSwingDistance, MeleeCooldownScale, MeleeInertia, MeleeMaxTurnRate;
        // UI
        public ConfigEntry<float> UiDistance, UiWidth, HudDistance, HudWidth, ScreenDistance, ScreenWidth;
        public ConfigEntry<bool> MenusOnScreen, CutscenesOnScreen, MainMenu3D;
        // Vehicles
        public ConfigEntry<bool> PhysicalSteering;
        public ConfigEntry<float> SteeringWheelRadius, SteeringMaxAngle;

        public VRConfig(ConfigFile cfg)
        {
            Enabled = cfg.Bind("General", "Enabled", true, "Enable VR. Disable to play flat with the mod installed.");
            DebugLogging = cfg.Bind("General", "DebugLogging", false, "Verbose logging.");
            DevCommands = cfg.Bind("General", "DevCommands", false, "Developer: execute commands written to BepInEx/OnirismVR_cmd.txt.");
            DebugDumpEyes = cfg.Bind("General", "DebugDumpEyes", false, "Periodically save the eye + UI images to BepInEx/OnirismVR_debug (developer aid).");

            RenderScale = cfg.Bind("Rendering", "RenderScale", 1.0f, new ConfigDescription("Multiplier on the per-eye resolution the VR runtime recommends (1 = the runtime's choice; set the resolution in your runtime's settings). Needs a restart.", new AcceptableValueRange<float>(0.3f, 2f)));
            Upscaler = cfg.Bind("Rendering", "Upscaler", "Off", new ConfigDescription("Per-eye temporal upscaling / anti-aliasing: DLAA (native resolution, best anti-aliasing), DLSS Quality / Balanced / Performance / UltraPerformance (renders fewer pixels and reconstructs: big GPU savings; NVIDIA RTX, Proton: NVAPI on (GE-Proton default), needs nvngx_dlss.dll in the plugin folder). FSR NativeAA / Quality / ... = AMD FSR 3.1 (any GPU; needs amd_fidelityfx_dx12.dll in the plugin folder).", new AcceptableValueList<string>("Off", "DLAA", "DLSS Quality", "DLSS Balanced", "DLSS Performance", "DLSS UltraPerformance", "FSR NativeAA", "FSR Quality", "FSR Balanced", "FSR Performance", "FSR UltraPerformance")));
            FsrSharpness = cfg.Bind("Rendering", "FsrSharpness", 0.3f, new ConfigDescription("FSR's own sharpening (RCAS) after upscaling, 0 = off.", new AcceptableValueRange<float>(0f, 1f)));
            DlssPreset = cfg.Bind("Rendering", "DlssPreset", 0, "DLSS model preset (0 = DLSS's default for the mode; 11 = K, the transformer model in DLSS 4 DLLs; 10 = J).");
            Msaa = cfg.Bind("Rendering", "MSAA", 1, new ConfigDescription("MSAA samples for eye buffers (1 = off, 2, 4, 8).", new AcceptableValueList<int>(1, 2, 4, 8)));
            NearClip = cfg.Bind("Rendering", "NearClip", 0.03f, "Near clip plane (meters).");
            FoveatedRendering = cfg.Bind("Rendering", "FoveatedRendering", "Auto", new ConfigDescription("Foveated rendering. EyeTracked = quad views: each eye drawn twice, the whole view at low resolution plus a full-resolution inset where you look (eye tracker via XR_EXT_eye_gaze_interaction, e.g. Steam Frame; without one it stays in the centre), without the upscaler. Fixed = quad views with the inset in the centre. DensityMask = radial density masking: one render per eye with the upscaler, the periphery shaded at half / quarter density (centred on your gaze with an eye tracker). Auto = EyeTracked when the headset has an eye tracker, else Off. Measured at Beyond resolution against Off with DLSS Quality: quad views ~4 ms (24%) less GPU per frame, ~3 ms more main-thread and render-thread CPU, inset not anti-aliased; the density mask saved no GPU time in this game.", new AcceptableValueList<string>("Auto", "Off", "EyeTracked", "Fixed", "DensityMask")));
            FoveationInsetDegrees = cfg.Bind("Rendering", "FoveationInsetDegrees", 25f, new ConfigDescription("Half-size of the full-resolution region (degrees). The periphery is rendered at the same pixel size, so a bigger inset also sharpens the periphery.", new AcceptableValueRange<float>(10f, 45f)));
            VrShaders = cfg.Bind("Rendering", "VrShaders", true, "Use the mod's VR versions of the game's most expensive per-eye effects (with the VR performance preset): Beautify as one pass. Off = the game's own effects.");
            ShareShadows = cfg.Bind("Rendering", "ShareShadows", true, "Render the sun's shadow map once per frame and reuse it for the second eye (both eyes then use exactly the same shadows). Needs SymmetricProjection.");
            SymmetricProjection = cfg.Bind("Rendering", "SymmetricProjection", true, "Render a centred frustum enclosing the lens frustum. The game's fog / sky / volumetric effects assume one; off = exact lens frustum but those effects look wrong in part of the view (pale box).");
            FlipVertical = cfg.Bind("Rendering", "FlipVertical", true, "Flip submitted images vertically (D3D11 render textures are stored bottom-up). Turn off only if the headset image is upside down.");
            CompositorFlip = cfg.Bind("Rendering", "CompositorFlip", true, "Flip the eye images without an extra copy: by the VR runtime (XR_FB_composition_layer_image_layout, when it supports it), otherwise while copying them into the headset's images. Off = the older flip blit plus copy. Turn off if the headset image is ever upside down.");
            MirrorToDesktop = cfg.Bind("Rendering", "MirrorToDesktop", true, "Show the left eye in the game window (costs one blit).");
            VrPerformancePreset = cfg.Bind("Rendering", "VrPerformancePreset", true, "Apply the VR performance overrides below while VR is active.");
            AmbientOcclusion = cfg.Bind("Rendering", "AmbientOcclusion", "VR", new ConfigDescription("Ambient occlusion: VR = fast stereo-safe setup (half resolution, lowest quality, no temporal filter, ambient light only), Game = the game's own settings (expensive), Off.", new AcceptableValueList<string>("VR", "Game", "Off")));
            Reflections = cfg.Bind("Rendering", "Reflections", "Off", new ConfigDescription("Screen-space reflections: Off, VR = downsampled with fewer samples and no temporal filter (stereo-safe), Game = the game's settings (expensive).", new AcceptableValueList<string>("Off", "VR", "Game")));
            Volumetrics = cfg.Bind("Rendering", "Volumetrics", "VR", new ConfigDescription("Volumetric light/fog: VR = no temporal sampling (its history would alternate between the eyes) and at least half resolution, Game = the game's settings, Off (big GPU win, changes the look).", new AcceptableValueList<string>("VR", "Game", "Off")));
            DisableBeautifyHeavy = cfg.Bind("Rendering", "DisableBeautifyHeavyEffects", true, "Turn off Beautify depth of field, lens dirt, vignette, chromatic aberration and motion-ish effects that are uncomfortable or broken in stereo.");
            DisableCameraFilters = cfg.Bind("Rendering", "DisableScreenFilters", true, "Disable full-screen 2D overlay/filter effects (screen overlays, CameraFilterPack) that break in stereo.");
            ShadowDistance = cfg.Bind("Rendering", "ShadowDistance", 60f, "Shadow distance override in VR (0 = keep game value).");
            LodBias = cfg.Bind("Rendering", "LodBias", 1.0f, "LOD bias override in VR (0 = keep game value).");
            UiResolutionX = cfg.Bind("Rendering", "UiResolutionX", 1920, "Resolution of the captured UI panel.");
            UiResolutionY = cfg.Bind("Rendering", "UiResolutionY", 1080, "Resolution of the captured UI panel.");

            SnapTurn = cfg.Bind("Comfort", "SnapTurn", false, "Snap turning (false = smooth turning).");
            SnapTurnAngle = cfg.Bind("Comfort", "SnapTurnAngle", 30f, "Degrees per snap turn.");
            SmoothTurnSpeed = cfg.Bind("Comfort", "SmoothTurnSpeed", 140f, "Degrees per second for smooth turning.");
            RoomScale = cfg.Bind("Comfort", "RoomScale", true, "Physically walking moves Carol.");
            RoomScaleLeash = cfg.Bind("Comfort", "RoomScaleLeash", 0.15f, "How far (m) your head may drift from Carol's body before she is pulled along.");
            HeadRelativeMovement = cfg.Bind("Comfort", "HeadRelativeMovement", true, "Stick movement follows where you look (true, default) or where the left controller points (false).");
            PlayerEyeHeight = cfg.Bind("Comfort", "PlayerEyeHeight", 0f, "Your real standing eye height in meters for world scaling (0 = auto-calibrate on first frames / recenter).");
            WorldScale = cfg.Bind("Comfort", "WorldScaleMultiplier", 1.0f, "World scale is automatic: you see from Carol's eye height (game world looks bigger, as if you were her size). >1 makes you taller, <1 smaller.");
            HapticsEnabled = cfg.Bind("Comfort", "Haptics", true, "Controller vibration (holsters, shots, melee hits, damage, UI).");
            HapticStrength = cfg.Bind("Comfort", "HapticStrength", 1.0f, new ConfigDescription("Vibration strength multiplier.", new AcceptableValueRange<float>(0f, 2f)));
            PhysicalCrouch = cfg.Bind("Comfort", "PhysicalCrouch", true, "Crouching in real life makes Carol sneak, getting very low makes her go prone (standing up again ends it).");
            HandClimbing = cfg.Bind("Comfort", "HandClimbing", true, "While climbing or hanging from monkey bars, grip and pull with your hands to move (the stick still works when no hand grips). A lets go.");
            ClimbFling = cfg.Bind("Comfort", "ClimbFling", true, "While climbing, pull yourself up quickly and let go to fling yourself upward.");
            ClimbFlingStrength = cfg.Bind("Comfort", "ClimbFlingStrength", 1.4f, new ConfigDescription("Multiplier on your release speed for climbing flings.", new AcceptableValueRange<float>(0.5f, 3f)));
            LeftHanded = cfg.Bind("Comfort", "LeftHanded", false, "Swap weapon hand to the left controller.");
            FingerTracking = cfg.Bind("Body", "FingerTracking", true, "Carol's fingers follow yours (OpenXR hand tracking: Index controller finger sensing or optical tracking; other controllers: trigger/grip/thumb rest).");

            ShowBody = cfg.Bind("Body", "ShowBody", true, "Render Carol's full body in first person.");
            HideHead = cfg.Bind("Body", "HideHead", true, "Hide the head/hair locally so it doesn't block the view.");
            BodyTurnThreshold = cfg.Bind("Body", "BodyTurnThreshold", 45f, "Degrees the head may turn before the body rotates to follow (while not moving).");
            HandPitch = cfg.Bind("Body", "HandPitch", 0f, "Tilts Carol's hands relative to your controllers (degrees, positive = fingers down).");
            HeadForwardOffset = cfg.Bind("Body", "HeadForwardOffset", 0f, "Extra distance (m, real-world) to move your eyes forward of where the game places Carol's first-person eyes.");

            DisableAimAssist = cfg.Bind("Weapons", "DisableAimAssist", true, "Disable the game's auto-aim in VR (shots go exactly where the gun points).");
            Holsters = cfg.Bind("Weapons", "Holsters", true, "Body holsters: grip at your left hip / right hip / right shoulder for guns 1-3, over your left shoulder for the umbrella. Off = use the weapon selector (hold B/Y) only.");
            Scopes = cfg.Bind("Weapons", "Scopes", true, "Picture-in-picture scopes on every weapon the game lets you zoom with (magnified view in a lens on the gun).");
            TwoHandedGrip = cfg.Bind("Weapons", "TwoHandedGrip", true, "Grip the front of a gun with your free hand to hold it two-handed. Rifles, bazookas, miniguns and scoped guns then aim along the line between your hands; pistols keep aiming with the gun hand.");
            ManualReload = cfg.Bind("Weapons", "ManualReload", false, "Clip-fed guns are reloaded by hand: grab a magazine from the pouch at the front of your belt with your free hand and push it into the gun. Off (default) = the game's automatic refill.");
            WorldCrosshair = cfg.Bind("Weapons", "WorldCrosshair", true, "Show a crosshair in the world where your gun (or hand-aimed turret) is pointing, instead of the game's screen-centre one.");
            GadgetThrowStrength = cfg.Bind("Weapons", "GadgetThrowStrength", 1.0f, new ConfigDescription("How far your real throws send grenades (1 = a ~5 m/s throw goes as far as the game's own throw).", new AcceptableValueRange<float>(0.3f, 3f)));
            TriggerMeleeCombo = cfg.Bind("Weapons", "TriggerMeleeCombo", false, "Right trigger with the umbrella out plays the game's canned melee combo (it locks your arm into the attack animation). Off = physical swings only.");
            HipGrabRadius = cfg.Bind("Weapons", "HolsterRadius", 0.2f, "Radius (m) of the holster zones: left hip, right hip and right shoulder hold guns 1-3, over the left shoulder = umbrella.");
            MeleeSwingDistance = cfg.Bind("Weapons", "MeleeSwingDistance", 0.35f, "How far (real meters) the umbrella tip must travel at swing speed before a swing deals damage.");
            MeleeCooldownScale = cfg.Bind("Weapons", "MeleeCooldownScale", 1.0f, "Swings are paced by the umbrella's own attack duration; this scales that pause (lower = faster swinging).");
            MeleeInertia = cfg.Bind("Weapons", "MeleeInertia", 22f, "How tightly the umbrella follows your hand (1/s; lower = heavier, more trailing).");
            MeleeMaxTurnRate = cfg.Bind("Weapons", "MeleeMaxTurnRate", 900f, "Fastest the umbrella can turn (degrees/s), about the speed of the game's attack animation.");
            MeleeSwingSpeed = cfg.Bind("Weapons", "MeleeSwingSpeed", 2.2f, "Controller speed (m/s) needed for a melee swing to deal damage.");

            MenusOnScreen = cfg.Bind("UI", "MenusOnScreen", true, "Map, loading screens (and the main menu when MainMenu3D is off) are shown as a flat projected screen (game image + menus).");
            MainMenu3D = cfg.Bind("UI", "MainMenu3D", true, "Main menu: stand in the 3D title scene in front of the lamp at Carol's size, with the menu floating in front of you (false = projected flat screen).");
            CutscenesOnScreen = cfg.Bind("UI", "CutscenesOnScreen", true, "Cutscenes play on the projected screen (comfortable). Off = immersive: you stand where the cutscene camera is.");
            ScreenDistance = cfg.Bind("UI", "ScreenDistance", 2.6f, "Distance (m) of the projected screen.");
            ScreenWidth = cfg.Bind("UI", "ScreenWidth", 3.4f, "Width (m) of the projected screen.");
            UiDistance = cfg.Bind("UI", "MenuDistance", 2.0f, "Distance of the menu panel.");
            UiWidth = cfg.Bind("UI", "MenuWidth", 2.4f, "Width of the menu panel (m).");
            HudDistance = cfg.Bind("UI", "HudDistance", 1.6f, "Distance of the in-game HUD panel.");
            WristHud = cfg.Bind("UI", "WristHud", true, "Health and gadgets on your left wrist, weapon and ammo on your right wrist (glance at them), instead of on the floating HUD.");
            HudWidth = cfg.Bind("UI", "HudWidth", 1.9f, "Width of the in-game HUD panel (m).");

            PhysicalSteering = cfg.Bind("Vehicles", "PhysicalSteering", true, "Grab the virtual steering wheel/handlebars with both hands to steer.");
            SteeringWheelRadius = cfg.Bind("Vehicles", "SteeringWheelRadius", 0.19f, "Steering wheel radius (m).");
            SteeringMaxAngle = cfg.Bind("Vehicles", "SteeringMaxAngle", 120f, "Wheel rotation (deg) for full lock.");
        }
    }
}

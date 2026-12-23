# Onirism VR

A BepInEx plugin that turns Onirism into a full first-person VR game over OpenXR (Direct3D 11, with Proton support on Linux). This is an experimental release. Vehicle controls and cockpit placement still need testing in a headset.

## Install

Use the [installer](installer/) on Windows or Linux to find Onirism in Steam,
install BepInEx and Onirism VR, and configure Direct3D 11 and the Linux Proton
wrapper. Get the installer on its own or at the top level of the mod ZIP from
[GitHub Releases](https://github.com/ObeseCatLord/Onirism-VR/releases). Run the
same installer again to update.

### Manual installation

1. Install 64-bit [BepInEx 5.4.23.4](https://github.com/BepInEx/BepInEx/releases) for Unity Mono into the Onirism game directory.
2. Extract the OnirismVR release ZIP into that same directory. The mod files go under `BepInEx/plugins/OnirismVR/`.
3. Use a Direct3D 11 launch. If the game starts with a different graphics API, add `-force-d3d11` to its launch options.

The release was compiled against Steam build 27598743 (December 2026 update). Linux users need Proton with OpenXR support.

## Running

1. Start your OpenXR runtime before the game.
2. On Linux with Steam and Proton, use this Steam launch option with the actual path to your installation.

   `"/path/to/Onirism/BepInEx/plugins/OnirismVR/vr-launch.sh" %command% -force-d3d11`

   The wrapper enables BepInEx and detects running Monado or WiVRn services. It also accepts an existing runtime setup.
3. If the runtime is unavailable, the game plays flat while the mod retries every 5 seconds.
   Add `-novr` to the game launch options to play in desktop mode. With the Proton wrapper, put it after `%command%`.

Check `BepInEx/LogOutput.log` for startup and rendering errors. Set `ONIRISMVR_DEBUG=1` in the environment to enable Proton and OpenXR diagnostics on Linux. To uninstall, remove `BepInEx/plugins/OnirismVR/` and clear the wrapper from your Steam launch options.

To build from source, put this checkout one directory below the game installation and run `dotnet build -c Release src/OnirismVR` from the checkout. Use `-p:GameDir=/path/to/Onirism` for a checkout elsewhere. The build deploys into BepInEx unless you pass `-p:NoDeploy=true`.

OnirismVR uses BepInEx, the Khronos OpenXR loader and AMD FidelityFX code. Development used AI coding assistance, including Claude and Codex. The first release’s performance review used GPT-6.2 Astra. The Ecto cabin uses AI-generated trim artwork. The [cockpit audit tool](tools/vehicle-audit/) builds previews locally from your installed game.

Config: `BepInEx/config/com.onirismvr.vr.cfg` (resolution, turning, room scale, height, holsters, crosshair, gadgets, melee feel, UI, steering, performance). Most comfort options can also be changed in the headset (VR Settings).

## Controls (right-handed; `Comfort.LeftHanded` swaps the sticks)

On Vive wands, touch to move or turn. Click the lower or upper edge for primary or secondary. Click the center for a stick click and slide while holding to sprint.

| Input | Action |
|---|---|
| Left stick | Move (direction follows where you look; `HeadRelativeMovement = false` for the left controller) |
| Left stick click | Sprint (hold); in the air: Pixie Dash |
| Right stick left/right | Smooth turn (snap turning is an option in VR Settings) |
| **Right thumbstick click** | Tap: sneak on/off (from prone: stand up; in the air: dive). **Hold**: go prone / get up |
| Right stick down / up | Slide (the game's roll; also the counter-dodge when an enemy attack winds up; standing still it dashes the way you face) / dive. |
| Right A | Jump / skip dialogue |
| Left A/X | Interact / pick up / enter and exit vehicles |
| **Hold B or Y** | The game's weapon selector appears in front of that hand (the weapon you hold is hidden meanwhile, the pointer leaves your hand): point at a gun (or flick the stick left/right), release to put it in **that** hand; stick up/down picks the gadget |
| Right B tap | Slide / dash, like right stick down |
| Left grip in the open | Slide / dash too (not within 30 cm of the held gun's front, where the grip takes the gun two-handed; not at holsters, pouches or your mouth) |
| Right trackpad press (Index; a hard squeeze on the pad) | Map (again, or B, closes it) |
| Touch-style controllers (one menu button, left) | Menu tap: pause. Hold ~1 s (a tick at 0.6 s) and let go: map. Hold 1.5 s: recenter + height. Works in either handedness |
| Left B/Y tap | Pick the next gadget (highlighted on your left wrist). The game has no gadget cycling: VR keeps the selection |
| Trigger | On the hand holding the gun: fire. On the hand holding the umbrella: hold to charge. On the empty hand: take the selected gadget (release to throw it where the hand points) |
| **Grip at your left chest pouch** | Take the selected gadget in that hand; **throw it for real and let go** (your hand's speed and direction; a gentle release lobs it the game's usual distance where you point). Grenades cook while held, as in the game; utility gadgets are used as you take them (`Weapons.GadgetThrowStrength`) |
| **Grip a free hand at your mouth** | Drink an elixir |
| Grip at a holster | **Left hip** = gun 1, **right hip** = gun 2, **right shoulder** = gun 3, **over the left shoulder** = umbrella. Either hand draws; grip there again with the item to put it away. Drawing the umbrella with the gun hand puts the gun away; with the other hand you **hold both** (swing the umbrella, shoot the gun); the moment you start firing, the umbrella goes away and that hand is free |
| Free hand grip on a gun's front | Hold any gun **two-handed**. Rifles, bazookas, miniguns and scoped guns aim along the line between your hands; pistols keep aiming with the gun hand. Release to let go |
| Free hand grip at the **front of your belt** | Only with `Weapons.ManualReload` on (off by default: the game refills clips automatically): take a magazine and push it into the gun just in front of the grip to reload; an empty gun dry-clicks until you do |
| **Climbing** (walls, ivy, monkey bars) | **Reach out and grip** a climbable surface to grab on (walking into it no longer starts a climb; Carol turns to the wall and snaps onto it as in the game). **Monkey bars**: reach up and grip near one (very generous: ~40 cm around your hand, grip held or let go up to ⅓ s earlier, so you can hold the grip while you jump); Carol hangs under the spot you grabbed. Walking or jumping under bars no longer grabs them by itself. Then **grip and pull** with either hand: pull down to climb up, sideways to traverse, hand-over-hand along monkey bars (movement follows the bar and keeps you centred under it; let go with both hands for ⅓ s to drop); Carol's hand stays on the hold you grabbed. Push away from the wall to let go; **pull up fast and let go to fling yourself upward** (`Comfort.ClimbFling`, `ClimbFlingStrength`) and catch the wall higher; A = the game's climbing leap / drop from bars. The stick still works when no hand grips (`Comfort.HandClimbing`) |
| Right grip elsewhere | Ledge / monkey-bar grab (the game's Climb action; never sent while you're climbing) |
| Hold the umbrella sideways across your view | Stand still with only the umbrella drawn to block. Once charged attacks are unlocked, hold its trigger to charge and release to attack. |
| Map open | Move stick pans, weapon stick up/down zooms. |
| Swing the umbrella | Physical melee: the tip must travel a real swing (~35 cm at speed) to hit, and swings are paced by the umbrella's own attack timing. It has a little weight (trails your hand slightly) |
| Squat for real | Sneak; get very low → prone; stand up → back up. Works with a gun drawn too (the flat game forbids sneaking while aiming; VR allows it) |
| Menu | Pause. **Hold 1.5 s** to recenter and recalibrate your height (stand straight) |
| Menus | Point the controller (laser + cursor), **trigger clicks**, right stick scrolls, **B goes back**, A confirms |
| Cutscenes and the new-game intro | **B or Y** skips, A advances dialogue |
| Glance at your wrists | Left: health (Carol's face, bar, HP) above the gadgets (counts, cooldowns, grenade fuse, selected one enlarged). Right: weapon and ammo. Stamina and the pearl / dream stone pickup counters stay on the floating HUD |

**VR Settings**: while paused (or in the main menu; online, whenever the pause menu is open) a *VR Settings* panel floats left of the menu. Point at its title and pull the
trigger to expand it, then click any row to change it: turning (smooth/fast smooth/snap 30°/45°), move direction, holsters,
real-crouch posture, climbing (stick / hands / hands + fling), two-handed rifles, manual reload, finger tracking, wrist HUD,
haptics (off/50/100/150%), left-handed, cutscenes on a screen, effects (VR / Low / Game), foveated rendering, **Controls** (a full
reference of the VR controls next to the panel) and recenter. Everything else lives in the config file.

**Mounts and vehicles**

Horses use the sticks and buttons. Point the weapon hand to aim the crosshair. Gripping or moving your hands never steers a horse. Stick steering is always available. On supported vehicles, grip the visible cockpit controls to steer. Set `Vehicles.PhysicalSteering = false` to use stick steering only.

On vehicles with a suitable cockpit screen or dashboard, look there for a health bar, numeric HP and weapon readiness. Guns with a cooldown show the time until the next shot. The motorcycle, Buzzard and prototype plane have separate health, compass and speed dials. The pirate ship’s brass compass includes a hull health bar. The drill uses the full inset display. The Mantas, BubbleJet, mechs, submarine, Sea Scooter and Corpo snowmobile have digital readouts and illuminated level bars. The Reaper and Corpo snowmobile show health, speed and heading on a single screen. The Ecto-1 has a dual-scale horizontal speedometer behind the steering wheel. The Spycar has speed, health and compass dials, plus a console showing when each gadget is ready. The yellow hovercraft has health and speed gauges on a panel behind the wheel. The tanks, Jeep and Jet Ski pair their health gauge with a speedometer. Vehicles without a display keep the standard HUD.

You sit in the vehicle with your legs in view and your feet on the controls. In anything with pedals, the right foot presses the throttle with the right trigger, and the left trigger works the brake: with the right foot where there is a clutch, with the left foot in karts and other two-pedal cabs. Aircraft, the crab, the Reaper and the BubbleJet have a pair of rudder pedals that follow your turns. Pedals that Carol cannot reach get an extension block of the right thickness. On bikes, the Jet Ski and the Sea Scooter the feet stay on the footrests.

| Vehicle | Control |
|---|---|
| Horses | Left stick moves, right stick turns, triggers use the mount’s attacks, right A jumps. |
| Karts, Jeep, Moon Rover, Mobile Drill, hovercraft, snowmobiles, bumper car, pirate ship, road roller, Ecto-1 and Spycar | Grip the left or right side of the wheel with the corresponding hand and turn. Both hands work together. Right trigger accelerates and left trigger brakes or reverses. |
| Jet Ski, motorcycle and Duck Pedalo | Grip either handle or both. Pull the right handle toward you to turn right. Release to steer with the stick. |
| Tank and vehicles without a mapped control | Steer with the movement stick. |
| Buzzard, Cessna, prototype plane and both Mantas | Grip the cockpit stick with either hand. Pull to climb, push to dive, move sideways to bank and twist to yaw or taxi. Release for thumbstick control. |
| BubbleJet | Grip the center stick. Push forward to move and pull back to reverse. Tilt sideways or twist to turn. Release for thumbstick movement. The triggers fire its weapons. |
| SeaScooter | Grip the handles. Push left and pull right to turn right, or reverse the motion to turn left. Lift to ascend and lower to dive. Move both forward or back for thrust. Triggers override thrust. |
| Submarine | Use the movement stick to turn and climb or dive. Triggers adjust throttle. |
| Vehicle weapons | Look to aim swivel guns. Fixed guns fire along the barrel. Press A to fire. |
| Vehicles with a jump or one extra attack | Press left Y (Index: left B). Where both exist, click the right stick to jump. |
| Spycar gadgets | Hold left Y (Index: left B) and push the right stick: up for rockets, left for lasers, right for smoke, down for the EMP. Right A fires the machine guns, right B switches the headlights and a right stick click jumps. |
| Spycar cabin buttons | Reach out and touch them with a free hand. The four switches under the screen fire rockets, lasers, smoke and EMP, from left to right. Hold the red button on the gear lever for the machine guns. On the tunnel behind it, amber is the headlights and green is the jump. |
| Small mounted guns | Look to aim, or grip the gun with either hand to point it. Release to resume head aim. Pull the trigger to fire. |
| Large seated turrets and deployed artillery | Look to aim and pull the weapon-hand trigger to fire. |
| Crab Mech and Exomech | Push or pull both handles to walk. Push left and pull right to turn right. Lift to jump and press down to stop. Release for thumbstick movement. Triggers operate weapons. |
| Other mechs | Left stick walks. Hold left grip and point to steer the mech, point the right controller to aim, trigger = primary, left trigger = secondary, A = jump |
| All | Left A/X enters and exits, right B toggles lights |


## What it does
- Stereo rendering of the game's own camera (keeps its post-processing), submitted via OpenXR; world scaled to Carol's size (your
  standing height is re-learned if you stand taller than calibrated, by at most 45 cm). When the runtime moves its tracking
  origin mid-game (Monado re-solving the lighthouse universe, a recenter), the floor you calibrated on is kept in place, so
  the world scale and crouch detection don't drift.
- **Effect-correct projection** (`Rendering.SymmetricProjection`): the game's fog, sky scattering, volumetrics and Beautify rebuild
  view rays assuming a centred frustum. Headset frustums are asymmetric, which made part of the view render those effects wrong
  (the faint pale "box"). Each eye now renders the centred frustum enclosing the lens frustum and submits exactly that to the
  compositor, so every effect is exact (swapchain is ~10% wider to keep pixel density).
- **VR versions of the heavy effects** (`[Rendering]`, also in VR Settings):
  - `AmbientOcclusion = VR`: the game's HBAO at its fastest quality, half resolution, no temporal filter (its history would alternate
    between the eyes), no colour bleeding, narrow blur, ambient-light-only (deferred, before reflections), distance-capped; Kino
    Obscurance downsampled with few samples. `Game` = original settings, `Off`.
  - `Volumetrics = VR`: Hx volumetric light/fog without temporal sampling (same eye-alternation problem) at ≥ half resolution.
  - `Reflections = Off` (default) / `VR`: Shiny SSRR downsampled, ≤16 samples, no temporal filter or animated jitter.
  - Single-pass stereo is not possible, tested: none of the game's 741 shaders (about 269,000 compiled programs, ~89% from store
    assets without source) has a stereo-instanced variant, and Unity doesn't support single-pass instanced with the built-in
    pipeline's deferred rendering. Forced on through a Unity XR display provider, both eyes come out white at ~5x the frame time.
    Unity's own multi-pass XR stereo was tried too: in the built-in pipeline it culls and renders shadows per eye like the mod
    does, so each eye stays a camera render of its own.
- **Foveated rendering** (`Rendering.FoveatedRendering = Auto | EyeTracked | Fixed | DensityMask | Off`, default Auto, toggle in
  VR Settings). Auto picks eye-tracked quad views when the headset has an eye tracker (e.g. Steam Frame), otherwise Off (the
  upscaler alone). Steam Frame's native foveation (`XR_FB_foveation` + `XR_META_foveation_eye_tracked`, per Valve's Steam Frame
  custom-engine docs) uses Vulkan fragment density maps, which a D3D11 game can't use, so the mod does it itself:
  - **Quad views** (EyeTracked / Fixed): each eye renders the whole view at reduced resolution plus a full-resolution inset
    (`FoveationInsetDegrees`, 25° half-size) aimed where you look, using `XR_EXT_eye_gaze_interaction` (the eye-tracking extension
    Valve documents for Steam Frame; any headset exposing it works; without one the inset stays centred). The inset camera is
    turned toward the gaze with a centred frustum, so effects stay exact, and composited with a perspective-correct feathered quad.
    Both peripheries are drawn first, then both insets. The periphery is rendered at the inset's pixel size: the game's effects keep
    buffers sized to the camera's target, and two sizes alternating every render re-created them each time until the GPU ran out of
    memory. The upscaler doesn't run in quad views, so the inset isn't anti-aliased.
  - **Radial density masking** (DensityMask, Valve's technique from The Lab): one render per eye, so DLSS / FSR keep running.
    Outside the full-resolution circle (`FoveationInsetDegrees`, centred on your gaze with an eye tracker) only every other 2x2
    block goes through the G-buffer pass, one in four beyond another 12°: a near-plane depth pattern stamped before the G-buffer
    makes the game's geometry skip the rest. Right after the G-buffer each skipped pixel gets the G-buffer and depth of a rendered
    neighbour (filling only depth or colour left the game's screen-space effects, AO and fog, bleeding the holes into the image),
    and after the render the average final colour of its rendered neighbours.
  - Measured in the simulator at Beyond resolution (2798x2644 per eye, NEWForest; `abfov`: the modes switched every 12 frames,
    median of 20-24 pairs), against Off with DLSS Quality (~16 ms GPU per frame): quad views 3.4-4.0 ms less GPU (~24%) and
    ~3 ms more main-thread and 3.2 ms more render-thread time; the density mask +2.4 ms GPU (the mask alone saves nothing: this
    game's G-buffer and lighting passes aren't limited by pixel shading, and the fills cost more). Sharing the sun's shadow map
    per quad-view pair worked but cost +0.18 ms GPU (shadows are cheap here), so quad views draw their own.
- Full body: Carol's body is visible (outfit pieces are only treated as head gear from how they are rigged, never from the
  current pose, and eye/neck placement is only measured while Carol stands still, so a reload of hair or accessories in an
  odd pose can no longer hide the body or push the view in front of it), the arms follow your controllers (IK, hands mapped from her bind pose so they sit like your
  real hands), the head, neck and hair are hidden only from your eyes. **The upper body follows your head**: the spine is twisted
  toward where you look and bent so the neck sits under your real head, replacing the run/idle lean (the chest no longer lunges
  ahead of your eyes when running); the legs and hips keep the game's animation, except on a vehicle's pedals.
- **Finger tracking** (`Body.FingerTracking`): with `XR_EXT_hand_tracking` (Index controllers' finger sensing via the controller
  data source, or optical tracking) each of Carol's finger bones is aimed along your tracked joint, relative to the palm, so it works
  with her 3-finger cartoon hands (chains are found under the palm; thumb by angle, the rest ordered across the hand). Other
  controllers: curls from trigger, grip and thumb rest. Hands holding a gun or the umbrella close around it.
- **Every outfit**: the body, hands and head hiding rebind on outfit swaps and when the game finishes loading a hairstyle; head gear
  that isn't skinned to the head (helmets, hats, masks) is detected and hidden from your eyes; eye placement is re-measured per outfit
  (outfits whose game "first-person" camera is really over-the-shoulder use the head bone, and the eyes are moved in front of bulky
  collars/padding).
- Guns sit in your hand exactly as Carol holds them (roll learned from the game's own hold animation), the barrel follows the
  controller's aim and shots leave the real muzzle. **World crosshair**: the game's own crosshair (with its hit markers) floats on
  whatever the shots will hit, at the real distance, so you can judge depth (`Weapons.WorldCrosshair`). Each gun's real shot path is
  measured from its first shots (spawn offset, direction, drop and the projectile's size: the Laser Dryer's shots are fat
  spheres that hit the ground or an edge well before a thin aiming ray would) and the crosshair traces that path.
- Weapons work in either hand (whichever hand drew it from a holster or opened the selector). The game only ever holds items
  in Carol's right palm: in the left hand guns and the umbrella take the mirror image of the right hand's grip (the umbrella
  mirrored around the part of its handle in the fist, measured from its posed mesh; a gun, which can't be mirrored, moved
  across so its centre plane through the muzzle sits mirrored), and the left fingers copy the right hand's animated grip,
  mirrored. Dev checks: `skincheck`, `gripcheck`, `fistcheck`, `mirrorcheck`, `handshot L|R back|palm|end`. Finger tracking steps
  aside for any hand that is holding something (gun, umbrella, gadget, magazine, foregrip).
- **Shots go where your hand points**: the game animates Carol in the physics step, before its weapon code reads the
  muzzle, which carried the gun back to the flat game's aiming pose (shots landed 3-5 deg off the barrel and below the
  crosshair). The VR gun pose is re-applied right before the game reads it; shots now land within ~0.3 deg of the crosshair.
  The first shots of each gun are checked against the crosshair in the log ("Shot check").
- **Picture-in-picture scopes** on every weapon the game can zoom with (37 of them: AWP, Kar98, Sig 552, Enfield, railguns,
  crossbow...): a scope camera looking down the barrel renders into a lens at the back of the weapon's scope part (top rear of the
  gun when the scope is part of the body mesh), with a reticle. Magnification is the game's own zoom (default FOV / `zoomValue`)
  and stays correct however close the lens is to your eye. When you put your eye to
  the scope the rest of the gun is hidden from your eyes, as with a real scope. The game's full-screen scope filter is disabled.
  The scope is one (non-stereo) extra render: full picture (640 px, MSAA, its own shadows) only while the lens is big in your
  view (aiming through it), otherwise a 320 px picture without a shadow map; not rendered at all while the lens is out of view.
  The scope view is a whole extra scene render, so it is only drawn while the lens is inside your field of view.
- **Two-handed guns** (`Weapons.TwoHandedGrip`): support hand on the foregrip, arm IK follows it, haptics on grab/release; long
  guns aim along the line between your hands.
- **Gun and umbrella together**: one in each hand; firing the gun puts the umbrella away (the game itself has no umbrella attacks
  while a gun is drawn, so the umbrella's trigger charge works only when it is held alone; physical swings hit either way).
- **Manual reloading** (optional, `Weapons.ManualReload`, off by default): the game has no reload button; clip-fed guns refill
  automatically when empty or holstered, and that stays the default. With manual reload on, those automatic refills are off; you
  fetch a magazine (the gun's own clip prop is shown in your hand) and insert it, which runs the game's own reload (gun animation,
  old clip drops) without the extra delay. Weapons without clips (batteries, charge weapons) always work as in the game.
- **Hand-over-hand climbing**: climbs start only when a hand grips a climbable surface (the game's `CanClimb` auto-start is gated
  on a recent hand grab; Carol is turned toward the wall and brought within the game's climb reach so its own snap runs). While
  Carol climbs or hangs, the velocity the game would take from the stick comes from your
  gripping hands instead (1:1 at Carol's scale), room-scale walking pauses so it can't drag her along the wall, and her hands stay
  pinned to the holds you grabbed. Haptics on every grab and a light pulse as you pull.
- The umbrella is gripped by its handle as in the game and swung physically (game damage, knockback, crates).
- The HUD glides after your view; menus are world-locked panels you point at; the game's fades darken your whole view.
- **Main menu in 3D**: you stand in the title scene in front of the save lamp at Carol's size, the menu floating before you
  (`UI.MainMenu3D`). Map and loading screens (and cutscenes, by default) use a flat projected screen (`UI.MenusOnScreen`,
  `UI.CutscenesOnScreen`).
- Tutorials describe the VR controls; prompts show controller glyphs and the gadget HUD names the actual VR buttons.
- Haptics: holsters (hover, draw, stow), selector (open, hover, pick), shots, charging, melee (swing, hit, swing too soon, ready
  again), damage taken, posture changes, gadget switch/use, map, menus (hover, clicks), steering wheel grabs.
- **Eye image hand-off** (`Rendering.CompositorFlip`): Unity's eye images are stored bottom-up. Runtimes that support
  `XR_FB_composition_layer_image_layout` flip them themselves, so the images go to the compositor as rendered (no flip copy per
  eye); otherwise the eye image is flipped while it is copied into the headset's image (one small native draw per eye instead of a
  flip blit into an extra texture plus a copy). Turn the option off if the headset image is ever upside down. `xrBeginFrame` is
  issued right after `xrWaitFrame` and every waited frame is ended even after an error. If the runtime goes away (Monado restarted,
  headset unplugged), VR shuts down cleanly and starts again by itself once the runtime is back (checked every 5 s).
- **DLSS / DLAA** (`Rendering.Upscaler`, VR Settings → Upscaler; `DlssPreset` / "DLSS model" picks e.g. the transformer
  model K; not used in quad views): each eye renders at DLSS's input size with a Halton sub-pixel jitter and is reconstructed by its own NGX
  SuperSampling instance (separate histories per eye). DLAA keeps the full resolution and only replaces the aliasing; DLSS
  Quality / Balanced / Performance / Ultra Performance render 44% / 34% / 25% / 11% of the pixels. Unity's motion vectors are
  unusable here (one camera renders both eyes with custom projections, so its "previous" matrix is the flat-screen one), so
  camera motion vectors are computed per eye from depth and each eye's exact current and previous view-projection by a
  small compute shader in `OnirismVRNative.dll` (`native/`, built with MinGW, compiled at runtime with D3DCompile). Moving
  objects (enemies, your own hands and gun, projectiles) are covered too: Unity's motion vectors contain them, but with a
  camera term built from `Camera.previousViewProjectionMatrix` (the flat-screen projection); the shader recomputes that
  term from depth, subtracts it, and adds the remaining object motion to the per-eye camera motion (a still scene leaves
  exactly zero). Note for shader authors: Wine's HLSL compiler turns `uint` -> `float` casts into bit casts, so the shader
  converts through `int`.
  Needs an NVIDIA RTX GPU and `nvngx_dlss.dll` (any recent DLSS game ships it) in `BepInEx/plugins/OnirismVR/`. NGX is called
  straight on the driver's `_nvngx.dll` (Proton: placed in the prefix when NVAPI is on, GE-Proton's default; Windows: found
  through the driver's registry entry), through thunks in the native DLL because NGX locates the calling module from the
  return address (calls from Mono's JIT code crash it).
  Switching upscaler (or turning it off) frees the other one's GPU memory (DLSS features, FSR contexts; the input images when
  off), and the history restarts on camera cuts, teleports and camera changes.
- **AMD FSR 3.1** (same `Upscaler` setting: FSR NativeAA / Quality / Balanced / Performance / UltraPerformance, any GPU;
  `FsrSharpness` / "FSR sharpening" = its RCAS pass): the FidelityFX runtime (`amd_fidelityfx_dx12.dll` from the FidelityFX
  SDK 1.1, e.g. shipped by games using FSR 3.1, in `BepInEx/plugins/OnirismVR/`) needs D3D12, so the native DLL creates a
  D3D12 device on the game's adapter and runs FSR on textures shared with the D3D11 device (NT handles), synchronised with a
  fence shared between both APIs (copy in + signal on D3D11, wait + FSR + signal on the D3D12 queue, wait + copy out on
  D3D11). Works on Windows and under Proton (DXVK and vkd3d-proton share resources and fences). Same jitter, depth and
  motion vectors as DLSS, one context per eye. FSR 4 needs an RDNA 4 Radeon and D3D12, and DLSS/FSR frame generation needs
  a D3D12/Vulkan desktop swapchain, so neither applies to this D3D11 game's VR output (the VR runtime's reprojection plays
  that role).
- **Holsters on your real body**: zones are placed from the headset alone (a torso estimate: yaw trailing your head, neck behind
  the eyes), never from Carol's skeleton, her running/aiming yaw or the arm IK, and are generous ellipsoids.
- **Wrist HUD** (`UI.WristHud`): the game's own health and gadget sections (left wrist) and weapon/ammo section (right
  wrist) are lifted off the floating HUD and worn like watches, placed like eduke32 VR's: off the controller
  11 cm back from its tip, the face tilted 35 degrees toward you, text along the forearm (raised just above the sleeve,
  measured from Carol's posed outfit so puffy sleeves don't swallow it), visible when you turn the wrist up and look at it. On the wrist the gadget slots form a row next to the elixir (on the HUD they
  sit under its ring).
- **Holster haptics**: entering a slot you can grab from gives a strong double knock, and a light heartbeat continues while
  your hand stays there.
- **Stereo-correct vegetation**: terrain detail flowers/grass drawn as billboards turn to face each eye separately in
  multi-pass stereo (wrong depth); in VR they are switched to fixed waving grass (restored when VR stops).
- **VR versions of the game's effects** (`Rendering.VrShaders`, on, with the VR performance preset):
  - Beautify, as the game configures it, is vibrance plus an invisible bloom (intensity 0.01) and a sharpen pass that its
    relaxation of 0 turns into a no-op. Its render callbacks are taken over by one pass with the same colour math
    (`Hidden/OnirismVR/BeautifyLite`, matches the game's output within 4/255), keeping its place in the effect chain; any
    other Beautify feature in use leaves the game's Beautify running.
  - Hx volumetric light is switched off while no volumetric light, fog volume or particle system is within its range (it
    then draws nothing but still runs its passes per eye), and back on as soon as one is.
  - The shaders are built with the game's Unity version (6000.0.60f1) from `unity/` (`unity/build.sh`, needs a Unity
    Personal licence) into `native/x86_64/onirismvr.shaders`, deployed next to the plugin.
- **Shared shadow map** (`Rendering.ShareShadows`, on): the sun's cascaded shadow map is rendered once per frame. Both eye renders
  keep the camera at the first eye (the second eye's view is given as a view matrix), so Unity fits identical cascades; the first
  eye's map is copied aside on the GPU right after it is drawn, the second eye draws no shadow casters and gets the copy back.
  The second eye's image is bit-identical to rendering its own map.
- **Performance** (`[Rendering]`): the eye resolution is the VR runtime's recommendation (`RenderScale` 1; set it in your
  runtime). One AO pass instead of two (Kino Obscurance off when HBAO runs), the post-processing
  stack's motion blur / depth of field / SSR / AO / grain / chromatic aberration off, Beautify on its cheaper path, 2 shadow
  cascades, every-frame realtime reflection probes time-sliced (from a level's first frame), stereo-breaking screen filters off,
  shadow distance capped, full terrain shaders to 150 m instead of 1 km (the base map beyond), at most 8 per-pixel lights for
  forward-rendered water and particles, vsync off. The `VR` AO setup is re-applied every second (the game's camera code turns Kino
  Obscurance back on next to HBAO). The `Effects` setting `Game` keeps the game's own AO, volumetrics and reflections (both AO
  passes, full quality): far more expensive per eye than `VR`. VR UI draws after transparent geometry, so water or particles never paint over the
  crosshair, selector or wrist panels. Every 10 s the log's `VR stats` line reports fps, the xrWaitFrame wait, eye render and
  main-thread CPU time per frame, the worst frame, frames that missed the headset's refresh ("late frames") and garbage
  collections, a second line the main thread per Unity phase (physics, the game's Update and LateUpdate, rendering) and per
  mod hook (FrameStart includes the xrWaitFrame wait, RenderEyes is the two eye renders), and a third the render thread's and
  the GPU's time for the frame's rendering (native D3D11 timestamp queries): the first place to look when VR stutters, and whether the CPU or the GPU is the limit.

## Developer testing (muted, headless)
`scripts/devtest.sh` runs the game muted inside a headless gamescope against a private simulated Monado and
executes dev commands (needs `General.DevCommands = true`). `scripts/stop-headless.sh` stops everything it started.
Commands (one per line, see `VR/VRDevCommands.cs`): `waitmenu`, `waitplayer`, `wait S`, `load SCENE`, `state`, `report`,
`dump`, `dump3p YAW`, `hand L|R x y z [pitch yaw roll]` (head-relative), `btn L|R trigger|grip|a|b|menu|stickclick V`,
`tap L|R NAME [S]`, `stick L|R X Y`, `swing L|R x1 y1 z1 x2 y2 z2 S`, `head HEIGHT|- [YAW] [PITCH]`, `clearinput`,
`gun SLOT`, `umbrella`, `selinfo`, `crossstate`, `guninfo`, `handbind`, `hudsel`, `tutorials`, `tutorial KEY`, `menuscene`, `pointsettings ROW`, `outfit KEY`, `costumes`, `foveation MODE`, `gaze X Y|off`, `fx ao|vol|refl MODE`, `fovoverride L R U D|off`, `fovsync 0|1`, `camcomps`, `camcomp NAME 0|1`, `weaponstats [all]`, `guntree NAME`, `giveweapon NAME`, `gunx`, `setclip N`, `handto L|R fore|well|lens|pouch|lhip|rhip|rshoulder|back|gadget|mouth`, `aimscope`, `tpclimb [RADIUS]`, `climbstate`, `tpbars`, `spawnbars [HEIGHT]` (test bar on the MonkeyBar layer), `layerscan N`, `findobj NAME`, `sceneindex N...`, `vehicles`, `sit car|plane N`, `exitvehicle`, `gadgets`, `gadget NAME`, `enemies`, `tpenemy D`, `tp X Y Z`, `vrgadget`, `givegadget NAME`, `projectiles`, `wrist`, `spine`, `fingers`, `shotpath`, `zones`, `rollinfo`, `itemhand 0|1`, `floorjump M` (simulated tracking origin move), `intro`, `introstate`, `loc KEY...`, `upscaler MODE` (spaces as `_`), `dlss`, `dlssdump EYE`, `jsign X Y`, `sharp`, `ngxverbose`, `interop` (D3D11/D3D12 sharing probe), `perfprobe` (cost of the mod's periodic lookups in this scene), `abfov ON OFF [ROUNDS]` (interleaved GPU/CPU A/B of two foveation modes), `fovinset DEG`, `rdm` (density mask state). Environment `ONIRISMVR_EYE_RENDER=2798x2644` renders the eyes at a headset's size in the simulator (scaled down for its small swapchain), for GPU measurements.

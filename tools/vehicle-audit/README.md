# Onirism VR cockpit audit

Open **site/gallery.html** to browse labeled screenshots, or **site/index.html** to inspect the 3D models. Both work locally in Chromium without Steam, Onirism, a server or a headset.

- Choose a vehicle or use the arrow keys. Drag the exterior to orbit and the cockpit to look around. Scroll to zoom.
- Drag the actual wheel, handlebar or flight stick. On a flight stick, drag vertically for pitch and horizontally for roll. Shift-drag horizontally for yaw. The sliders preview the same motion. Use Turn, Lift and Travel for the SeaScooter, Crab Mech and Exomech. Drag the cockpit view to inspect the Ecto-1 bench and rear compartment.
- **Look ahead** checks the view through the windows. **Reset view** looks down at the controls. **Inspect display** faces the selected surface. HP, speed, compass heading and weapon status are samples.
- **Check clipping** casts 81 rays per gauge or individual screen readout from the driver’s eye at the current steering angle. Green dots show a clear line of sight. Red dots mark obstructions. The footer lists the meshes in the way. The close-up camera cuts away foreground geometry, but the check always uses the seated eye.
- The mod and viewer share cockpit measurements from `Cockpits.csv`, `Fittings.csv` and `Instruments.csv`. Eye height is measured above the driver seat in game centimeters. The viewer uses a nominal 0.52 world scale. An unmapped vehicle uses an estimated 65 cm preview height and the game’s seated head pose in VR.
- The catalog uses the installed game's serialized asset IDs and driver seats. It covers 31 mechanical models including variants. The viewer approximates materials, rest poses, screen selection and steering geometry. Dynamic spawns, animated bones, physics and controller tracking are outside this preview. A missing dashboard match is a reason to check the model in game.

## Regenerate locally

From this directory, with Node, Python and Chromium installed, run:

    npm ci
    python3 -m venv .venv
    .venv/bin/pip install UnityPy==1.25.4 numpy
    .venv/bin/python build.py /path/to/Onirism
    node capture.mjs
    node check.mjs
    node visibility.mjs

Pass model IDs to `node measure.mjs` to save unlabelled 480 × 300 seat views and inverse camera matrices in `site/measure`. Use `node visibility.mjs` to check the whole catalog or pass model IDs to limit the scan. The scan tests opaque vehicle geometry at rest. It cannot detect lettering overlap, movement in game or headset-specific views.

Set CHROMIUM to override /usr/bin/chromium. Pass model IDs such as Moon_Rover to capture.mjs for individual images. The build reads the maximum steering angle from the installed config and previews physical steering enabled. If a game update changes asset IDs, update vehicles.json first. Each entry stores the asset filename, root GameObject path ID and script path ID. Keep site/ local. It contains game-derived assets and is ignored by Git.


## Cockpit artwork

Run `model_cabin.py`, `model_ecto.py`, `model_spy.py`, `model_trims.py` and `model_pedals.py` as Blender Python scripts to rebuild the original embedded models. `Trims.csv` lists the extra parts of each vehicle: `static` parts use the driver's seat as origin, `wheel` parts turn with the wheel's hub. `Pedals.csv` lists each pedal's role, mesh, hinge position and tint. A row without a mesh is a footrest, with the foot's pitch in degrees in place of the tint. The cabin is a static mesh. The wheel and moving grips have separate pivots. After exporting models or changing fitting colors, run `python surfaces.py` with NumPy and Pillow. This generates the UV tables, textured color atlas, tangent-space normals and packed surface maps. Red and alpha carry Unity metallic and smoothness. Green and blue carry Three.js roughness and metalness. The Ecto upholstery uses separate trim maps. Recheck the vertex counts in the cockpit and instrument tables after editing geometry. Run `instruments.py` with Inkscape installed (optionally naming styles, such as `spy`) to regenerate the dials, digital screens and segmented glyph atlas. For a shared display, follow the Reaper row in `Instruments.csv`. After `digital`, specify the roll in degrees, height in pixels, the glass outline as space-separated x:y pairs and the field layout as space-separated kind:x:y:width:height entries. Use a 640-pixel-wide canvas with the origin at the top left. Unity and the viewer use the same outline for the housing and the same layout for live data. The HDG slider previews heading. The Ecto-1 speed control drives a 0–180 km/h pointer behind the steering wheel. Rebuild the viewer and the plugin after changing shared data.

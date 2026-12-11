# Onirism VR installer

The installer finds Onirism in Steam libraries, installs the latest Onirism VR
release and sets up the game's Steam launch options. Run it again to update.
It installs the 64-bit Windows BepInEx loader when needed, including on Linux
where Onirism runs through Proton.

## Run it

- **Windows (x86-64)** — double-click `onirism-vr-installer-windows-x86_64.exe`.
- **Linux (x86-64)** — from a terminal, run
  `chmod +x onirism-vr-installer-linux-x86_64 && ./onirism-vr-installer-linux-x86_64`.

Both executables are also at the top level of the mod release ZIP. When
extracted into the game folder, they use that copy of Onirism automatically.

Choose **Install or update**. If several copies are found, choose the one you
want to update. You can also enter the folder containing `Onirism.exe`.

Close Onirism before installing. When prompted, exit Steam completely so the
installer can update launch options, then reopen Steam after it finishes. If
there is no Steam profile with an Onirism entry yet, run Onirism through Steam
once and retry **Set up Steam launch options**. Linux users need Proton enabled
for Onirism. Start your OpenXR runtime before playing. The installer keeps
existing launch arguments such as `-novr`.

The installer verifies the GitHub release ZIP digest and the pinned BepInEx
download digest. Updates replace the known Onirism VR files while retaining your
BepInEx configuration and other plugins. A partial BepInEx installation or
conflicting `winhttp.dll` needs manual repair before installation. Steam's
configuration is backed up as `localconfig.vdf.onirism-vr-backup`.

## Command line

Substitute your platform's executable name for `onirism-vr-installer`.

```text
onirism-vr-installer status
onirism-vr-installer install --yes --game "/path/to/Onirism"
onirism-vr-installer install --package Onirism-VR-v0.1.0.zip --no-steam-setup
onirism-vr-installer setup
```

`--package` uses a local release ZIP instead of downloading the mod. BepInEx is
still downloaded if missing. Use a ZIP you trust. `--no-steam-setup` leaves
Steam's launch options alone.

## Build

Run `bash build.sh` from this folder with Go 1.25 or newer. The Windows and
Linux executables are written to `dist/`. Run `go test ./...` for package,
rollback and Steam launch option tests. Run
`bash installer/bundle.sh path/to/Onirism-VR-vVERSION.zip` from the repository
root to build and add both executables to a release ZIP.

The Steam discovery and KeyValues reader are adapted from the
[Serious Sam 2 VR installer](https://github.com/ObeseCatLord/Serious-Sam-2-VR/tree/v0.3.2-dev.5ef98f74c9df/installer).

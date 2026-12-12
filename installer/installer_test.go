package main

import (
	"archive/zip"
	"bytes"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestLaunchOptionsMerge(t *testing.T) {
	current := "DXVK_HUD=1 gamescope -- %command% -novr"
	game := "/steam library/Onirism"
	got, err := launchOptions(current, game, "linux")
	want := "PRESSURE_VESSEL_IMPORT_OPENXR_1_RUNTIMES=1 DXVK_HUD=1 gamescope -- bash '/steam library/Onirism/BepInEx/plugins/OnirismVR/vr-launch.sh' %command% -force-d3d11 -novr"
	if err != nil || got != want {
		t.Fatalf("got %q, %v", got, err)
	}
	if again, err := launchOptions(got, game, "linux"); err != nil || again != got {
		t.Fatalf("options changed on second update: %q, %v", again, err)
	}
	if got, err := launchOptions("-novr", game, "windows"); err != nil || got != "-novr -force-d3d11" {
		t.Fatalf("Windows options: %q, %v", got, err)
	}
	if _, err := launchOptions("-force-vulkan", game, "linux"); err == nil {
		t.Fatal("expected conflicting renderer error")
	}
}

func TestSteamConfigEditsOnlyOnirism(t *testing.T) {
	config := `"UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" {
		"9" { "LaunchOptions" "untouched" } // keep comment
		"1057640" { "OtherSetting" "1" "LaunchOptions" "-novr" }
	} } } } }`
	got, found, err := updateSteamConfig(config, "/game", "windows")
	want := strings.Replace(config, `"-novr"`, `"-novr -force-d3d11"`, 1)
	if err != nil || !found || got != want {
		t.Fatalf("got %q, %v, %v", got, found, err)
	}
	without := strings.Replace(config, ` "LaunchOptions" "-novr"`, "", 1)
	got, found, err = updateSteamConfig(without, "/game", "windows")
	if err != nil || !found || !strings.Contains(got, `"-force-d3d11"`) {
		t.Fatalf("inserting launch options: %s, %v", got, err)
	}
	if again, _, err := updateSteamConfig(got, "/game", "windows"); err != nil || got != again {
		t.Fatalf("inserted config did not round-trip: %v", err)
	}
}

func TestRejectZipTraversal(t *testing.T) {
	var out bytes.Buffer
	z := zip.NewWriter(&out)
	w, err := z.Create("../winhttp.dll")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := w.Write([]byte("unexpected")); err != nil {
		t.Fatal(err)
	}
	if err := z.Close(); err != nil {
		t.Fatal(err)
	}
	if _, err := loadZip(out.Bytes(), false); err == nil || !strings.Contains(err.Error(), "invalid ZIP path") {
		t.Fatalf("expected path error, got %v", err)
	}
}

func TestFailedUpdateRestoresPlugin(t *testing.T) {
	game := t.TempDir()
	root, err := os.OpenRoot(game)
	if err != nil {
		t.Fatal(err)
	}
	defer root.Close()
	if err := root.MkdirAll(pluginDir+"openxr_loader.dll", 0755); err != nil {
		t.Fatal(err)
	}
	name := pluginDir + "OnirismVR.dll"
	if err := root.WriteFile(name, []byte("old"), 0644); err != nil {
		t.Fatal(err)
	}
	err = replaceFiles(game, root, map[string][]byte{name: []byte("new"), pluginDir + "openxr_loader.dll": []byte("loader")})
	if err == nil {
		t.Fatal("expected update to fail")
	}
	if got, err := root.ReadFile(name); err != nil || string(got) != "old" {
		t.Fatalf("rollback: %q, %v", got, err)
	}
	if matches, _ := filepath.Glob(filepath.Join(game, ".onirism-vr-stage-*")); len(matches) != 0 {
		t.Fatalf("unneeded staging files left behind: %v", matches)
	}
}

func TestRelocatedLaunchOptions(t *testing.T) {
	current := "DXVK_HUD=1 gamescope -- %command% -novr"
	old, err := launchOptions(current, "/Sam's old library/Onirism", "linux")
	if err != nil {
		t.Fatal(err)
	}
	got, err := launchOptions(old, "/new library/Onirism", "linux")
	want, _ := launchOptions(current, "/new library/Onirism", "linux")
	if err != nil || got != want {
		t.Fatalf("relocation: %q, %v", got, err)
	}
	if _, err := launchOptions("bash /custom/vr-launch.sh %command%", "/new", "linux"); err == nil {
		t.Fatal("unrecognized custom wrapper would be rewritten")
	}
}

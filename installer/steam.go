package main

import (
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"runtime"
	"strconv"
	"strings"
)

const steamAppID = "1057640"

func gameFolder(input string) (string, error) {
	input = strings.Trim(strings.TrimSpace(input), "\"")
	if input == "" {
		return "", errors.New("no game folder selected")
	}
	if strings.EqualFold(filepath.Base(input), "Onirism.exe") {
		input = filepath.Dir(input)
	}
	dir, err := filepath.Abs(input)
	if err != nil {
		return "", err
	}
	dir, err = filepath.EvalSymlinks(dir)
	if err != nil {
		return "", err
	}
	for _, name := range []string{"Onirism.exe", "Onirism_Data/Managed/Assembly-CSharp.dll"} {
		file, err := os.Stat(filepath.Join(dir, filepath.FromSlash(name)))
		if err != nil || !file.Mode().IsRegular() {
			return "", fmt.Errorf("%s is not an Onirism game folder", dir)
		}
	}
	return dir, nil
}

func readVDF(file string) (*vdfNode, error) {
	data, err := os.ReadFile(file)
	if err != nil {
		return nil, err
	}
	return vdfParse(string(data))
}

func findGames() []string {
	var games []string
	seen := make(map[string]bool)
	for _, root := range steamRoots() {
		libs := []string{root}
		for _, branch := range []string{"steamapps", "config"} {
			tree, err := readVDF(filepath.Join(root, branch, "libraryfolders.vdf"))
			if err != nil {
				continue
			}
			folders := tree.path("libraryfolders")
			if folders == nil {
				continue
			}
			for _, entry := range folders.children {
				if _, err := strconv.Atoi(entry.key); err != nil {
					continue
				}
				folder := entry.value
				if leaf, ok := entry.leaf("path"); ok {
					folder = leaf.value
				}
				if folder != "" {
					libs = append(libs, vdfUnescape(folder))
				}
			}
		}
		for _, lib := range libs {
			apps := filepath.Join(lib, "steamapps")
			name := "Onirism"
			if manifest, err := readVDF(filepath.Join(apps, "appmanifest_"+steamAppID+".acf")); err == nil {
				if app := manifest.path("AppState"); app != nil {
					if leaf, ok := app.leaf("installdir"); ok {
						name = vdfUnescape(leaf.value)
					}
				}
			}
			if dir, err := gameFolder(filepath.Join(apps, "common", name)); err == nil && !seen[dir] {
				games = append(games, dir)
				seen[dir] = true
			}
		}
	}
	return games
}

var (
	d3d11         = regexp.MustCompile(`(?i)(^|\s)-force-d3d11(\s|$)`)
	otherRenderer = regexp.MustCompile(`(?i)(^|\s)-force-(d3d12|vulkan|glcore|opengl|metal)(\s|$)`)
)

func launchOptions(current, game, platform string) (string, error) {
	opts := strings.TrimSpace(current)
	if otherRenderer.MatchString(opts) {
		return "", fmt.Errorf("existing launch options select a different graphics API")
	}
	if platform == "linux" && !strings.Contains(opts, "vr-launch.sh") {
		wrapper := filepath.Join(game, filepath.FromSlash(pluginDir), "vr-launch.sh")
		if strings.ContainsAny(wrapper, "\r\n") || strings.Contains(wrapper, "%command%") {
			return "", fmt.Errorf("Steam cannot safely represent the wrapper path")
		}
		prefix := "bash '" + strings.ReplaceAll(wrapper, "'", "'\\''") + "' "
		if strings.Contains(opts, "%command%") {
			opts = strings.Replace(opts, "%command%", prefix+"%command%", 1)
		} else {
			opts = strings.TrimSpace(prefix + "%command% " + opts)
		}
	}
	if platform == "linux" && !strings.Contains(opts, "PRESSURE_VESSEL_IMPORT_OPENXR_1_RUNTIMES=") {
		opts = "PRESSURE_VESSEL_IMPORT_OPENXR_1_RUNTIMES=1 " + opts
	}

	if !d3d11.MatchString(opts) {
		if strings.Contains(opts, "%command%") {
			opts = strings.Replace(opts, "%command%", "%command% -force-d3d11", 1)
		} else {
			opts = strings.TrimSpace(opts + " -force-d3d11")
		}
	}
	return opts, nil
}

func setupSteam(game string) error {
	fallback, _ := launchOptions("", game, runtime.GOOS)
	if running("steam") {
		return fmt.Errorf("Steam is running. Exit Steam and rerun the installer with the setup command, or add these options manually:\n  %s", fallback)
	}
	found := false
	seen := make(map[string]bool)
	var problems error
	for _, root := range steamRoots() {
		files, _ := filepath.Glob(filepath.Join(root, "userdata", "*", "config", "localconfig.vdf"))
		for _, file := range files {
			real, err := filepath.EvalSymlinks(file)
			if err != nil || seen[real] {
				continue
			}
			seen[real] = true
			current, err := os.ReadFile(real)
			if err != nil {
				problems = errors.Join(problems, err)
				continue
			}
			next, matched, err := updateSteamConfig(string(current), game, runtime.GOOS)
			if err != nil {
				problems = errors.Join(problems, fmt.Errorf("%s: %w", real, err))
				continue
			}
			found = found || matched
			if !matched || next == string(current) {
				continue
			}
			if running("steam") {
				return errors.New("Steam restarted before setup finished; exit Steam and retry setup")
			}
			if err := writeSteamConfig(real, current, []byte(next)); err != nil {
				problems = errors.Join(problems, fmt.Errorf("%s: %w", real, err))
				continue
			}
			fmt.Println("Updated Steam launch options in", real)
		}
	}
	if !found {
		problems = errors.Join(problems, fmt.Errorf("No Steam profile with an Onirism entry was found. Add these options in Steam:\n  %s", fallback))
	}
	return problems
}

func updateSteamConfig(text, game, platform string) (string, bool, error) {
	tree, err := vdfParse(text)
	if err != nil {
		return text, false, err
	}
	app := tree.path("UserLocalConfigStore", "Software", "Valve", "Steam", "apps", steamAppID)
	if app == nil {
		return text, false, nil
	}
	leaf, exists := app.leaf("LaunchOptions")
	current := ""
	if exists {
		current = vdfUnescape(leaf.value)
	}
	opts, err := launchOptions(current, game, platform)
	if err != nil || opts == current {
		return text, true, err
	}
	quoted := "\"" + vdfEscape(opts) + "\""
	if exists {
		return text[:leaf.start] + quoted + text[leaf.end:], true, nil
	}
	entry := "\n\t\t\t\t\"LaunchOptions\"\t\t" + quoted + "\n"
	return text[:app.end] + entry + text[app.end:], true, nil
}

func writeSteamConfig(file string, previous, next []byte) error {
	backup, err := os.OpenFile(file+".onirism-vr-backup", os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err == nil {
		_, err = backup.Write(previous)
		err = errors.Join(err, backup.Close())
		if err != nil {
			_ = os.Remove(backup.Name())
			return err
		}
	} else if !os.IsExist(err) {
		return err
	}

	tmp, err := os.CreateTemp(filepath.Dir(file), ".onirism-vr-config-")
	if err != nil {
		return err
	}
	defer os.Remove(tmp.Name())
	info, err := os.Stat(file)
	if err == nil {
		err = tmp.Chmod(info.Mode().Perm())
	}
	if err == nil {
		_, err = tmp.Write(next)
	}
	err = errors.Join(err, tmp.Close())
	if err != nil {
		return err
	}
	return os.Rename(tmp.Name(), file)
}

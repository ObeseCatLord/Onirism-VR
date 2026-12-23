package main

import (
	"archive/zip"
	"bytes"
	"errors"
	"fmt"
	"io"
	"io/fs"
	"os"
	"path"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
)

const pluginDir = "BepInEx/plugins/OnirismVR/"
const receipt = pluginDir + ".installer-version"

var modFiles = []string{
	"OnirismVR.dll", "OnirismVRNative.dll", "openxr_loader.dll", "onirismvr.shaders",
	"vr-launch.sh", "FidelityFX-LICENSE.txt", "OpenXR-LICENSE.txt",
}
var loaderFiles = []string{"BepInEx/core/BepInEx.dll", "BepInEx/core/BepInEx.Preloader.dll", "BepInEx/core/0Harmony.dll", "winhttp.dll", "doorstop_config.ini"}

func loadZip(data []byte, loader bool) (map[string][]byte, error) {
	z, err := zip.NewReader(bytes.NewReader(data), int64(len(data)))
	if err != nil {
		return nil, err
	}
	files := make(map[string][]byte)
	total := 0
	for _, f := range z.File {
		if !fs.ValidPath(strings.TrimSuffix(f.Name, "/")) || strings.ContainsAny(f.Name, "\\:") {
			return nil, fmt.Errorf("invalid ZIP path %q", f.Name)
		}
		if f.FileInfo().IsDir() {
			continue
		}
		accepted := false
		if loader {
			accepted = f.Name == "winhttp.dll" || f.Name == "doorstop_config.ini" || f.Name == ".doorstop_version" ||
				(path.Dir(f.Name) == "BepInEx/core" && (path.Ext(f.Name) == ".dll" || path.Ext(f.Name) == ".xml"))
		} else {
			for _, name := range modFiles {
				if f.Name == pluginDir+name {
					accepted = true
					break
				}
			}
		}
		if !accepted {
			continue
		}
		if _, duplicate := files[f.Name]; duplicate || !f.Mode().IsRegular() || f.UncompressedSize64 > uint64(maxPackage-total) {
			return nil, fmt.Errorf("invalid or duplicate ZIP entry %q", f.Name)
		}
		r, err := f.Open()
		if err != nil {
			return nil, err
		}
		payload, err := io.ReadAll(io.LimitReader(r, int64(maxPackage-total)+1))
		r.Close()
		if err != nil {
			return nil, err
		}
		total += len(payload)
		if total > maxPackage || len(payload) == 0 {
			return nil, fmt.Errorf("invalid size for %q", f.Name)
		}
		files[f.Name] = payload
	}
	required := loaderFiles
	if !loader {
		required = []string{pluginDir + "OnirismVR.dll", pluginDir + "OnirismVRNative.dll",
			pluginDir + "openxr_loader.dll", pluginDir + "onirismvr.shaders", pluginDir + "vr-launch.sh"}
	}
	for _, name := range required {
		if _, ok := files[name]; !ok {
			return nil, fmt.Errorf("missing %s in ZIP", name)
		}
	}
	return files, nil
}

func needsLoader(root *os.Root) (bool, error) {
	found := 0
	for _, name := range loaderFiles {
		f, err := root.Lstat(name)
		switch {
		case err == nil && f.Mode().IsRegular():
			found++
		case !errors.Is(err, fs.ErrNotExist):
			return false, fmt.Errorf("cannot use loader file %s (expected a regular file): %v", name, err)
		}
	}
	if found == 0 {
		return true, nil
	}
	if found == len(loaderFiles) {
		return false, nil
	}
	return false, fmt.Errorf("partial BepInEx or another winhttp.dll is present; repair the existing loader before installing")
}

func install(game string, payload []byte, tag string) error {
	root, err := os.OpenRoot(game)
	if err != nil {
		return err
	}
	defer root.Close()
	lock := ".onirism-vr-install.lock"
	f, err := root.OpenFile(lock, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if errors.Is(err, fs.ErrExist) {
		return fmt.Errorf("another installation is running, or an earlier one was interrupted; if none is running, delete %s and try again", filepath.Join(game, lock))
	}
	if err != nil {
		return fmt.Errorf("acquire installation lock: %w", err)
	}
	f.Close()
	defer root.Remove(lock)

	files, err := loadZip(payload, false)
	if err != nil {
		return err
	}
	missing, err := needsLoader(root)
	if err != nil {
		return err
	}
	if missing {
		fmt.Println("Downloading BepInEx 5.4.23.4...")
		raw, err := verifiedDownload(loaderURL, loaderDigest)
		if err != nil {
			return err
		}
		loader, err := loadZip(raw, true)
		if err != nil {
			return err
		}
		for name, data := range loader {
			if _, err := root.Lstat(name); !errors.Is(err, fs.ErrNotExist) {
				return fmt.Errorf("BepInEx destination already exists or is inaccessible: %s", name)
			}
			files[name] = data
		}
	}
	files[receipt] = []byte(tag + "\n")
	return replaceFiles(game, root, files)
}

func replaceFiles(game string, root *os.Root, files map[string][]byte) (failure error) {
	tmp, err := os.MkdirTemp(game, ".onirism-vr-stage-")
	if err != nil {
		return err
	}
	stage := path.Base(strings.ReplaceAll(tmp, "\\", "/"))
	preserve := false
	defer func() {
		if !preserve {
			_ = root.RemoveAll(stage)
		}
	}()

	names := make([]string, 0, len(files))
	for name := range files {
		names = append(names, name)
	}
	sort.Strings(names)

	type change struct {
		name, backup string
		installed    bool
	}
	var changes []change
	defer func() {
		if failure == nil {
			return
		}
		for i := len(changes) - 1; i >= 0; i-- {
			c := changes[i]
			if c.installed {
				if err := root.Remove(c.name); err != nil {
					failure = errors.Join(failure, err)
				}
			}
			if c.backup != "" {
				if err := root.Rename(c.backup, c.name); err != nil {
					preserve = true
					failure = errors.Join(failure, fmt.Errorf("restore %s from %s: %w", c.name, c.backup, err))
				}
			}
		}
	}()

	for i, name := range names {
		if err := root.MkdirAll(path.Dir(name), 0755); err != nil {
			return err
		}
		mode := fs.FileMode(0644)
		if runtime.GOOS == "linux" && name == pluginDir+"vr-launch.sh" {
			mode = 0755
		}
		from := fmt.Sprintf("%s/%d.new", stage, i)
		if err := root.WriteFile(from, files[name], mode); err != nil {
			return err
		}
		c := change{name: name}
		info, err := root.Lstat(name)
		if err == nil {
			if !info.Mode().IsRegular() {
				return fmt.Errorf("refusing to replace non-regular file %s", name)
			}
			if !strings.HasPrefix(name, pluginDir) {
				return fmt.Errorf("refusing to replace existing loader file %s", name)
			}
			c.backup = fmt.Sprintf("%s/%d.old", stage, i)
			if err := root.Rename(name, c.backup); err != nil {
				return err
			}
		} else if !errors.Is(err, fs.ErrNotExist) {
			return err
		}
		changes = append(changes, c)
		if err := root.Rename(from, name); err != nil {
			return err
		}
		changes[len(changes)-1].installed = true
	}
	return nil
}

package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"
)

const (
	releaseAPI   = "https://api.github.com/repos/ObeseCatLord/Onirism-VR/releases/latest"
	loaderURL    = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.4/BepInEx_win_x64_5.4.23.4.zip"
	loaderDigest = "sha256:f881201b79da03e513bf97cdf39607ffa7f9e0d31a519b1aeeca8eb60f8309e7"
	maxPackage   = 64 << 20
)

var client = &http.Client{Timeout: 90 * time.Second}

type asset struct {
	Name   string
	URL    string `json:"browser_download_url"`
	Digest string
}

func fetch(url string, limit int64) ([]byte, error) {
	req, err := http.NewRequest(http.MethodGet, url, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "Onirism-VR-Installer")
	resp, err := client.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("%s returned %s", url, resp.Status)
	}
	data, err := io.ReadAll(io.LimitReader(resp.Body, limit+1))
	if err == nil && int64(len(data)) > limit {
		err = fmt.Errorf("download exceeds size limit")
	}
	return data, err
}

func latestRelease() (string, asset, error) {
	data, err := fetch(releaseAPI, 1<<20)
	if err != nil {
		return "", asset{}, err
	}
	var result struct {
		Tag    string `json:"tag_name"`
		Assets []asset
	}
	if err := json.Unmarshal(data, &result); err != nil {
		return "", asset{}, err
	}
	expected := "Onirism-VR-" + result.Tag + ".zip"
	for _, a := range result.Assets {
		if a.Name == expected && result.Tag != "" &&
			strings.HasPrefix(a.URL, "https://github.com/ObeseCatLord/Onirism-VR/releases/download/") {
			return result.Tag, a, nil
		}
	}
	return "", asset{}, fmt.Errorf("latest release has no %s asset", expected)
}

func verifiedDownload(url, digest string) ([]byte, error) {
	want, err := hex.DecodeString(strings.TrimPrefix(digest, "sha256:"))
	if !strings.HasPrefix(digest, "sha256:") || err != nil || len(want) != sha256.Size {
		return nil, fmt.Errorf("no valid SHA-256 digest for %s", url)
	}
	data, err := fetch(url, maxPackage)
	if err != nil {
		return nil, err
	}
	if sum := sha256.Sum256(data); !strings.EqualFold(hex.EncodeToString(sum[:]), digest[7:]) {
		return nil, fmt.Errorf("SHA-256 mismatch for %s", url)
	}
	return data, nil
}

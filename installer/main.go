package main

import (
	"bufio"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"runtime"
	"strconv"
	"strings"
)

func main() {
	in := bufio.NewReader(os.Stdin)
	interactive := len(os.Args) == 1
	err := run(os.Args[1:], in)
	if err != nil && !errors.Is(err, flag.ErrHelp) {
		fmt.Fprintln(os.Stderr, err)
	}
	if interactive && runtime.GOOS == "windows" {
		fmt.Print("\nPress Enter to close. ")
		_, _ = in.ReadString('\n')
	}
	if err != nil && !errors.Is(err, flag.ErrHelp) {
		os.Exit(1)
	}
}

func run(args []string, in *bufio.Reader) error {
	command := ""
	if len(args) > 0 && !strings.HasPrefix(args[0], "-") {
		command, args = args[0], args[1:]
	}
	cfg := flag.NewFlagSet("onirism-vr-installer", flag.ContinueOnError)
	gameArg := cfg.String("game", "", "Onirism game directory")
	packageArg := cfg.String("package", "", "local release ZIP for an offline mod install")
	yes := cfg.Bool("yes", false, "install without prompting")
	noSetup := cfg.Bool("no-steam-setup", false, "skip editing Steam launch options")
	cfg.Usage = func() {
		fmt.Fprintln(cfg.Output(), "Usage: onirism-vr-installer [install|status|setup] [options]")
		cfg.PrintDefaults()
	}
	if err := cfg.Parse(args); err != nil {
		return err
	}
	if cfg.NArg() != 0 {
		return fmt.Errorf("unexpected argument %q", cfg.Arg(0))
	}
	if command != "" && command != "install" && command != "status" && command != "setup" {
		return fmt.Errorf("unknown command %q", command)
	}

	game, err := chooseGame(*gameArg, in)
	if err != nil {
		return err
	}
	fmt.Println("Onirism VR")
	fmt.Println("Game folder:", game)
	data, _ := os.ReadFile(filepath.Join(game, filepath.FromSlash(receipt)))
	installed := strings.TrimSpace(string(data))
	if installed == "" {
		if _, err := os.Stat(filepath.Join(game, filepath.FromSlash(pluginDir+"OnirismVR.dll"))); err == nil {
			installed = "manual installation"
		} else {
			installed = "none"
		}
	}
	fmt.Println("Installed:", installed)

	if command == "" {
		fmt.Println("\n1. Install or update\n2. Set up Steam launch options\n3. Quit")
		switch answer(in, "Choice: ") {
		case "1":
			command = "install"
		case "2":
			command = "setup"
		default:
			return nil
		}
	}
	if command == "setup" {
		return setupSteam(game)
	}

	tag := ""
	var remote asset
	if *packageArg == "" || command == "status" {
		tag, remote, err = latestRelease()
		if err != nil {
			return err
		}
		fmt.Println("Latest:", tag)
	}
	if command == "status" {
		return nil
	}
	if running("Onirism.exe") {
		return errors.New("close Onirism before installing or updating")
	}
	if !*yes && !strings.EqualFold(answer(in, "Install or update in this folder? [y/N] "), "y") {
		return nil
	}
	var payload []byte
	if *packageArg != "" {
		payload, err = readPackage(*packageArg)
		tag = "local ZIP (" + filepath.Base(*packageArg) + ")"
	} else {
		fmt.Println("Downloading", remote.Name)
		payload, err = verifiedDownload(remote.URL, remote.Digest)
	}
	if err != nil {
		return err
	}
	if err = install(game, payload, tag); err != nil {
		return err
	}
	fmt.Println("Onirism VR installed:", tag)
	if *noSetup {
		return nil
	}

	if running("steam") && !*yes {
		fmt.Println("Exit Steam completely, then press Enter to configure launch options. Type skip to leave Steam settings alone.")
		line, err := in.ReadString('\n')
		if err != nil || strings.TrimSpace(line) != "" {
			return nil
		}
	}
	if err := setupSteam(game); err != nil {
		return fmt.Errorf("mod files installed, Steam setup incomplete: %w", err)
	}
	return nil
}

func chooseGame(explicit string, in *bufio.Reader) (string, error) {
	if explicit != "" {
		return gameFolder(explicit)
	}
	if executable, err := os.Executable(); err == nil {
		if game, err := gameFolder(filepath.Dir(executable)); err == nil {
			return game, nil
		}
	}
	games := findGames()
	if len(games) == 1 {
		return games[0], nil
	}
	for i, dir := range games {
		fmt.Printf("%d. %s\n", i+1, dir)
	}
	input := answer(in, "Enter the Onirism folder or a listed number: ")
	if n, err := strconv.Atoi(input); err == nil && n >= 1 && n <= len(games) {
		return games[n-1], nil
	}
	return gameFolder(input)
}

func answer(in *bufio.Reader, prompt string) string {
	fmt.Print(prompt)
	line, _ := in.ReadString('\n')
	return strings.TrimSpace(line)
}

func readPackage(name string) ([]byte, error) {
	f, err := os.Open(name)
	if err != nil {
		return nil, err
	}
	defer f.Close()
	data, err := io.ReadAll(io.LimitReader(f, maxPackage+1))
	if err == nil && len(data) > maxPackage {
		err = fmt.Errorf("ZIP exceeds size limit")
	}
	return data, err
}

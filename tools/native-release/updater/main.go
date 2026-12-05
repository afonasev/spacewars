package main

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sync"
	"time"
)

func platformID() string {
	if runtime.GOOS == "windows" {
		return "windows-x64"
	}
	return "macos-universal"
}
func executableName(s string) string {
	if runtime.GOOS == "windows" {
		return s + ".exe"
	}
	return s
}
func hostRoot(exe string) (string, error) {
	p := filepath.Dir(exe)
	if !hashOK(filepath.Base(p)) || filepath.Base(filepath.Dir(p)) != "releases" {
		return "", errors.New("helper must run from installed release")
	}
	return filepath.Dir(filepath.Dir(p)), nil
}

var restartRequested = errors.New("restart requested")
var crashAfterReady = errors.New("game failed after readiness")

func main() {
	if e := run(); e != nil {
		if errors.Is(e, restartRequested) {
			os.Exit(11)
		}
		if errors.Is(e, crashAfterReady) {
			os.Exit(12)
		}
		fmt.Fprintln(os.Stderr, e)
		os.Exit(1)
	}
}
func run() error {
	if len(os.Args) == 5 && os.Args[1] == "--install-payload" {
		return installPayload(os.Args[2], os.Args[3], os.Args[4])
	}
	if len(os.Args) == 5 && os.Args[1] == "--sign-document" {
		return signDocument(os.Args[2], os.Args[3], os.Args[4])
	}
	if len(os.Args) == 5 && os.Args[1] == "--verify-package" {
		return verifyPackageFile(os.Args[2], os.Args[3], os.Args[4])
	}
	if len(os.Args) > 1 && os.Args[1] == "--pack" {
		return pack(os.Args[2:])
	}
	if len(os.Args) == 3 && os.Args[1] == "--keygen" {
		return keygen(os.Args[2])
	}
	exe, e := os.Executable()
	if e != nil {
		return e
	}
	exe, e = filepath.EvalSymlinks(exe)
	if e != nil {
		return e
	}
	if len(os.Args) == 3 && os.Args[1] == "--activate" {
		return activateInstalled(filepath.Dir(exe), os.Args[2], platformID())
	}
	if len(os.Args) > 1 && (os.Args[1] == "--apply" || os.Args[1] == "--rollback") {
		root, e := hostRoot(exe)
		if e != nil {
			return e
		}
		if os.Args[1] == "--rollback" {
			unlock, e := acquireApplyLock(root)
			if e != nil {
				return e
			}
			defer unlock()
			a, e := readActive(root)
			if e != nil {
				return e
			}
			if !hashOK(a.Previous) {
				return errors.New("no recovery release")
			}
			if _, e = installed(root, a.Previous, platformID()); e != nil {
				return e
			}
			return atomicJSON(filepath.Join(root, "active.json"), Active{ID: a.Previous})
		}
		if len(os.Args) != 3 {
			return errors.New("missing stage")
		}
		return applyStage(root, os.Args[2], platformID())
	}
	if len(os.Args) > 1 && os.Args[1] == "--host" {
		root, e := hostRoot(exe)
		if e != nil {
			return e
		}
		return host(root, exe)
	}
	root := filepath.Dir(exe)
	if runtime.GOOS == "darwin" {
		seed := filepath.Join(filepath.Dir(root), "Resources")
		base, e := os.UserConfigDir()
		if e != nil {
			return e
		}
		root = filepath.Join(base, "Spacewars", storeNamespace())
		if e = seedMacStore(seed, root); e != nil {
			return e
		}
	}
	for {
		a, e := readActive(root)
		if e != nil {
			return e
		}
		m, verifyError := installed(root, a.ID, platformID())
		if verifyError == nil {
			verifyError = verifyReleaseFiles(root, m)
		}
		if verifyError != nil {
			if e = recoverPrevious(root, a); e != nil {
				return verifyError
			}
			continue
		}
		c := exec.Command(filepath.Join(root, "releases", a.ID, executableName("UpdateHost")), append([]string{"--host"}, applicationArgs(os.Args[1:])...)...)
		c.Stdout = os.Stdout
		c.Stderr = os.Stderr
		e = c.Run()
		var exited *exec.ExitError
		if errors.As(e, &exited) && exited.ExitCode() == 11 {
			continue
		}
		if errors.As(e, &exited) && exited.ExitCode() == 12 {
			return nil
		}
		if e != nil && hashOK(a.Previous) {
			if recoverPrevious(root, a) == nil {
				continue
			}
		}
		return e
	}
}
func recoverPrevious(root string, a Active) error {
	if !hashOK(a.Previous) {
		return errors.New("no previous signed release")
	}
	m, e := installed(root, a.Previous, platformID())
	if e != nil {
		return e
	}
	if e = verifyReleaseFiles(root, m); e != nil {
		return e
	}
	if base, e := os.UserCacheDir(); e == nil {
		dir := filepath.Join(base, "Spacewars", storeNamespace())
		_ = os.MkdirAll(dir, 0700)
		_ = os.WriteFile(filepath.Join(dir, "last-error.txt"), []byte("candidate bootstrap failed"), 0600)
	}
	return rollbackWithPermission(filepath.Join(root, "releases", a.Previous, executableName("UpdateHost")))
}

type Status struct {
	Notice        string `json:"notice"`
	Version       string `json:"version"`
	ReleaseDate   string `json:"release_date,omitempty"`
	Available     string `json:"available"`
	AvailableDate string `json:"available_date,omitempty"`
	State         string `json:"state"`
	Error         string `json:"error"`
	Done          int64  `json:"done"`
	Total         int64  `json:"total"`
	highlight     string
}

var discoverForHost = candidate
var stageForHost = stageUpdateContext
var applyForHost = applyWithPermission

func host(root, exe string) error {
	platform := platformID()
	a, e := readActive(root)
	if e != nil {
		return e
	}
	current, e := installed(root, a.ID, platform)
	if e != nil {
		return e
	}
	cacheBase, e := os.UserCacheDir()
	if e != nil {
		return e
	}
	cache := filepath.Join(cacheBase, "Spacewars", storeNamespace(), digest([]byte(root)))
	if e = os.MkdirAll(cache, 0700); e != nil {
		return e
	}
	releaseHost, e := acquireHostLock(root, cache)
	if e != nil {
		fmt.Fprintln(os.Stderr, "Spacewars host is busy:", e)
		return crashAfterReady
	}
	defer releaseHost()
	launcher, e := launcherForHost(launcherRelease(root, a.ID))
	if e != nil {
		return fmt.Errorf("launcher view: %w", e)
	}
	if launcher != nil {
		defer launcher.close()
	}
	pendingStage := ""
	if pending, e := readPending(root, cache); e == nil {
		if _, skip := os.Stat(filepath.Join(cache, "skip-pending-once")); skip == nil || launcher != nil {
			_ = os.Remove(filepath.Join(cache, "skip-pending-once"))
			pendingStage = pending
		} else {
			if e = applyForHost(exe, pending); e == nil {
				_ = os.Remove(filepath.Join(cache, "pending.json"))
				return restartBootstrap(root)
			}
			_ = os.WriteFile(filepath.Join(cache, "last-error.txt"), []byte(e.Error()), 0600)
			pendingStage = pending
		}
	}
	tokenBytes := make([]byte, 32)
	if _, e = rand.Read(tokenBytes); e != nil {
		return e
	}
	token := hex.EncodeToString(tokenBytes)
	listener, e := net.Listen("tcp", "127.0.0.1:0")
	if e != nil {
		return e
	}
	var mu sync.Mutex
	status := Status{Version: current.Version, ReleaseDate: current.ReleaseDate, State: "checking"}
	if _, e := os.Stat(filepath.Join(cache, "last-error.txt")); e == nil {
		status.Notice = "Предыдущее обновление не удалось. Рабочая версия сохранена."
		_ = os.Remove(filepath.Join(cache, "last-error.txt"))
	}
	var next Manifest
	var raw []byte
	stage := pendingStage
	if stage != "" {
		status.State = "prepared"
		if b, e := os.ReadFile(filepath.Join(stage, "manifest.json")); e == nil {
			if m, e := verifyEnvelope(b, platform); e == nil {
				status.Available = m.Version
				status.AvailableDate = m.ReleaseDate
			}
		}
	}
	commit := false
	ready := false
	playerReady := make(chan struct{})
	menu := false
	var downloadCancel context.CancelFunc
	var downloadDone chan struct{}
	paused := false
	var historyCancel context.CancelFunc
	var historyDone chan struct{}
	beginDownload := func() {
		ctx, cancel := context.WithCancel(context.Background())
		downloadCancel = cancel
		downloadDone = make(chan struct{})
		finished := downloadDone
		status.State = "downloading"
		status.Done = 0
		status.Total = 0
		status.Error = ""
		paused = false
		m, b := next, append([]byte(nil), raw...)
		go func() {
			defer close(finished)
			s, err := stageForHost(ctx, root, cache, m, b, func(d, t int64) { mu.Lock(); status.Done = d; status.Total = t; mu.Unlock() })
			mu.Lock()
			defer mu.Unlock()
			downloadCancel = nil
			if ctx.Err() != nil {
				if paused {
					status.State = "paused"
				} else {
					status.State = "available"
				}
				return
			}
			if err != nil {
				status.State = "error"
				status.Error = err.Error()
				return
			}
			if err = writePending(root, cache, s, m, b); err != nil {
				status.State = "error"
				status.Error = err.Error()
				return
			}
			stage = s
			status.State = "prepared"
		}()
	}
	// Caller holds mu. Cancellation is acknowledged before allowing match entry.
	stopDownload := func(pause bool) {
		if downloadCancel == nil {
			return
		}
		paused = pause
		downloadCancel()
		done := downloadDone
		mu.Unlock()
		<-done
		mu.Lock()
	}
	defer func() { mu.Lock(); stopDownload(false); mu.Unlock() }()

	check := func() {
		b, m, err := discoverForHost(platform)
		mu.Lock()
		defer mu.Unlock()
		if status.State != "checking" {
			return
		}
		if err != nil {
			status.State = "offline"
			status.Error = err.Error()
			return
		}
		if m.Sequence > current.Sequence && newerVersion(m.Version, current.Version) {
			if err = rememberHighest(cache, m); err != nil {
				status.State = "error"
				status.Error = err.Error()
				return
			}
			next = m
			raw = b
			status.Available = m.Version
			status.AvailableDate = m.ReleaseDate
			status.highlight = m.releaseHighlight
			status.State = "available"
		} else {
			status.State = "current"
		}
	}
	mux := http.NewServeMux()
	mux.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("Authorization") != "Bearer "+token {
			http.Error(w, "unauthorized", 401)
			return
		}
		w.Header().Set("Content-Type", "application/json")
		w.Header().Set("Cache-Control", "no-store")
		mu.Lock()
		defer mu.Unlock()
		switch r.URL.Path {
		case "/status":
			if r.Method != "GET" {
				http.Error(w, "method", 405)
				return
			}
		case "/ready":
			if r.Method != "POST" {
				http.Error(w, "method", 405)
				return
			}
			if !ready {
				ready = true
				close(playerReady)
			}
			menu = true
			if paused && status.State == "paused" {
				beginDownload()
			}
		case "/play":
			if r.Method != "POST" || status.State == "applying" {
				http.Error(w, "busy", 409)
				return
			}
			menu = false
			stopDownload(true)
			if historyCancel != nil {
				historyCancel()
				done := historyDone
				mu.Unlock()
				<-done
				mu.Lock()
			}
		case "/menu":
			if r.Method != "POST" {
				http.Error(w, "method", 405)
				return
			}
			menu = true
			if paused && status.State == "paused" {
				beginDownload()
			}
		case "/update":
			if r.Method != "POST" || !menu || status.State != "available" && status.State != "error" || next.Sequence <= current.Sequence {
				http.Error(w, "unavailable", 409)
				return
			}
			beginDownload()
		case "/cancel":
			if r.Method != "POST" || (status.State != "downloading" && status.State != "paused") {
				http.Error(w, "unavailable", 409)
				return
			}
			stopDownload(false)
			paused = false
			status.State = "available"
		case "/history", "/history-image":
			if r.Method != "GET" || !menu {
				http.Error(w, "menu only", 409)
				return
			}
			if historyCancel != nil {
				historyCancel()
				pending := historyDone
				mu.Unlock()
				<-pending
				mu.Lock()
			}
			ctx, cancel := context.WithCancel(r.Context())
			historyCancel = cancel
			historyDone = make(chan struct{})
			done := historyDone
			mu.Unlock()
			var history ReleaseHistory
			var media []byte
			var err error
			if r.URL.Path == "/history" {
				history, err = cachedHistory(ctx, root, current.Version)
			} else {
				media, err = historyImage(ctx, root, current.Version, r.URL.Query().Get("version"), r.URL.Query().Get("asset"))
			}
			mu.Lock()
			cancel()
			historyCancel = nil
			close(done)
			if err != nil {
				http.Error(w, err.Error(), 502)
				return
			}
			if r.URL.Path == "/history-image" {
				w.Header().Set("Content-Type", "image/png")
				_, _ = w.Write(media)
			} else {
				_ = json.NewEncoder(w).Encode(history)
			}
			return
		case "/commit":
			if r.Method != "POST" || !menu || status.State != "prepared" {
				http.Error(w, "not prepared", 409)
				return
			}
			commit = true
			status.State = "applying"
		default:
			http.NotFound(w, r)
			return
		}
		_ = json.NewEncoder(w).Encode(status)
	})
	server := &http.Server{Handler: mux, ReadHeaderTimeout: 5 * time.Second}
	go server.Serve(listener)
	defer server.Close()
	if status.State == "checking" {
		go check()
	}
	running := false
	if launcher != nil {
		viewStop := make(chan struct{})
		defer close(viewStop)
		go func() {
			tick := time.NewTicker(200 * time.Millisecond)
			defer tick.Stop()
			for {
				mu.Lock()
				v := launcherView(status, running)
				mu.Unlock()
				if launcher.send(v) != nil {
					return
				}
				select {
				case <-tick.C:
				case <-viewStop:
					return
				case <-launcher.closed:
					return
				}
			}
		}()
	}
	for {
		if launcher != nil {
			mu.Lock()
			menu = true
			ready = false
			playerReady = make(chan struct{})
			commit = false
			if paused && status.State == "paused" {
				beginDownload()
			}
			mu.Unlock()
			for {
				select {
				case <-launcher.closed:
					return launcher.err
				case action := <-launcher.actions:
					mu.Lock()
					if action == "play" {
						menu = false
						stopDownload(true)
						running = true
						mu.Unlock()
						goto launchPlayer
					}
					switch status.State {
					case "available", "error":
						if next.Sequence > current.Sequence {
							beginDownload()
						}
					case "downloading", "paused":
						stopDownload(false)
						paused = false
						status.State = "available"
					case "prepared":
						status.State = "applying"
						prepared := stage
						mu.Unlock()
						applyErr := applyForHost(exe, prepared)
						mu.Lock()
						if applyErr == nil {
							mu.Unlock()
							_ = os.Remove(filepath.Join(cache, "pending.json"))
							return restartBootstrap(root)
						}
						status.State = "prepared"
						status.Notice = "Не удалось установить обновление. Попробуйте снова."
					}
					mu.Unlock()
				}
			}
		}
	launchPlayer:
		game := exec.Command(filepath.Join(root, "releases", a.ID, filepath.FromSlash(current.Entry)), applicationArgs(os.Args[1:])...)
		game.Env = append(os.Environ(), "SPACEWARS_UPDATE_ENDPOINT=http://"+listener.Addr().String(), "SPACEWARS_UPDATE_TOKEN="+token)
		game.Stdout = os.Stdout
		game.Stderr = os.Stderr
		if e = game.Start(); e != nil {
			if launcher == nil {
				return e
			}
			mu.Lock()
			running = false
			status.Notice = "Не удалось запустить игру. Попробуйте снова."
			mu.Unlock()
			continue
		}
		exit := make(chan error, 1)
		go func() { exit <- game.Wait() }()
		timer := time.NewTimer(90 * time.Second)
		var gameErr error
		readiness := (<-chan struct{})(playerReady)
	waitPlayer:
		for {
			select {
			case gameErr = <-exit:
				break waitPlayer
			case <-timer.C:
				mu.Lock()
				ok := ready
				mu.Unlock()
				if !ok {
					_ = game.Process.Kill()
				}
				gameErr = <-exit
				break waitPlayer
			case <-readiness:
				readiness = nil
				if launcher != nil {
					launcher.close()
				}
			}
		}
		timer.Stop()
		mu.Lock()
		doCommit, healthy := commit, ready
		preparedStage := stage
		mu.Unlock()
		if preparedStage != "" && healthy && gameErr == nil {
			if e = applyForHost(exe, preparedStage); e != nil {
				_ = os.WriteFile(filepath.Join(cache, "last-error.txt"), []byte(e.Error()), 0600)
			} else {
				_ = os.Remove(filepath.Join(cache, "pending.json"))
			}
			if doCommit {
				if e != nil {
					_ = os.WriteFile(filepath.Join(cache, "skip-pending-once"), []byte("1"), 0600)
				}
				return restartBootstrap(root)
			}
			return nil
		}
		if gameErr != nil && !healthy && hashOK(a.Previous) {
			if e = rollbackWithPermission(exe); e != nil {
				return fmt.Errorf("bootstrap recovery failed: %w", e)
			}
			return restartBootstrap(root)
		}
		if launcher == nil || healthy {
			return classifyPlayerExit(healthy, gameErr)
		}
		mu.Lock()
		running = false
		if gameErr != nil {
			status.Notice = "Игра завершилась с ошибкой. Можно запустить снова."
		}
		// No click made while the Player was alive may launch another Player.
		for len(launcher.actions) > 0 {
			<-launcher.actions
		}
		mu.Unlock()
	}
}
func classifyPlayerExit(ready bool, err error) error {
	if ready && err != nil {
		return crashAfterReady
	}
	return err
}
func restartBootstrap(root string) error { return restartRequested }

// Internal helper switches are never forwarded to Unity; application flags survive restarts.
func applicationArgs(args []string) []string {
	result := []string{}
	for _, arg := range args {
		if arg != "--host" {
			result = append(result, arg)
		}
	}
	return result
}

package main

import (
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"encoding/base64"
	"errors"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestLauncherMinimalStates(t *testing.T) {
	for _, s := range []Status{{State: "current", Version: "1"}, {State: "offline", Version: "1", Error: "network"}, {State: "checking", Version: "1"}} {
		v := launcherView(s, false)
		if v.Primary != "Играть сейчас" || v.Secondary != "" || v.Busy {
			t.Fatalf("installed game must remain playable: %+v", v)
		}
	}
	v := launcherView(Status{State: "downloading", Total: 10, Done: 6}, false)
	if v.Progress != 60 || v.Secondary != "Отменить" {
		t.Fatal(v)
	}
	v = launcherView(Status{State: "prepared", Available: "2"}, false)
	if v.Secondary != "Установить" {
		t.Fatal(v)
	}
	v = launcherView(Status{State: "available", Available: "2"}, true)
	if !v.Busy || v.Secondary != "" || v.Message != "Доступна новая версия 2 · дата не указана" {
		t.Fatal(v)
	}
}
func TestLauncherVersionDatesAndDiscoveryTruth(t *testing.T) {
	for _, tt := range []struct{ state, message, title string }{
		{"checking", "Проверка обновлений…", "Проверяем обновления"},
		{"offline", "Не удалось проверить обновления", "Проверка недоступна"},
		{"current", "Последняя версия — проверено", "Игра готова к запуску"},
		{"available", "Доступна новая версия 1.0.1 от 04.11.2026", "Доступно обновление"},
		{"prepared", "Готова к установке версия 1.0.1 от 04.11.2026", "Обновление готово"},
	} {
		for _, running := range []bool{false, true} {
			v := launcherView(Status{State: tt.state, Version: "1.0.0", ReleaseDate: "2026-11-03", Available: "1.0.1", AvailableDate: "2026-11-04"}, running)
			wantVersion := "Текущая версия 1.0.0 от 03.11.2026"
			if channel == "test" {
				wantVersion += " · test"
			}
			if v.Version != wantVersion || v.Message != tt.message {
				t.Fatalf("%s running=%v: %+v", tt.state, running, v)
			}
			wantTitle := tt.title
			if running {
				wantTitle = "Spacewars запущена"
			}
			if v.Title != wantTitle {
				t.Fatalf("%s: title %q", tt.state, v.Title)
			}
			if running && (!v.Busy || v.Secondary != "") {
				t.Fatal(v)
			}
		}
	}
	for _, date := range []string{"", "not-a-date", "2026-02-30"} {
		if got := launcherReleaseLabel("1", date); got != "1 · дата не указана" {
			t.Fatal(got)
		}
	}
}
func TestPanoramaReleaseHighlightAndProgress(t *testing.T) {
	body := "## Русский\r\n### Главное для игроков\r\n#### Карты\r\n- Новая карта — подробности.\r\n### Всё остальное\r\n- Другая запись"
	highlight := launcherReleaseHighlight(body)
	if highlight != "Новая карта" || launcherReleaseHighlight("## Русский\n- Обычная запись") != "" {
		t.Fatalf("unexpected featured release item: %q", highlight)
	}
	if got := launcherReleaseHighlight("### Главное для игроков\n- Первая фраза. Подробное описание."); got != "Первая фраза." {
		t.Fatal(got)
	}
	longBody := "### Главное для игроков\n- " + strings.Repeat("Карта ", 40)
	if len([]rune(launcherReleaseHighlight(longBody))) > 116 {
		t.Fatal("panoramic highlight must fit a short label")
	}
	status := Status{State: "available", Version: "1.0.0", Available: "1.0.1", AvailableDate: "2026-11-04", highlight: highlight}
	v := launcherView(status, false)
	if v.Release != "v1.0.1" || v.Detail != "Дата выпуска · 04.11.2026" || v.Highlight != highlight || v.ShowProgress {
		t.Fatal(v)
	}
	status.Notice = "Рабочая версия сохранена."
	v = launcherView(status, false)
	if v.Highlight != "" || !strings.HasPrefix(v.Message, status.Notice) {
		t.Fatal(v)
	}
	status.State = "downloading"
	v = launcherView(status, false)
	if !v.ShowProgress || v.Release != "v1.0.1" || v.Secondary != "Отменить" {
		t.Fatal(v)
	}
	v = launcherView(Status{State: "current"}, false)
	if v.Release != "" || v.Highlight != "" || v.ShowProgress {
		t.Fatal(v)
	}
}

func TestLauncherClosesOnReadinessAndLetsPlayerExitNormally(t *testing.T) {
	for _, scenario := range []string{"ordinary", "close-during-startup", "retry-before-readiness"} {
		t.Run(scenario, func(t *testing.T) {
			oldLauncher, oldDiscover, oldChannel, oldKey := launcherForHost, discoverForHost, channel, publicKey
			defer func() {
				launcherForHost = oldLauncher
				discoverForHost = oldDiscover
				channel = oldChannel
				publicKey = oldKey
			}()
			channel = "test"
			root := t.TempDir()
			t.Setenv("SPACEWARS_LAUNCHER_FIXTURE", root)
			t.Setenv("SPACEWARS_LAUNCHER_SCENARIO", scenario)
			base, _ := os.UserCacheDir()
			defer os.RemoveAll(filepath.Join(base, "Spacewars", storeNamespace(), digest([]byte(root))))
			pub, key, _ := ed25519.GenerateKey(rand.Reader)
			publicKey = base64.StdEncoding.EncodeToString(pub)
			script := []byte(`#!/usr/bin/env python3
import os,pathlib,sys,urllib.request,time
p=pathlib.Path(os.environ['SPACEWARS_LAUNCHER_FIXTURE'])
count=p/'count'; n=int(count.read_text())+1 if count.exists() else 1;count.write_text(str(n))
if n==1 and os.environ['SPACEWARS_LAUNCHER_SCENARIO']=='retry-before-readiness':sys.exit(1)
(p/'started').touch()
def await_file(name):
 for _ in range(500):
  if (p/name).exists():return
  time.sleep(.01)
 raise RuntimeError('fixture timeout: '+name)
await_file('allow-ready')
r=urllib.request.Request(os.environ['SPACEWARS_UPDATE_ENDPOINT']+'/ready',method='POST',headers={'Authorization':'Bearer '+os.environ['SPACEWARS_UPDATE_TOKEN']})
urllib.request.urlopen(r).read()
(p/'ready').touch()
await_file('exit')
(p/'exited').touch()
`)
			m := sample()
			m.Platform = platformID()
			m.Files[0].Size = int64(len(script))
			m.Files[0].Hash = digest(script)
			m.Files[0].Chunks = []Chunk{{Hash: digest(script), Size: int64(len(script))}}
			release := launcherRelease(root, m.ID)
			os.MkdirAll(release, 0755)
			os.WriteFile(filepath.Join(release, m.Entry), script, 0755)
			os.WriteFile(filepath.Join(release, "manifest.json"), signWith(m, key), 0644)
			atomicJSON(filepath.Join(root, "active.json"), Active{ID: m.ID})
			discoverForHost = func(string) ([]byte, Manifest, error) { return nil, Manifest{}, errors.New("offline fixture") }
			driver := `import sys,json,pathlib,os
p=pathlib.Path(os.environ['SPACEWARS_LAUNCHER_FIXTURE']); scenario=os.environ['SPACEWARS_LAUNCHER_SCENARIO']; phase=0
for line in sys.stdin:
 s=json.loads(line)
 if phase==0:
  assert not (p/'count').exists(), 'Player started without Play'
  print('play',flush=True);phase=1
 elif phase==1 and scenario=='retry-before-readiness' and not s['busy'] and s['message'].startswith('Игра завершилась с ошибкой'):
  assert (p/'count').read_text()=='1'
  (p/'retry-offered').touch();print('play',flush=True);phase=2
 elif s['busy'] and (p/'started').exists():
  (p/'view-during-startup').touch()
  if scenario=='close-during-startup':break
  if scenario=='ordinary' and phase==1:
   print('play',flush=True);print('secondary',flush=True);phase=2
 elif (p/'exited').exists():break
(p/'view-closed').touch()
`
			launcherForHost = func(string) (*desktopLauncher, error) {
				return startLauncherCommand(exec.Command("python3", "-u", "-c", driver))
			}
			done := make(chan struct{})
			var hostErr error
			go func() {
				hostErr = host(root, filepath.Join(release, "UpdateHost"))
				close(done)
			}()
			mark := func(name string) {
				if err := os.WriteFile(filepath.Join(root, name), nil, 0600); err != nil {
					t.Error(err)
				}
			}
			defer func() {
				mark("allow-ready")
				mark("exit")
				select {
				case <-done:
				case <-time.After(8 * time.Second):
					t.Error("host timeout")
				}
			}()
			await := func(name string) {
				deadline := time.NewTimer(5 * time.Second)
				defer deadline.Stop()
				for {
					if _, err := os.Stat(filepath.Join(root, name)); err == nil {
						return
					}
					select {
					case <-done:
						t.Fatalf("host exited before %s: %v", name, hostErr)
					case <-deadline.C:
						t.Fatalf("fixture did not reach %s", name)
					case <-time.After(10 * time.Millisecond):
					}
				}
			}
			await("view-during-startup")
			if scenario == "close-during-startup" {
				await("view-closed")
			} else if _, err := os.Stat(filepath.Join(root, "view-closed")); err == nil {
				t.Fatal("launcher closed before Player readiness")
			}
			mark("allow-ready")
			await("ready")
			await("view-closed")
			select {
			case <-done:
				t.Fatalf("closing the launcher terminated Player: %v", hostErr)
			default:
			}
			mark("exit")
			select {
			case <-done:
				if hostErr != nil {
					t.Fatal(hostErr)
				}
			case <-time.After(8 * time.Second):
				t.Fatal("normal Player exit did not finish the host")
			}
			if _, err := os.Stat(filepath.Join(root, "exited")); err != nil {
				t.Fatal("Player did not exit normally", err)
			}
			count, err := os.ReadFile(filepath.Join(root, "count"))
			want := "1"
			if scenario == "retry-before-readiness" {
				want = "2"
				if _, err := os.Stat(filepath.Join(root, "retry-offered")); err != nil {
					t.Fatal("launch failure did not leave the Play action available", err)
				}
			}
			if err != nil || string(count) != want {
				t.Fatalf("Player launches: got %q, want %s: %v", count, want, err)
			}
		})
	}
}

func TestLauncherInstallBeforePlayer(t *testing.T) {
	oldLauncher, oldDiscover, oldStage, oldApply, oldChannel, oldKey := launcherForHost, discoverForHost, stageForHost, applyForHost, channel, publicKey
	defer func() {
		launcherForHost = oldLauncher
		discoverForHost = oldDiscover
		stageForHost = oldStage
		applyForHost = oldApply
		channel = oldChannel
		publicKey = oldKey
	}()
	channel = "test"
	root := t.TempDir()
	t.Setenv("SPACEWARS_LAUNCHER_FIXTURE", root)
	base, _ := os.UserCacheDir()
	defer os.RemoveAll(filepath.Join(base, "Spacewars", storeNamespace(), digest([]byte(root))))
	pub, key, _ := ed25519.GenerateKey(rand.Reader)
	publicKey = base64.StdEncoding.EncodeToString(pub)
	current := sample()
	current.Platform = platformID()
	release := launcherRelease(root, current.ID)
	os.MkdirAll(release, 0755)
	os.WriteFile(filepath.Join(release, "manifest.json"), signWith(current, key), 0644)
	atomicJSON(filepath.Join(root, "active.json"), Active{ID: current.ID})
	next := transportSample()
	next.Platform = platformID()
	next.Sequence = current.Sequence + 1
	next.Version = "1.0.1"
	raw := signWith(next, key)
	discoverForHost = func(string) ([]byte, Manifest, error) { return raw, next, nil }
	stageForHost = func(ctx context.Context, root, cache string, m Manifest, b []byte, progress func(int64, int64)) (string, error) {
		progress(6, 10)
		stage := filepath.Join(cache, "stage")
		os.MkdirAll(stage, 0700)
		os.WriteFile(filepath.Join(stage, "manifest.json"), b, 0600)
		return stage, nil
	}
	applied := 0
	applyForHost = func(exe, stage string) error {
		applied++
		if applied == 1 {
			return errors.New("denied fixture")
		}
		return nil
	}
	driver := `import sys,json,pathlib,os
p=pathlib.Path(os.environ['SPACEWARS_LAUNCHER_FIXTURE']);phase=0
for line in sys.stdin:
 s=json.loads(line)
 assert not s['busy'] or s['message']=='Установка…'
 if phase==0 and s['secondary'].startswith('Обновить'):
  print('secondary',flush=True);phase=1
 elif phase==1 and s['secondary'].startswith('Установить'):
  print('secondary',flush=True);phase=2
 elif phase==2 and s['message'].startswith('Не удалось установить'):
  (p/'retry-verified').write_text('old version remains playable')
  assert s['primary']=='Играть сейчас' and not s['busy']
  print('secondary',flush=True);phase=3
`
	launcherForHost = func(string) (*desktopLauncher, error) {
		return startLauncherCommand(exec.Command("python3", "-u", "-c", driver))
	}
	if err := host(root, filepath.Join(release, "UpdateHost")); !errors.Is(err, restartRequested) {
		t.Fatalf("expected bootstrap restart after install: %v", err)
	}
	if applied != 2 {
		t.Fatalf("apply/retry count: %d", applied)
	}
	if _, err := os.Stat(filepath.Join(root, "retry-verified")); err != nil {
		t.Fatal(err)
	}
	a, err := readActive(root)
	if err != nil || a.ID != current.ID {
		t.Fatal("host changed pointer outside privileged apply", err)
	}
}

// A durable staged update must never apply before the native window asks.
func TestLauncherPendingRequiresExplicitInstall(t *testing.T) {
	oldLauncher, oldApply, oldChannel, oldKey := launcherForHost, applyForHost, channel, publicKey
	defer func() {
		launcherForHost = oldLauncher
		applyForHost = oldApply
		channel = oldChannel
		publicKey = oldKey
	}()
	channel = "test"
	root := t.TempDir()
	t.Setenv("SPACEWARS_LAUNCHER_FIXTURE", root)
	base, _ := os.UserCacheDir()
	cache := filepath.Join(base, "Spacewars", storeNamespace(), digest([]byte(root)))
	defer os.RemoveAll(cache)
	pub, key, _ := ed25519.GenerateKey(rand.Reader)
	publicKey = base64.StdEncoding.EncodeToString(pub)
	current := sample()
	current.Platform = platformID()
	release := launcherRelease(root, current.ID)
	os.MkdirAll(release, 0755)
	os.WriteFile(filepath.Join(release, "manifest.json"), signWith(current, key), 0644)
	atomicJSON(filepath.Join(root, "active.json"), Active{ID: current.ID})
	next := transportSample()
	next.Platform = platformID()
	next.Sequence = current.Sequence + 1
	next.Version = "1.0.1"
	next.ID = digest([]byte("pending-launcher-update"))
	next.Transport.Tag = "v1.0.1"
	next.Transport.Asset = "Spacewars-1.0.1-" + next.Platform + ".pack"
	raw := signWith(next, key)
	stage := filepath.Join(cache, "staged", next.ID)
	os.MkdirAll(stage, 0700)
	os.WriteFile(filepath.Join(stage, "manifest.json"), raw, 0600)
	if err := writePending(root, cache, stage, next, raw); err != nil {
		t.Fatal(err)
	}
	if _, err := readPending(root, cache); err != nil {
		t.Fatal("invalid pending fixture", err)
	}
	calls := 0
	applyForHost = func(exe, stage string) error {
		calls++
		if _, err := os.Stat(filepath.Join(root, "consented")); err != nil {
			t.Error("applied without visible consent")
		}
		return errors.New("denied UAC fixture")
	}
	driver := `import sys,json,pathlib,os
p=pathlib.Path(os.environ['SPACEWARS_LAUNCHER_FIXTURE']);phase=0
for line in sys.stdin:
 s=json.loads(line)
 if phase==0:
  assert s['secondary']=='Установить' and not s['busy'],s
  (p/'consented').write_text('explicit install')
  print('secondary',flush=True);phase=1
 elif s['message'].startswith('Не удалось установить'):
  assert s['primary']=='Играть сейчас' and not s['busy']
  (p/'retry-visible').write_text('ok');break
`
	launcherForHost = func(string) (*desktopLauncher, error) {
		return startLauncherCommand(exec.Command("python3", "-u", "-c", driver))
	}
	if err := host(root, filepath.Join(release, "UpdateHost")); err != nil {
		t.Fatal(err)
	}
	if calls != 1 {
		t.Fatalf("apply calls: %d", calls)
	}
	if _, err := os.Stat(filepath.Join(root, "retry-visible")); err != nil {
		t.Fatal(err)
	}
	if _, err := readPending(root, cache); err != nil {
		t.Fatal("pending update lost", err)
	}
	a, err := readActive(root)
	if err != nil || a.ID != current.ID {
		t.Fatal("working release changed", err)
	}
}

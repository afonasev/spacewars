#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private IEnumerator CaptureLobbyEvidence()
        {
            Directory.CreateDirectory(lobbyEvidence);
            yield return new WaitForSecondsRealtime(2);
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"01-main.png"));
            yield return new WaitForSecondsRealtime(.5f);
            ShowLobby();
            yield return new WaitForSecondsRealtime(1);
            if(runtime!=null||input.WorldInputEnabled)throw new InvalidOperationException("Lobby started authority/input.");
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"02-lobby.png"));
            yield return new WaitForSecondsRealtime(.5f);
            lobbyScreen.Q<TextField>("lobby-human-name").value="Командир";
            if(lobbyScreen.Q<TextField>("lobby-ai-name")!=null)throw new InvalidOperationException("Bot name must not be editable.");
            var human = lobbySetup.Participants[0];
            var bot = lobbySetup.Participants[1];
            human.Color = 4;
            bot.Color = 4;
            RebuildRoster();
            RefreshLobbyPreview();
            RefreshLobbyValidation();
            if(launchButton.enabledSelf)throw new InvalidOperationException("Duplicate color accepted.");
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"03-invalid.png"));
            yield return new WaitForSecondsRealtime(.5f);
            bot.Color = 3;
            human.Team = 3;
            bot.Team = 7;
            RebuildRoster();
            RefreshLobbyPreview();
            RefreshLobbyValidation();
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"04-configured.png"));
            yield return new WaitForSecondsRealtime(.5f);
            LaunchLobbyMatch();
            yield return WaitForLobbyEvidenceMatch(1, "Lobby failed to start.");
            yield return new WaitForSecondsRealtime(3);
            var configuration = runtime.LobbyConfiguration;
            if (configuration.ParticipantColor(0) != 4 || configuration.Participants[0].Team != 3 ||
                configuration.ParticipantColor(1) != 3 || configuration.Participants[1].Team != 7 ||
                configuration.ParticipantName(0) != "Командир" || view.Tick <= 0 || view.Failure != null)
                throw new InvalidOperationException("Match setup was not bound.");
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"05-match.png"));
            yield return new WaitForSecondsRealtime(.5f);
            Pause(true);yield return new WaitForSecondsRealtime(.5f);
            long tick=runtime.Latest.Tick;yield return new WaitForSecondsRealtime(.5f);
            if(runtime.Latest.Tick!=tick)throw new InvalidOperationException("Pause advanced ticks.");
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"06-pause.png"));
            yield return new WaitForSecondsRealtime(.5f);
            Restart();yield return new WaitForSecondsRealtime(2);
            if(runtime.Generation!=2||runtime.LobbyConfiguration.ParticipantColor(0)!=4)throw new InvalidOperationException("Restart lost setup.");
            ReturnToLobby();yield return new WaitForSecondsRealtime(1);
            if(!inLobby||runtime!=null||lobbySetup.Participants[0].Name!="Командир")throw new InvalidOperationException("Return lost lobby state.");
            ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"07-return.png"));
            yield return new WaitForSecondsRealtime(.5f);
            LaunchLobbyMatch();
            yield return WaitForLobbyEvidenceMatch(3, "Relaunch failed.");
            yield return new WaitForSecondsRealtime(3);
            if (runtime?.Generation != 3 || view == null || view.Tick <= 0 || view.Failure != null)
                throw new InvalidOperationException("Relaunched match did not advance.");
            File.WriteAllText(Path.Combine(lobbyEvidence,"smoke.json"),"{\"result\":\"passed\",\"scope\":\"Development Player auto route: menu/lobby/invalid colors/configure/launch/paused tick/restart/return/relaunch\",\"seed\":"+runtime.Latest.Seed+",\"generation\":3,\"physical_device_acceptance\":false,\"natural_outcome_tested\":false}");
            Debug.Log("LOBBY_PLAYER_SMOKE_PASS");Quit();
        }

        private IEnumerator WaitForLobbyEvidenceMatch(int generation, string failure)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            while (preparing && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (preparing || inLobby || runtime?.Generation != generation)
                throw new InvalidOperationException(failure);
        }

        private void FailLobbyEvidence(Exception failure)
        {
            Debug.LogException(failure);
            runtime?.RequestStop();
            Application.Quit(1);
        }
    }
}
#endif

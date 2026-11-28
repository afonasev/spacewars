using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private const float SpectatorColorsButtonWidth = 130;
        private const float SpectatorColorsButtonGap = 8;
        private Button spectatorColorsButton;
        private VisualElement spectatorPrimaryControls,spectatorColorControls;
        private SpectatorTeamPalette spectatorPalette;

        private bool UsesSpectatorTeamColors =>
            spectatorMode && !inLobby && (localCoordinator ?? this).spectatorPalette != null;

        private int FirstMatchTeamSlot(int team)
        {
            var roster = matchSetup?.Participants;
            if (roster != null)
                return SpectatorTeamPalette.FirstSlot(roster, team);
            if (view == null) return -1;
            for (int slot = 0; slot < view.Participants.Count; slot++)
                if (view.Participants[slot].Team == team) return slot;
            return -1;
        }

        private bool TrySpectatorPaint(PlayableOwner owner, bool teamColor, out Color paint)
        {
            if (UsesSpectatorTeamColors)
                return (localCoordinator ?? this).spectatorPalette.TryPaint(owner, teamColor, out paint);
            paint = default;
            return false;
        }

        private Button CreateSpectatorColorsButton()
        {
            spectatorColorsButton = Button("", ToggleSpectatorColors);
            spectatorColorsButton.name = "spectator-colors-toggle";
            spectatorColorsButton.style.width = spectatorColorsButton.style.minWidth = SpectatorColorsButtonWidth;
            spectatorColorsButton.style.height = spectatorColorsButton.style.minHeight = 26;
            spectatorColorsButton.style.marginLeft = spectatorColorsButton.style.marginTop = spectatorColorsButton.style.marginBottom = 0;
            spectatorColorsButton.style.marginRight = SpectatorColorsButtonGap;
            spectatorColorsButton.style.paddingTop = spectatorColorsButton.style.paddingBottom = 0;
            spectatorColorsButton.style.fontSize = 11;
            spectatorColorsButton.style.whiteSpace = WhiteSpace.NoWrap;
            SyncSpectatorColorsButton();
            return spectatorColorsButton;
        }

        private float SpectatorColorCounterWidth
        {
            get
            {
                float width = localHumanCount <= 1 ? OrbitalTheme.SplitDiagnosticsInset() * 2 : 0;
                return width > 0 ? width + 8 : 0;
            }
        }

        private void LayoutSpectatorColorButton(float width)
        {
            if (spectatorColorsButton == null || spectatorColorControls == null) return;
            bool separateRow = width < SpectatorControlsWidth + SpectatorColorCounterWidth;
            var row = separateRow ? spectatorColorControls : spectatorPrimaryControls;
            if (spectatorColorsButton.parent == row) return;

            spectatorColorsButton.RemoveFromHierarchy();
            if (separateRow) row.Add(spectatorColorsButton);
            else row.Insert(row.IndexOf(spectatorModeButton),spectatorColorsButton);
            spectatorColorsButton.style.marginRight = separateRow ? 0 : SpectatorColorsButtonGap;
            spectatorColorControls.style.display = separateRow ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SyncSpectatorColorsButton()
        {
            if (spectatorColorsButton == null) return;
            bool teamColors = UsesSpectatorTeamColors;
            spectatorColorsButton.text = teamColors ? "Цвета: команды" : "Цвета: игроки";
            spectatorColorsButton.tooltip = teamColors
                ? "Вернуть цвета игроков."
                : "Включить цвета команд. На карте — цвет флага, в бою — оттенки игроков.";
            spectatorColorsButton.style.color = teamColors ? Cyan : Ink;
        }

        private void ToggleSpectatorColors()
        {
            var coordinator = localCoordinator ?? this;
            if (!spectatorMode || inLobby || coordinator.matchSetup?.Participants == null) return;
            coordinator.spectatorPalette = UsesSpectatorTeamColors
                ? null : new SpectatorTeamPalette(coordinator.matchSetup.Participants, coordinator.LobbyPaint);

            coordinator.RefreshSpectatorColors();
            foreach (var seat in coordinator.localPresentations)
                if (seat != coordinator) seat.RefreshSpectatorColors();
        }

        private void RefreshSpectatorColors()
        {
            spectatorSequence = -1;
            SyncSpectatorColorsButton();
            UpdateSpectatorHud();
            RefreshChatAuthorColors();
            compactMap?.MarkDirtyRepaint();
            tacticalMap?.MarkDirtyRepaint();
            sharedLocalMap?.MarkDirtyRepaint();
            signalWorldLayer?.MarkDirtyRepaint();
        }
    }

    internal sealed class SpectatorTeamPalette
    {
        // Rows follow NativeLobbyConfiguration.ColorHex. The lead slot uses the
        // lobby color itself. These are the remaining shades in roster order.
        private static readonly uint[,] SpectatorTeamShades =
        {
            {0xADEAFF,0x36BCE2,0x00A1C6,0x85E1FF,0x1697B9,0x117E9D},
            {0xFF8C97,0xE03C5A,0xC11542,0xFF7283,0xD42B54,0xA61C39},
            {0x8EE42F,0x79CA00,0x68B000,0x9CF142,0x72BD13,0x57980C},
            {0xFFF0C7,0xE3B728,0xC59D00,0xFFE390,0xD5AB19,0xAC8900},
            {0xD5A7FF,0xAB67E2,0x914CC5,0xCE94FF,0x9F5AD5,0x7B3EA8},
            {0xFFC29A,0xE2833B,0xC56919,0xFFAF78,0xD4752A,0xA95817},
            {0xA9FFE1,0x2AD4A9,0x00B690,0x81F9D4,0x16C39C,0x009979},
            {0xD7D7D7,0xBFBFBF,0xA7A7A7,0xE4E4E4,0xB3B3B3,0x909090}
        };

        private readonly Color[] players;
        private readonly Color[] teams;

        internal SpectatorTeamPalette(IReadOnlyList<NativeLobbyParticipant> roster, System.Func<PlayableOwner?,Color> lobbyPaint)
        {
            players = new Color[roster.Count];
            teams = new Color[roster.Count];
            var teamRanks = new Dictionary<int,int>();
            for (int slot = 0; slot < roster.Count; slot++)
            {
                int team = roster[slot].Team;
                teamRanks.TryGetValue(team, out int rank);
                teamRanks[team] = rank + 1;
                int lead = FirstSlot(roster, team);
                Color basePaint = lobbyPaint((PlayableOwner)lead);
                teams[slot] = basePaint;
                if (rank == 0)
                {
                    players[slot] = basePaint;
                    continue;
                }
                uint rgb = SpectatorTeamShades[roster[lead].Color, rank - 1];
                players[slot] = new Color32((byte)(rgb >> 16),(byte)(rgb >> 8),(byte)rgb,255);
            }
        }

        internal static int FirstSlot(IReadOnlyList<NativeLobbyParticipant> roster, int team)
        {
            for (int slot = 0; slot < roster.Count; slot++)
                if (roster[slot].Team == team) return slot;
            return -1;
        }

        internal bool TryPaint(PlayableOwner owner, bool teamColor, out Color paint)
        {
            var palette = teamColor ? teams : players;
            if ((uint)owner < palette.Length)
            {
                paint = palette[(int)owner];
                return true;
            }
            paint = default;
            return false;
        }
    }
}

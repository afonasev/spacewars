using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private static readonly Color OwnMatchColor = new Color32(0x69,0xB6,0xFF,255);
        private static readonly Color[] AlliedMatchColors =
        {
            new Color32(0xFF,0xF1,0x8B,255), new Color32(0xE3,0xE8,0x4E,255),
            new Color32(0xC9,0xA0,0x24,255), new Color32(0xFF,0xDC,0x65,255),
            new Color32(0xC3,0xC4,0x31,255), new Color32(0xF1,0xCC,0x25,255),
            new Color32(0xD9,0xB5,0x50,255)
        };
        private static readonly Color[] EnemyMatchColors =
        {
            new Color32(0xFF,0x87,0x93,255), new Color32(0xFF,0x6F,0x58,255),
            new Color32(0xE7,0x46,0x37,255), new Color32(0xB9,0x2B,0x56,255),
            new Color32(0xEF,0x52,0x80,255), new Color32(0xC7,0x3B,0x43,255),
            new Color32(0xDF,0x68,0x6E,255)
        };

        private Color[] relationshipColors;
        private long relationshipGeneration = -1;
        private double? tacticalRtStarted;
        private bool tacticalRtConsumed;
        private Button tacticalColorsToggle;

        private bool UsesRelationshipColors => relationshipColors != null &&
            view?.Generation == relationshipGeneration && !inLobby && !spectatorMode;

        private Color MatchPaint(PlayableOwner? owner)
        {
            if (owner.HasValue)
            {
                if (TrySpectatorPaint(owner.Value, teamColor:false, out var spectatorColor)) return spectatorColor;
                if (UsesRelationshipColors && (uint)owner.Value < relationshipColors.Length)
                    return relationshipColors[(int)owner.Value];
            }
            return LobbyPaint(owner);
        }

        private Color MatchMapPaint(PlayableOwner? owner) =>
            owner.HasValue && TrySpectatorPaint(owner.Value, teamColor:true, out var paint) ? paint : MatchPaint(owner);

        private Color? SignalAuthorPaint(PlayableOwner owner) =>
            UsesRelationshipColors || UsesSpectatorTeamColors ? MatchPaint(owner) : (Color?)null;

        private Color? SignalMapAuthorPaint(PlayableOwner owner) =>
            UsesRelationshipColors || UsesSpectatorTeamColors ? MatchMapPaint(owner) : (Color?)null;

        private void CreateTacticalColorsControl()
        {
            tacticalColorsToggle = Button("", ToggleMatchColors);
            tacticalColorsToggle.name = "tactical-colors-toggle";
            tacticalColorsToggle.focusable = false;
            tacticalColorsToggle.style.position = Position.Absolute;
            tacticalColorsToggle.style.left = TacticalInset;
            tacticalColorsToggle.style.height = TacticalToggleHeight;
            tacticalColorsToggle.style.fontSize = 12;
            tacticalOverlay.Add(tacticalColorsToggle);
        }

        private void SyncTacticalColorsControl()
        {
            tacticalColorsToggle.style.display = TacticalTeamActive ? DisplayStyle.Flex : DisplayStyle.None;
            tacticalColorsToggle.style.top = NativeDevicePreferences.ShowFps || NativeDevicePreferences.ShowTps || NativeDevicePreferences.ShowPing && InNetworkMatch ?  36 : TacticalInset;
            tacticalColorsToggle.text = UsesRelationshipColors ? "Цвета: стороны" : "Цвета: игроки";
            if (battleController) tacticalColorsToggle.text += " · удерж. RT";
            tacticalColorsToggle.tooltip = UsesRelationshipColors
                ? "Свои — синие, союзники — жёлтые, враги — красные. Вернуть цвета игроков."
                : "Включить цвета своих, союзников и врагов.";
        }

        private void ToggleMatchColors()
        {
            if (!TacticalTeamActive) return;
            if (UsesRelationshipColors)
                relationshipColors = null;
            else
            {
                relationshipColors = RelationshipPalette(matchSetup.Participants, (int)view.Owner);
                relationshipGeneration = view.Generation;
            }
            tacticalTeamFrame = null;
            compactMap.MarkDirtyRepaint();
            tacticalMap.MarkDirtyRepaint();
            signalWorldLayer?.MarkDirtyRepaint();
            SyncTacticalTeam();
            RefreshChatAuthorColors();
        }

        private static Color[] RelationshipPalette(IReadOnlyList<NativeLobbyParticipant> roster, int viewer)
        {
            var colors = new Color[roster.Count];
            int ally = 0, enemy = 0;
            int team = roster[viewer].Team;
            for (int slot = 0; slot < roster.Count; slot++)
            {
                if (slot == viewer) colors[slot] = OwnMatchColor;
                else if (roster[slot].Team == team) colors[slot] = AlliedMatchColors[ally++];
                else colors[slot] = EnemyMatchColors[enemy++];
            }
            return colors;
        }

        private void CancelTacticalRt()
        {
            tacticalRtStarted = null;
            tacticalRtConsumed = false;
        }

        private void PollTacticalRt(Gamepad pad)
        {
            if (!TacticalTeamActive)
            {
                CancelTacticalRt();
                return;
            }
            var trigger = pad.rightTrigger;
            double now = Time.unscaledTimeAsDouble;
            if (!tacticalRtStarted.HasValue && trigger.wasPressedThisFrame)
            {
                tacticalRtStarted = now;
                tacticalRtConsumed = false;
                battleController = true;
            }
            if (!tacticalRtStarted.HasValue) return;
            if (!tacticalRtConsumed && (now - tacticalRtStarted.Value) * 1000 >= battleInputProfile.holdMs)
            {
                tacticalRtConsumed = true;
                ToggleMatchColors();
            }
            if (trigger.wasReleasedThisFrame)
            {
                if (!tacticalRtConsumed) ToggleTacticalTeam();
                CancelTacticalRt();
            }
        }
    }
}

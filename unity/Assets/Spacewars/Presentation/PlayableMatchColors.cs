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
        private VisualElement tacticalColorsFrame;
        private Button tacticalColorsToggle;
        private Label tacticalColorsCaption;
        private VisualElement tacticalColorsTrigger;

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
            tacticalColorsFrame = CreateTacticalControlFrame("tactical-colors-frame");
            tacticalColorsFrame.style.left = TacticalInset;
            tacticalColorsFrame.style.height = TacticalToggleHeight +
                tacticalColorsFrame.style.borderTopWidth.value + tacticalColorsFrame.style.borderBottomWidth.value;
            tacticalColorsToggle = CreateTacticalToggle("tactical-colors-toggle", ToggleMatchColors, true,
                out tacticalColorsCaption, out tacticalColorsTrigger);
            tacticalColorsFrame.Add(tacticalColorsToggle);
            tacticalOverlay.Add(tacticalColorsFrame);
        }

        private void SyncTacticalColorsControl(bool active, bool rosterOnly)
        {
            var parent = rosterOnly ? tacticalTeamHeader : tacticalColorsFrame;
            if (tacticalColorsToggle.parent != parent) parent.Insert(0, tacticalColorsToggle);
            tacticalColorsFrame.style.display = active && !rosterOnly ? DisplayStyle.Flex : DisplayStyle.None;
            tacticalColorsFrame.style.top = NativeDevicePreferences.ShowFps || NativeDevicePreferences.ShowTps ||
                NativeDevicePreferences.ShowPing && InNetworkMatch ? 36 : TacticalInset;
            tacticalColorsCaption.text = UsesRelationshipColors ? "Цвета: стороны" : "Цвета: игроки";
            tacticalColorsTrigger.style.display = ShowTacticalTrigger ? DisplayStyle.Flex : DisplayStyle.None;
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

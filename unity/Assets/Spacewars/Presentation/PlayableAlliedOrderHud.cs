using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using OrderIcon = Spacewars.Presentation.TeamSignalWheel.Icon;
using OrderOption = Spacewars.Presentation.TeamSignalWheel.Option;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private enum SignalStage { Kind, Recipient, Forces, Duration, Orders, Action, Cancel, Transfer }

        private static readonly AlliedDefenseDuration[] DefenseChoices = {
            AlliedDefenseDuration.Permanent, AlliedDefenseDuration.FiveMinutes,
            AlliedDefenseDuration.ThreeMinutes, AlliedDefenseDuration.OneMinute
        };

        private SignalStage signalStage;
        private TeamSignalKind signalKind;
        private AlliedOrderForces signalForces;
        private PlayableOwner? signalBot;
        private PlayableOwner?[] signalRecipients = Array.Empty<PlayableOwner?>();
        private PlayableAlliedOrder[] signalOrderChoices = Array.Empty<PlayableAlliedOrder>();
        private PlayableAlliedOrder signalEditing;
        private NavPoint? signalTransferPreview;

        private PlayableOwner[] AvailableAlliedBots() =>
            view.Participants.Where(p => p.Control == OfflineControl.Ai && p.Team == view.Team &&
                p.Id != view.OwnerId && ownerFrame?.EliminatedOwners.Contains(p.Id) != true)
                .Select(p => (PlayableOwner)(p.LogicalPlayer - 1)).ToArray();

        private string AlliedBotName(PlayableOwner bot) => matchSetup?.ParticipantName((int)bot) ??
            view.Participants.FirstOrDefault(p => p.LogicalPlayer == (int)bot + 1)?.Id ?? bot.ToString();

        private static string AlliedForcesLabel(AlliedOrderForces forces) => forces switch
        {
            AlliedOrderForces.All => "Все войска",
            AlliedOrderForces.MainArmy => "Основная армия",
            _ => "Свободная группа"
        };

        private void ShowSignalStage(SignalStage stage)
        {
            signalStage = stage;
            signalStickReady = false;
            signalWheel.style.display = stage == SignalStage.Transfer ? DisplayStyle.None : DisplayStyle.Flex;
            switch (stage)
            {
                case SignalStage.Kind:
                    signalWheel.ShowSignals();
                    break;
                case SignalStage.Recipient:
                    ShowSignalRecipients();
                    break;
                case SignalStage.Forces:
                    signalWheel.SetOptions(new[] {
                        new OrderOption("Все войска", OrbitalTheme.Ink, OrderIcon.All, "all-forces"),
                        new OrderOption("Основная\nармия", OrbitalTheme.Ink, OrderIcon.Main, "main-army"),
                        new OrderOption("Свободная\nгруппа", OrbitalTheme.Ink, OrderIcon.Group, "free-group")
                    }, "Силы");
                    break;
                case SignalStage.Duration:
                    signalWheel.SetOptions(DefenseChoices.Select(duration => new OrderOption(
                        duration == AlliedDefenseDuration.Permanent ? "Постоянно" : PlayableAlliedOrder.Seconds(duration)/60 + " мин",
                        OrbitalTheme.Ink, duration == AlliedDefenseDuration.Permanent ? OrderIcon.Permanent : OrderIcon.Timer))
                        .ToArray(), "Срок");
                    break;
                case SignalStage.Orders:
                    signalWheel.SetOptions(signalOrderChoices.Select(order =>
                        new OrderOption(AlliedBotName(order.Bot) + "\n" + TeamSignalArtwork.Title(order.Kind),
                            LobbyPaint(order.Bot), OrderIcon.Bot)).ToArray(), "Приказ");
                    break;
                case SignalStage.Action:
                    signalWheel.SetOptions(new[] {
                        new OrderOption("Перенести\nприказ", OrbitalTheme.Cyan, OrderIcon.Transfer, "move-order"),
                        new OrderOption("Отменить\nприказ", TeamSignalArtwork.Paint(TeamSignalKind.Attack), OrderIcon.Cancel, "cancel-order")
                    }, AlliedBotName(signalEditing.Bot), LobbyPaint(signalEditing.Bot));
                    break;
                case SignalStage.Cancel:
                    signalWheel.SetOptions(new[] {
                        new OrderOption("Отменить\nприказ", TeamSignalArtwork.Paint(TeamSignalKind.Attack), OrderIcon.Confirm),
                        new OrderOption("Назад", OrbitalTheme.Ink, OrderIcon.Cancel)
                    }, AlliedBotName(signalEditing.Bot), LobbyPaint(signalEditing.Bot));
                    break;
            }

            signalHints.Clear();
            if(stage!=SignalStage.Transfer)
                signalHints.Add(new RadialControlHint(signalWheelPad?"LS":"Мышь","Выбор",signalWheelPad,SeatPad));
            signalHints.Add(new RadialControlHint(signalWheelPad?"A":"ЛКМ",
                stage==SignalStage.Kind?"Выбрать":stage==SignalStage.Transfer?"Новая точка":"Подтвердить",signalWheelPad,SeatPad));
            signalHints.Add(new RadialControlHint(signalWheelPad?"B":"Esc",stage==SignalStage.Kind?"Отмена":"Назад",signalWheelPad,SeatPad));
        }

        private void ShowSignalRecipients()
        {
            var bots = AvailableAlliedBots();
            var options = new List<OrderOption>();
            var recipients = new List<PlayableOwner?>();
            options.Add(new OrderOption("Всем\nботам", OrbitalTheme.Ink, OrderIcon.Bots, "all-bots"));
            recipients.Add(null);
            foreach (var bot in bots)
            {
                options.Add(new OrderOption(AlliedBotName(bot), LobbyPaint(bot), OrderIcon.Bot, "bot-" + (int)bot));
                recipients.Add(bot);
            }
            options.Add(new OrderOption("Только\nсигнал", OrbitalTheme.Ink, OrderIcon.Pin, "signal-only"));
            signalRecipients = recipients.ToArray();
            signalWheel.SetOptions(options.ToArray(), "Кому");
        }

        private void ConfirmSignalStage()
        {
            if(!signalWheelOpen||signalWheel.Selected<0||!CanSignal)return;
            int picked=signalWheel.Selected;
            switch (signalStage)
            {
                case SignalStage.Kind:
                    signalKind=TeamSignalArtwork.Sectors[picked];
                    if(signalKind==TeamSignalKind.Recon||AvailableAlliedBots().Length==0)
                        SendOrdinarySignal(signalKind);
                    else ShowSignalStage(SignalStage.Recipient);
                    break;
                case SignalStage.Recipient:
                    if(picked==signalRecipients.Length){SendOrdinarySignal(signalKind);break;}
                    signalBot=signalRecipients[picked];
                    ShowSignalStage(SignalStage.Forces);
                    break;
                case SignalStage.Forces:
                    signalForces=(AlliedOrderForces)picked;
                    if(signalKind==TeamSignalKind.Defend)ShowSignalStage(SignalStage.Duration);
                    else SendAlliedSignal(AlliedDefenseDuration.Permanent);
                    break;
                case SignalStage.Duration:
                    SendAlliedSignal(DefenseChoices[picked]);
                    break;
                case SignalStage.Orders:
                    signalEditing=signalOrderChoices[picked];
                    ShowSignalStage(SignalStage.Action);
                    break;
                case SignalStage.Action:
                    if(picked==0)
                    {
                        ShowSignalStage(SignalStage.Transfer);
                        if(signalWheelPad)padCursorGround=signalEditing.Point;
                    }
                    else ShowSignalStage(SignalStage.Cancel);
                    break;
                case SignalStage.Cancel:
                    if(picked==0)
                    {
                        QueueHumanIntent(PlayableAlliedOrder.Edit(generation,LocalOwnerId,signalEditing.Id,null));
                        CancelTeamSignal();
                    }
                    else SignalBack();
                    break;
            }
        }

        private void SignalBack()
        {
            if(!signalWheelOpen)return;
            signalTransferPreview=null;
            switch (signalStage)
            {
                case SignalStage.Recipient: ShowSignalStage(SignalStage.Kind); break;
                case SignalStage.Forces: ShowSignalStage(SignalStage.Recipient); break;
                case SignalStage.Duration: ShowSignalStage(SignalStage.Forces); break;
                case SignalStage.Action when signalOrderChoices.Length>1: ShowSignalStage(SignalStage.Orders); break;
                case SignalStage.Cancel:
                case SignalStage.Transfer: ShowSignalStage(SignalStage.Action); break;
                default: CancelTeamSignal(); break;
            }
        }

        private void SendAlliedSignal(AlliedDefenseDuration duration)
        {
            QueueHumanIntent(PlayableAlliedOrder.Issue(generation,LocalOwnerId,signalKind,signalBot,signalForces,duration,signalPoint));
            CancelTeamSignal();
        }

        private PlayableAlliedOrder AlliedOrderAt(Vector2 cursor)
        {
            float radius=(float)profile.TeamSignalMapPixels+6;
            float best=radius*radius;
            PlayableAlliedOrder nearest=null;
            foreach(var order in view.AlliedOrders)
            {
                float distance=(tacticalMap.Point(order.Point)-cursor).sqrMagnitude;
                if(distance>best||(distance==best&&nearest!=null))continue;
                best=distance;
                nearest=order;
            }
            return nearest;
        }

        private bool TryOpenAlliedOrder(Vector2 screen,bool pad)
        {
            if(!CanSignal||!mapOpen||TacticalRosterOnly||battleRally||PadAuxiliaryWheel||view.AlliedOrders.Count==0)return false;
            if(!pad&&MapAt(screen)!=2)return false;
            Vector2 cursor=pad?tacticalMap.Point(padCursorGround):tacticalMap.WorldToLocal(GlobalPanelPoint(screen));
            var nearest=AlliedOrderAt(cursor);
            if(nearest==null)return false;
            signalOrderChoices=view.AlliedOrders.Where(order=>order.Point.Equals(nearest.Point)).ToArray();
            BeginSignalWheel(tacticalMap.LocalToWorld(cursor)-root.worldBound.position,pad);
            if(signalOrderChoices.Length==1)
            {
                signalEditing=nearest;
                ShowSignalStage(SignalStage.Action);
            }
            else ShowSignalStage(SignalStage.Orders);
            return true;
        }

        private PlayableAlliedOrder HoveredAlliedOrder()
        {
            if(!mapOpen||TacticalRosterOnly||signalWheelOpen||view.AlliedOrders.Count==0)return null;
            if(battleController)return AlliedOrderAt(tacticalMap.Point(padCursorGround));
            var mouse=input?.AssignedMouse??UnityEngine.InputSystem.Mouse.current;
            if(mouse==null)return null;
            Vector2 at=mouse.position.ReadValue();
            return MapAt(at)==2?AlliedOrderAt(tacticalMap.WorldToLocal(GlobalPanelPoint(at))):null;
        }

        private void ConfirmSignalTransfer()
        {
            if(!CanSignal||signalEditing==null||!signalTransferPreview.HasValue||signalTransferPreview.Value.Equals(signalEditing.Point))return;
            QueueHumanIntent(PlayableAlliedOrder.Edit(generation,LocalOwnerId,signalEditing.Id,signalTransferPreview));
            CancelTeamSignal();
        }

        private void UpdateAlliedOrderMaps()
        {
            var orders=CanSeeAlliedOrders()?view.AlliedOrders:Array.Empty<PlayableAlliedOrder>();
            compactMap?.SetAlliedOrders(orders,view.Tick,LobbyPaint);
            tacticalMap?.SetAlliedOrders(orders,view.Tick,LobbyPaint,
                mapOpen?AlliedBotName:(Func<PlayableOwner,string>)null,signalTransferPreview,signalEditing??HoveredAlliedOrder());
        }

        private bool CanSeeAlliedOrders() => view!=null&&!view.OwnerEliminated&&!spectatorMode&&matchSetup?.Spectator!=true;
    }
}

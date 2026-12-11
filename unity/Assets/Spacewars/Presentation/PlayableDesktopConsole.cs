using System;
using System.Linq;
using Spacewars.Input;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        DesktopCommandGrid desktopGrid;
        RadialActionCard desktopHoverCard;
        VisualElement desktopRow;
        Label refineryYield, desktopQueueTitle;
        VisualElement desktopQueueStatus, desktopQueueFill;
        bool UseDesktopConsole => SeatUsesKeyboard && !battleController && !BotSeat && !ViewingField;
        bool DesktopConsoleVisible => desktopGrid != null && desktopGrid.style.display.value == DisplayStyle.Flex;

        static readonly OfflinePadAction[] DesktopOrders = {
            new OfflinePadAction("order:move","Движение",true,"Выберите точку назначения."),
            new OfflinePadAction("order:attack","Атака",true,"Выберите противника или точку для атаки с продвижением."),
            new OfflinePadAction("order:follow","Следовать",true,"Выберите свой или союзный юнит."),
            new OfflinePadAction("order:stop","Стоп",true,"Остановить выбранные юниты."),
            new OfflinePadAction("order:hold","Удерживать позицию",true,"Остановиться и удерживать текущую позицию.")
        };

        void CreateDesktopConsole()
        {
            desktopRow = new VisualElement { name = "desktop-command-row" };
            desktopRow.style.flexDirection = FlexDirection.Row;
            desktopRow.style.alignItems = Align.Center;
            desktopGrid = new DesktopCommandGrid(ActivateDesktopCommand);
            desktopGrid.style.display = DisplayStyle.None;
            desktopRow.Add(desktopGrid);
            desktopGrid.HoverChanged += UpdateDesktopHover;
            desktopHoverCard = new RadialActionCard { name = "desktop-hover-card" };
            desktopHoverCard.style.position = Position.Absolute;
            desktopHoverCard.style.display = DisplayStyle.None;
            root.Add(desktopHoverCard);
            refineryYield = new Label { name = "desktop-refinery-income", pickingMode = PickingMode.Ignore };
            refineryYield.style.color = Muted;
            refineryYield.style.display = DisplayStyle.None;
            dockBody.Add(refineryYield);
            desktopQueueStatus = new VisualElement { name = "desktop-queue-status", pickingMode = PickingMode.Ignore };
            desktopQueueStatus.style.display = DisplayStyle.None;
            desktopQueueTitle = new Label();
            desktopQueueTitle.style.fontSize = 11;
            desktopQueueTitle.style.color = OrbitalTheme.Ink;
            desktopQueueStatus.Add(desktopQueueTitle);
            var rail = new VisualElement();
            rail.style.height = 3;
            rail.style.marginTop = 1;
            rail.style.marginBottom = 4;
            rail.style.backgroundColor = OrbitalTheme.Line;
            desktopQueueFill = new VisualElement();
            desktopQueueFill.style.height = 3;
            desktopQueueFill.style.backgroundColor = OrbitalTheme.Cyan;
            rail.Add(desktopQueueFill);
            desktopQueueStatus.Add(rail);
            dockBody.Insert(dockBody.IndexOf(dockContents), desktopQueueStatus);
        }

        void UpdateDesktopConsole(PlayableBuildingSnapshot building, bool showBuilding)
        {
            bool eligible = !paused && !mapOpen && !restarting && !quitting && !orbitalOpen &&
                !scanTargeting && !signalWheelOpen && inspectionEntityId == 0 &&
                view.Outcome == PlayableMatchOutcome.Playing;
            bool units = building == null && selectedSite == 0 && selectionDockUnits.Length > 0;
            if (!eligible || !showBuilding && !units)
            {
                HideDesktopConsole();
                return;
            }

            if (desktopRow.parent == null)
            {
                armyRegion.Insert(armyRegion.IndexOf(dockBody), desktopRow);
                desktopRow.Insert(0, dockBody);
                dockBody.style.minWidth = 0;
            }
            desktopGrid.Bind(units ? DesktopOrders : battleActions);
            desktopGrid.style.display = DisplayStyle.Flex;
            armyRegion.style.display = DisplayStyle.Flex;
            if (selectedSite != 0 && building == null)
            {
                selectionLabel.text = siteLabel.text;
                dockIdentity.style.display = DisplayStyle.Flex;
                dockContents.style.display = DisplayStyle.None;
            }
            var order = building?.PrivateState?.Orders?.FirstOrDefault(o => o.Active);
            var research = building?.PrivateState?.Research?.FirstOrDefault(o => o.Active && o.CenterId == building.Id);
            bool active = order != null || research != null;
            desktopQueueStatus.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            if (active)
            {
                double progress = order?.Progress ?? research.Progress;
                string title = order != null ? "Выпуск · " + ProductionName(order) : ResearchName(research.Kind);
                if (research != null) dockQueueCount.style.display = DisplayStyle.None;
                desktopQueueTitle.text = $"{title}   {(int)(progress * 100)}%";
                desktopQueueFill.style.width = Length.Percent((float)(progress * 100));
            }
            bool refinery = building?.Kind == PlayableBuildingKind.Refinery;
            refineryYield.style.display = refinery ? DisplayStyle.Flex : DisplayStyle.None;
            if (refinery)
            {
                var income = building.RefineryUpgraded ? profile.RefineryUpgradedIncome : profile.RefineryIncomePerPeriod;
                refineryYield.text = $"Доход завода: {income:0.#} за {profile.IncomePeriodSeconds:0.#} с";
            }
            LayoutDesktopConsole(root.resolvedStyle.width);
            UpdateDesktopHover();
        }

        void LayoutDesktopConsole(float width)
        {
            if (!DesktopConsoleVisible || !(width > 0)) return;
            float mapReserve = localHumanCount > 1 ? 12 : (float)profile.MinimapCompactSize + 24;
            var shared = (localCoordinator ?? this).sharedMapFrame;
            if (shared != null && shared.worldBound.Overlaps(root.worldBound))
                mapReserve = Mathf.Min(width, shared.worldBound.width / 2 + 12);
            float available = Mathf.Max(128,width-mapReserve);
            // Keep the command targets intact in narrow split seats; stack only when necessary.
            bool stack = available < DesktopCommandGrid.GridWidth + 145;
            desktopRow.style.flexDirection = stack ? FlexDirection.Column : FlexDirection.Row;
            desktopRow.style.alignItems = stack ? Align.FlexEnd : Align.Center;
            armyRegion.style.width = Mathf.Min(available, DesktopCommandGrid.GridWidth + 236);
            dockBody.style.flexGrow = 1;
            dockBody.style.width = stack ? Length.Percent(100) : new StyleLength(StyleKeyword.Auto);
            desktopGrid.style.marginLeft = stack ? 0 : 6;
        }

        void HideDesktopConsole()
        {
            if (!DesktopConsoleVisible) return;
            desktopGrid.style.display = DisplayStyle.None;
            desktopGrid.ClearHover();
            desktopHoverCard.style.display = DisplayStyle.None;
            refineryYield.style.display = desktopQueueStatus.style.display = DisplayStyle.None;
            armyRegion.Insert(armyRegion.IndexOf(desktopRow), dockBody);
            desktopRow.RemoveFromHierarchy();
            dockBody.style.width = dockBody.style.minWidth = StyleKeyword.Null;
            dockBody.style.flexGrow = StyleKeyword.Null;
            if (root.resolvedStyle.width > 0) LayoutBuildingDock(root.resolvedStyle.width);
        }

        void UpdateDesktopHover()
        {
            var action = desktopGrid.Hovered;
            if (!DesktopConsoleVisible || action == null)
            {
                desktopHoverCard.style.display = DisplayStyle.None;
                return;
            }
            desktopHoverCard.Set(action,false,null,compact:root.contentRect.height < 550);
            desktopHoverCard.style.display = DisplayStyle.Flex;
            desktopHoverCard.style.width = Mathf.Min(desktopHoverCard.PreferredWidth, root.contentRect.width - 8);
            float left = Mathf.Clamp(armyRegion.worldBound.xMax - root.worldBound.xMin - desktopHoverCard.style.width.value.value,
                4, Mathf.Max(4,root.contentRect.width-desktopHoverCard.style.width.value.value-4));
            desktopHoverCard.style.left = left;
            desktopHoverCard.style.bottom = Mathf.Clamp(root.worldBound.yMax-armyRegion.worldBound.yMin+4,
                4, Mathf.Max(4,root.contentRect.height-desktopHoverCard.PreferredHeight-4));
            desktopHoverCard.BringToFront();
        }

        void ActivateDesktopCommand(string id,bool secondary)
        {
            if (!UseDesktopConsole || !DesktopConsoleVisible || !CanSubmitHumanCommand() ||
                mapOpen || orbitalOpen || signalWheelOpen || scanTargeting) return;
            root.Focus();
            if (!id.StartsWith("order:",StringComparison.Ordinal))
            {
                ExecuteBattleAction(id,secondary,false);
                return;
            }
            if (secondary || !HasDesktopUnits()) return;
            switch (id)
            {
                case "order:move": input.BeginDesktopTarget(DesktopOrderTarget.Move); break;
                case "order:follow": input.BeginDesktopTarget(DesktopOrderTarget.Follow); break;
                case "order:attack": input.BeginDesktopTarget(DesktopOrderTarget.None,true); break;
                case "order:hold": input.ClearMode(); Submit(PlayableCommandKind.Hold); break;
                case "order:stop": input.ClearMode(); Submit(PlayableCommandKind.Stop); break;
            }
        }

        bool HasDesktopUnits() => view.Entities.Any(e => e.Owner == view.Owner && e.Health > 0 && selection.Contains(e.Id));

        bool PlaceDesktopUnitOrder(DesktopOrderTarget target,int map,Vector2 screen,bool append)
        {
            if (!UseDesktopConsole || !CanSubmitHumanCommand() || !HasDesktopUnits()) return false;
            if (target == DesktopOrderTarget.Follow)
            {
                if (map != 0 || append) return false;
                int id = Pick(screen,false);
                var ally = view.Entities.FirstOrDefault(e => e.Id == id && e.Health > 0 && !IsOpponent(e.Owner));
                if (ally == null || selection.Contains(id)) return false;
                Submit(PlayableCommandKind.Follow,null,ally.Position,id);
                return true;
            }
            if (map > 0) MapOrder(map,screen,false,append);
            else
            {
                var point = GroundFromRay(cameraView.ScreenPointToRay(screen),out _,out var location);
                if (double.IsNaN(point.X) || profile.AuthoredMap is ILayeredPlayableTerrain && !location.HasValue) return false;
                Submit(PlayableCommandKind.Move,null,point,mode:append ? PlayableOrderMode.Append : PlayableOrderMode.Replace,location:location);
            }
            return true;
        }
    }
}

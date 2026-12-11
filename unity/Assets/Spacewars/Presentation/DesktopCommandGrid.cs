using System;
using UnityEngine;
using UnityEngine.UIElements;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    // One persistent set of hit targets per local viewport. Refreshing a snapshot preserves hover.
    internal sealed class DesktopCommandGrid : VisualElement
    {
        const int Columns = 4, Rows = 3;
        internal const float CellWidth = 36, CellHeight = 32, Gap = 2;
        internal const float GridWidth = (CellWidth + Gap) * Columns;
        readonly Cell[] cells = new Cell[Columns * Rows];
        readonly OfflinePadAction[] assigned = new OfflinePadAction[Columns * Rows];
        int hovered = -1;
        public OfflinePadAction Hovered => hovered >= 0 ? assigned[hovered] : null;
        public event Action HoverChanged;

        internal DesktopCommandGrid(Action<string,bool> invoke)
        {
            name = "desktop-command-grid";
            style.flexShrink = 0;
            style.width = GridWidth;
            style.alignSelf = Align.Center;
            for (int row = 0; row < Rows; row++)
            {
                var line = new VisualElement();
                line.style.flexDirection = FlexDirection.Row;
                Add(line);
                for (int column = 0; column < Columns; column++)
                {
                    int slot = row * Columns + column;
                    var cell = cells[slot] = new Cell();
                    line.Add(cell);
                    string pressedId = null;
                    cell.clicked += () => {
                        if (pressedId == null || assigned[slot]?.Sector.Id == pressedId) Invoke(slot, false);
                        pressedId = null;
                    };
                    cell.RegisterCallback<PointerDownEvent>(e => {
                        if (e.button == 0) pressedId = assigned[slot]?.Sector.Id ?? "";
                        if (e.button == 1) { Invoke(slot, true); e.StopImmediatePropagation(); }
                    }, TrickleDown.TrickleDown);
                    cell.RegisterCallback<PointerEnterEvent>(_ => Highlight(slot));
                    cell.RegisterCallback<PointerLeaveEvent>(_ => { if (hovered == slot) Highlight(-1); });
                }
            }

            void Invoke(int slot, bool secondary)
            {
                var action = assigned[slot];
                if (action?.Sector.Enabled == true) invoke(action.Sector.Id, secondary);
            }
        }

        public void ClearHover() => Highlight(-1);

        void Highlight(int index)
        {
            if (index == hovered) return;
            if (hovered >= 0) cells[hovered].RemoveFromClassList("desktop-command-hover");
            hovered = index;
            if (Hovered != null) cells[index].AddToClassList("desktop-command-hover");
            HoverChanged?.Invoke();
        }

        static int Slot(OfflinePadAction action)
        {
            string id = action.Sector.Id;
            if (action.ProductionUnit.HasValue)
                return action.ProductionUnit.Value switch {
                    PlayableEntityKind.Explorer or PlayableEntityKind.Hawk or PlayableEntityKind.Cerberus => 0,
                    PlayableEntityKind.Tank or PlayableEntityKind.Skat or PlayableEntityKind.Leviathan => 1,
                    PlayableEntityKind.Shkval => 2,
                    PlayableEntityKind.Igla => 3,
                    _ => -1
                };
            if (id.EndsWith(":repair", StringComparison.Ordinal)) return 10;
            if (id.EndsWith(":sale", StringComparison.Ordinal)) return 11;
            if (id.EndsWith(":producer-upgrade", StringComparison.Ordinal)) return 8;
            if (action.Presentation?.IsResearch == true)
            {
                var kind = action.Command?.Research;
                // Unavailable research deliberately has no command; its sector still identifies it.
                var suffix = id.Substring(id.LastIndexOf(':') + 1);
                kind ??= suffix switch {
                    "tank-chassis" => PlayableResearchKind.TankChassis,
                    "explorer-assault-guns" => PlayableResearchKind.ExplorerAssaultGuns,
                    "shkval-guidance" => PlayableResearchKind.ShkvalGuidance,
                    _ => Enum.TryParse<PlayableResearchKind>(suffix,out var k) ? k : (PlayableResearchKind?)null
                };
                if (kind.HasValue)
                {
                    int order = OfflinePadWorldActions.ResearchMenuOrder(kind.Value);
                    return order == 5 ? 8 : order > 5 ? order - 1 : order;
                }
            }
            return -1;
        }

        public void Bind(OfflinePadAction[] actions)
        {
            Array.Clear(assigned,0,assigned.Length);
            foreach (var action in actions)
            {
                int slot = Slot(action);
                if (slot >= 0) assigned[slot] = action;
            }
            int next = 0;
            foreach (var action in actions)
            {
                if (Array.IndexOf(assigned,action) >= 0) continue;
                while (next < assigned.Length && assigned[next] != null) next++;
                if (next < assigned.Length) assigned[next++] = action;
            }
            var layout = Spacewars.Input.PlayableKeyboardLayout.Current;
            for (int i = 0; i < cells.Length; i++) cells[i].Bind(assigned[i],layout);
            if (hovered >= 0) cells[hovered].EnableInClassList("desktop-command-hover",Hovered != null);
        }

        sealed class Cell : Button
        {
            readonly RadialArtwork art = new RadialArtwork();
            readonly Label price = new Label(), key = new Label(), repeat = new Label("∞");
            readonly Image locked = new Image { name = "desktop-command-lock", image = OrbitalGlyph.TextureFor("lock-panel") };
            readonly VisualElement orderArt = new VisualElement();
            OfflinePadAction action;
            internal Cell()
            {
                focusable = false;
                AddToClassList("desktop-command-cell");
                style.width = style.minWidth = style.maxWidth = CellWidth;
                style.height = style.minHeight = style.maxHeight = CellHeight;
                style.marginRight = style.marginBottom = Gap;
                foreach (var child in new VisualElement[]{art,orderArt,price,key,repeat,locked})
                {
                    child.pickingMode = PickingMode.Ignore;
                    child.style.position = Position.Absolute;
                    Add(child);
                }
                art.style.left = art.style.right = 2; art.style.top = 1;
                orderArt.style.left = orderArt.style.top = 0;
                orderArt.style.right = orderArt.style.bottom = 0;
                orderArt.generateVisualContent += ctx => DrawOrder(ctx, orderArt.contentRect.center, action?.Sector.Id);
                price.AddToClassList("desktop-command-price");
                key.style.fontSize = 9;
                key.AddToClassList("desktop-command-key");
                repeat.AddToClassList("desktop-command-key");
                locked.style.width = locked.style.height = 11;
                locked.style.right = 1; locked.style.top = 1;
            }

            internal void Bind(OfflinePadAction next, Spacewars.Input.PlayableKeyboardLayout layout)
            {
                action = next;
                string id = next?.Sector.Id;
                name = id == null ? "desktop-empty" : "desktop-" + id;
                EnableInClassList("desktop-command-empty", next == null);
                EnableInClassList("desktop-command-unavailable", next != null &&
                    (!next.Sector.Enabled || next.Sector.Hold == "repeat" && next.Command == null));
                bool unit = id != null && id.StartsWith("order:",StringComparison.Ordinal);
                art.style.display = next != null && !unit ? DisplayStyle.Flex : DisplayStyle.None;
                orderArt.style.display = unit ? DisplayStyle.Flex : DisplayStyle.None;
                if (unit) orderArt.MarkDirtyRepaint();
                if (next != null && !unit)
                {
                    art.Set(next.Presentation?.Artwork ?? OrbitalPrecision.Glyph(id),
                        next.Presentation?.Upgrade == true, false,
                        next.Sector.Enabled && (next.Sector.Hold != "repeat" || next.Command != null),
                        next.ProductionUnit.HasValue, next.Presentation?.IsResearch == true);
                }
                price.text = next?.Price.HasValue == true ?
                    (id.EndsWith(":sale", StringComparison.Ordinal) ? "+" : "") + next.PriceText : "";
                art.style.bottom = price.text.Length > 0 ? 8 : 1;
                repeat.style.display = next?.Repeat == true ? DisplayStyle.Flex : DisplayStyle.None;
                locked.style.display = next?.MissingPrerequisite == true ? DisplayStyle.Flex : DisplayStyle.None;
                key.text = id switch { "order:attack" => layout.Attack.ToString(), "order:stop" => layout.Stop.ToString(),
                    "order:hold" => layout.Hold.ToString(), _ => "" };
            }
        }

        static void DrawOrder(MeshGenerationContext ctx,Vector2 at,string id)
        {
            if (id == null) return;
            var painter = ctx.painter2D;
            if (id == "order:attack" || id == "order:hold")
                TeamSignalArtwork.Glyph(painter,at,id == "order:attack" ? TeamSignalKind.Attack : TeamSignalKind.Defend,22,OrbitalTheme.Cyan);
            else
                TeamSignalWheel.DrawOrderIcon(painter,at,id switch { "order:move" => TeamSignalWheel.Icon.Pin,
                    "order:follow" => TeamSignalWheel.Icon.Group, _ => TeamSignalWheel.Icon.Cancel },19,OrbitalTheme.Cyan);
        }
    }
}

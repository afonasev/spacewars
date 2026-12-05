using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    internal sealed class MenuActionIcon : VisualElement
    {
        internal enum Kind { Back, Add, Connect, Network, Film, Settings, Play, Save, Rename, Delete, Sword, Flask, Door }

        private MenuActionIcon(Kind kind)
        {
            name = "menu-action-icon";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 10;
            style.top = Length.Percent(50);
            style.marginTop = -8;
            style.width = style.height = 16;
            generateVisualContent += context =>
            {
                var painter = context.painter2D;
                painter.strokeColor = OrbitalTheme.Muted;
                painter.lineWidth = 1.5f;
                painter.lineCap = LineCap.Round;
                painter.lineJoin = LineJoin.Round;
                painter.BeginPath();
                Draw(painter, kind);
                painter.Stroke();
            };
        }

        internal static Button Attach(Button button, Kind kind, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var caption = button.Q<Label>();
            if (caption == null)
            {
                caption = new Label(button.text);
                button.text = "";
                button.Add(caption);
            }
            caption.name = "menu-action-caption";
            caption.pickingMode = PickingMode.Ignore;
            caption.style.whiteSpace = WhiteSpace.NoWrap;
            caption.style.unityTextAlign = alignment;
            caption.style.marginLeft = caption.style.marginRight = 0;
            caption.style.paddingLeft = caption.style.paddingRight = 0;
            button.style.alignItems = Align.Stretch;
            button.style.justifyContent = Justify.Center;
            button.style.paddingLeft = button.style.paddingRight = 30;
            button.Add(new MenuActionIcon(kind));
            return button;
        }

        private static void Draw(Painter2D painter, Kind kind)
        {
            void Begin(float x, float y) => painter.MoveTo(new Vector2(x, y));
            void End(float x, float y) => painter.LineTo(new Vector2(x, y));
            void Line(float x1, float y1, float x2, float y2) { Begin(x1, y1); End(x2, y2); }
            void Box(float x, float y, float width, float height)
            {
                Begin(x, y); End(x + width, y); End(x + width, y + height); End(x, y + height); painter.ClosePath();
            }

            switch (kind)
            {
                case Kind.Back:
                    Line(2, 8, 14, 8);
                    Begin(7, 3); End(2, 8); End(7, 13);
                    break;
                case Kind.Add:
                    Line(2, 8, 14, 8); Line(8, 2, 8, 14);
                    break;
                case Kind.Connect:
                    Begin(9, 2); End(14, 2); End(14, 14); End(9, 14);
                    Line(2, 8, 10, 8);
                    Begin(7, 5); End(10, 8); End(7, 11);
                    break;
                case Kind.Network:
                    Box(6, 2, 4, 4); Box(2, 10, 4, 4); Box(10, 10, 4, 4);
                    Line(8, 6, 8, 8);
                    Begin(4, 10); End(4, 8); End(12, 8); End(12, 10);
                    break;
                case Kind.Film:
                    Box(2, 3, 12, 10);
                    Line(5, 3, 5, 13); Line(11, 3, 11, 13);
                    Line(2, 8, 5, 8); Line(11, 8, 14, 8);
                    break;
                case Kind.Settings:
                    painter.Arc(new Vector2(8, 8), 4.7f, 0, 360); painter.ClosePath();
                    painter.Arc(new Vector2(8, 8), 1.8f, 0, 360); painter.ClosePath();
                    Line(8, 1, 8, 3); Line(8, 13, 8, 15);
                    Line(1, 8, 3, 8); Line(13, 8, 15, 8);
                    Line(3, 3, 4.6f, 4.6f); Line(11.4f, 11.4f, 13, 13);
                    Line(13, 3, 11.4f, 4.6f); Line(4.6f, 11.4f, 3, 13);
                    break;
                case Kind.Play:
                    Begin(4, 2); End(14, 8); End(4, 14); painter.ClosePath();
                    break;
                case Kind.Sword:
                    Begin(6, 7.5f); End(11, 2.5f); End(14, 2); End(13.5f, 5); End(8.5f, 10); painter.ClosePath();
                    Line(4, 8, 8, 12);
                    Line(6, 10, 2.5f, 13.5f);
                    Line(2, 13, 3, 14);
                    break;
                case Kind.Flask:
                    Line(6, 2, 10, 2);
                    Begin(6.5f, 2); End(6.5f, 6); End(2.5f, 12.5f); End(3.5f, 14);
                    End(12.5f, 14); End(13.5f, 12.5f); End(9.5f, 6); End(9.5f, 2);
                    Line(4.5f, 9.5f, 11.5f, 9.5f);
                    break;
                case Kind.Door:
                    Begin(3, 14); End(3, 2); End(13, 2); End(13, 14); End(9, 14);
                    Begin(3, 2); End(9, 4); End(9, 14.5f); End(3, 14); painter.ClosePath();
                    Line(6.7f, 8.5f, 7, 8.5f);
                    break;
                case Kind.Save:
                    DrawSave(painter);
                    break;
                case Kind.Rename:
                    Begin(3, 10); End(11, 2); End(14, 5); End(6, 13); End(2, 14); painter.ClosePath();
                    Line(9, 4, 12, 7);
                    break;
                case Kind.Delete:
                    Line(2, 4, 14, 4); Begin(6, 4); End(6, 2); End(10, 2); End(10, 4);
                    Begin(4, 4); End(5, 14); End(11, 14); End(12, 4);
                    Line(8, 7, 8, 11);
                    break;
            }
        }

        internal static void DrawSave(Painter2D painter)
        {
            painter.MoveTo(new Vector2(8, 2));
            painter.LineTo(new Vector2(8, 10));
            painter.MoveTo(new Vector2(5, 7));
            painter.LineTo(new Vector2(8, 10));
            painter.LineTo(new Vector2(11, 7));
            painter.MoveTo(new Vector2(2, 10));
            painter.LineTo(new Vector2(2, 14));
            painter.LineTo(new Vector2(14, 14));
            painter.LineTo(new Vector2(14, 10));
        }
    }
}

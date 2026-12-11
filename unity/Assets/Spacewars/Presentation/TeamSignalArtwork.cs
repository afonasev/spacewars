using System;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    // Fixed silhouette proportions are artwork, not gameplay tuning.
    public static class TeamSignalArtwork
    {
        public static readonly TeamSignalKind[] Sectors={TeamSignalKind.Attack,TeamSignalKind.Recon,TeamSignalKind.Defend};
        public static string Title(TeamSignalKind kind)=>kind==TeamSignalKind.Attack?"Атака":kind==TeamSignalKind.Defend?"Защита":"Разведка";
        public static Color Paint(TeamSignalKind kind)=>kind==TeamSignalKind.Attack?new Color(1,.48f,.35f):kind==TeamSignalKind.Defend?new Color(.32f,.85f,1):new Color(1,.76f,.30f);
        public static void Glyph(Painter2D p,Vector2 at,TeamSignalKind kind,float size,Color color)
        {
            float r=size*.34f;p.strokeColor=color;p.fillColor=color;p.lineWidth=Mathf.Max(1.5f,size*.085f);
            if(kind==TeamSignalKind.Attack){foreach(float y in new[]{-.14f,.18f}){p.BeginPath();p.MoveTo(at+new Vector2(-r,size*y+r*.25f));p.LineTo(at+new Vector2(0,size*y-r*.65f));p.LineTo(at+new Vector2(r,size*y+r*.25f));p.Stroke();}}
            else if(kind==TeamSignalKind.Defend){p.BeginPath();p.MoveTo(at+new Vector2(-r,-r));p.LineTo(at+new Vector2(0,-r*.7f));p.LineTo(at+new Vector2(r,-r));p.LineTo(at+new Vector2(r,r*.2f));p.LineTo(at+new Vector2(0,r*1.1f));p.LineTo(at+new Vector2(-r,r*.2f));p.ClosePath();p.Stroke();}
            else {p.BeginPath();for(int i=0;i<=24;i++){float a=i*Mathf.PI*2/24;var q=at+new Vector2(Mathf.Cos(a)*r*1.2f,Mathf.Sin(a)*r*.72f);if(i==0)p.MoveTo(q);else p.LineTo(q);}p.ClosePath();p.Stroke();p.BeginPath();p.Arc(at,r*.28f,0,360);p.Fill();}
        }
        internal static void AlliedMark(Painter2D p, Vector2 at, TeamSignalKind kind, float size, Color owner, bool focused)
        {
            float radius = size * .62f;
            p.fillColor = new Color(.035f, .06f, .08f, .97f);
            p.strokeColor = owner;
            p.lineWidth = Mathf.Max(1, size * .08f);
            p.BeginPath(); p.Arc(at,radius,0,360); p.Fill(); p.Stroke();
            Glyph(p,at,kind,size*.83f,Paint(kind));
            if (!focused) return;
            p.strokeColor = OrbitalTheme.Ink;
            p.BeginPath(); p.Arc(at,radius+3,0,360); p.Stroke();
        }

        public static void Mark(Painter2D p,Vector2 ground,TeamSignalKind kind,float size,float alpha,bool map,Color? ownerPaint=null)
        {
            if(alpha<=0)return;var color=ownerPaint??Paint(kind);color.a=alpha;
            p.strokeColor=color;p.lineWidth=Mathf.Max(1,size*.07f);
            if(map){p.fillColor=new Color(.035f,.06f,.08f,.92f*alpha);p.BeginPath();p.Arc(ground,size*.62f,0,360);p.Fill();p.Stroke();Glyph(p,ground,kind,size*.85f,color);}
            else{p.BeginPath();for(int i=0;i<=32;i++){float a=i*Mathf.PI*2/32;var q=ground+new Vector2(Mathf.Cos(a)*size*.65f,Mathf.Sin(a)*size*.23f);if(i==0)p.MoveTo(q);else p.LineTo(q);}p.ClosePath();p.Stroke();Glyph(p,ground-new Vector2(0,size*1.05f),kind,size,color);}
        }
    }
    public sealed class TeamSignalWheel : VisualElement
    {
        internal enum Icon { Bot, Bots, Pin, All, Main, Group, Timer, Permanent, Transfer, Cancel, Confirm }

        internal readonly struct Option
        {
            internal readonly string Text, Id;
            internal readonly Color Color;
            internal readonly TeamSignalKind? Signal;
            internal readonly Icon Icon;

            internal Option(string text, Color color, Icon icon, string id = null)
            { Text = text; Color = color; Icon = icon; Id = id; Signal = null; }

            internal Option(TeamSignalKind signal)
            {
                Text = TeamSignalArtwork.Title(signal);
                Color = TeamSignalArtwork.Paint(signal);
                Signal = signal;
                Icon = default;
                Id = signal.ToString().ToLowerInvariant();
            }
        }

        private Option[] options;
        private Label[] titles;
        private readonly Label center;
        private bool original;
        public int Selected { get; private set; } = -1;

        public TeamSignalWheel()
        {
            name = "team-signal-wheel";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            generateVisualContent += Draw;
            center = new Label { pickingMode = PickingMode.Ignore };
            center.style.position = Position.Absolute;
            center.style.unityTextAlign = TextAnchor.MiddleCenter;
            center.style.whiteSpace = WhiteSpace.Normal;
            ShowSignals();
            RegisterCallback<GeometryChangedEvent>(_ => LayoutTitles());
        }

        internal void ShowSignals()
        {
            var signals = Array.ConvertAll(TeamSignalArtwork.Sectors, kind => new Option(kind));
            SetOptions(signals, null);
        }

        internal void SetOptions(Option[] items, string context, Color? color = null)
        {
            Clear();
            original = context == null;
            options = items;
            titles = new Label[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                var label = new Label(item.Text)
                {
                    name = "team-signal-label-" + (item.Id ?? i.ToString()),
                    pickingMode = PickingMode.Ignore
                };
                label.style.position = Position.Absolute;
                label.style.unityTextAlign = TextAnchor.MiddleCenter;
                label.style.whiteSpace = original ? WhiteSpace.NoWrap : WhiteSpace.Normal;
                label.style.color = original ? OrbitalTheme.Ink : item.Color;
                label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
                label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
                titles[i] = label;
                Add(label);
            }
            if (!original)
            {
                center.text = context;
                center.style.color = color ?? OrbitalTheme.Ink;
                Add(center);
            }
            LayoutTitles();
            Choose(Vector2.zero, 1);
        }

        private void LayoutTitles()
        {
            float size = contentRect.width;
            if (size <= 0) return;
            for (int i = 0; i < titles.Length; i++)
            {
                var title = titles[i];
                if (original)
                {
                    float x = i == 0 ? .50f : i == 1 ? .74f : .26f;
                    title.style.left = Mathf.Round(size * (x - .145f));
                    title.style.top = Mathf.Round(size * (i == 0 ? .205f : .71f));
                    title.style.width = Mathf.Round(size * .29f);
                    title.style.height = Mathf.Round(size * .08f);
                    title.style.fontSize = Mathf.Max(10, Mathf.Round(size * .052f));
                    continue;
                }

                var at = SectorPoint(i, size, titles.Length > 5 ? .34f : .33f);
                float width = size * (titles.Length > 5 ? .27f : .35f);
                title.style.width = width;
                title.style.height = size * .14f;
                title.style.left = Mathf.Clamp(at.x - width * .5f, 0, size - width);
                title.style.top = Mathf.Clamp(at.y - size * .009f, 0, size * .86f);
                title.style.fontSize = Mathf.Max(9, Mathf.Round(size * (titles.Length > 5 ? .041f : .048f)));
            }
            center.style.left = center.style.top = size * .31f;
            center.style.width = center.style.height = size * .38f;
            center.style.fontSize = Mathf.Max(10, Mathf.Round(size * .047f));
        }

        private Vector2 SectorPoint(int index, float size, float radius)
        {
            float angle = (-90f + index * 360f / options.Length) * Mathf.Deg2Rad;
            return Vector2.one * (size * .5f) + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (size * radius);
        }

        public void Choose(Vector2 direction, float deadzone)
        {
            var step = Math.PI * 2 / options.Length;
            Selected = direction.magnitude <= deadzone ? -1 :
                (int)Math.Floor((Math.Atan2(direction.x, -direction.y) + Math.PI * 2 + step / 2) % (Math.PI * 2) / step);
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float size = contentRect.width;
            var at = Vector2.one * (size * .5f);
            var p = ctx.painter2D;
            float step = 360f / options.Length;
            for (int i = 0; i < options.Length; i++)
            {
                float start = -90 - step / 2 + i * step;
                float end = start + step;
                p.fillColor = i == Selected ? new Color(.08f,.27f,.33f,.97f) : new Color(.035f,.06f,.08f,.94f);
                p.strokeColor = i == Selected ? OrbitalTheme.Cyan : new Color(.38f,.48f,.54f);
                p.lineWidth = i == Selected ? 2 : 1;
                p.BeginPath();
                for (int k = 0; k <= 32; k++)
                {
                    float angle = Mathf.Lerp(start, end, k / 32f) * Mathf.Deg2Rad;
                    var point = at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (size * .49f);
                    if (k == 0) p.MoveTo(point); else p.LineTo(point);
                }
                for (int k = 32; k >= 0; k--)
                {
                    float angle = Mathf.Lerp(start, end, k / 32f) * Mathf.Deg2Rad;
                    p.LineTo(at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (size * .20f));
                }
                p.ClosePath(); p.Fill(); p.Stroke();

                var glyph = SectorPoint(i, size, .34f) - Vector2.up * (size * .035f);
                var option = options[i];
                if (option.Signal.HasValue) TeamSignalArtwork.Glyph(p, glyph, option.Signal.Value, size * .13f, option.Color);
                else DrawOrderIcon(p, glyph, option.Icon, size * .078f, option.Color);
            }

            p.fillColor = new Color(.035f,.06f,.08f,1);
            p.strokeColor = new Color(.38f,.48f,.54f);
            p.lineWidth = 1;
            p.BeginPath(); p.Arc(at, size * .20f, 0, 360); p.Fill(); p.Stroke();
            if (!original) return;
            p.fillColor = p.strokeColor = OrbitalTheme.Ink;
            p.lineWidth = Mathf.Max(1.2f, size * .006f);
            p.BeginPath(); p.Arc(at, Mathf.Max(1.5f, size * .008f), 0, 360); p.Fill();
            foreach (float radius in new[] { size * .035f, size * .065f })
                foreach (float start in new[] { -42f, 138f })
                { p.BeginPath(); p.Arc(at, radius, start, start + 84); p.Stroke(); }
        }

        internal static void DrawOrderIcon(Painter2D p, Vector2 at, Icon icon, float size, Color paint)
        {
            p.strokeColor = paint;
            p.lineWidth = Mathf.Max(1, size * .09f);
            float r = size * .45f;
            void Line(params Vector2[] points)
            {
                p.BeginPath(); p.MoveTo(at + points[0]);
                for (int i = 1; i < points.Length; i++) p.LineTo(at + points[i]);
                p.Stroke();
            }
            void Box(float x, float y, float half)
            {
                Line(new Vector2(x-half,y-half),new Vector2(x+half,y-half),new Vector2(x+half,y+half),
                    new Vector2(x-half,y+half),new Vector2(x-half,y-half));
            }
            void Ring(Vector2 offset, float radius)
            { p.BeginPath(); p.Arc(at + offset, radius, 0, 360); p.Stroke(); }

            switch (icon)
            {
                case Icon.Bot:
                case Icon.Bots:
                    Box(0, 0, r * .70f);
                    Line(new Vector2(0,-r),new Vector2(0,-r*.70f));
                    Ring(new Vector2(-r*.25f,0),r*.09f); Ring(new Vector2(r*.25f,0),r*.09f);
                    if (icon == Icon.Bots) Line(new Vector2(-r,r),new Vector2(r,r));
                    break;
                case Icon.Pin:
                    Ring(new Vector2(0,-r*.2f),r*.46f);
                    Line(new Vector2(-r*.44f,0),new Vector2(0,r),new Vector2(r*.44f,0));
                    break;
                case Icon.All:
                case Icon.Main:
                case Icon.Group:
                    Box(0,-r*.45f,icon==Icon.Main?r*.46f:r*.27f);
                    Box(-r*.52f,r*.48f,r*.27f); Box(r*.52f,r*.48f,r*.27f);
                    if (icon == Icon.All) Box(0,r*.48f,r*.19f);
                    break;
                case Icon.Timer:
                    Ring(Vector2.zero,r);
                    Line(new Vector2(0,-r*.54f),Vector2.zero,new Vector2(r*.46f,r*.29f));
                    break;
                case Icon.Permanent:
                    Ring(new Vector2(-r*.40f,0),r*.46f); Ring(new Vector2(r*.40f,0),r*.46f);
                    break;
                case Icon.Transfer:
                    Line(new Vector2(-r,-r*.25f),new Vector2(r,-r*.25f),new Vector2(r*.56f,-r*.70f));
                    Line(new Vector2(r,r*.25f),new Vector2(-r,r*.25f),new Vector2(-r*.56f,r*.70f));
                    break;
                case Icon.Cancel:
                    Line(new Vector2(-r,-r),new Vector2(r,r)); Line(new Vector2(r,-r),new Vector2(-r,r));
                    break;
                case Icon.Confirm:
                    Line(new Vector2(-r,0),new Vector2(-r*.27f,r*.62f),new Vector2(r,-r*.57f));
                    break;
            }
        }
    }
}

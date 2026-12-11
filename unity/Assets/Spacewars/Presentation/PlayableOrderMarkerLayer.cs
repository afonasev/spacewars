using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    // Personal selection feedback, accepted orders and their observed queue links.
    public sealed class PlayableOrderMarkerLayer : VisualElement
    {
        IReadOnlyList<PlayableQueueMarker> markers=Array.Empty<PlayableQueueMarker>();
        private IReadOnlyList<NavLocation> inputPulse=Array.Empty<NavLocation>();
        private float inputProgress=1;
        readonly Func<NavLocation,Vector2?> project;readonly bool compact;readonly float scale;readonly EnvironmentArtProfile art;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        internal int InputPulseDrawFrame { get; private set; } = -1;
#endif
        public int VisibleCount=>markers.Count;
        public PlayableOrderMarkerLayer(Func<NavLocation,Vector2?> project,bool compact=false,EnvironmentArtProfile art=null,bool tactical=false)
        {
            this.project=project;this.compact=compact;scale=compact?.46f:tactical?.79f:1f;this.art=art??EnvironmentArtProfile.Load();this.art.Validate();pickingMode=PickingMode.Ignore;name="tactical-order-markers";
            style.position=Position.Absolute;style.left=0;style.right=0;style.top=0;style.bottom=0;generateVisualContent+=Draw;
        }
        public void Set(IReadOnlyList<PlayableQueueMarker> next,IReadOnlyList<NavLocation> pulse=null,double progress=1)
        {markers=next??Array.Empty<PlayableQueueMarker>();inputPulse=pulse??Array.Empty<NavLocation>();inputProgress=(float)progress;MarkDirtyRepaint();}
        void Draw(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            foreach (var location in inputPulse)
            {
                var point = project(location);
                if (!point.HasValue || !contentRect.Contains(point.Value)) continue;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                InputPulseDrawFrame = Time.frameCount;
#endif
                p.strokeColor = new Color(.88f, .95f, 1, (1-inputProgress)*.75f);
                p.lineWidth = art.orderMarkerWidth;
                p.BeginPath();
                p.Arc(point.Value, Mathf.Lerp(3, 6, inputProgress)*scale, 0, 360);
                p.Stroke();
            }
            // Paint links first so a crossing segment can never obscure a node or its number.
            foreach (var marker in markers)
            {
                if (marker.Incoming.Count == 0 || !marker.Location.HasValue) continue;
                var end = project(marker.Location.Value);
                if (!end.HasValue) continue;
                var color = ChainColor(marker);
                color.a *= marker.ConfirmationElapsed >= 0 ? .78f : .55f;
                foreach (var origin in marker.Incoming)
                {
                    var from = project(origin);
                    if (from.HasValue) DrawLink(p, from.Value, end.Value, color);
                }
            }
            foreach (var marker in markers)
            {
                if (!marker.Location.HasValue) continue;
                var point = project(marker.Location.Value);
                if (!point.HasValue || !contentRect.Contains(point.Value)) continue;
                var at = point.Value;
                if (marker.ChainElapsed >= 0) DrawNode(ctx, at, marker);
                if (marker.ConfirmationElapsed >= 0)
                    DrawBrackets(p, at, marker.Kind, (float)marker.ConfirmationElapsed);
                else if (marker.ChainElapsed < 0)
                {
                    float radius = art.orderMarkerRadius * (scale == 1 ? 1 : .5f);
                    float font = art.orderMarkerFontSize * (scale == 1 ? 1 : .625f);
                    var color = marker.Attack ? Color.red : Color.green;
                    p.lineWidth = art.orderMarkerWidth;
                    p.strokeColor = color;
                    p.BeginPath(); p.Arc(at, radius, 0, 360); p.Stroke();
                    Number(ctx, at, marker.Number, font, color);
                }
            }
        }

        static Color Tint(PlayableCommandKind kind) => kind == PlayableCommandKind.Move
            ? new Color(.60f,1,.77f) : new Color(1,.60f,.52f);

        static Color ChainColor(PlayableQueueMarker marker)
        {
            var color = Tint(marker.Kind);
            color.a = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.75f, 1, (float)marker.ChainElapsed));
            return color;
        }

        void Outline(Painter2D p, Color color, float width)
        {
            p.strokeColor = new Color(.07f,.12f,.12f,color.a);
            p.lineWidth = width + art.orderConfirmationOutline;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }

        void DrawLink(Painter2D p, Vector2 from, Vector2 to, Color color)
        {
            var delta = to - from;
            float length = delta.magnitude;
            if (length < 1) return;
            var direction = delta / length;
            p.BeginPath();
            for (float distance = 0; distance < length; distance += 8)
            {
                p.MoveTo(from + direction * distance);
                p.LineTo(from + direction * Mathf.Min(distance + 4, length));
            }
            Outline(p, color, compact ? 1 : 1.45f);
        }

        static void Number(MeshGenerationContext ctx, Vector2 center, int number, float font, Color color)
        {
            var text = number.ToString();
            var pos = center - new Vector2(text.Length*font*.28f, font*.55f);
            ctx.DrawText(text, pos, font, color, null);
        }

        void DrawNode(MeshGenerationContext ctx, Vector2 at, PlayableQueueMarker marker)
        {
            var color = ChainColor(marker);
            var p = ctx.painter2D;
            float r = compact ? 2.1f : 4.2f;
            p.BeginPath();
            if (marker.Attack)
            {
                p.MoveTo(at + Vector2.up*r); p.LineTo(at + Vector2.right*r);
                p.LineTo(at + Vector2.down*r); p.LineTo(at + Vector2.left*r); p.ClosePath();
            }
            else p.Arc(at, r, 0, 360);
            Outline(p, color, 1.4f);
            if (compact && marker.ConfirmationElapsed < 0) return;
            float font = compact ? 9 : 12;
            float offset = compact ? 10 : 16;
            if (marker.ConfirmationElapsed >= 0)
            {
                float outerRadius = art.orderConfirmationRadius * (1 + art.orderConfirmationTravel) * scale;
                offset = Mathf.Max(offset, outerRadius + font * .5f + art.orderConfirmationWidth + 1);
            }
            var center = at - Vector2.up * offset;
            var shadow = new Color(.06f,.1f,.1f,color.a);
            Number(ctx, center - Vector2.one, marker.Number, font, shadow);
            Number(ctx, center + Vector2.one, marker.Number, font, shadow);
            Number(ctx, center, marker.Number, font, new Color(.96f,1,.98f,color.a));
        }

        void DrawBrackets(Painter2D p, Vector2 at, PlayableCommandKind kind, float elapsed)
        {
            float t = elapsed / art.orderConfirmationDuration;
            if (t >= 1) return;
            float travel = 1 - Mathf.SmoothStep(0, 1, t/art.orderConfirmationConverge);
            float r = art.orderConfirmationRadius * scale * (1 + travel*art.orderConfirmationTravel);
            var color = Tint(kind);
            color.a = art.orderConfirmationOpacity * (1 - Mathf.SmoothStep(0, 1,
                Mathf.InverseLerp(art.orderConfirmationFadeStart, 1, t)));
            float width = compact ? art.orderConfirmationWidth*.75f : art.orderConfirmationWidth;
            bool direct = kind == PlayableCommandKind.Attack;
            int count = direct ? 4 : 3;
            p.BeginPath();
            for (int i = 0; i < count; i++)
            {
                float angle = (-90 + i*360f/count)*Mathf.Deg2Rad;
                var axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle))*r;
                var side = new Vector2(-axis.y, axis.x);
                if (direct)
                {
                    p.MoveTo(at + axis - side*.5f); p.LineTo(at + axis - side);
                    p.LineTo(at + axis*.5f - side);
                }
                else
                {
                    p.MoveTo(at + axis - side*.37f); p.LineTo(at + axis*.68f);
                    p.LineTo(at + axis + side*.37f);
                }
            }
            if (kind != PlayableCommandKind.Move)
            {
                p.MoveTo(at - Vector2.right*r*.30f); p.LineTo(at + Vector2.right*r*.30f);
                p.MoveTo(at - Vector2.up*r*.30f); p.LineTo(at + Vector2.up*r*.30f);
            }
            Outline(p, color, width);
            if (kind == PlayableCommandKind.Move)
            {
                p.fillColor = color;
                p.BeginPath(); p.Arc(at, Mathf.Max(1.3f,r*.16f), 0, 360); p.Fill();
            }
        }
        public static Vector2? WorldPoint(VisualElement root,Camera camera,PlayableProfile profile,NavLocation location,bool mirrored=false)
        {
            if(root?.panel==null||camera==null)return null;
            var p=location.Position;
            var world=new Vector3((float)p.X,(float)PlayableWorld.PresentationHeight(profile.AuthoredMap,location)+.1f,(float)p.Z);
            var viewport=camera.WorldToViewportPoint(world);if(viewport.z<=0||viewport.x<0||viewport.x>1||viewport.y<0||viewport.y>1)return null;
            if(mirrored)viewport.x=1-viewport.x;
            if(camera.targetTexture!=null)return new Vector2((camera.rect.x+viewport.x*camera.rect.width)*root.contentRect.width,(1-camera.rect.y-viewport.y*camera.rect.height)*root.contentRect.height);
            var screen=camera.WorldToScreenPoint(world);if(mirrored)screen.x=camera.pixelRect.xMax-(screen.x-camera.pixelRect.x);return RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(screen.x,Screen.height-screen.y));
        }
    }
}

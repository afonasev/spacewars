using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed class OrbitalLoadingEmblem : VisualElement
    {
        public float AnimationPhase => Time.realtimeSinceStartup;
        public int PaintCount { get; private set; }
        public float LastPaintedPhase { get; private set; }

        public OrbitalLoadingEmblem()
        {
            name = "loading-emblem";
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
        }

        private void Paint(MeshGenerationContext context)
        {
            LastPaintedPhase = AnimationPhase;
            PaintCount++;
            var painter = context.painter2D;
            var center = contentRect.center;
            var radius = Mathf.Max(0, Mathf.Min(contentRect.width, contentRect.height) * .5f - 2);
            if (radius <= 0) return;
            void Arc(float start, float sweep, Color color)
            {
                painter.strokeColor = color;
                painter.lineWidth = 2;
                painter.BeginPath();
                for (int i = 0; i <= 32; i++)
                {
                    float angle = (start + sweep * i / 32) * Mathf.Deg2Rad;
                    var point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                    if (i == 0) painter.MoveTo(point); else painter.LineTo(point);
                }
                painter.Stroke();
            }
            Arc(0, 360, new Color(.39f, .48f, .51f));
            Arc(LastPaintedPhase * 180, 95, new Color(.39f, .94f, .86f));
        }
    }

    internal static class OrbitalLoadingView
    {
        internal static void SetTitle(VisualElement screen, string title)
        {
            var label = screen.Q<Label>("loading-map-title");
            // The lobby selector includes seat capacity, which only applies when choosing a map.
            int capacity = title?.LastIndexOf(" (", System.StringComparison.Ordinal) ?? -1;
            if (capacity > 0 && title.EndsWith(")", System.StringComparison.Ordinal) &&
                int.TryParse(title.Substring(capacity + 2, title.Length - capacity - 3), out _))
                title = title.Substring(0, capacity);
            label.text = title;
            label.style.display = string.IsNullOrEmpty(title) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        internal static VisualElement Create(VisualElement root, string status)
        {
            var screen = OrbitalTheme.Screen(root, "loading-screen");
            OrbitalTheme.Install(screen);
            CommandPostBackdrop.Apply(screen, 0);
            var shade = new VisualElement { pickingMode = PickingMode.Ignore };
            shade.AddToClassList("orbital-loading-shade");
            shade.generateVisualContent += DrawGradient;
            screen.Add(shade);

            var wordmark = new Image { name = "loading-wordmark", image = Resources.Load<Texture2D>("CommandPost/Wordmark"), scaleMode = ScaleMode.ScaleToFit };
            wordmark.AddToClassList("orbital-loading-wordmark");
            screen.Add(wordmark);
            var activity = new VisualElement();
            activity.AddToClassList("orbital-loading-activity");
            screen.Add(activity);
            var title = OrbitalTheme.Text("", "orbital-loading-title");
            title.name = "loading-map-title";
            title.style.display = DisplayStyle.None;
            activity.Add(title);
            var row = new VisualElement();
            row.AddToClassList("orbital-loading-line");
            activity.Add(row);
            var emblem = new OrbitalLoadingEmblem();
            row.Add(emblem);
            var label = OrbitalTheme.Text(status, "orbital-loading-status");
            label.name = "loading-status";
            row.Add(label);
            var profile = OrbitalTheme.Text("", "orbital-loading-profile");
            profile.name = "loading-profile";
            profile.style.display = DisplayStyle.None;
            activity.Add(profile);
            emblem.schedule.Execute(() => {
                if (screen.resolvedStyle.display != DisplayStyle.None) emblem.MarkDirtyRepaint();
            }).Every(16);
            return screen;
        }

        private static void DrawGradient(MeshGenerationContext context)
        {
            var area = context.visualElement.contentRect;
            if (area.width <= 0 || area.height <= 0) return;
            var mesh = context.Allocate(6, 12);
            void Edge(float y, float alpha)
            {
                Color32 tint = new Color(.025f, .05f, .08f, alpha);
                mesh.SetNextVertex(new Vertex { position = new Vector3(0, y, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(area.width, y, Vertex.nearZ), tint = tint });
            }
            Edge(0, .04f);
            Edge(area.height * .58f, .08f);
            Edge(area.height, .94f);
            for (ushort first = 0; first <= 2; first += 2)
            {
                mesh.SetNextIndex(first); mesh.SetNextIndex((ushort)(first + 1)); mesh.SetNextIndex((ushort)(first + 2));
                mesh.SetNextIndex((ushort)(first + 2)); mesh.SetNextIndex((ushort)(first + 1)); mesh.SetNextIndex((ushort)(first + 3));
            }
        }
    }
}

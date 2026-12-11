using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    // All art coordinates are pixels in the approved painting. Resize the stage as one piece
    // so the scout, antenna spindle and windows stay registered with the landscape.
    internal sealed class CommandPostBackdrop : VisualElement
    {
        private const float ArtWidth = 1585, ArtHeight = 992;
        private const float ArrivalSeconds = 3.6f;
        private static bool entranceUsed;

        private readonly VisualElement stage;
        private readonly Image scout, tyres, shadow;
        private readonly Image[] dust = new Image[4];
        private readonly CommandPostWorkLights workLights;
        private readonly Antenna rotor;
        private readonly VisualElement[] shutters;
        private bool entering;
        private double elapsed;
        private float rightEdge = ArtWidth;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void BeginSession() => entranceUsed = false;

        // Secondary screens start with the scout parked. Opening them, including the
        // startup loading screen, must not consume the main menu's first arrival.
        internal static void Apply(VisualElement page, float shadeOpacity = .32f)
        {
            var backdrop = new CommandPostBackdrop(false);
            page.Insert(0, backdrop);
            if (shadeOpacity > 0)
            {
                var shade = new VisualElement { pickingMode = PickingMode.Ignore };
                shade.StretchToParentSize();
                shade.style.backgroundColor = new Color(.025f, .05f, .075f, shadeOpacity);
                page.Insert(1, shade);
            }
            backdrop.schedule.Execute(() => {
                if (page.resolvedStyle.display == DisplayStyle.None || backdrop.worldBound.width <= 0)
                {
                    backdrop.workLights.Sleep();
                    return;
                }
                backdrop.elapsed = Time.realtimeSinceStartupAsDouble;
                backdrop.PaintMotion();
            }).Every(50);
        }

        internal static void ApplyReadingShade(VisualElement page)
        {
            Apply(page, 0);
            var shade = new VisualElement { pickingMode = PickingMode.Ignore };
            shade.StretchToParentSize();
            page.Insert(1, shade);
            shade.generateVisualContent += context => {
                var size = shade.contentRect.size;
                if (size.x <= 0 || size.y <= 0) return;
                var mesh = context.Allocate(8, 18);
                void Stop(float x, float alpha)
                {
                    Color32 tint = new Color(.025f, .05f, .075f, alpha);
                    mesh.SetNextVertex(new Vertex { position = new Vector3(x, 0, Vertex.nearZ), tint = tint });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(x, size.y, Vertex.nearZ), tint = tint });
                }
                float contentEdge = Mathf.Min(700, size.x * .58f);
                Stop(0, .96f);
                Stop(contentEdge * .78f, .94f);
                Stop(contentEdge, .78f);
                Stop(Mathf.Min(size.x, contentEdge + size.x * .19f), 0);
                for (ushort i = 0; i < 6; i += 2)
                {
                    mesh.SetNextIndex(i); mesh.SetNextIndex((ushort)(i+2)); mesh.SetNextIndex((ushort)(i+1));
                    mesh.SetNextIndex((ushort)(i+1)); mesh.SetNextIndex((ushort)(i+2)); mesh.SetNextIndex((ushort)(i+3));
                }
            };
        }

        internal CommandPostBackdrop(bool mainMenu = true)
        {
            name = "command-post-backdrop";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.right = style.top = style.bottom = 0;
            style.overflow = Overflow.Hidden;
            stage = Place(this, new VisualElement(), 0, 0, ArtWidth, ArtHeight);
            stage.style.backgroundImage = Resources.Load<Texture2D>("CommandPost/Dusk");
            stage.style.transformOrigin = new TransformOrigin(0, 0);

            // Each patch contains the unlit glass, frame and surrounding falloff in art coordinates.
            shutters = new[] { Window(0, 672, 555, 46, 32), Window(1, 875, 582, 40, 32),
                Window(2, 638, 558, 28, 28) };
            rotor = Place(stage, new Antenna(), 1108, 231, 365, 155);
            workLights = Place(stage, new CommandPostWorkLights(), 885, 380, 700, 360);

            shadow = Picture("ScoutShadow", 875, 747, 453, 85);
            for (int i = 0; i < dust.Length; i++)
                dust[i] = Picture("RoadDust", 1155, 758, 88, 36);
            tyres = Picture("ScoutTyres", 875, 718, 350, 94);
            scout = Picture("Scout", 875, 628, 350, 184);
            // Common ground anchor expressed in the three differently cropped sprites.
            shadow.style.transformOrigin = new TransformOrigin(180, 45);
            tyres.style.transformOrigin = new TransformOrigin(180, 74);
            scout.style.transformOrigin = new TransformOrigin(180, 164);
            entering = mainMenu && !entranceUsed;
            if (mainMenu) entranceUsed = true;
            RegisterCallback<GeometryChangedEvent>(e => Resize(e.newRect.size));
            PaintMotion();
        }

        private static T Place<T>(VisualElement parent, T child, float x, float y, float w, float h) where T : VisualElement
        {
            child.pickingMode = PickingMode.Ignore;
            child.style.position = Position.Absolute;
            child.style.left = x;
            child.style.top = y;
            child.style.width = w;
            child.style.height = h;
            parent.Add(child);
            return child;
        }

        private Image Picture(string asset, float x, float y, float w, float h) =>
            Place(stage, new Image { name = asset, scaleMode = ScaleMode.StretchToFill,
                image = Resources.Load<Texture2D>("CommandPost/" + asset) }, x, y, w, h);

        private Image Window(int slot, float x, float y, int width, int height)
        {
            var window = Picture("WindowShadows", x, y, width, height);
            window.uv = new Rect(slot * 48f / 144, 1 - height / 32f, width / 144f, height / 32f);
            return window;
        }

        private static void Frame(Image sheet, int index, int columns, int rows)
        {
            sheet.uv = new Rect(index % columns / (float)columns, 1 - (index / columns + 1f) / rows,
                1f / columns, 1f / rows);
        }

        private void Resize(Vector2 viewport)
        {
            if (viewport.x <= 0 || viewport.y <= 0) return;
            float zoom = Mathf.Max(viewport.x / ArtWidth, viewport.y / ArtHeight);
            // On a super-wide display extend the dark area behind the menu; keep the parked scout in view.
            zoom = Mathf.Min(zoom, viewport.y / ArtHeight * 1.28f);
            float extra = viewport.x - ArtWidth * zoom;
            float left = extra >= 0 ? extra : extra * .5f;
            float top = (viewport.y - ArtHeight * zoom) * .54f;
            stage.style.scale = new Scale(new Vector3(zoom, zoom, 1));
            stage.style.translate = new Translate(left, top);
            rightEdge = (viewport.x - left) / zoom;
            PaintMotion();
        }

        internal void Park()
        {
            entering = false;
            PaintMotion();
        }

        internal void Advance(float seconds)
        {
            if (layout.width <= 0 || float.IsNaN(layout.width)) return;
            elapsed += seconds;
            PaintMotion();
        }

        private void PaintMotion()
        {
            MoveScout();
            rotor.SetYaw((float)(elapsed % 32) * (2 * Mathf.PI / 32));
            workLights.Present(elapsed);
            for (int i = 0; i < shutters.Length; i++)
            {
                float phase = (float)((elapsed + i * 4.3) % (21 + i * 3.7));
                float dark = Mathf.SmoothStep(0, 1, (phase - 6) * 2)
                           * (1 - Mathf.SmoothStep(0, 1, (phase - 12) * 2));
                shutters[i].style.opacity = dark;
            }
        }

        private float RoadOffset(float t)
        {
            // Enter already at road speed. Integrate a cosine braking curve to reach zero speed at the mark.
            const float brakeAt = .44f;
            float brake = Mathf.InverseLerp(brakeAt, 1, t);
            float progress = (Mathf.Min(t, brakeAt) + (1 - brakeAt) *
                (brake + Mathf.Sin(brake * Mathf.PI) / Mathf.PI) * .5f) / ((1 + brakeAt) * .5f);
            return Mathf.Max(0, (rightEdge + 48 - 875) * (1 - progress));
        }

        private void MoveScout()
        {
            float t = entering ? Mathf.Clamp01((float)elapsed / ArrivalSeconds) : 1;
            float brake = Mathf.InverseLerp(.44f, 1, t);
            float dx = RoadOffset(t);
            float dy = -.19f * dx;
            const float perspective = .00034f;
            float size = 1 / (1 + perspective * dx);
            var scale = new Scale(new Vector3(size, size, 1));
            tyres.style.scale = scout.style.scale = shadow.style.scale = scale;

            // Integrate road distance divided by projected wheel radius. Each phase therefore
            // covers the same patch of ground even while the scout approaches the camera.
            float road = dx * (1 + .5f * perspective * dx);
            float turns = road / (2 * Mathf.PI * 19);
            int tread = Mathf.RoundToInt(Mathf.Repeat(turns, 1) * 40) % 40;
            Frame(tyres, tread, 5, 8);

            float speed = (1 + Mathf.Cos(brake * Mathf.PI)) * .5f;
            float front = RoadHeight(road), rear = RoadHeight(road + 128);
            float heave = speed * (front + rear) * .35f;
            float pitch = speed * (rear - front) * .37f - .85f * Mathf.Pow(Mathf.Sin(brake * Mathf.PI), 2);
            float idle = (1 - speed) * (.11f * Wave(3.1) + .035f * Wave(5.3));
            tyres.style.translate = shadow.style.translate = new Translate(dx, dy);
            scout.style.translate = new Translate(dx, dy + heave + idle);
            scout.style.rotate = new Rotate(Angle.Degrees(pitch));
            UpdateDust();
        }

        private void UpdateDust()
        {
            // Leave each short-lived puff at the rear tyre contact where it was emitted.
            const float interval = .18f;
            for (int i = 0; i < dust.Length; i++)
            {
                float age = Mathf.Repeat((float)elapsed - i * interval, interval * dust.Length);
                float born = (float)elapsed - age;
                if (!entering || born < 0 || born >= ArrivalSeconds)
                {
                    dust[i].style.opacity = 0;
                    continue;
                }
                float t = born / ArrivalSeconds;
                float dx = RoadOffset(t);
                float size = 1 / (1 + .00034f * dx);
                float life = age / (interval * dust.Length);
                float speed = (1 + Mathf.Cos(Mathf.InverseLerp(.44f, 1, t) * Mathf.PI)) * .5f;
                float spread = size * (.55f + life);
                dust[i].style.scale = new Scale(new Vector3(spread, spread, 1));
                dust[i].style.translate = new Translate(dx + (size - 1) * 145 + age * 10,
                    -.19f * dx - age * 13);
                dust[i].style.opacity = .42f * speed * Mathf.Sin(Mathf.PI * life);
            }
        }

        private static float RoadHeight(float distance) =>
            1.65f * Mathf.Sin(distance * .047f) + .8f * Mathf.Sin(distance * .091f + .7f);

        private float Wave(double hz) => (float)System.Math.Sin(elapsed * (2 * System.Math.PI * hz));

        // Project the rotating antenna around the vertical spindle. The two faces swap at
        // half a turn; the narrow offset between them gives an edge-on profile.
        private sealed class Antenna : VisualElement
        {
            private readonly Texture2D artwork = Resources.Load<Texture2D>("CommandPost/Antenna");
            private float angle;

            internal Antenna() { generateVisualContent += Draw; }
            internal void SetYaw(float yaw) { angle = yaw; MarkDirtyRepaint(); }

            private void Draw(MeshGenerationContext context)
            {
                float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                // At a quarter turn the broad faces are edge-on; the ends still have visible thickness.
                DrawEnd(context, c, s, s > 0 ? 123 : 4, 29, 80);
                DrawEnd(context, c, s, s > 0 ? 319 : 190, 18, 66);
                DrawFace(context, c, s, -Mathf.Sign(c) * 3, new Color32(102, 110, 125, 255));
                DrawFace(context, c, s, Mathf.Sign(c) * 3,
                    c >= 0 ? new Color32(255,255,255,255) : new Color32(177,185,203,255));
            }

            private static void DrawEnd(MeshGenerationContext context, float c, float s, float x, float top, float bottom)
            {
                float arm = x - 151;
                float center = 171 + arm * c;
                float halfWidth = Mathf.Abs(3 * s);
                float rise = 26 + arm * s * .10f;
                var painter = context.painter2D;
                painter.fillColor = new Color32(38, 40, 54, 255);
                painter.BeginPath();
                painter.MoveTo(new Vector2(center - halfWidth, top + rise));
                painter.LineTo(new Vector2(center + halfWidth, top + rise));
                painter.LineTo(new Vector2(center + halfWidth, bottom + rise));
                painter.LineTo(new Vector2(center - halfWidth, bottom + rise));
                painter.ClosePath();
                painter.Fill();
            }

            private void DrawFace(MeshGenerationContext context, float c, float s, float depth, Color32 tint)
            {
                var mesh = context.Allocate(4, 6, artwork);
                void Corner(float x, float y, float u, float v)
                {
                    float arm = x - 151;
                    mesh.SetNextVertex(new Vertex {
                        position = new Vector3(171 + arm * c - depth * s, 26 + y + arm * s * .10f, Vertex.nearZ),
                        tint = tint, uv = new Vector2(u, v)
                    });
                }
                Corner(0, 0, 0, 1); Corner(324, 0, 1, 1);
                Corner(324, 92, 1, 0); Corner(0, 92, 0, 0);
                if (c >= 0)
                {
                    mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                    mesh.SetNextIndex(2); mesh.SetNextIndex(3); mesh.SetNextIndex(0);
                }
                else
                {
                    mesh.SetNextIndex(0); mesh.SetNextIndex(3); mesh.SetNextIndex(2);
                    mesh.SetNextIndex(2); mesh.SetNextIndex(1); mesh.SetNextIndex(0);
                }
            }
        }
    }
}

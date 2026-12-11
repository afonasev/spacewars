using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    // One transparent layer on the painting. Only redraw when either world fixture turns.
    internal sealed class CommandPostWorkLights : Image
    {
        private readonly Quaternion[] rotations = new Quaternion[2];
        private readonly Vector4[] lenses = new Vector4[2], aims = new Vector4[2];
        private readonly Matrix4x4[] models = new Matrix4x4[2];
        private readonly Mesh head;
        private readonly Material finish;
        private readonly Texture facade;
        private Material paint;
        private RenderTexture surface, samples;
        private CommandBuffer commands;
        private bool painted;

        internal CommandPostWorkLights()
        {
            name = "CommandPostWorkLights";
            scaleMode = ScaleMode.StretchToFill;
            var model = BuildingFloodlights.CloseHead;
            head = model.sharedMesh;
            finish = model.GetComponent<Renderer>().sharedMaterial;
            facade = Resources.Load<Texture>("CommandPost/Facade");
            RegisterCallback<DetachFromPanelEvent>(_ => ReleaseSurface());
        }

        internal Quaternion Rotation(int side) => rotations[side];

        internal void Present(double seconds)
        {
            if (panel == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            if (!surface || !surface.IsCreated() || !samples.IsCreated()) CreateSurface();

            var optics = BuildingFloodlights.HeadquartersProfile;
            var pitch = Quaternion.Euler(optics.pitch, 0, 0);
            bool changed = !painted;
            for (int i = 0; i < 2; i++)
            {
                float bearing = BuildingFloodlights.SweepBearing(0, i, seconds);
                var rotation = BuildingFloodlights.HeadRotation(i, bearing);
                changed |= !rotations[i].Equals(rotation);
                rotations[i] = rotation;
                // The two mounting points are registered to the corners of the painted roof.
                var mount = new Vector3((i == 0 ? -118.5f : 118.5f) / 84, optics.mount.y, 0);
                models[i] = Matrix4x4.TRS(mount, rotation, Vector3.one * optics.scale);
                lenses[i] = models[i].MultiplyPoint3x4(optics.lens);
                aims[i] = rotation * pitch * Vector3.forward;
            }
            if (!changed) return;
            paint.SetVectorArray("_Lens", lenses);
            paint.SetVectorArray("_Aim", aims);
            commands.Clear();
            commands.SetRenderTarget(samples);
            commands.ClearRenderTarget(true, true, Color.clear);
            commands.Blit(facade, samples, paint, 0);
            commands.SetRenderTarget(samples);
            foreach (var model in models) commands.DrawMesh(head, model, paint, 0, 1);
            commands.Blit(samples, surface, paint, 2);
            Graphics.ExecuteCommandBuffer(commands);
            painted = true;
            MarkDirtyRepaint();
        }

        private void CreateSurface()
        {
            ReleaseSurface();
            var optics = BuildingFloodlights.HeadquartersProfile;
            surface = new RenderTexture(700, 360, 0, RenderTextureFormat.ARGB32) {
                name = "Menu work lights", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            surface.Create();
            samples = new RenderTexture(surface.width * 2, surface.height * 2, 24, RenderTextureFormat.ARGB32) {
                name = "Menu work light coverage", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            samples.Create();
            image = surface;
            paint = new Material(Resources.Load<Shader>("CommandPost/WorkLights"));
            paint.SetTexture("_CoverageLayer", samples);
            paint.SetVector("_FilterOffset", new Vector4(.85f / samples.width, .85f / samples.height, 0, 0));
            float outer = Mathf.Cos(optics.outerAngle * .5f * Mathf.Deg2Rad);
            float inner = Mathf.Cos(optics.innerAngle * .5f * Mathf.Deg2Rad);
            paint.SetVector("_Cone", new Vector4(1/(optics.range * optics.range), outer,
                1/Mathf.Max(.001f,inner-outer), optics.intensity));
            paint.SetMatrix("_MenuProjection", GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(0,700,-360,0,.1f,30),true));
            paint.SetTexture("_Finish", ModelTexture("baseColorTexture", "_BaseMap", "_MainTex") ?? Texture2D.grayTexture);
            paint.SetTexture("_Leds", ModelTexture("emissiveTexture", "_EmissionMap") ?? Texture2D.blackTexture);
            commands = new CommandBuffer { name = "Command post work lights" };
        }

        private Texture ModelTexture(params string[] properties)
        {
            foreach (string property in properties)
                if (finish.HasProperty(property) && finish.GetTexture(property) is Texture texture)
                    return texture;
            return null;
        }

        internal void Sleep()
        {
            if (painted) ReleaseSurface();
        }

        private void ReleaseSurface()
        {
            painted = false;
            image = null;
            commands?.Release();
            commands = null;
            if (surface) { surface.Release(); Object.Destroy(surface); }
            if (samples) { samples.Release(); Object.Destroy(samples); }
            if (paint) Object.Destroy(paint);
        }
    }
}

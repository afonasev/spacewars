using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Experimental.Rendering;

namespace Spacewars.Presentation
{
    public sealed class UnitOcclusionFeature : ScriptableRendererFeature
    {
        private OutlinePass pass;
        public override void Create() { pass = new OutlinePass(); }
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            if (data.cameraData.camera.TryGetComponent<UnitOcclusionView>(out var view) && view.Owners != 0)
                renderer.EnqueuePass(pass);
        }
        protected override void Dispose(bool disposing) { pass?.Dispose(); }

        private sealed class OutlinePass : ScriptableRenderPass
        {
            private static readonly List<ShaderTagId> Tags = new()
            {
                new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly"), new ShaderTagId("SRPDefaultUnlit")
            };
            private readonly Material[] masks = new Material[8];
            private Material outline;
            private sealed class MaskData { internal readonly List<RendererListHandle> Lists = new(); }
            private sealed class VisibleData { internal RendererListHandle Units; }
            private sealed class CompositeData { internal TextureHandle Mask; internal Material Material; }

            internal OutlinePass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            }
            internal void Dispose()
            {
                foreach (var material in masks) CoreUtils.Destroy(material);
                CoreUtils.Destroy(outline);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var camera = frame.Get<UniversalCameraData>();
                var view = camera.camera.GetComponent<UnitOcclusionView>();
                if (!view || view.Owners == 0) return;
                var resources = frame.Get<UniversalResourceData>();
                var rendering = frame.Get<UniversalRenderingData>();
                var lights = frame.Get<UniversalLightData>();
                if (!outline) outline = CoreUtils.CreateEngineMaterial(Resources.Load<Shader>("UnitOcclusion"));
                var desc = graph.GetTextureDesc(resources.activeColorTexture);
                desc.name = "Unit silhouette mask";
                desc.format = GraphicsFormat.R8G8B8A8_UNorm;
                // The visibility pass shares the opaque scene's depth attachment, including its MSAA samples.
                desc.msaaSamples = graph.GetTextureDesc(resources.activeDepthTexture).msaaSamples;
                desc.bindTextureMS = false;
                desc.clearBuffer = true;
                desc.clearColor = Color.clear;
                var mask = graph.CreateTexture(desc);
                desc.name = "Nearest unit depth";
                desc.format = GraphicsFormat.D32_SFloat;
                var depth = graph.CreateTexture(desc);
                using (var builder = graph.AddRasterRenderPass<MaskData>("Occluded unit silhouettes", out var data))
                {
                    data.Lists.Clear();
                    builder.SetRenderAttachment(mask, 0);
                    builder.SetRenderAttachmentDepth(depth);
                    for (int i = 0; i < masks.Length; i++)
                    {
                        if ((view.Owners & (1 << i)) == 0) continue;
                        if (!masks[i]) masks[i] = CoreUtils.CreateEngineMaterial(outline.shader);
                        masks[i].SetColor("_OutlineColor", view.Colors[i]);
                        var list = Units(masks[i], 0, 1u << (UnitOcclusionView.FirstRenderingLayer + i));
                        builder.UseRendererList(list);
                        data.Lists.Add(list);
                    }
                    builder.SetRenderFunc((MaskData d, RasterGraphContext ctx) =>
                    {
                        foreach (var list in d.Lists) ctx.cmd.DrawRendererList(list);
                    });
                }
                // Mark all visible hull fragments against the depth that actually hid them on screen.
                // A custom map shader may draw opaque cover without participating in the depth prepass.
                using (var builder = graph.AddRasterRenderPass<VisibleData>("Visible unit samples", out var data))
                {
                    data.Units = Units(outline, 1, (uint)view.Owners << UnitOcclusionView.FirstRenderingLayer);
                    builder.UseRendererList(data.Units);
                    builder.SetRenderAttachment(mask, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                    builder.SetRenderFunc((VisibleData d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.Units));
                }
                using (var builder = graph.AddRasterRenderPass<CompositeData>("Owner-colored occluded units", out var data))
                {
                    data.Mask = mask;
                    data.Material = outline;
                    builder.UseTexture(mask);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderFunc((CompositeData d, RasterGraphContext ctx) =>
                        Blitter.BlitTexture(ctx.cmd, d.Mask, new Vector4(1, 1, 0, 0), d.Material, 2));
                }

                RendererListHandle Units(Material material, int passIndex, uint layers)
                {
                    var draw = RenderingUtils.CreateDrawingSettings(Tags, rendering, camera, lights, SortingCriteria.CommonOpaque);
                    draw.overrideMaterial = material;
                    draw.overrideMaterialPassIndex = passIndex;
                    var filter = new FilteringSettings(RenderQueueRange.opaque, camera.camera.cullingMask, layers);
                    return graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, filter));
                }
            }
        }
    }
}

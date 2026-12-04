#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Spacewars.Tests.PlayMode
{
    // Use the same catalog as the map baker, including the campaign and proving grounds.
    public sealed class MapCoverContractTests
    {
        static Type Authoring => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("Spacewars.Editor.PreparedMapsAuthoring"))
            .First(type => type != null);

        internal static IEnumerable<string> MapKeys => (string[])Authoring.GetField("Maps").GetValue(null);

        [UnityTest, Timeout(120000)]
        public IEnumerator ObservedHullHasAnOutlineOnlyBehindOpaqueGround([ValueSource(nameof(MapKeys))] string key)
        {
            var profile = (PlayableProfile)Authoring.GetMethod("Profile").Invoke(null, new object[] { key });
            Assert.AreEqual(key, PreparedMapCache.MapKey(profile.AuthoredMap), "Catalog entry resolved to a different map");

            var host = new GameObject("Map cover contract " + key);
            var target = new RenderTexture(256, 192, 24) { antiAliasing = 4 };
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            var previousTarget = RenderTexture.active;
            try
            {
                using var world = new PlayableWorld(host.transform, profile, staged: true);
                yield return world.Preparation;
                world.SetPresentationLayer(29);
                world.InspectionReveal();

                var headquarters = TerritoryRules.Sites(profile).FirstOrDefault(site => site.Kind == PlayableBuildingKind.Headquarters);
                var ground = world.Point(headquarters?.Position ?? profile.Headquarters(PlayableOwner.Player));
                var camera = new GameObject("Cover camera").AddComponent<Camera>();
                camera.transform.SetParent(host.transform);
                camera.transform.SetPositionAndRotation(ground + Vector3.up * 25, Quaternion.Euler(90, 0, 0));
                camera.orthographic = true;
                camera.orthographicSize = 6;
                camera.cullingMask = 1 << 29;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.targetTexture = target;
                camera.gameObject.AddComponent<ContactOcclusionCamera>().Configure(ContactOcclusionProfile.Load());
                var outlines = camera.gameObject.AddComponent<UnitOcclusionView>();

                var tank = world.Tank(1, true);
                tank.Root.position = ground + Vector3.down * 3;
                int undiscovered = CountOutlinePixels(camera, target, pixels);
                outlines.Include(tank, (int)PlayableOwner.Player, Color.magenta);
                int covered = CountOutlinePixels(camera, target, pixels);

                tank.Root.position = ground + Vector3.up * 9;
                int exposed = CountOutlinePixels(camera, target, pixels);
                outlines.Owners = 0;
                int exposedWithoutOutline = CountOutlinePixels(camera, target, pixels);

                TestContext.WriteLine($"{key}: undiscovered={undiscovered}, covered={covered}, exposed={exposed}, exposed without outline={exposedWithoutOutline}");
                Assert.Greater(covered - undiscovered, 10, "Owner-colored pixels behind opaque ground");
                Assert.AreEqual(exposedWithoutOutline, exposed, "Exposed hull acquired an outline");
                camera.targetTexture = null;
            }
            finally
            {
                RenderTexture.active = previousTarget;
                Object.Destroy(host);
                target.Release();
                Object.Destroy(target);
                Object.Destroy(pixels);
            }
        }

        static int CountOutlinePixels(Camera camera, RenderTexture target, Texture2D pixels)
        {
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply();
            return pixels.GetPixels32().Count(c => c.r > 150 && c.b > 150 && c.g + 70 < Math.Min(c.r, c.b));
        }
    }
}
#endif

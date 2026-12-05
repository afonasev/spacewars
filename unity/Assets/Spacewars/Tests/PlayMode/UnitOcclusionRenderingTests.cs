using System.Collections;
using System.IO;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Spacewars.Tests.PlayMode
{
    public sealed class UnitOcclusionRenderingTests
    {
        [UnityTest]
        public IEnumerator OnlyCoveredHullGetsAnOutlineAndTranslucentFill()
        {
            var root = new GameObject("Outline comparison");
            var target = new RenderTexture(256, 192, 24);
            var pixels = new Texture2D(256, 192, TextureFormat.RGB24, false);
            var camera = new GameObject("Outline test camera").AddComponent<Camera>();
            camera.transform.SetParent(root.transform);
            camera.transform.position = new Vector3(0, 0, -8);
            camera.orthographic = true;
            camera.orthographicSize = 3;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << 29;
            camera.targetTexture = target;
            var view = camera.gameObject.AddComponent<UnitOcclusionView>();
            GameObject Box(float x, float z, float width, float height)
            {
                var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
                obj.layer = 29;
                obj.transform.SetParent(root.transform);
                obj.transform.position = new Vector3(x,0,z);
                obj.transform.localScale = new Vector3(width,height,0.5f);
                return obj;
            }
            var unit = Box(0,0,3,1);
            var cover = Box(-1.5f,-2,3,2);
            var hull = new PlayableWorld.Actor { Hull=unit.transform };
            Color32[] ReadFrame()
            {
                camera.Render();
                var old = RenderTexture.active;
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0,0,256,192),0,0);
                pixels.Apply();
                RenderTexture.active = old;
                return pixels.GetPixels32();
            }
            try
            {
                yield return null;
                var background = ReadFrame();
                view.Include(hull,0,Color.magenta);
                var covered = ReadFrame();
                var dir = System.Environment.GetEnvironmentVariable("SPACEWARS_OUTLINE_EVIDENCE");
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(Path.Combine(dir,"partial-cover.png"),pixels.EncodeToPNG());
                }
                bool Pink(Color32 c) => c.r > c.g + 45 && c.b > c.g + 45;
                int left=0,right=0;
                for(int y=0;y<192;y++) for(int x=0;x<256;x++)
                    if(Pink(covered[y*256+x])) { if(x<128)left++;else right++; }
                Assert.Greater(left,20,"Covered edge");
                Assert.Less(right,5,"Exposed hull");
                var fill = covered[96 * 256 + 104];
                var coverColor = background[96 * 256 + 104];
                Assert.Greater(fill.r,coverColor.r + 10,"Covered interior is tinted");
                Assert.Greater(fill.b,coverColor.b + 10,"Covered interior uses the owner color");
                Assert.Greater(fill.g,0,"The underlying cover still contributes to the fill");
                for (int x = 80; x < 82; x++)
                {
                    var edge = covered[96 * 256 + x];
                    Assert.Greater(edge.r,fill.r + 30,"Both contour pixels stand out from the fill");
                    Assert.Greater(edge.b,fill.b + 30,"Both contour pixels stand out from the fill");
                }
                Assert.AreEqual(background[96 * 256 + 144],covered[96 * 256 + 144],"The exposed model is unchanged");
                view.Include(new PlayableWorld.Actor { Hull=cover.transform },1,Color.green);
                Assert.False(System.Array.Exists(ReadFrame(),Pink),"Unit overlap alone");
                view.Owners = 0;
                Assert.False(System.Array.Exists(ReadFrame(),Pink),"No known contacts");
            }
            finally
            {
                camera.targetTexture = null;
                Object.Destroy(root); Object.Destroy(target); Object.Destroy(pixels);
            }
        }

        [UnityTest]
        public IEnumerator CoveredNereidaTankCanBePickedFromItsRenderedOutline()
        {
            var map = new NereidaMap(new NereidaProfileData());
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map);
            var root = new GameObject("Nereida outline witness");
            using var world = new PlayableWorld(root.transform, profile);
            var position = map.Point(0, 0, 42);
            var unit = new PlayableEntitySnapshot(1, PlayableOwner.Player, PlayableEntityKind.Tank,
                position, 100, false, 0, 0, 0, location: new NavLocation(position, "ice"));
            var tank = world.Tank(unit.Id, true);
            tank.Root.position = world.EntityPoint(unit);
            var camera = new GameObject("View through the bridge").AddComponent<Camera>();
            camera.transform.SetParent(root.transform);
            camera.transform.position = tank.Root.position + new Vector3(3, 22, -4);
            camera.transform.LookAt(tank.Root.position);
            camera.orthographic = true;
            camera.orthographicSize = 9;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.05f, .08f, .11f);
            world.SetPresentationLayer(29);
            camera.cullingMask = 1 << 29;
            camera.gameObject.AddComponent<ContactOcclusionCamera>().Configure(ContactOcclusionProfile.Load());
            var outlines = camera.gameObject.AddComponent<UnitOcclusionView>();
            const int width = 900, height = 600;
            var target = new RenderTexture(width, height, 24);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var prior = RenderTexture.active;
            camera.targetTexture = target;

            PlayableSnapshot Perspective(PlayableOwner owner, params PlayableEntitySnapshot[] contacts) =>
                new PlayableSnapshot(profile.ProfileId, profile.Revision, 1, 7, 1, 1, RuntimeStatus.Running,
                    false, PlayableMatchOutcome.Playing, 0, null, contacts,
                    System.Array.Empty<PlayableBuildingSnapshot>(), System.Array.Empty<PlayableProjectileSnapshot>(),
                    null, null, owner: owner);

            Color32[] ReadFrame()
            {
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                RenderTexture.active = prior;
                return pixels.GetPixels32();
            }

            try
            {
                yield return null;
                var covered = ReadFrame();
                outlines.Include(tank, (int)unit.Owner, Color.cyan);
                var outlined = ReadFrame();
                var directory = System.Environment.GetEnvironmentVariable("SPACEWARS_OUTLINE_EVIDENCE");
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllBytes(Path.Combine(directory, "nereida-outline.png"), pixels.EncodeToPNG());
                }

                var own = Perspective(PlayableOwner.Player, unit);
                var opposing = Perspective(PlayableOwner.Enemy, unit);
                var fogged = Perspective(PlayableOwner.Enemy);
                var edgePixels = new System.Collections.Generic.List<int>();
                int picks = 0;
                for (int i = 0; i < outlined.Length; i++)
                {
                    var color = outlined[i];
                    if (color.Equals(covered[i]) || color.g < 100 || color.b < 100 ||
                        color.r + 50 >= System.Math.Min(color.g, color.b)) continue;
                    edgePixels.Add(i);
                    var pointer = new Vector2(i % width + .5f, i / width + .5f);
                    if (world.PickUnitModel(camera, own, pointer, onlyOwn: true) != unit.Id) continue;
                    picks++;
                    Assert.AreEqual(unit.Id, world.PickUnitModel(camera, opposing, pointer, onlyOwn: false, onlyHostile: true));
                    Assert.Zero(world.PickUnitModel(camera, fogged, pointer, onlyOwn: false, onlyHostile: true));
                }
                Assert.Greater(edgePixels.Count, 8, "Actual Nereida deck hides the tank and shows its owner-colored edge.");
                Assert.Greater(picks, 8, "Rendered edge pixels resolve to the unit for selection and attack.");

                // Render() removes units absent from the new team snapshot. Even if other units
                // keep this owner's layer active, the lost contact must leave no edge behind.
                world.Remove(unit.Id);
                yield return null;
                var afterContactLoss = ReadFrame();
                foreach (int i in edgePixels)
                {
                    var color = afterContactLoss[i];
                    Assert.False(color.Equals(outlined[i]) && !color.Equals(covered[i]), "Stale outline after contact loss");
                }
            }
            finally
            {
                RenderTexture.active = prior;
                camera.targetTexture = null;
                Object.Destroy(root);
                Object.Destroy(target);
                Object.Destroy(pixels);
            }
        }
    }
}

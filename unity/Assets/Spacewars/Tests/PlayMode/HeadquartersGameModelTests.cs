using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

public sealed class HeadquartersGameModelTests
{
    [UnityTest] public IEnumerator SharedBuildingPathUsesApprovedModelAndPreservesOwnerAndEnvelope()
    {
        var host=new GameObject("Headquarters game integration witness");
        var ambient=RenderSettings.ambientLight;var ambientMode=RenderSettings.ambientMode;
        PlayableWorld world=null;Material groundMaterial=null;
        try
        {
            var profile=PlayableProfile.Default;world=new PlayableWorld(host.transform,profile);
            var friendly=world.Building(7001,"Headquarters",true);
            var enemy=world.Building(7002,"Headquarters",false);
            foreach(var actor in new[]{friendly,enemy})
            {
                Assert.That(actor.Hull.name,Does.StartWith("headquarters-a"));
                Assert.IsTrue(actor.Hull.GetComponentsInChildren<Transform>(true).Any(t=>t.name=="landmark__hq__command-entry"));
                Assert.IsEmpty(actor.Hull.GetComponentsInChildren<Collider>(true));
                Assert.That(actor.Hull.localScale.x,Is.EqualTo(profile.HeadquartersModelHeightMeters*profile.HeadquartersModelScale/4.2).Within(.00001));
                Assert.That(actor.Root.localScale,Is.EqualTo(Vector3.one));
                var support=actor.Hull.GetComponentsInChildren<Renderer>().Single(r=>r.sharedMaterials.Any(m=>m.name.EndsWith("foundation-concrete")));
                float radius=0;
                for(int i=0;i<8;i++)
                {
                    var point=support.localBounds.center+Vector3.Scale(support.localBounds.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    point=actor.Root.InverseTransformPoint(support.transform.TransformPoint(point));radius=Mathf.Max(radius,new Vector2(point.x,point.z).magnitude);
                }
                Assert.Greater(actor.Selection.transform.localScale.x,radius+(float)profile.BuildingSelectionPadding);
            }
            AssertPaint(friendly,new Color(.19f,.72f,.77f));AssertPaint(enemy,new Color(.93f,.34f,.23f));
            var colors=new[]{new Color(.19f,.72f,.77f),new Color(.82f,.22f,.16f),new Color(.25f,.66f,.30f),new Color(.66f,.34f,.8f)};
            var sourceColors=Resources.Load<GameObject>("StyleA/headquarters-a").GetComponentsInChildren<Renderer>().SelectMany(r=>r.sharedMaterials).Select(m=>m.GetColor("_BaseColor")).ToArray();
            foreach(var color in colors){PlayableWorld.PaintOwner(friendly,color);AssertPaint(friendly,color);AssertPaint(enemy,new Color(.93f,.34f,.23f));}
            CollectionAssert.AreEqual(sourceColors,Resources.Load<GameObject>("StyleA/headquarters-a").GetComponentsInChildren<Renderer>().SelectMany(r=>r.sharedMaterials).Select(m=>m.GetColor("_BaseColor")).ToArray());
            friendly.Root.position=new Vector3(-2.5f,0,0);enemy.Root.position=new Vector3(2.5f,0,0);
            friendly.Selection.SetActive(true);enemy.Selection.SetActive(true);
            foreach(var actor in new[]{friendly,enemy})foreach(var t in actor.Root.GetComponentsInChildren<Transform>(true))t.gameObject.layer=30;
            var floor=GameObject.CreatePrimitive(PrimitiveType.Plane);floor.transform.SetParent(host.transform);floor.layer=30;floor.transform.position=Vector3.down*.02f;
            groundMaterial=new Material(Shader.Find("Universal Render Pipeline/Lit"));groundMaterial.color=new Color(.30f,.32f,.34f);floor.GetComponent<Renderer>().sharedMaterial=groundMaterial;
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.6f,.62f,.65f);
            var light=new GameObject("Witness daylight").AddComponent<Light>();light.transform.SetParent(host.transform);light.type=LightType.Directional;light.intensity=1.6f;light.transform.rotation=Quaternion.Euler(50,-35,0);
            var camera=new GameObject("Shared world witness camera").AddComponent<Camera>();camera.transform.SetParent(host.transform);camera.orthographic=true;camera.orthographicSize=4.5f;camera.cullingMask=1<<30;camera.nearClipPlane=.05f;camera.farClipPlane=100;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.30f,.32f,.34f);camera.transform.position=new Vector3(1,7,-12);camera.transform.LookAt(new Vector3(0,1,0));camera.GetUniversalAdditionalCameraData().renderPostProcessing=false;
            foreach(var actor in new[]{friendly,enemy})
            {
                world.FaceBuilding(actor,camera);
                var expected=Vector3.back;
                Assert.That(Vector3.Dot(actor.Hull.forward,expected),Is.GreaterThan(.9999));
            }
            yield return null;
            string evidence=Environment.GetEnvironmentVariable("HEADQUARTERS_GAME_EVIDENCE");
            if(!string.IsNullOrEmpty(evidence)){Directory.CreateDirectory(evidence);Capture(camera,Path.Combine(evidence,"headquarters-game-path.png"));}
            world.Remove(7001);yield return null;
            var rebuilt=world.Building(7001,"Headquarters",true);Assert.That(rebuilt.Hull.name,Does.StartWith("headquarters-a"));AssertPaint(rebuilt,colors[0]);
            world.Rebind(profile);yield return null;Assert.IsEmpty(world.Actors);
            var restarted=world.Building(7003,"Headquarters",false);Assert.That(restarted.Hull.name,Does.StartWith("headquarters-a"));AssertPaint(restarted,new Color(.93f,.34f,.23f));
        }
        finally{world?.Dispose();Object.Destroy(host);if(groundMaterial)Object.Destroy(groundMaterial);RenderSettings.ambientLight=ambient;RenderSettings.ambientMode=ambientMode;}
    }
    [TestCase(PlayableBuildingKind.Headquarters)]
    [TestCase(PlayableBuildingKind.Outpost)]
    public void ReadyCentralAntennaRotatesWithMatchTime(PlayableBuildingKind kind)
    {
        var host = new GameObject("Central antenna test");
        try
        {
            using var world = new PlayableWorld(host.transform, PlayableProfile.Default);
            var actor = world.Building(7001, kind.ToString(), true);
            var rotor = actor.Hull.GetComponentsInChildren<Transform>().Single(node => node.name == "antennaYaw");
            var hull = actor.Hull.localRotation;
            var bind = rotor.localRotation;
            void Present(long tick, ConstructionPhase phase)
            {
                var building = new PlayableBuildingSnapshot(7001, PlayableOwner.Player, kind, default, 100,
                    1, 0, 0, default, phase: phase);
                var view = new PlayableSnapshot(PlayableProfile.RequiredProfileId, 1, 1, 73, tick, tick,
                    RuntimeStatus.Running, false, PlayableMatchOutcome.Playing, 0, null,
                    Array.Empty<PlayableEntitySnapshot>(), new[] { building }, Array.Empty<PlayableProjectileSnapshot>(),
                    new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null);
                world.UpdateFactoryModel(actor, building, view);
            }
            Present(60, ConstructionPhase.Constructing);
            Assert.AreEqual(bind, rotor.localRotation);
            Present(60, ConstructionPhase.Ready);
            var operating = rotor.localRotation;
            Assert.Greater(Quaternion.Angle(bind, operating), 1f);
            Present(60, ConstructionPhase.Ready);
            Assert.AreEqual(operating, rotor.localRotation);
            Present(90, ConstructionPhase.Ready);
            Assert.Greater(Quaternion.Angle(operating, rotor.localRotation), 1f);
            Assert.AreEqual(hull, actor.Hull.localRotation);
        }
        finally { Object.DestroyImmediate(host); }
    }

    [TestCase(PlayableBuildingKind.Headquarters)]
    [TestCase(PlayableBuildingKind.Outpost)]
    public void FloodlightsHoldAndTurnIndependentlyOnTheMatchClock(PlayableBuildingKind kind)
    {
        var root = new GameObject(kind + " work lights");
        var world = new PlayableWorld(root.transform, PlayableProfile.Default);
        try
        {
            var building = world.Building(7001, kind.ToString(), true);
            var lamps = building.Hull.GetComponentsInChildren<Light>();
            Assert.AreEqual(2, lamps.Length);
            Assert.IsTrue(lamps.All(l => l.type == LightType.Spot && l.shadows == LightShadows.None));
            int leftOnly = 0, rightOnly = 0, holding = 0;
            for (int tick = 0; tick < 360; tick++)
            {
                var a = lamps[0].transform.rotation;
                var b = lamps[1].transform.rotation;
                building.Floodlights.Drive(7001, tick / 30d, true);
                bool left = Quaternion.Angle(a, lamps[0].transform.rotation) > .05f;
                bool right = Quaternion.Angle(b, lamps[1].transform.rotation) > .05f;
                if (left && !right) leftOnly++;
                if (right && !left) rightOnly++;
                if (!left && !right) holding++;
            }
            Assert.Greater(leftOnly, 0);
            Assert.Greater(rightOnly, 0);
            Assert.Greater(holding, 0);
            var pose = lamps[0].transform.rotation;
            building.Floodlights.Drive(7001, 359 / 30d, false);
            Assert.AreEqual(pose, lamps[0].transform.rotation);
            Assert.IsTrue(lamps.All(l => !l.enabled));
        }
        finally { world.Dispose(); Object.DestroyImmediate(root); }
    }

    [UnityTest]
    public IEnumerator MenuHeadsTrackTheActualHeadquartersPivotsDuringTurnsAndHolds()
    {
        var host = new GameObject("menu and match lamp comparison");
        try
        {
            var menu = host.AddComponent<NativeMainMenu>();
            yield return null;
            yield return null;
            var lights = UnityEngine.UIElements.UQueryExtensions.Q<CommandPostWorkLights>(menu.ScreenRoot);
            using var world = new PlayableWorld(host.transform, PlayableProfile.Default);
            var building = world.Building(7000, "Headquarters", true);
            var beams = building.Hull.GetComponentsInChildren<Light>();
            Assert.That(beams.Length, Is.EqualTo(2));
            for (int tick = 0; tick <= 420; tick += 3)
            {
                double time = tick / 30d;
                lights.Present(time);
                building.Floodlights.Drive(7000, time, true);
                for (int side = 0; side < 2; side++)
                    Assert.That(Quaternion.Angle(beams[side].transform.parent.localRotation,
                        lights.Rotation(side)), Is.LessThan(.06f), $"side {side}, tick {tick}");
            }
        }
        finally { Object.DestroyImmediate(host); }
    }

    [UnityTest]
    public IEnumerator GroundKeepsTheSameHeadquartersBeamWhenTheCameraTurns()
    {
        const int layer = 30;
        const int size = 768;
        var host = new GameObject("Headquarters ground-light witness");
        var target = new RenderTexture(size, size, 24);
        var pixels = new Texture2D(size, size, TextureFormat.RGB24, false);
        var material = new Material(Shader.Find("Spacewars/ConstructionApron"));
        Mesh mesh = null;
        var previous = RenderTexture.active;
        try
        {
            using var world = new PlayableWorld(host.transform, PlayableProfile.Default);
            var positions = new[] { -12f, 0f, 24f };
            var actors = new PlayableWorld.Actor[positions.Length];
            for (int i = 0; i < actors.Length; i++)
            {
                var actor = actors[i] = world.Building(7001 + i, "Headquarters", true);
                actor.Root.position = new Vector3(positions[i], 0, 0);
                world.FaceBuilding(actor);
                foreach (var node in actor.Root.GetComponentsInChildren<Transform>(true))
                    node.gameObject.layer = layer;
            }
            var beam = actors[2].Hull.GetComponentsInChildren<Light>().First();
            var ray = new Ray(beam.transform.position, beam.transform.forward);
            Assert.True(new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance));
            Vector3 probe = ray.GetPoint(distance);
            Assert.Less(distance, beam.range);

            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(host.transform);
            floor.layer = layer;
            floor.transform.localScale = new Vector3(9, 1, 9);
            mesh = floor.GetComponent<MeshFilter>().mesh;
            mesh.colors = Enumerable.Repeat(Color.white, mesh.vertexCount).ToArray();
            floor.GetComponent<Renderer>().sharedMaterial = material;
            material.SetColor("_BaseColor", new Color(.35f, .35f, .35f));

            var camera = new GameObject("Orbit witness camera").AddComponent<Camera>();
            camera.transform.SetParent(host.transform);
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 31;
            camera.aspect = 1;
            camera.cullingMask = 1 << layer;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 150;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            target.Create();
            yield return null;

            float ReadProbe(string filename = null)
            {
                RenderPipeline.SubmitRenderRequest(camera,
                    new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                pixels.Apply();
                string evidence = Environment.GetEnvironmentVariable("HEADQUARTERS_GAME_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence) && filename != null)
                {
                    Directory.CreateDirectory(evidence);
                    File.WriteAllBytes(Path.Combine(evidence, filename), pixels.EncodeToPNG());
                }
                var sample = camera.WorldToViewportPoint(probe);
                Assert.That(sample.x, Is.InRange(.02f, .98f));
                Assert.That(sample.y, Is.InRange(.02f, .98f));
                return pixels.GetPixel((int)(sample.x * size), (int)(sample.y * size)).grayscale;
            }

            var losses = new float[2];
            int angle = 0;
            foreach (float yaw in new[] { -28f, 28f })
            {
                var at = new Vector3(5, 0, -3);
                camera.transform.position = at + Quaternion.Euler(0, yaw, 0) * new Vector3(0, 43, -30);
                camera.transform.LookAt(at);
                actors[0].Floodlights.Drive(7001, 0, false);
                actors[1].Floodlights.Drive(7002, 0, false);
                actors[2].Floodlights.Drive(7003, 0, false);
                float dark = ReadProbe();
                actors[2].Floodlights.Drive(7003, 0, true);
                float solo = ReadProbe();
                Assert.Greater(solo - dark, .015f, "The tested beam must brighten the ground.");
                actors[0].Floodlights.Drive(7001, 0, true);
                actors[1].Floodlights.Drive(7002, 0, true);
                float crowded = ReadProbe("headquarters-orbit-" + angle + ".png");
                TestContext.WriteLine($"yaw={yaw}: unlit={dark:F3}, solo={solo:F3}, all={crowded:F3}");
                losses[angle++] = Mathf.Abs(crowded - solo);
            }
            Assert.That(losses, Has.All.LessThanOrEqualTo(.025f), "Other bases must not cut out this beam.");
        }
        finally
        {
            RenderTexture.active = previous;
            target.Release();
            Object.Destroy(target);
            Object.Destroy(pixels);
            Object.Destroy(material);
            if (mesh) Object.Destroy(mesh);
            Object.Destroy(host);
        }
    }

    [UnityTest]
    public IEnumerator OutpostWorkLightsReachTheApronAndRespectTheView()
    {
        const int layer = 30;
        const int size = 800;
        var host = new GameObject("Outpost floodlight witness");
        var target = new RenderTexture(size, size, 24) { antiAliasing = 4 };
        var pixels = new Texture2D(size, size, TextureFormat.RGB24, false);
        var material = new Material(Shader.Find("Spacewars/ConstructionApron"));
        var previous = RenderTexture.active;
        Mesh mesh = null;
        try
        {
            using var world = new PlayableWorld(host.transform, PlayableProfile.Default);
            var outpost = world.Building(7001, nameof(PlayableBuildingKind.Outpost), true);
            outpost.Hull.rotation = Quaternion.identity;
            outpost.Health.parent.gameObject.SetActive(false);
            outpost.Selection.SetActive(false);
            foreach (var node in outpost.Root.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = layer;
            var lamps = outpost.Hull.GetComponentsInChildren<Light>();
            Assert.AreEqual(2, lamps.Length);
            var amber = new Color(.93f, .34f, .23f);
            PlayableWorld.PaintOwner(outpost, amber);
            var markers = outpost.Hull.GetComponentsInChildren<Renderer>()
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(finish => finish.name.EndsWith("team-emissive")).ToArray();
            Assert.IsNotEmpty(markers, "The existing owner-colored markers must still be present.");

            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(host.transform);
            floor.layer = layer;
            floor.transform.localScale = new Vector3(3, 1, 3);
            mesh = floor.GetComponent<MeshFilter>().mesh;
            mesh.colors = Enumerable.Repeat(Color.white, mesh.vertexCount).ToArray();
            floor.GetComponent<Renderer>().sharedMaterial = material;
            material.SetColor("_BaseColor", new Color(.35f, .37f, .40f));

            var sun = new GameObject("Dusk key").AddComponent<Light>();
            sun.transform.SetParent(host.transform);
            sun.transform.rotation = Quaternion.Euler(44, -30, 0);
            sun.type = LightType.Directional;
            sun.color = new Color(.72f, .81f, 1f);
            sun.intensity = .55f;
            var camera = new GameObject("Outpost RTS camera").AddComponent<Camera>();
            camera.transform.SetParent(host.transform);
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 4.4f;
            camera.cullingMask = 1 << layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.transform.position = new Vector3(7, 9.5f, 10.5f);
            camera.transform.LookAt(new Vector3(0, 1.32f, .55f));
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            target.Create();
            yield return null;

            float[] Read(string filename = null)
            {
                RenderPipeline.SubmitRenderRequest(camera,
                    new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                pixels.Apply();
                string evidence = Environment.GetEnvironmentVariable("HEADQUARTERS_GAME_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence) && filename != null)
                {
                    Directory.CreateDirectory(evidence);
                    File.WriteAllBytes(Path.Combine(evidence, filename), pixels.EncodeToPNG());
                }
                return lamps.Select(lamp =>
                {
                    var ray = new Ray(lamp.transform.position, lamp.transform.forward);
                    Assert.True(new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance));
                    Assert.Less(distance, lamp.range);
                    Vector3 point = ray.GetPoint(distance);
                    Assert.Greater(point.z, .9f, "The beam must clear the front wall.");
                    var sample = camera.WorldToViewportPoint(point);
                    return pixels.GetPixel((int)(sample.x * size), (int)(sample.y * size)).grayscale;
                }).ToArray();
            }

            outpost.Floodlights.Drive(7001, 0, false);
            foreach (var lamp in lamps) lamp.transform.parent.gameObject.SetActive(false);
            var baseline = Read("outpost-work-lights-before.png");
            foreach (var lamp in lamps) lamp.transform.parent.gameObject.SetActive(true);
            outpost.Floodlights.Drive(7001, 0, true);
            var lit = Read("outpost-work-lights-after.png");
            Assert.That(lit.Zip(baseline, (on, off) => on - off), Has.All.GreaterThan(.025f));

            foreach (var node in outpost.Root.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = layer - 1;
            var otherView = Read();
            for (int i = 0; i < baseline.Length; i++)
                Assert.That(otherView[i], Is.EqualTo(baseline[i]).Within(.01f));
            foreach (var node in outpost.Root.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = layer;

            for (int frame = 0; frame <= 32; frame++)
            {
                outpost.Floodlights.Drive(7001, 4.9 + frame / 15d, true);
                if (frame % 8 == 0) Read($"outpost-work-sweep-{frame:D2}.png");
            }
        }
        finally
        {
            RenderTexture.active = previous;
            target.Release();
            Object.Destroy(target);
            Object.Destroy(pixels);
            Object.Destroy(material);
            if (mesh) Object.Destroy(mesh);
            Object.Destroy(host);
        }
    }

    [UnityTest]
    public IEnumerator PerimeterLightsFollowBothTurretsAndStayAimedAtTheGround()
    {
        const int layer = 30;
        const int size = 960;
        var host = new GameObject("Perimeter lighting witness");
        var target = new RenderTexture(size, size, 24) { antiAliasing = 4 };
        var pixels = new Texture2D(size, size, TextureFormat.RGB24, false);
        var material = new Material(Shader.Find("Spacewars/ConstructionApron"));
        var previous = RenderTexture.active;
        Mesh mesh = null;
        try
        {
            var profile = PlayableProfile.Default;
            using var world = new PlayableWorld(host.transform, profile);
            var kinds = new[] { PlayableBuildingKind.SentryTurret, PlayableBuildingKind.GaussTower };
            var actors = kinds.Select((kind, i) => world.Building(7001 + i, kind.ToString(), true)).ToArray();
            for (int i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                actor.Root.position = new Vector3((i * 2 - 1) * 2.5f, 0, 0);
                actor.Health.parent.gameObject.SetActive(false);
                actor.Selection.SetActive(false);
                foreach (var node in actor.Root.GetComponentsInChildren<Transform>(true))
                    node.gameObject.layer = layer;
            }
            var lamps = actors.Select(a => a.Root.GetComponentsInChildren<Light>().Single()).ToArray();
            var rigs = actors.Select(a => a.Hull.GetComponent<SentryTurretRig>()).ToArray();

            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(host.transform);
            floor.layer = layer;
            floor.transform.localScale = new Vector3(4, 1, 4);
            mesh = floor.GetComponent<MeshFilter>().mesh;
            mesh.colors = Enumerable.Repeat(Color.white, mesh.vertexCount).ToArray();
            floor.GetComponent<Renderer>().sharedMaterial = material;
            material.SetColor("_BaseColor", new Color(.32f, .34f, .37f));

            var sun = new GameObject("Dusk key").AddComponent<Light>();
            sun.transform.SetParent(host.transform);
            sun.transform.rotation = Quaternion.Euler(50, -26, 0);
            sun.type = LightType.Directional;
            sun.color = new Color(.72f, .81f, 1f);
            sun.intensity = .85f;
            var camera = new GameObject("Fixed perimeter camera").AddComponent<Camera>();
            camera.transform.SetParent(host.transform);
            camera.enabled = false;
            camera.orthographic = true;
            camera.aspect = 1;
            camera.orthographicSize = 6.7f;
            camera.cullingMask = 1 << layer;
            camera.transform.position = new Vector3(5, 10, 11);
            camera.transform.LookAt(new Vector3(0, .9f, 1.6f));
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            target.Create();
            yield return null;

            float[] Read(Vector3[] points, string filename = null)
            {
                RenderPipeline.SubmitRenderRequest(camera,
                    new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                pixels.Apply();
                string evidence = Environment.GetEnvironmentVariable("HEADQUARTERS_GAME_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence) && filename != null)
                {
                    Directory.CreateDirectory(evidence);
                    File.WriteAllBytes(Path.Combine(evidence, filename), pixels.EncodeToPNG());
                }
                return points.Select(point =>
                {
                    var sample = camera.WorldToViewportPoint(point);
                    Assert.That(sample.x, Is.InRange(.01f, .99f));
                    Assert.That(sample.y, Is.InRange(.01f, .99f));
                    return pixels.GetPixel((int)(sample.x * size), (int)(sample.y * size)).grayscale;
                }).ToArray();
            }

            void Present(ConstructionPhase phase)
            {
                for (int i = 0; i < actors.Length; i++)
                {
                    var building = new PlayableBuildingSnapshot(7001 + i, PlayableOwner.Player, kinds[i], default,
                        100, 1, 0, 0, default, phase: phase);
                    var snapshot = new PlayableSnapshot(profile.ProfileId, profile.Revision, 1, 73, 0, 0,
                        RuntimeStatus.Running, false, PlayableMatchOutcome.Playing, 0, null,
                        Array.Empty<PlayableEntitySnapshot>(), new[] { building }, Array.Empty<PlayableProjectileSnapshot>(),
                        new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null);
                    world.UpdateFactoryModel(actors[i], building, snapshot);
                }
            }

            Vector3 Probe(Light lamp)
            {
                var ray = new Ray(lamp.transform.position, lamp.transform.forward);
                Assert.True(new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance));
                Assert.Less(distance, lamp.range);
                return ray.GetPoint(distance);
            }

            foreach (var rig in rigs) rig.SetWorldAngles(Math.PI / 2, 0);
            yield return null;
            var rotations = lamps.Select(lamp => lamp.transform.rotation).ToArray();
            foreach (var rig in rigs) rig.SetWorldAngles(Math.PI / 2, Math.PI / 3);
            yield return null;
            for (int i = 0; i < rigs.Length; i++)
            {
                Assert.AreEqual(actors[i].Root, lamps[i].transform.parent.parent);
                Assert.That(Quaternion.Angle(rotations[i], lamps[i].transform.rotation), Is.LessThan(.05f));
                rigs[i].SetWorldAngles(Math.PI / 2, 0);
            }
            yield return null;
            var before = lamps.Select(Probe).ToArray();
            var near = lamps.Zip(before, (lamp, center) =>
            {
                var origin = lamp.transform.position;
                var basePoint = new Vector3(origin.x, 0, origin.z);
                Assert.That(Vector3.Distance(basePoint, center), Is.GreaterThan(2.5f * origin.y),
                    "The optical axis should hit the approach well beyond the foundation.");
                return Vector3.Lerp(basePoint, center, .42f);
            }).ToArray();
            var initialProbes = before.Concat(near).ToArray();
            Present(ConstructionPhase.Constructing);
            foreach (var lamp in lamps) lamp.transform.parent.gameObject.SetActive(false);
            var unlit = Read(initialProbes, "perimeter-before.png");
            foreach (var lamp in lamps) lamp.transform.parent.gameObject.SetActive(true);
            Present(ConstructionPhase.Ready);
            var lit = Read(initialProbes, "perimeter-ahead.png");
            for (int i = 0; i < lamps.Length; i++)
            {
                float approachGain = lit[i] - unlit[i];
                float nearGain = lit[i + lamps.Length] - unlit[i + lamps.Length];
                Assert.Greater(approachGain, .025f);
                Assert.Less(nearGain, .3f * approachGain, "The near apron must stay dimmer than the approach.");
                TestContext.WriteLine($"{kinds[i]}: approach gain={approachGain:F3}, near gain={nearGain:F3}");
            }

            rigs[0].SetWorldAngles(Math.PI * .83, Math.PI / 3);
            rigs[1].SetWorldAngles(Math.PI * .17, 0);
            yield return null;
            camera.orthographicSize = 9.5f;
            var after = lamps.Select(Probe).ToArray();
            Assert.That(after.Zip(before, Vector3.Distance), Has.All.GreaterThan(1f));
            var moved = Read(after, "perimeter-turned.png");
            Present(ConstructionPhase.Constructing);
            var turnedUnlit = Read(after);
            Assert.That(moved.Zip(turnedUnlit, (on, off) => on - off), Has.All.GreaterThan(.025f));
        }
        finally
        {
            RenderTexture.active = previous;
            target.Release();
            Object.Destroy(target);
            Object.Destroy(pixels);
            Object.Destroy(material);
            if (mesh) Object.Destroy(mesh);
            Object.Destroy(host);
        }
    }

    static void AssertPaint(PlayableWorld.Actor actor,Color color)
    {
        int body=0,lamps=0;
        foreach(var renderer in actor.Hull.GetComponentsInChildren<Renderer>())for(int i=0;i<renderer.sharedMaterials.Length;i++)
        {
            string role=renderer.sharedMaterials[i].name;if(!role.EndsWith("team-primary")&&!role.EndsWith("team-emissive"))continue;
            var block=new MaterialPropertyBlock();renderer.GetPropertyBlock(block,i);Assert.AreEqual(StoredColor("_BaseColor",color),block.GetColor("_BaseColor"));
            if(role.EndsWith("team-emissive")){lamps++;Assert.AreEqual(StoredColor("_EmissionColor",color*actor.MaterialFinish.TeamEmissionFor(role)),block.GetColor("_EmissionColor"));}else body++;
        }
        Assert.Greater(body,0);Assert.Greater(lamps,0);
    }
    // Match ActorMaterialRenderingTests: exact native color-space round trip, without tolerance.
    static Color StoredColor(string property,Color color)
    {var block=new MaterialPropertyBlock();block.SetColor(property,color);return block.GetColor(property);}
    static void Capture(Camera camera,string path)
    {
        var target=new RenderTexture(1600,1000,24);var texture=new Texture2D(1600,1000,TextureFormat.RGB24,false);var previous=RenderTexture.active;
        try{camera.targetTexture=target;camera.Render();RenderTexture.active=target;texture.ReadPixels(new Rect(0,0,1600,1000),0,0);texture.Apply();File.WriteAllBytes(path,texture.EncodeToPNG());}
        finally{camera.targetTexture=null;RenderTexture.active=previous;target.Release();Object.Destroy(target);Object.Destroy(texture);}
    }
}

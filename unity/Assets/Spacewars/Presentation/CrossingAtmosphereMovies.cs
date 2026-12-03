#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class CrossingStartYardEvidence
    {
        static int? MovieStartMinute
        {
            get
            {
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-crossingsMovieStart");
                return i >= 0 && i+1 < args.Length ? int.Parse(args[i+1], CultureInfo.InvariantCulture) : (int?)null;
            }
        }


        IEnumerator MeasureRainFrameCost(NavPoint home)
        {
            var camera = Get<Camera>("cameraView");
            var center = new Vector3((float)home.X, 0, (float)home.Z);
            var profile = Get<PlayableProfile>("profile");
            var offset = FarSpectator ? new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ) : new Vector3(0,60,-48);
            camera.transform.position = center + offset;
            camera.transform.LookAt(center);
            bool normalZoom = Array.IndexOf(Environment.GetCommandLineArgs(), "-crossingsNormalSpectatorZoom") >= 0;
            float spectatorZoom = (float)(normalZoom ? profile.CameraOrthoSize : profile.CameraMaxZoom);
            camera.orthographicSize = FarSpectator ? spectatorZoom : 17;
            bool live = Array.IndexOf(Environment.GetCommandLineArgs(), "-crossingsRainTimingLive") >= 0;
            if (FarSpectator && Array.IndexOf(Environment.GetCommandLineArgs(), "-crossingsMatureSpectator") >= 0)
            {
                const string observer = Spacewars.Runtime.PlayableRuntime.LocalSpectatorId;
                runtime.SetSpectatorSpeed(observer,4);
                yield return Wait(() => View.Tick>=5400 || runtime.Result!=null,150,"spectator warm-up");
                Require(runtime.Result==null,"match active after three minutes");
                runtime.SetSpectatorSpeed(observer,1);
            }
            if (!live)
            {
                runtime.RequestPause(true);
                yield return Wait(() => View.Paused, 10, "frozen match for paired frame timing");
            }
            var sky = Get<CrossingsAtmosphere>("atmosphere");
            int start = 0;
            while (start < 86400 && (sky.Weather(start).x < .76f || sky.Weather(start+8).x < .7f)) start++;
            Require(start < 86400, "steady rain interval");
            log.WriteLine($"seed={runtime.MatchSeed} profile={Get<NativeBalanceStore>("balanceStore")?.ActiveIdentity} sky={sky.Profile.id}@{sky.Profile.revision} tick={View.Tick} rainStart={start} live={live} spectator={FarSpectator} zoom={camera.orthographicSize} center={center}");
            using var probe = new NativeFrameTimingProbe(output, true);
            using var csv = new StreamWriter(Path.Combine(output,"rain-timing.csv"));
            csv.WriteLine("block,rain,frame,wall_ms,gpu_ms,gpu_stamp");
            // ABBA then BAAB balances warm-up and linear drift. No readbacks during measurement.
            bool[] sequence = {false,true,true,false,true,false,false,true};
            int samples = FarSpectator ? 360 : 120;
            var tickAtStart = View.Tick;
            for (int block = 0; block < sequence.Length; block++)
            {
                app.ReviewSuppressWeather = !sequence[block];
                double origin = Time.realtimeSinceStartupAsDouble;
                for (int i=-30; i<samples; i++)
                {
                    app.ReviewAtmosphereSeconds = start + (Time.realtimeSinceStartupAsDouble-origin)%8;
                    yield return null;
                    var sample = new Spacewars.Runtime.NativeRouteFrameSample();
                    probe.Read(ref sample);
                    if (i >= 0)
                        csv.WriteLine(FormattableString.Invariant($"{block},{(sequence[block]?1:0)},{i},{sample.WallFrameMs:F4},{sample.GpuMs:F4},{sample.TimingStamp}"));
                }
            }
            Require(!FarSpectator || Mathf.Approximately(camera.orthographicSize,spectatorZoom), "requested spectator zoom retained");
            Require(!live || View.Tick>tickAtStart, "live simulation advances");
            log.WriteLine($"endTick={View.Tick}");
            app.ReviewAtmosphereSeconds = null;
            app.ReviewSuppressWeather = false;
        }

        static int FindMovieSeed(int minute)
        {
            var profile = FrontMap=="grove" || FrontMap=="range" || FrontMap=="moon" ? CrossingsAtmosphereProfile.LoadResource(FrontMap=="grove" ? "GroveAtmosphere" : FrontMap=="range" ? "RangeAtmosphere" : "LunarAtmosphere") : CrossingsAtmosphereProfile.Load(CityReview || FrontMap=="city", meridian: FrontMap=="meridian", dock: DockReview, basalt: BasaltReview, highland: HighlandReview, polar: PolarReview);
            for (int seed=1; seed<=4096; seed++)
            {
                var sky = new CrossingsAtmosphere(profile,seed);
                if (sky.StartMinute == minute && sky.Weather(0) == Vector3.zero) return seed;
            }
            throw new InvalidOperationException("No matching clear starting light: " + minute);
        }

        IEnumerator RecordAtmosphereMovies(PlayableProfile profile, NavPoint home, int minute)
        {
            var sky = Get<CrossingsAtmosphere>("atmosphere");
            Require(sky != null && sky.StartMinute == minute, "curated start loaded");
            Require((DockReview || CrossingsAtmosphere.WeatherEnabled) && CrossingsAtmosphere.DaylightEnabled, "weather and daylight enabled");
            log.WriteLine($"seed={runtime.MatchSeed} start={minute} profile={Get<NativeBalanceStore>("balanceStore")?.ActiveIdentity} atmosphere={sky.Profile.id}@{sky.Profile.revision}");
            // Reveal the map only in this development-camera recording.
            reveal = !WeatherSpectator;
            app.RevealWeatherForInspection = reveal;
            var hq = new Vector3((float)home.X,0,(float)home.Z);
            var bridge = Vector3.zero;
            var yard = new Vector3(-43,0,40);
            var river = new Vector3(0,0,18);
            var camera = Get<Camera>("cameraView");
            var lens = minute == 7 ? hq : minute == 26 ? bridge : yard;
            if (FrontMap != null)
            {
                if (FrontMap == "crossings" && Array.IndexOf(Environment.GetCommandLineArgs(), "-crossingsDustVisibility") >= 0)
                {
                    double dust = WeatherWindow(1);
                    yield return Clip("dust", new Vector3(-23,0,16),21,32,dust,dust+8);
                    int peak = 0;
                    for (int t=1;t<86400;t++)
                        if (sky.Weather(t).y > sky.Weather(peak).y) peak=t;
                    Require(View.Entities.Count>0,"visible units for dust review");
                    var point = View.Entities[0].Position;
                    var center = new Vector3((float)point.X,0,(float)point.Z);
                    try
                    {
                        app.ReviewSuppressWeather=true;
                        yield return Clip("units-clear",center,17,32,peak-2,peak+2);
                        app.ReviewSuppressWeather=false;
                        yield return Clip("units-dust",center,17,32,peak-2,peak+2);
                    }
                    finally { app.ReviewSuppressWeather=false; app.ReviewAtmosphereSeconds=null; }
                    var crossings = (ThreeCrossingsMap)profile.AuthoredMap;
                    Vector3 approach = Vector3.zero;
                    bool UnitAtBridge()
                    {
                        foreach (var unit in View.Entities)
                        {
                            var pos = unit.Position;
                            double deckZ = Math.Round(pos.Z/crossings.CrossingZ)*crossings.CrossingZ;
                            if (Math.Abs(deckZ) > crossings.CrossingZ || Math.Abs(pos.Z-deckZ) > 10 ||
                                Math.Abs(pos.X) > crossings.RiverHalfWidth + 9) continue;
                            approach = new Vector3((float)(Math.Sign(pos.X)*(crossings.RiverHalfWidth+5)),0,(float)deckZ);
                            return true;
                        }
                        return false;
                    }
                    const string observer = Spacewars.Runtime.PlayableRuntime.LocalSpectatorId;
                    runtime.SetSpectatorSpeed(observer,4);
                    try { yield return Wait(UnitAtBridge,150,"unit at a bridge approach"); }
                    finally { runtime.SetSpectatorSpeed(observer,1); }
                    yield return Clip("bridge-units",approach,18,32,dust,dust+8);
                    yield break;
                }
                if (profile.AuthoredMap is DeafMirrorMap moon)
                {
                    var site=moon.Headquarters(PlayableOwner.Player);
                    var center=new Vector3((float)site.X,0,(float)site.Z);
                    yield return Clip("lunar-sun",center,23,20,0,sky.Profile.cycleMinutes*30);
                }
                else if (FrontMap=="meridian")
                {
                    double gust=WeatherWindow(1), mist=WeatherWindow(2);
                    yield return Clip("salt", new Vector3(3,0,-8),22,20,gust,gust+8);
                    yield return Clip("basin", new Vector3(0,0,51),31,10,mist,mist+8);
                }
                else
                {
                    var center=FrontMap=="city" ? new Vector3(-50,0,88) : new Vector3(-9,0,1);
                    if (FrontMap=="grove" || FrontMap=="range")
                    {
                        var site=profile.AuthoredMap.Headquarters(PlayableOwner.Player);
                        center=new Vector3((float)site.X,0,(float)site.Z);
                    }
                    int cloud=0;
                    while (cloud<86400 && !(sky.DryCloudCover(cloud)>.55f && sky.DryCloudCover(cloud+16)>.5f
                        && (sky.StartMinute+cloud/60f)%sky.Profile.cycleMinutes < 48)) cloud+=3;
                    Require(cloud<86400 && sky.Weather(cloud)==Vector3.zero,"dry cloud spell");
                    yield return Clip("cloud",center,22,18,cloud,cloud+16);
                    if (FrontMap=="grove")
                    {
                        int t=0;
                        while (t<86400 && !(sky.Weather(t).x>.29f && sky.Weather(t+8).x>.28f)) t+=3;
                        Require(t<86400,"valley drizzle");
                        yield return Clip("drizzle",center,16,18,t,t+8);
                    }
                    if (FrontMap=="grove" || FrontMap=="range")
                        yield return Clip("daylight",center,25,18,0,sky.Profile.cycleMinutes*60);
                    if (FrontMap=="crossings")
                    {
                        double dust=WeatherWindow(1), mist=WeatherWindow(2);
                        yield return Clip("dust",new Vector3(-23,0,16),21,32,dust,dust+8);
                        yield return Clip("river",river,17,-28,mist,mist+8);
                    }
                }
                app.ReviewAtmosphereSeconds=null;
                yield break;
            }
            if (PolarReview)
            {
                var map = (NereidaMap)profile.AuthoredMap;
                var point = map.Point(0, 4, 36);
                var deck = new Vector3((float)point.X, (float)map.MiddleHeight, (float)point.Z);
                double drift = WeatherWindow(1), snow = SnowWindow(PolarSnowfall.Light);
                double SnowWindow(PolarSnowfall mode)
                {
                    for (int t=0;t<172800;t+=2)
                        if (sky.SnowfallAt(t)==mode && sky.Weather(t).x>.56f && sky.Weather(t+8).x>.52f) return t;
                    throw new InvalidOperationException("No evening recording window for "+mode);
                }
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nereidaStormReview") >= 0)
                {
                    bool OnBridge()
                    {
                        foreach (var unit in View.Entities)
                        {
                            if (unit.Location?.SurfaceId?.StartsWith("bridge/",StringComparison.Ordinal) != true) continue;
                            deck = new Vector3((float)unit.Position.X,(float)map.MiddleHeight,(float)unit.Position.Z);
                            return true;
                        }
                        return false;
                    }
                    const string observer=Spacewars.Runtime.PlayableRuntime.LocalSpectatorId;
                    runtime.SetSpectatorSpeed(observer,4);
                    try { yield return Wait(OnBridge,200,"unit on the elevated bridge"); }
                    finally { runtime.SetSpectatorSpeed(observer,1); }
                    runtime.RequestPause(true);
                    yield return Wait(()=>View.Paused,10,"same bridge units for both snowfalls");
                    foreach (var mode in new[]{PolarSnowfall.Heavy,PolarSnowfall.Blizzard})
                    {
                        double start=SnowWindow(mode);
                        yield return Clip("nereida-"+mode.ToString().ToLowerInvariant(),deck,20,-28,start,start+8);
                    }
                    app.ReviewAtmosphereSeconds=null;
                    yield break;
                }
                yield return Clip("nereida-drift", deck, 25, -28, drift, drift+8);
                yield return Clip("nereida-snow", deck, 24, -28, snow, snow+8);
                yield return Clip("nereida-cycle", deck, 34, -28, 0, sky.Profile.cycleMinutes*60);
                app.ReviewAtmosphereSeconds = null;
                yield break;
            }
            if (HighlandReview)
            {
                var pass = new Vector3(22,0,0);
                double shower = WeatherWindow(0);
                double end = shower;
                while (sky.Weather(end).x > 0) end++;
                yield return Clip("highland-cloud", pass, 18, -20, 0, 20);
                yield return Clip("highland-rain", pass, 14, -20, shower, shower+8);
                yield return Clip("highland-drying", pass, 14, -20, end-5, end+42);
                yield return Clip("highland-daylight", pass, 24, -20, 0, sky.Profile.cycleMinutes*60);
                app.ReviewAtmosphereSeconds = null;
                yield break;
            }
            if (BasaltReview)
            {
                var shoulder = new Vector3(37, 0, 17);
                double morning = WeatherWindow(2);
                double evening = WeatherWindow(1);
                yield return Clip("basalt-mist", shoulder, 16, -24, morning, morning + 8);
                yield return Clip("basalt-ash", shoulder, 16, -24, evening, evening + 8);
                yield return Clip("basalt-mist-wide", new Vector3(10,0,6), 36, -24, morning, morning + 8);
                yield return Clip("basalt-ash-wide", new Vector3(10,0,6), 36, -24, evening, evening + 8);
                app.ReviewAtmosphereSeconds = null;
                yield break;
            }
            if (DockReview)
            {
                var sun = Get<Light>("atmosphereSun");
                var color = sun.color;
                var intensity = sun.intensity;
                var fill = RenderSettings.ambientLight;
                yield return Clip("dock-1x", hq, 14, 15, 0, 8);
                var rotation = sun.transform.rotation;
                yield return Clip("dock-orbit", hq, 14, 15, 8, 8 + sky.Profile.cycleMinutes * 30);
                Require(Mathf.Abs(Quaternion.Angle(rotation, sun.transform.rotation) - 180) < .1f, "half orbit rotates sunlight 180 degrees");
                Require(sun.color == color && sun.intensity == intensity && RenderSettings.ambientLight == fill, "constant direct light and fill");
                var held = sun.transform.rotation;
                string key = CrossingsAtmosphere.DaylightKey;
                bool hadSetting = PlayerPrefs.HasKey(key);
                int initialSetting = PlayerPrefs.GetInt(key, 1);
                try
                {
                    PlayerPrefs.SetInt(key, 0);
                    app.ReviewAtmosphereSeconds += 300;
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    Require(Quaternion.Angle(held, sun.transform.rotation) < .01f, "daylight toggle holds the orbital angle");
                }
                finally
                {
                    if (hadSetting) PlayerPrefs.SetInt(key, initialSetting);
                    else PlayerPrefs.DeleteKey(key);
                }
                app.ReviewAtmosphereSeconds = null;
                yield break;
            }
            if (CityReview)
            {
                var street = new Vector3(-50,0,88);
                var block = minute == 7 ? hq : minute == 46 ? street : new Vector3(-52,0,-30);
                yield return Clip("start-"+minute, block, minute == 63 ? 24 : 18,
                    minute == 7 ? -18 : minute == 46 ? 32 : 5, 0, 300);
                if (minute == 46)
                {
                    int drizzle = -1, shower = -1;
                    for (int t=0; t<86400 && (drizzle<0 || shower<0); t+=2)
                    {
                        float rain = sky.Weather(t).x;
                        if (drizzle<0 && rain>.27f && rain<.45f && sky.Weather(t+18).x>.25f
                            && sky.Weather(t+18).x<.45f) drizzle=t;
                        if (shower<0 && rain>.85f && sky.Weather(t+8).x>.80f) shower=t;
                    }
                    Require(drizzle>=0 && shower>=0, "both city rain styles scheduled");
                    yield return Clip("drizzle", street, 15, 32, drizzle, drizzle+8);
                    yield return Clip("shower", street, 15, 32, shower, shower+8);
                    int end=shower;
                    while (sky.Weather(end).x>0) end++;
                    yield return Clip("drying", street, 15, 32, end-5, end+42);
                }
                app.ReviewAtmosphereSeconds=null;
                yield break;
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-crossingsRiverReview") >= 0)
            {
                double windy = WeatherWindow(1);
                int first = (int)windy;
                while (first>0 && sky.Weather(first).y>0) first--;
                int last = (int)windy+1;
                while (sky.Weather(last).y>0) last++;
                yield return Clip("gust",new Vector3(-22,0,16),22,32,first-2,last+2);
                double misty=WeatherWindow(2);
                yield return Clip("mist",river,14,-40,misty,misty+8);
                yield return Clip("mist-orbit",new Vector3(0,0,18),12,-40,misty,misty+8);
                app.ReviewAtmosphereSeconds=null;
                yield break;
            }
            yield return Clip("start-"+minute, lens, minute == 26 ? 26 : 17, minute == 7 ? 0 : minute == 26 ? 38 : -35, 0, 300);

            double WeatherWindow(int channel)
            {
                for (int t=0;t<86400;t+=3)
                {
                    var w = sky.Weather(t);
                    var end = sky.Weather(t+8);
                    if (channel < 0 ? w == Vector3.zero && end == Vector3.zero :
                        w[channel] > .55f && end[channel] > .48f) return t;
                }
                throw new InvalidOperationException("No sample for weather channel "+channel);
            }
            if (minute == 7)
            {
                yield return Clip("shadow-1x",hq,13,10,0,8);
                double t = WeatherWindow(0);
                yield return Clip("rain",hq,13,10,t,t+8);
                t = WeatherWindow(-1);
                yield return Clip("clear",yard,19,-16,t,t+8);
            }
            if (minute == 26)
            {
                double t = WeatherWindow(1);
                yield return Clip("wind",new Vector3(-22,0,16),22,32,t,t+8);
                t = WeatherWindow(2);
                yield return Clip("mist",river,14,-40,t,t+8);
            }
            if (minute == 44)
                yield return Clip("night-dawn",bridge,32,24,0,(sky.Profile.cycleMinutes+7-minute)*60);
            app.ReviewAtmosphereSeconds = null;

            IEnumerator Clip(string name,Vector3 center,float size,float yaw,double from,double to)
            {
                int frames = name=="gust" || name=="cloud" || name.StartsWith("units-",StringComparison.Ordinal) ? Mathf.RoundToInt((float)(to-from)*18)+1 : 145;
                string folder = Path.Combine(output,name);
                Directory.CreateDirectory(folder);
                using var csv = new StreamWriter(Path.Combine(folder,"frames.csv"));
                csv.WriteLine("frame,seconds,rain,wind,mist,azimuth,elevation");
                for(int i=0;i<frames;i++)
                {
                    float mix = i/(float)(frames-1);
                    double seconds = from+(to-from)*mix;
                    app.ReviewAtmosphereSeconds=seconds;
                    Vector3 offset = name=="mist-orbit"
                        ? Quaternion.Euler(0,yaw+mix*48,0)*new Vector3(0,34,-65)
                        : Quaternion.Euler(0,yaw,0)*(CityReview ? new Vector3(0,42,-58) : new Vector3(0,60,-48));
                    camera.transform.position=center+offset;
                    camera.transform.LookAt(center);
                    camera.orthographicSize=size;
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    var frame=ScreenCapture.CaptureScreenshotAsTexture();
                    try { File.WriteAllBytes(Path.Combine(folder,i.ToString("D4")+".jpg"),frame.EncodeToJPG(91)); }
                    finally { Destroy(frame); }
                    var w=sky.Weather(seconds);
                    var angle=Get<Light>("atmosphereSun").transform.eulerAngles;
                    csv.WriteLine(FormattableString.Invariant($"{i},{seconds:F3},{w.x:F5},{w.y:F5},{w.z:F5},{angle.y:F3},{angle.x:F3}"));
                }
                log.WriteLine("CAPTURE "+name+" frames="+frames+" center="+center+" yaw="+yaw);
            }
        }
    }
}
#endif

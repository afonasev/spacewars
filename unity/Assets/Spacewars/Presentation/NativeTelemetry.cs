using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spacewars.Runtime;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal static class NativeTelemetry
    {
        internal const string Preference = "spacewars.telemetry.enabled";
        internal const string Hint =
            "Телеметрия помогает нам улучшать игру и быстрее исправлять ошибки. Мы не собираем персональные данные.";

        static readonly object Gate = new();
        static readonly Regex Frame = new(
            @"^\s*(?:at )?((?:Spacewars|UnityEngine|UnityEditor|System|Newtonsoft|Mono)\.[A-Za-z0-9_.+:]{1,155})\s*\(",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Dictionary<string, ErrorCount> Errors = new();
        static NativeTelemetryQueue queue;
        static Timer flush;
        static string client, os;
        static int epoch;

        sealed class ErrorCount
        {
            internal readonly string Id = Guid.NewGuid().ToString("N");
            internal readonly long At = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            internal int Count;
            internal int Written;
        }

        internal static bool Enabled => PlayerPrefs.GetInt(Preference, 1) != 0;

        internal static Uri ReadEndpoint()
        {
            var setting = Environment.GetEnvironmentVariable("SPACEWARS_TELEMETRY_ENDPOINT")
                ?? Resources.Load<TextAsset>("TelemetryEndpoint")?.text.Trim();
            if (Uri.TryCreate(setting, UriKind.Absolute, out var uri) &&
                (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback)) &&
                uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0)
                return uri;
            return null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        static void Initialize()
        {
            if (Application.isBatchMode) return;
            var endpointOverride = Environment.GetEnvironmentVariable("SPACEWARS_TELEMETRY_ENDPOINT");
            var identityPath = Path.Combine(Application.streamingAssetsPath, "TestBuildIdentity.json");
            if (!ShouldStart(Application.isEditor, Debug.isDebugBuild, endpointOverride, identityPath))
                return;
            var endpoint = ReadEndpoint();

            lock (Gate)
            {
                client = Application.version;
                os = Application.platform switch
                {
                    RuntimePlatform.OSXPlayer or RuntimePlatform.OSXEditor => "macos",
                    RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor => "windows",
                    RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor => "linux",
                    _ => "other"
                };
                try
                {
                    // The legacy queue may contain records from local and test builds.
                    queue = new NativeTelemetryQueue(Path.Combine(Application.persistentDataPath, "ProductionTelemetry"), endpoint);
                    if (Enabled) Enable();
                    else queue.Disable();
                    PlayableRuntime.TelemetryRuntimeFailure = MatchFailure;
                    Application.logMessageReceivedThreaded += UnityError;
                    Application.quitting += Shutdown;
                    flush = new Timer(_ => FlushErrors(), null, 10_000, 10_000);
                }
                catch (Exception error) when (StorageFault(error))
                {
                    queue?.Dispose();
                    queue = null;
                }
            }
        }

        internal static bool ShouldStart(bool editor, bool development, string endpointOverride, string identityPath)
        {
            if (editor || development || endpointOverride == "off") return false;
            try
            {
                var identity = JObject.Parse(File.ReadAllText(identityPath));
                return identity["Channel"] is JValue { Value: "production" } &&
                    identity["TestBuild"] is JValue { Value: false } &&
                    identity["Development"] is JValue { Value: false };
            }
            catch (Exception error) when (StorageFault(error) || error is JsonException)
            {
                return false;
            }
        }

        internal static void SetEnabled(bool enabled)
        {
            NativePreferenceWriter.SetInt(Preference, enabled ? 1 : 0);
            lock (Gate)
            {
                if (queue == null || queue.Enabled == enabled) return;
                epoch++;
                Errors.Clear();
                if (enabled) Enable();
                else queue.Disable();
            }
        }

        static void Enable()
        {
            queue.Enable();
            if (!queue.BeginSession()) return;
            queue.FinishSession(true);
            Capture("InterruptedProcess", "");
        }

        internal static int MatchEpoch
        {
            get { lock (Gate) return queue?.Enabled == true ? epoch : -1; }
        }

        internal static JObject Record(string id, long at, string kind, JObject data) => new()
        {
            ["v"] = 1, ["id"] = id, ["at"] = at, ["client"] = client, ["kind"] = kind, ["data"] = data
        };

        internal static void Put(JObject record, int matchEpoch, bool active = false)
        {
            lock (Gate)
            {
                if (matchEpoch < 0 || matchEpoch != epoch) return;
                try { queue?.Put(record, active); }
                catch (Exception error) when (StorageFault(error)) { }
            }
        }

        internal static void DiscardMatch(string id, int matchEpoch)
        {
            lock (Gate)
            {
                if (matchEpoch != epoch) return;
                try { queue?.DiscardMatch(id); }
                catch (Exception error) when (StorageFault(error)) { }
            }
        }

        static void UnityError(string message, string stack, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                Capture(type.ToString(), stack);
        }

        internal static void MatchFailure(Exception error) => Capture("Exception", error.StackTrace);

        internal static string[] CleanStack(string stack) => (stack ?? string.Empty).Split('\n')
            .Select(line => Frame.Match(line)).Where(match => match.Success)
            .Select(match => match.Groups[1].Value.Replace(':', '.')).Take(16).ToArray();

        static void Capture(string type, string stack)
        {
            lock (Gate)
            {
                if (queue?.Enabled != true) return;
                var frames = CleanStack(stack);
                var key = type + "|" + string.Join("|", frames);
                if (!Errors.TryGetValue(key, out var row))
                {
                    if (Errors.Count >= 512) return;
                    Errors.Add(key, row = new ErrorCount());
                }
                if (row.Count < int.MaxValue) row.Count++;
                if (row.Count == 1) WriteError(key, row);
            }
        }

        static void WriteError(string key, ErrorCount row)
        {
            if (row.Written == row.Count) return;
            var parts = key.Split('|');
            try
            {
                queue.Put(Record(row.Id, row.At, "error", new JObject
                {
                    ["os"] = os, ["type"] = parts[0], ["count"] = row.Count,
                    ["stack"] = new JArray(parts.Skip(1).Where(part => part.Length != 0))
                }));
                row.Written = row.Count;
            }
            catch (Exception error) when (StorageFault(error)) { }
        }

        static void FlushErrors()
        {
            lock (Gate)
            {
                if (queue?.Enabled != true) return;
                foreach (var pair in Errors) WriteError(pair.Key, pair.Value);
            }
        }

        static void Shutdown()
        {
            lock (Gate)
            {
                PlayableRuntime.TelemetryRuntimeFailure = null;
                Application.logMessageReceivedThreaded -= UnityError;
                Application.quitting -= Shutdown;
                flush?.Dispose();
                FlushErrors();
                try { if (queue?.Enabled == true) queue.FinishSession(false); }
                catch (Exception error) when (StorageFault(error)) { }
                queue?.Dispose();
                queue = null;
                Errors.Clear();
                epoch++;
            }
        }

        static bool StorageFault(Exception error) => error is IOException || error is UnauthorizedAccessException;
    }
}

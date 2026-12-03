using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class NativeTelemetryTests
    {
        const string Production = "{\"Channel\":\"production\",\"TestBuild\":false,\"Development\":false}";
        const string TestEndpoint = "https://example.invalid/v1/telemetry";

        [TestCase(Production, false, false, null, true)]
        [TestCase(Production, false, false, TestEndpoint, true)]
        [TestCase(Production, false, false, "off", false)]
        [TestCase(Production, true, false, TestEndpoint, false)]
        [TestCase(Production, false, true, TestEndpoint, false)]
        [TestCase("{\"Channel\":\"test\",\"TestBuild\":true,\"Development\":false}", false, false, TestEndpoint, false)]
        [TestCase("{\"Channel\":\"production\",\"TestBuild\":true,\"Development\":false}", false, false, TestEndpoint, false)]
        [TestCase("{\"Channel\":\"production\",\"TestBuild\":false,\"Development\":true}", false, false, TestEndpoint, false)]
        [TestCase("{\"Channel\":\"production\",\"TestBuild\":\"false\",\"Development\":false}", false, false, null, false)]
        [TestCase("{\"TestBuild\":false,\"Development\":false}", false, false, TestEndpoint, false)]
        [TestCase("invalid JSON", false, false, TestEndpoint, false)]
        [TestCase(null, false, false, TestEndpoint, false)]
        public void TelemetryRequiresAnExplicitProductionBuild(string identity, bool editor,
            bool development, string endpointOverride, bool expected)
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            var path = Path.Combine(directory.FullName, "TestBuildIdentity.json");
            try
            {
                if (identity != null) File.WriteAllText(path, identity);
                Assert.That(NativeTelemetry.ShouldStart(editor, development, endpointOverride, path),
                    Is.EqualTo(expected));
            }
            finally
            {
                directory.Delete(true);
            }
        }

        [Test]
        public void StackDropsMessageArgumentsAndLocalPaths()
        {
            var stack = "Spacewars.Game.Tick (System.String privateArgument) (at /Users/local/private.cs:3)\n" +
                "  at System.Runtime.X() in C:\\Users\\local\\file.cs:26\n" +
                "Spacewars.Game:Step()\nUntrusted.Player.Name()";
            Assert.That(NativeTelemetry.CleanStack(stack), Is.EqualTo(new[] { "Spacewars.Game.Tick", "System.Runtime.X", "Spacewars.Game.Step" }));
        }

        [Test]
        public void ChronicleKeepsOnlyAllowedNumericFields()
        {
            var input = new[]
            {
                new MatchFact(10, 1, 1.5, PlayableOwner.Player, MatchFactKind.UnitCompleted, 20, 4, "private name"),
                new MatchFact(11, 2, 1.6, PlayableOwner.Enemy, MatchFactKind.HumanAction, 1, 0, "private command"),
                new MatchFact(50, 3, 5.0, PlayableOwner.Enemy, MatchFactKind.RelayCaptured, 0, 8, "Вышка связи №27"),
            };
            var encoded = NativeMatchTelemetry.EncodeTimeline(input, 2);
            using var bytes = new MemoryStream(Convert.FromBase64String(encoded));
            using var gzip = new GZipStream(bytes, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip);
            Assert.That(reader.ReadToEnd(), Is.EqualTo("{\"v\":1,\"events\":[[1,0,1,4],[5,1,4,27]]}"));
        }

        [Test]
        public void OverLimitChronicleIsOmitted()
        {
            var random = new Random(129);
            var input = Enumerable.Range(0, 15000).Select(i => new MatchFact(i, i, i / 10,
                (PlayableOwner)random.Next(8), MatchFactKind.BuildingCompleted, 0, random.Next())).ToArray();
            Assert.That(NativeMatchTelemetry.EncodeTimeline(input, 8), Is.Null);
        }

        [Test]
        public void QueueResumesAfterOfflineExitAndDeletesOnlyAfterReceipt()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            JObject Record(long at) => new JObject
            {
                ["v"] = 1, ["id"] = Guid.NewGuid().ToString("N"), ["at"] = at, ["kind"] = "error"
            };

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var current = Record(now);
                using (var offline = new NativeTelemetryQueue(root, null))
                {
                    offline.Enable();
                    offline.Put(Record(now - 15 * 86400));
                    offline.Put(current);
                }
                Assert.That(Directory.GetFiles(root, "*.json").Length, Is.EqualTo(1));

                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                using var online = new NativeTelemetryQueue(root, new Uri($"http://127.0.0.1:{port}/v1/telemetry"));
                online.Enable();
                var first = Receive(listener, 503);
                Assert.That((string)first["id"], Is.EqualTo((string)current["id"]));
                Assert.That(Directory.GetFiles(root, "*.json").Length, Is.EqualTo(1));
                var retry = Receive(listener, 204);
                Assert.That(JToken.DeepEquals(first, retry), Is.True);
                Assert.That(SpinWait.SpinUntil(() => Directory.GetFiles(root, "*.json").Length == 0, 4000), Is.True);
                online.Put(Record(now));
                online.Disable();
                online.Put(Record(now));
                Assert.That(Directory.GetFiles(root, "*.json"), Is.Empty);
            }
            finally
            {
                listener.Stop();
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        static JObject Receive(TcpListener listener, int status)
        {
            var accept = listener.AcceptTcpClientAsync();
            Assert.That(accept.Wait(TimeSpan.FromSeconds(12)), Is.True, "Client should send to loopback");
            using var client = accept.Result;
            client.ReceiveTimeout = 4000;
            using var network = client.GetStream();
            using var reader = new StreamReader(network);
            Assert.That(reader.ReadLine(), Does.StartWith("POST /v1/telemetry "));
            int length = 0;
            for (string header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine())
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(header.Substring(15).Trim());
            Assert.That(length, Is.GreaterThan(0));
            var payload = new char[length];
            Assert.That(reader.ReadBlock(payload, 0, length), Is.EqualTo(length));
            byte[] response = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status} {(status == 204 ? "No Content" : "Service Unavailable")}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            network.Write(response, 0, response.Length);
            return JObject.Parse(new string(payload));
        }

        [Test]
        public void PackagedReleaseComparisonRejectsChangedTermsAndAi()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var store = new NativeBalanceStore(PlayableProfile.Default,
                path, authoring:false, startOnRelease:true);
            Assert.That(store.MatchesPackagedRelease(store.Active, store.ActiveAiProfile), Is.True);
            var changed = store.Active.CopyData();
            changed.startingCredits += 10;
            Assert.That(store.MatchesPackagedRelease(PlayableProfile.Create(changed, store.Active.AuthoredMap),
                store.ActiveAiProfile), Is.False);
            Assert.That(store.MatchesPackagedRelease(store.Active, Spacewars.Simulation.Ai.AiProfile.Initial), Is.False);
        }
    }
}

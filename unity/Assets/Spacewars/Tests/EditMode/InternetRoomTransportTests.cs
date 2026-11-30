using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Spacewars.Runtime;

namespace Spacewars.Tests.EditMode
{
    public sealed class InternetRoomTransportTests
    {
        [TestCase("127.0.0.1")]
        [TestCase("::1")]
        public void DirectRoomUsesHostCertificateAndPreservesFrames(string address)
        {
            if (address == "::1" && !Socket.OSSupportsIPv6) Assert.Ignore("IPv6 unavailable");
            RoundTrip(address).GetAwaiter().GetResult();
        }

        [Test]
        public void UnreachableCandidateFailsWithoutAnUnexpectedMonoException()
        {
            using var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            closed.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)closed.LocalEndPoint).Port;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var failure = Assert.Catch(() =>
                {
                    using var unexpected = InternetRoomWire.Dial("127.0.0.1", port, null,
                        TimeSpan.FromMilliseconds(20), CancellationToken.None).GetAwaiter().GetResult();
                });
                Assert.That(InternetRoomService.NetworkError(failure), Is.True, failure.ToString());
            }
        }

        private static async Task RoundTrip(string address)
        {
            using var certificate = InternetRoomCertificate.Create();
            Assert.That(certificate.HasPrivateKey, Is.True);
            var ip = IPAddress.Parse(address);
            var listener = new TcpListener(ip, 0);
            listener.Start();
            try
            {
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                using var stop = deadline.Token.Register(listener.Stop);
                var dial = InternetRoomWire.Dial(address, port, InternetRoomWire.Fingerprint(certificate),
                    TimeSpan.FromSeconds(3), deadline.Token);
                var accept = InternetRoomWire.Accept(await listener.AcceptTcpClientAsync().ConfigureAwait(false),
                    certificate, deadline.Token);
                using var guest = await dial.ConfigureAwait(false);
                using var host = await accept.ConfigureAwait(false);
                byte[] sent = LanPacket.Encode(LanMessage.Chat, new LanChatLine { Text = "local TLS" });
                await guest.Write(sent, deadline.Token).ConfigureAwait(false);
                CollectionAssert.AreEqual(sent, await host.Read(1024, deadline.Token).ConfigureAwait(false));
            }
            finally { listener.Stop(); }
        }
    }
}

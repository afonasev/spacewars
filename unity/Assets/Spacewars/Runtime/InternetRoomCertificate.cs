using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Spacewars.Runtime
{
    internal static class InternetRoomCertificate
    {
        private const string Subject = "CN=Spacewars room";

        internal static X509Certificate2 Create(int lifetimeDays = 2)
        {
            using (var key = RSA.Create(2048))
            {
                var now = DateTimeOffset.UtcNow;
                try
                {
                    var request = new CertificateRequest(Subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    using (var generated = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(lifetimeDays)))
                        return new X509Certificate2(generated.Export(X509ContentType.Pkcs12));
                }
                catch (PlatformNotSupportedException)
                {
                    return CreateWithUnityMono(key, now.UtcDateTime, lifetimeDays);
                }
            }
        }

        // Unity's Mono exposes CertificateRequest in its reference assemblies,
        // but its constructor is a stub. Use the certificate builder included
        // in that runtime, keeping the per-room private key on the host.
        private static X509Certificate2 CreateWithUnityMono(RSA key, DateTime now, int lifetimeDays)
        {
            var mono = Assembly.Load("Mono.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=0738eb9f132ed756");
            var builder = mono.GetType("Mono.Security.X509.X509CertificateBuilder", true);
            var draft = Activator.CreateInstance(builder, (byte)3);
            var serial = new byte[16];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(serial);
            serial[serial.Length - 1] &= 0x7f;
            void Set(string property, object value) => builder.GetProperty(property).SetValue(draft, value);
            Set("SerialNumber", serial);
            Set("IssuerName", Subject);
            Set("SubjectName", Subject);
            Set("NotBefore", now.AddMinutes(-5));
            Set("NotAfter", now.AddDays(lifetimeDays));
            Set("SubjectPublicKey", key);
            Set("Hash", "SHA256");
            var bytes = (byte[])builder.GetMethod("Sign", new[] { typeof(RSA) }).Invoke(draft, new object[] { key });
            var certificateType = mono.GetType("Mono.Security.X509.X509Certificate", true);
            var certificate = Activator.CreateInstance(certificateType, bytes);
            var containerType = mono.GetType("Mono.Security.X509.PKCS12", true);
            var container = Activator.CreateInstance(containerType);
            string password = Guid.NewGuid().ToString("N");
            containerType.GetProperty("Password").SetValue(container, password);
            containerType.GetMethod("AddCertificate", new[] { certificateType }).Invoke(container, new[] { certificate });
            containerType.GetMethod("AddPkcs8ShroudedKeyBag", new[] { typeof(AsymmetricAlgorithm) }).Invoke(container, new object[] { key });
            var pfx = (byte[])containerType.GetMethod("GetBytes").Invoke(container, null);
            try { return new X509Certificate2(pfx, password, X509KeyStorageFlags.EphemeralKeySet); }
            finally { Array.Clear(pfx, 0, pfx.Length); }
        }
    }
}

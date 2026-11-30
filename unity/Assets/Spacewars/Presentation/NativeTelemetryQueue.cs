using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Spacewars.Presentation
{
    internal sealed class NativeTelemetryQueue : IDisposable
    {
        const long ErrorQuota = 20_000_000;
        const long MatchQuota = 180_000_000;
        static readonly TimeSpan Retention = TimeSpan.FromDays(14);
        readonly object gate = new();
        readonly string directory;
        readonly FileStream ownership;
        readonly HttpClient http;
        readonly Uri endpoint;
        CancellationTokenSource worker;
        bool enabled;

        internal NativeTelemetryQueue(string directory, Uri endpoint)
        {
            this.directory = directory;
            this.endpoint = endpoint;
            Directory.CreateDirectory(directory);
            ownership = File.Open(Path.Combine(directory, "queue.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            if (endpoint != null)
                http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { Timeout = TimeSpan.FromSeconds(8) };
        }

        internal bool Enabled { get { lock (gate) return enabled; } }

        internal void Enable()
        {
            lock (gate)
            {
                if (enabled) return;
                DeletePattern("*.tmp");
                Rotate();
                enabled = true;
                worker = new CancellationTokenSource();
                var token = worker.Token;
                _ = Task.Run(() => SendLoop(token));
            }
        }

        internal void Disable()
        {
            lock (gate)
            {
                StopSending();
                foreach (var pattern in new[] { "*.json", "*.active", "*.rejected", "*.tmp", "launch.marker" })
                    DeletePattern(pattern);
            }
        }

        void StopSending()
        {
            enabled = false;
            worker?.Cancel();
            worker?.Dispose();
            worker = null;
        }

        internal void Put(JObject record, bool active = false)
        {
            lock (gate)
            {
                if (!enabled) return;
                string file = RecordPath(record, active);
                Write(file, record.ToString(Formatting.None));
                if (!active && (string)record["kind"] == "match")
                    File.Delete(RecordPath(record, true));
                Rotate();
            }
        }

        internal void DiscardMatch(string id)
        {
            lock (gate)
            {
                DeletePattern("match-*-" + id + ".active");
            }
        }

        string RecordPath(JObject record, bool active)
        {
            // Keep original event time in the filename so retries and error count updates do not renew retention.
            return Path.Combine(directory,
                $"{(string)record["kind"]}-{(long)record["at"]:D12}-{(string)record["id"]}{(active ? ".active" : ".json")}");
        }

        void Rotate()
        {
            Rotate("error-*.*", ErrorQuota);
            Rotate("match-*.*", MatchQuota);
        }

        void Rotate(string pattern, long quota)
        {
            long cutoff = DateTimeOffset.UtcNow.Subtract(Retention).ToUnixTimeSeconds();
            var files = new DirectoryInfo(directory).GetFiles(pattern)
                .Where(file => file.Extension == ".json" || file.Extension == ".active" || file.Extension == ".rejected")
                .OrderBy(file => file.Name, StringComparer.Ordinal).ToArray();
            long remaining = files.Sum(file => file.Length);
            foreach (var file in files)
            {
                var fields = file.Name.Split('-');
                if (remaining <= quota && fields.Length == 3 && long.TryParse(fields[1], out long at) && at > cutoff)
                    break;
                remaining -= file.Length;
                file.Delete();
            }
        }

        void DeletePattern(string pattern)
        {
            foreach (string file in Directory.GetFiles(directory, pattern))
                File.Delete(file);
        }

        internal bool BeginSession()
        {
            lock (gate)
            {
                string path = Path.Combine(directory, "launch.marker");
                bool interrupted = File.Exists(path);
                Write(path, "");
                return interrupted;
            }
        }

        internal void FinishSession(bool interrupted)
        {
            lock (gate)
            {
                foreach (string path in Directory.GetFiles(directory, "match-*.active"))
                {
                    try
                    {
                        var record = JObject.Parse(File.ReadAllText(path));
                        if (!File.Exists(RecordPath(record, false)))
                        {
                            record["data"]["reason"] = interrupted ? "Interrupted" : "Left";
                            Put(record);
                        }
                        else File.Delete(path);
                    }
                    catch (JsonException) { File.Delete(path); }
                }
                if (!interrupted)
                    File.Delete(Path.Combine(directory, "launch.marker"));
            }
        }

        static void Write(string path, string content)
        {
            string temporary = path + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using var writer = new StreamWriter(file);
                writer.Write(content);
                writer.Flush();
                file.Flush(true);
            }
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }

        async Task SendLoop(CancellationToken token)
        {
            int retry = 2;
            while (!token.IsCancellationRequested)
            {
                bool sent = false;
                try
                {
                    if (endpoint != null)
                        sent = await SendOne(token).ConfigureAwait(false);
                }
                catch (Exception error) when (token.IsCancellationRequested &&
                    (error is OperationCanceledException || error is ObjectDisposedException)) { return; }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is HttpRequestException || error is OperationCanceledException)
                {
                    retry = Math.Min(retry * 2, 300);
                }
                if (sent)
                {
                    retry = 2;
                    continue;
                }
                try { await Task.Delay(TimeSpan.FromSeconds(retry), token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        async Task<bool> SendOne(CancellationToken token)
        {
            string path;
            byte[] body;
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                Rotate();
                path = Directory.GetFiles(directory, "*.json").OrderBy(Path.GetFileName, StringComparer.Ordinal).FirstOrDefault();
                if (path == null) return false;
                body = File.ReadAllBytes(path);
            }
            using var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status != 204 && status != 400 && status != 413)
                throw new HttpRequestException("Telemetry receiver is unavailable.");
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(body))
                {
                    if (status == 204)
                        File.Delete(path);
                    else
                    {
                        string rejected = Path.ChangeExtension(path, ".rejected");
                        if (File.Exists(rejected)) File.Replace(path, rejected, null);
                        else File.Move(path, rejected);
                    }
                }
            }
            return true;
        }

        public void Dispose()
        {
            lock (gate)
            {
                StopSending();
                http?.Dispose();
                ownership.Dispose();
            }
        }
    }
}

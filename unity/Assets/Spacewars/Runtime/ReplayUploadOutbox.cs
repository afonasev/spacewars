using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Spacewars.Runtime
{
    // One spool per host match. It is also readable after shutdown, so a normal
    // finish does not turn a slow upload into a truncated server recording.
    internal sealed class ReplayUploadOutbox
    {
        private readonly string path;

        private sealed class Job
        {
            public string Room, Secret;
            public string[] Members;
            public bool Lan;
            public MatchReplayLibrary.Recording Recording;
        }

        private sealed class Final
        {
            public MatchReplayLibrary.Recording Recording;
            public Dictionary<string, long> Cutoffs;
        }

        private ReplayUploadOutbox(string path) => this.path = path;
        private string Timeline => Path.Combine(path, "match.swr");

        internal static ReplayUploadOutbox Create(string directory, NetworkReplaySession session,
            MatchReplayLibrary.Recording recording)
        {
            var outbox = new ReplayUploadOutbox(Path.Combine(directory, session.Id.ToString("N")));
            ReplayFiles.Write(Path.Combine(outbox.path, "job.json"), ReplayMetadata.Encode(new Job
            {
                Recording = recording, Room = session.Room, Secret = session.Secret, Members = session.Tokens, Lan = session.Lan != null
            }));
            return outbox;
        }

        internal FileStream OpenWrite() => new FileStream(Timeline, FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.Read, 64 * 1024);

        internal InternetReplayUpload OpenUpload(InternetRoomService service)
        {
            var job = ReplayMetadata.Decode<Job>(File.ReadAllBytes(Path.Combine(path, "job.json")));
            string result = Path.Combine(path, "final.json");
            var terminal = File.Exists(result) ? ReplayMetadata.Decode<Final>(File.ReadAllBytes(result)) : null;
            var input = new FileStream(Timeline, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try
            {
                return new InternetReplayUpload(service, job.Room, job.Secret, job.Recording, job.Members, input,
                    terminal?.Recording, terminal?.Cutoffs, job.Lan);
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }

        internal void Complete(MatchReplayLibrary.Recording recording, Dictionary<string, long> cutoffs)
            => ReplayFiles.Write(Path.Combine(path, "final.json"), ReplayMetadata.Encode(new Final { Recording = recording, Cutoffs = cutoffs }));

        internal void Observe(InternetReplayUpload upload, Task recording, Action<Exception> onError)
        {
            _ = Task.WhenAll(upload.Completion, recording).ContinueWith(done =>
            {
                if (done.IsFaulted)
                {
                    onError(done.Exception.GetBaseException());
                    return;
                }
                if (done.Status != TaskStatus.RanToCompletion) return;
                try
                {
                    if (File.Exists(Path.Combine(path, "final.json"))) Directory.Delete(path, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { onError(error); }
            }, TaskScheduler.Default);
        }

        internal static void Resume(string directory, InternetRoomService service, Action<Exception> onError)
        {
            if (service == null || !Directory.Exists(directory)) return;
            foreach (string path in Directory.EnumerateDirectories(directory))
            {
                if (!Guid.TryParseExact(Path.GetFileName(path), "N", out _) ||
                    !File.Exists(Path.Combine(path, "final.json"))) continue;
                new ReplayUploadOutbox(path).UploadCompleted(service, onError);
            }
        }
        internal void UploadCompleted(InternetRoomService service, Action<Exception> onError)
        {
            if (!File.Exists(Path.Combine(path, "final.json"))) return;
            try { Observe(OpenUpload(service), Task.CompletedTask, onError); }
            catch (Exception error) when (InternetRoomService.NetworkError(error) || error is UnauthorizedAccessException)
            {
                onError(error);
            }
        }
    }
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Spacewars.Runtime
{
    // One closed-size chunk per recorded frame, with a shared compression window
    // inside each checkpoint. A recording prefix doesn't require a stream footer.
    internal sealed class BrotliCheckpointStream : IDisposable
    {
        private const string Library = "spacewars_replay_brotli";
        internal const int MaximumDecodedBytes = 32 * 1024 * 1024;
        private EncoderHandle encoder;
        private DecoderHandle decoder;

        internal byte[] Encode(byte[] bytes, bool checkpoint, int quality = 11)
        {
            if (bytes.Length == 0 || bytes.Length > MaximumDecodedBytes)
                throw new InvalidDataException("Replay Brotli input exceeds the size limit.");
            if (checkpoint)
            {
                encoder?.Dispose();
                encoder = null;
                ResetReader();
            }
            encoder ??= new EncoderHandle(quality);
            var buffer = new byte[bytes.Length + bytes.Length / 8 + 1024];
            int written = replay_brotli_flush(encoder, bytes, bytes.Length, buffer, buffer.Length);
            if (written <= 0) throw new InvalidDataException("Could not encode replay Brotli chunk.");
            Array.Resize(ref buffer, written);
            return buffer;
        }

        internal void ResetReader()
        {
            decoder?.Dispose();
            decoder = null;
        }

        internal byte[] Decode(byte[] chunk, int length)
        {
            if (length <= 0 || length > MaximumDecodedBytes || chunk.Length == 0)
                throw new InvalidDataException("Invalid replay Brotli chunk length.");
            decoder ??= new DecoderHandle();
            var buffer = new byte[length + 1];
            if (replay_brotli_decode(decoder, chunk, chunk.Length, buffer, buffer.Length) != length)
                throw new InvalidDataException("Replay Brotli output differs from its prefix.");
            Array.Resize(ref buffer, length);
            return buffer;
        }

        public void Dispose()
        {
            encoder?.Dispose();
            encoder = null;
            ResetReader();
        }

        private sealed class EncoderHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            internal EncoderHandle(int quality) : base(true)
            {
                SetHandle(replay_brotli_encoder(quality));
                if (IsInvalid) throw new IOException("Replay Brotli encoder could not be initialized.");
            }

            protected override bool ReleaseHandle()
            {
                replay_brotli_free_encoder(handle);
                return true;
            }
        }

        private sealed class DecoderHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            internal DecoderHandle() : base(true)
            {
                SetHandle(replay_brotli_decoder());
                if (IsInvalid) throw new IOException("Replay Brotli decoder could not be initialized.");
            }

            protected override bool ReleaseHandle()
            {
                replay_brotli_free_decoder(handle);
                return true;
            }
        }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr replay_brotli_encoder(int quality);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr replay_brotli_decoder();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern void replay_brotli_free_encoder(IntPtr state);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern void replay_brotli_free_decoder(IntPtr state);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int replay_brotli_flush(EncoderHandle state, byte[] input, int length,
            [Out] byte[] output, int capacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int replay_brotli_decode(DecoderHandle state, byte[] input, int length,
            [Out] byte[] output, int capacity);
    }
}

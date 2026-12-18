using System.Buffers.Binary;
using CallCenter.Application.DTOs;

namespace CallCenter.Infrastructure.Audio;

internal static class TelephoneSilence
{
    // Only inspect canonical Asterisk WAV (8 kHz, mono, signed PCM16).
    // Pass other containers, extra chunks and uncertain audio through to STT.
    public static async Task<bool> IsNearSilentAsync(AudioUpload audio, CancellationToken token)
    {
        var stream = audio.Content;
        if (audio.MediaType != "audio/wav" || !stream.CanSeek) return false;
        var start = stream.Position;
        var size = stream.Length - start;
        if (size is < 46 or > 1048576 || size % 2 != 0) return false;

        try
        {
            var header = new byte[44];
            await stream.ReadExactlyAsync(header, token);
            if (!header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)) != size - 8
                || !header.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8)
                || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16)) != 16
                || BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(20)) != 1
                || BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(22)) != 1
                || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(24)) != 8000
                || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(28)) != 16000
                || BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(32)) != 2
                || BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(34)) != 16
                || !header.AsSpan(36, 4).SequenceEqual("data"u8)
                || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(40)) != size - 44)
                return false;

            var buffer = new byte[6400];
            while (stream.Position < stream.Length)
            {
                var count = (int)Math.Min(buffer.Length, stream.Length - stream.Position);
                await stream.ReadExactlyAsync(buffer.AsMemory(0, count), token);
                for (var i = 0; i < count; i += 320)
                {
                    // A single 20 ms window above -54 dBFS RMS or a peak above
                    // -40 dBFS is enough to preserve a short, quiet utterance.
                    var end = Math.Min(i + 320, count);
                    long energy = 0;
                    for (int j = i; j < end; j += 2)
                    {
                        int value = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(j));
                        if (Math.Abs(value) >= 328) return false;
                        energy += value * value;
                    }
                    if (energy >= 65 * 65 * ((end - i) / 2)) return false;
                }
            }
            return true;
        }
        finally { stream.Position = start; }
    }
}

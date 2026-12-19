using System.Buffers.Binary;

namespace CallCenter.Infrastructure.Streaming;

// Stateful mono 8 kHz filter. Never remove frames: silence still drives server VAD.
public sealed class TelephoneFilter(InputProfile profile)
{
    private readonly double gain = Math.Pow(10, profile.GainDb / 20.0);
    private double x1, x2, y1, y2;
    private double envelope = 1;

    public byte[] Process(byte[] pcm)
    {
        if (!profile.Enabled || pcm.Length == 0) return pcm;
        var result = new byte[pcm.Length];
        // Second-order Butterworth high-pass, 150 Hz at 8 kHz.
        double energy = 0;
        for (int i = 0; i < pcm.Length; i += 2)
        {
            double x = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i));
            double y = 0.920066 * (x - 2*x1 + x2) + 1.833732*y1 - 0.846798*y2;
            x2 = x1;
            x1 = x;
            y2 = y1;
            y1 = y;
            energy += y*y;
            Write(result, i, y);
        }

        // Soft attenuation for quiet background. Open quickly and close slowly
        // to retain consonants and short pauses. No hard noise gate.
        var rms = Math.Sqrt(energy / (pcm.Length / 2));
        var target = Math.Clamp(rms / 350.0, 0.25, 1);
        var rate = target > envelope ? 0.08 : 0.001;
        for (int i = 0; i < result.Length; i += 2)
        {
            envelope += rate * (target - envelope);
            Write(result, i, BinaryPrimitives.ReadInt16LittleEndian(result.AsSpan(i)) * gain * envelope);
        }
        return result;
    }

    private static void Write(byte[] output, int offset, double sample) =>
        BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(offset),
            (short)Math.Clamp(Math.Round(sample), short.MinValue, short.MaxValue));
}

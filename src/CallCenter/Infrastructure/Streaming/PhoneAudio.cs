using System.Buffers.Binary;

namespace CallCenter.Infrastructure.Streaming;

// AudioSocket type 0x10 is signed little-endian 8 kHz mono. OpenAI PCM is 24 kHz.
internal sealed class PhoneAudio
{
    private int previous;
    private readonly double[] history = new double[49];
    private static readonly double[] Filter = LowPass();

    public byte[] Upsample(byte[] input)
    {
        var result = new byte[input.Length * 3];
        for (int i = 0, offset = 0; i < input.Length; i += 2)
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(i));
            for (int step = 1; step <= 3; step++, offset += 2)
                BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(offset),
                    (short)(previous + (sample - previous) * step / 3));
            previous = sample;
        }
        return result;
    }

    // Windowed sinc at 3.5 kHz before 3:1 decimation. Preserve filter state across frames.
    private static double[] LowPass()
    {
        var taps = new double[49];
        for (int i = 0; i < taps.Length; i++)
        {
            var x = Math.PI * (i - 24);
            var sinc = i == 24 ? 7.0 / 24 : Math.Sin(x * 7 / 24) / x;
            taps[i] = sinc * (0.54 - 0.46 * Math.Cos(Math.PI * i / 24));
        }
        var gain = taps.Sum();
        return taps.Select(t => t / gain).ToArray();
    }

    public byte[] Packet(byte[] pcm)
    {
        byte[] packet = new byte[323];
        packet[0] = 0x10;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1), 320);
        for (int i = 0; i < 160; i++)
        {
            Array.Copy(history, 3, history, 0, history.Length - 3);
            for (var j = 0; j < 3; j++)
                history[history.Length - 3 + j] = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 6 + j * 2));
            double value = 0;
            for (int j = 0; j < history.Length; j++) value += history[j] * Filter[j];
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(3 + 2 * i),
                (short)Math.Clamp(value, short.MinValue, short.MaxValue));
        }
        return packet;
    }
}

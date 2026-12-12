using NAudio.Dsp;

namespace GlassBar;

// Short, overlapping Hann windows. Only the frequency levels leave the analyzer.
internal sealed class Spectrum(int rate)
{
    internal const int Bands = 20;
    private const int Power = 11;
    private const int Size = 1 << Power;
    private static readonly float[] Window = Enumerable
        .Range(0, Size)
        .Select(i => (float)FastFourierTransform.HannWindow(i, Size))
        .ToArray();
    private readonly float[] samples = new float[Size];
    private readonly Complex[] fft = new Complex[Size];
    private int index,
        pending;
    private double ceiling = -33;

    internal double[]? Feed(ReadOnlySpan<float> input, int channels)
    {
        if (channels < 1 || rate < 8000)
            return null;
        for (int i = 0; i + channels <= input.Length; i += channels)
        {
            float v = channels == 1 ? input[i] : (input[i] + input[i + 1]) * .5f;
            samples[index] = float.IsFinite(v) ? Math.Clamp(v, -1, 1) : 0;
            index = (index + 1) & (Size - 1);
            pending++;
        }
        if (pending < rate / 38)
            return null;
        pending = 0;
        for (int i = 0; i < Size; i++)
        {
            fft[i].X = samples[(index + i) & (Size - 1)] * Window[i];
            fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, Power, fft);
        Span<double> power = stackalloc double[Bands];
        double max = Math.Min(14000, rate * .46);
        int start = 1;
        double peak = -120;
        for (int band = 0; band < Bands; band++)
        {
            int end = Math.Min(
                Size / 2,
                Math.Max(
                    start + 1,
                    (int)Math.Round(42 * Math.Pow(max / 42, (band + 1.0) / Bands) * Size / rate)
                )
            );
            double energy = 0;
            for (int j = start; j < end; j++)
                energy += fft[j].X * fft[j].X + fft[j].Y * fft[j].Y;
            power[band] = 10 * Math.Log10(energy + 1e-14) + band * .48;
            peak = Math.Max(peak, power[band]);
            start = end;
        }
        // Slow gain release keeps quiet passages responsive without amplifying silence.
        ceiling = Math.Max(-48, Math.Max(peak, ceiling - .22));
        var result = new double[Bands + 2];
        double gate = Math.Clamp((peak + 78) / 18, 0, 1);
        for (int i = 0; i < Bands; i++)
        {
            double level = Math.Clamp(1 + (power[i] - ceiling) / 38, 0, 1);
            double edge = Math.Min(1, Math.Min(i + 1, Bands - i) / 3.0);
            result[i + 1] = gate * edge * level * level;
        }
        return result;
    }
}

using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace HydrogenPlayer.Services;

public sealed class TonePlayer : IDisposable
{
    private const int SampleRate = 44100;
    private readonly MediaPlayer _player = new();
    private int _generation;
    private bool _isDisposed;

    public async Task PlayToneAsync(
        double frequency,
        double duration,
        double volume,
        IReadOnlyList<double> bandGains)
    {
        if (_isDisposed)
        {
            return;
        }

        var generation = ++_generation;
        _player.Pause();
        var wav = CreateWave(frequency, duration, bandGains);
        var stream = new InMemoryRandomAccessStream();
        var writer = new DataWriter(stream);
        writer.WriteBytes(wav);
        await writer.StoreAsync();
        writer.DetachStream();
        if (_isDisposed || generation != _generation)
        {
            return;
        }

        stream.Seek(0);
        _player.Source = MediaSource.CreateFromStream(stream, "audio/wav");
        _player.Volume = Math.Clamp(volume, 0, 1);
        _player.Play();
    }

    private static byte[] CreateWave(double frequency, double duration, IReadOnlyList<double> bandGains)
    {
        var sampleCount = Math.Max(1, (int)(duration * SampleRate));
        var dataSize = sampleCount * 2;
        using var stream = new MemoryStream(44 + dataSize);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataSize);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataSize);

        var ratios = new[] { 0.5, 1.0, 2.0, 3.0, 4.0 };
        var gains = new double[ratios.Length];
        var totalGain = 0.0;
        for (var index = 0; index < ratios.Length; index++)
        {
            var decibels = index < bandGains.Count ? bandGains[index] : 0;
            gains[index] = Math.Pow(10, decibels / 20);
            totalGain += gains[index];
        }

        var attackSamples = Math.Max(1, (int)(0.02 * SampleRate));
        var releaseSamples = Math.Max(1, (int)(0.15 * SampleRate));
        for (var index = 0; index < sampleCount; index++)
        {
            var time = (double)index / SampleRate;
            var value = 0.0;
            for (var band = 0; band < ratios.Length; band++)
            {
                value += Math.Sin(2 * Math.PI * frequency * ratios[band] * time) * gains[band];
            }

            value /= Math.Max(0.001, totalGain);
            var envelope = Math.Min(
                1,
                Math.Min((double)index / attackSamples, (double)(sampleCount - index - 1) / releaseSamples));
            writer.Write((short)Math.Clamp(value * envelope * short.MaxValue, short.MinValue, short.MaxValue));
        }

        writer.Flush();
        return stream.ToArray();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _generation++;
        _player.Pause();
        _player.Dispose();
    }
}

namespace MyDyIsland.Core;

/// <summary>
/// Farklı kaynaklardan gelen sesleri (bilgisayar, mikrofon) ortak zaman çizgisinde karıştırır. 48 kHz, stereo, 16 bit.
/// Ses gelmeyen aralıklar sessizlik olur; Windows hiçbir şey çalmazken paket göndermediği için bu gereklidir.
/// </summary>
public sealed class AudioTimeline(int sources)
{
    public const int Rate = 48000, Channels = 2, BytesPerFrame = 4;
    private const int Capacity = Rate * 6, Jitter = Rate / 50;

    private readonly Lock _lock = new();
    private readonly int[] _mix = new int[Capacity * Channels];
    private readonly long[] _next = new long[sources];
    private long _read;

    /// <param name="at">Paketin kayıt başından beri geçen süresi.</param>
    public void Write(int source, TimeSpan at, ReadOnlySpan<short> samples)
    {
        lock (_lock)
        {
            var start = (long)Math.Round(at.TotalSeconds * Rate);
            // Küçük zaman oynamalarında paketler uç uca eklenir, yoksa çıtırtı duyulur. Büyük fark gerçek bir boşluktur.
            if (Math.Abs(start - _next[source]) <= Jitter) start = _next[source];
            var frames = samples.Length / Channels;
            _next[source] = start + frames;
            for (var i = 0; i < frames; i++)
            {
                var frame = start + i;
                if (frame < _read || frame >= _read + Capacity) continue; // Çok geç ya da çok erken.
                var slot = (int)(frame % Capacity) * Channels;
                _mix[slot] += samples[i * Channels];
                _mix[slot + 1] += samples[i * Channels + 1];
            }
        }
    }

    /// <summary>Sıradaki parçayı verir ve yerini boşaltır.</summary>
    public void Read(Span<short> output)
    {
        lock (_lock)
        {
            for (var i = 0; i < output.Length / Channels; i++, _read++)
            {
                var slot = (int)(_read % Capacity) * Channels;
                for (var c = 0; c < Channels; c++)
                {
                    output[i * Channels + c] = (short)Math.Clamp(_mix[slot + c], short.MinValue, short.MaxValue);
                    _mix[slot + c] = 0;
                }
            }
        }
    }
}

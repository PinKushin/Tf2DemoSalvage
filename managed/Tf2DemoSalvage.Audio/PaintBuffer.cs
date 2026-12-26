using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>One of the mixer's paint buffers: a chunk of stereo ints in 16-bit range, summed into and doubled in rate (D304).</summary>
/// <remarks>engine.dll of 2026-12-23: the buffers <c>0x180047040</c>, the doubling <c>0x180046b10</c>.</remarks>
internal sealed class PaintBuffer
{
    /// <summary>The most output samples one chunk is (<c>0x180047340</c>).</summary>
    public const int Most = SoundPaint.OldMostChunk;

    private readonly int[] _samples = new int[Most * 2];

    /// <summary>The last frame each doubling left behind, for the first of its next chunk: 11,025's, then 22,050's.</summary>
    private readonly (int Left, int Right)[] _last = new (int, int)[2];

    /// <summary>The first frames of the chunk, left and right in turn.</summary>
    /// <param name="frames">How many.</param>
    /// <returns>Them, to add to.</returns>
    public Span<int> Frames(int frames) => _samples.AsSpan(0, frames * 2);

    /// <summary>Empties it for the next chunk; what the doublings carry over stays.</summary>
    public void Clear() => Array.Clear(_samples);

    /// <summary>Forgets what the doublings carry over, for a mix that starts afresh.</summary>
    public void Reset() => Array.Clear(_last);

    /// <summary>
    /// Doubles its rate: each frame stands at the odd place, and half way between it and the one before at the even.
    /// </summary>
    /// <param name="frames">How many it holds, half of what it will.</param>
    /// <param name="pass">0 from 11,025, 1 from 22,050.</param>
    public void Double(int frames, int pass)
    {
        (int left, int right) = _last[pass];
        _last[pass] = (_samples[(frames * 2) - 2], _samples[(frames * 2) - 1]);

        // Backwards, so nothing is written over before it is read.
        for (int at = frames - 1; at >= 0; at--)
        {
            int l = _samples[at * 2];
            int r = _samples[(at * 2) + 1];
            (int beforeL, int beforeR) = at == 0 ? (left, right) : (_samples[(at * 2) - 2], _samples[(at * 2) - 1]);

            _samples[(at * 4) + 2] = l;
            _samples[(at * 4) + 3] = r;
            _samples[at * 4] = (beforeL + l) >> 1;
            _samples[(at * 4) + 1] = (beforeR + r) >> 1;
        }
    }
}

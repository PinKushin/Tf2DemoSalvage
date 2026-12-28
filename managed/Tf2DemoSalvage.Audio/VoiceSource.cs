using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Audio;

/// <summary>One ear pair of volumes a voice is added to a paint buffer at, whole numbers of 256ths up to 255.</summary>
/// <param name="Left">The left ear's.</param>
/// <param name="Right">The right ear's.</param>
internal readonly record struct PaintVolume(int Left, int Right)
{
    /// <summary>Whether it adds nothing.</summary>
    public bool Silent => Left == 0 && Right == 0;
}

/// <summary>Where a voice is in its sound, and how the mixer reads it on: the engine's channel mixer (D304).</summary>
/// <remarks>
/// <code>
/// G:0x18004f0c0  step = rate * pitch / the pass's rate, with 28 bits of fraction, or 14 when it interpolates
/// G:0x180040160  it interpolates when the pitch has a fraction (snd_pitchquality 1, its default)
/// the sum        sample * volume >> 8, a volume an ear, 0 to 255
/// </code>
/// Above the engine, a sound at a rate no pass has is read by the last pass, interpolated; the engine leaves it silent.
/// </remarks>
internal sealed class VoiceSource
{
    private const int StepBits = 28;

    private const int BlendBits = 14;

    private readonly int _rate;
    private readonly int _channels;
    private readonly int _loopStart;
    private readonly bool _loops;

    /// <summary>A stream's reads still to play, oldest first; null for a sound held whole.</summary>
    private readonly Queue<ReadOnlyMemory<short>>? _reads;

    private ReadOnlyMemory<short> _samples;

    /// <summary>The frames of <see cref="_samples"/>.</summary>
    private int _frames;

    private double _position;

    /// <summary>One at its first sample, not yet running.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="pitch">Its rate, 1 unshifted.</param>
    /// <param name="stream">Whether more of it arrives as it plays (<see cref="Feed"/>).</param>
    public VoiceSource(SoundSample sound, float pitch, bool stream)
    {
        _rate = sound.SampleRate;
        _channels = sound.Channels;
        _loops = sound.Loops && !stream;
        _samples = sound.Pcm16.IsEmpty ? Sixteen(sound.Samples.Span) : sound.Pcm16;
        _frames = sound.FrameCount;
        _loopStart = Math.Clamp(sound.LoopStart, 0, Math.Max(0, _frames - 1));
        _reads = stream ? new Queue<ReadOnlyMemory<short>>() : null;
        Pitch = pitch;
    }

    /// <summary>Its rate, 1 unshifted; one no sound can play at counts as that.</summary>
    public float Pitch
    {
        get;
        set => field = value > 0f ? value : 1f;
    }

    /// <summary>Whether the mixer reads it; not before its start, nor while it stands silent.</summary>
    public bool Running { get; set; }

    /// <summary>Whether it has played out. A stream never has: it waits for more.</summary>
    public bool Ended { get; private set; }

    /// <summary>The frame it is at; a stream's counts from the oldest read it holds.</summary>
    public int Offset => (int)_position;

    /// <summary>How many frames it has yet to play.</summary>
    public int Left
    {
        get
        {
            int left = _frames - Offset;

            foreach (ReadOnlyMemory<short> read in _reads ?? [])
            {
                left += read.Length / _channels;
            }

            return Math.Max(0, left);
        }
    }

    /// <summary>Moves it into its sound.</summary>
    /// <param name="frame">The frame to play next.</param>
    public void Skip(int frame) => _position = frame;

    /// <summary>Moves a stream on, into its next reads where it goes past this one; past the last it waits for more, as when it is played dry.</summary>
    /// <param name="frames">How many frames it does not play.</param>
    public void MoveOn(int frames) => _position += frames;

    /// <summary>Takes what a stream's reader read, after what it already holds.</summary>
    /// <param name="samples">The samples, copied: the reader's buffer is its own.</param>
    public void Feed(ReadOnlySpan<short> samples)
    {
        if (!samples.IsEmpty)
        {
            _reads!.Enqueue(samples.ToArray());
        }
    }

    /// <summary>The pass that mixes it: 11,025, 22,050, or 44,100 for every other rate.</summary>
    public int Pass => _rate is 11025 or 22050 ? _rate : SoundPaint.OutputRate;

    /// <summary>Adds its next frames to up to three buffers, and moves it on.</summary>
    /// <param name="count">The pass's frames in this chunk.</param>
    /// <param name="skip">The first of them it sounds in: more than 0 where its wait ends inside the chunk.</param>
    /// <param name="fade">What its samples are scaled by before any volume.</param>
    /// <param name="room">The room's buffer.</param>
    /// <param name="toRoom">Its volumes there.</param>
    /// <param name="rest">The buffer of the rest of it: the facing one, or the dry one.</param>
    /// <param name="toRest">Its volumes there.</param>
    public void Mix(int count, int skip, float fade, PaintBuffer room, PaintVolume toRoom, PaintBuffer rest, PaintVolume toRest)
    {
        if (Ended || _rate <= 0)
        {
            return;
        }

        double step = (double)(_rate * Pitch) / Pass;
        bool blends = Pitch % 1f > 0f || Pass % _rate != 0;

        // The engine's step holds 14 bits where it blends two samples, 28 where it does not.
        double scale = blends ? 1 << BlendBits : 1 << StepBits;
        step = Math.Truncate(step * scale) / scale;

        Span<int> wet = room.Frames(count);
        Span<int> dry = rest.Frames(count);
        int volume = (int)(fade * 256f);

        for (int at = skip; at < count; at++)
        {
            if (_position >= _frames && !Wrap())
            {
                return;
            }

            ReadOnlySpan<short> samples = _samples.Span;
            int frame = (int)_position;
            int left = samples[frame * _channels];
            int right = _channels > 1 ? samples[(frame * _channels) + 1] : left;

            if (blends)
            {
                int along = (int)((_position - frame) * (1 << BlendBits));
                (int nextLeft, int nextRight) = After(samples, frame, left, right);
                left += ((nextLeft - left) * along) >> BlendBits;
                right += ((nextRight - right) * along) >> BlendBits;
            }

            if (volume != 256)
            {
                left = (left * volume) >> 8;
                right = (right * volume) >> 8;
            }

            wet[at * 2] += (left * toRoom.Left) >> 8;
            wet[(at * 2) + 1] += (right * toRoom.Right) >> 8;
            dry[at * 2] += (left * toRest.Left) >> 8;
            dry[(at * 2) + 1] += (right * toRest.Right) >> 8;
            _position += step;
        }

        // One that ran out on the chunk's last frame has ended here, not a chunk later.
        if (_position >= _frames)
        {
            _ = Wrap();
        }
    }

    /// <summary>The frame after one, for a blend: a loop's is where it goes back to, a stream's its next read's first, and at the end itself.</summary>
    private (int Left, int Right) After(ReadOnlySpan<short> samples, int frame, int left, int right)
    {
        int next = frame + 1;

        if (next >= _frames)
        {
            if (_reads is not null && _reads.TryPeek(out ReadOnlyMemory<short> read))
            {
                return (read.Span[0], read.Span[_channels - 1]);
            }

            if (!_loops)
            {
                return (left, right);
            }

            next = _loopStart;
        }

        return (samples[next * _channels], samples[(next * _channels) + _channels - 1]);
    }

    /// <summary>Goes on past the end: back to where a loop starts, or into a stream's next read; false where there is no more.</summary>
    private bool Wrap()
    {
        while (_position >= _frames)
        {
            if (_loops)
            {
                _position = _loopStart + ((_position - _loopStart) % (_frames - _loopStart));
            }
            else if (_reads is null)
            {
                Ended = true;
                return false;
            }
            else if (_reads.TryDequeue(out ReadOnlyMemory<short> read))
            {
                _position -= _frames;
                (_samples, _frames) = (read, read.Length / _channels);
            }
            else
            {
                // Played dry: the channel waits, silent, for its reader.
                (_samples, _frames, _position) = (default, 0, 0d);
                return false;
            }
        }

        return true;
    }

    private static short[] Sixteen(ReadOnlySpan<float> samples)
    {
        short[] sixteen = new short[samples.Length];

        for (int at = 0; at < sixteen.Length; at++)
        {
            sixteen[at] = (short)Math.Clamp(MathF.Round(samples[at] * 32768f), short.MinValue, short.MaxValue);
        }

        return sixteen;
    }
}

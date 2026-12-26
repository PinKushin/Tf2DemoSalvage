using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>`PTC`: a pitch moved by reading each slice of sound faster or slower, and patching its length (B1020; <c>DspEffectsConformanceTests</c>).</summary>
/// <remarks>
/// It is a slice late. **The patch is the engine's, slip and all**: the slice it fades out of is shifted down by twelve bits with the rest,
/// so it is gone at once and the other fades in from nothing (<c>I:0x18003d870-0x18003d895</c>).
/// </remarks>
internal sealed class DspPitch : IDspProcessor
{
    private readonly float _pitch;
    private readonly int[] _in;
    private readonly int[] _out;
    private readonly int _fade;
    private readonly int _moved;
    private readonly int _range;
    private readonly DspReadHead _head = new();
    private int _at;

    /// <summary>A silent one.</summary>
    /// <param name="pitch">What the pitch is multiplied by.</param>
    /// <param name="slice">A slice, in ms; it is lengthened where the move would not fit.</param>
    /// <param name="fade">The patch, in ms.</param>
    public DspPitch(float pitch, float slice, float fade)
    {
        float moved = Math.Abs((pitch - 1f) * slice);
        float length = Math.Max(moved * 1.1f, slice);
        float most = Math.Min(fade, moved * 0.9f);

        _pitch = pitch;
        _fade = Samples(Math.Min(most, (length - moved) * 0.9f));
        _moved = Samples(moved);
        _in = new int[Samples(length)];
        _range = Samples(length * pitch);

        // Longer than what is read, by a sample or so of rounding either way.
        _out = new int[Math.Max(_range, _in.Length + _moved) + 8];
        _head.Start(pitch, _range);
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        // A slice of nothing, which no preset within its limits makes.
        if (_in.Length == 0)
        {
            return 0;
        }

        _in[_at++] = sample;
        int output = _out[Math.Min(_head.Next(), _out.Length - 1)];

        if (_at == _in.Length)
        {
            _at = 0;
            _head.Start(_pitch, _range);
            Patch();
        }

        return output;
    }

    private static int Samples(float milliseconds) => DspMath.Trunc(milliseconds * SoundPaint.OutputRate / 1000f);

    /// <summary>Makes the slice as much longer or shorter as its reading will shorten or lengthen it.</summary>
    private void Patch()
    {
        bool up = _pitch > 1f;
        int end = up ? _in.Length : _in.Length - _moved;
        int first = end - _fade;
        int over = up ? _in.Length - _moved - _fade : _in.Length - _fade;

        Array.Copy(_in, _out, first);

        for (int at = 0; at < _fade; at++)
        {
            int from = _in[first + at];
            _out[first + at] = (((_in[over + at] - from) * (at * DspMath.One / _fade)) + from) >> 12;
        }

        if (up)
        {
            Array.Copy(_in, _in.Length - _moved, _out, _in.Length, _moved);
        }
    }

    /// <summary>Where a slice is read: a step a sample, which rests past the end it runs into.</summary>
    private sealed class DspReadHead
    {
        private int _step;
        private int _range;
        private int _fraction;
        private int _position;
        private bool _over;

        public void Start(float step, int range)
        {
            _step = DspRamp.Step(step);
            _range = range;
            _fraction = _position = 0;
            _over = false;
        }

        /// <summary>The next place; the call that runs over gives the last one, and those after it the place run to.</summary>
        public int Next()
        {
            if (_over)
            {
                return _position;
            }

            int was = _position;
            _fraction += _step;
            _position += _fraction >> 20;
            _fraction &= (1 << 20) - 1;
            _over = _step == 0 || _position < 0 || _position >= _range;

            return _over ? was : _position;
        }
    }
}

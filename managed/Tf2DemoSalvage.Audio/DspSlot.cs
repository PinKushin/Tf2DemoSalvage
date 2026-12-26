using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>One of the mixer's effect slots: the preset it plays, and the one it is leaving (B1020; <c>DspSlotConformanceTests</c>).</summary>
/// <param name="presets">The presets its numbers name.</param>
/// <param name="fadeSeconds">How long a change takes, for a preset that does not say.</param>
/// <param name="random">What moves modulated lines.</param>
/// <param name="ears">2 for a slot in which each ear has the preset to itself, `dsp_spatial`'s; 1 for one that hears their mean.</param>
internal sealed class DspSlot(DspPresets presets, float fadeSeconds, UniformRandomStream random, int ears = 1)
{
    private DspChain[] _chain = [];
    private DspChain[] _leaving = [];
    private int _left;
    private DspRamp? _fade;
    private bool _squared;

    /// <summary>The preset playing; 0 for none.</summary>
    public int Number { get; private set; }

    private int _remaining;

    /// <summary>Whether its preset is one that ends by itself, and has.</summary>
    public bool Ended => presets[Number].Duration > 0f && _remaining <= 0;

    /// <summary>The last preset it had that does not end by itself, which it goes back to after one that does.</summary>
    public int Before { get; private set; }

    /// <summary>Whether a change is under way, during which the next one waits.</summary>
    public bool Fading => _fade is { Done: false };

    /// <summary>Whether it leaves what goes through it as it is: nothing playing, and nothing leaving.</summary>
    public bool Empty => Number == 0 && _left == 0;

    /// <summary>Begins on a preset with no fade, as the slots are made (<c>I:0x180036060</c>); one that names none leaves it empty.</summary>
    /// <param name="number">The preset.</param>
    public void Start(int number)
    {
        if (number > 0 && number < presets.Count)
        {
            (_chain, Number) = (Made(number), number);
        }
    }

    /// <summary>Changes to another preset, from the old one's sound over a fade.</summary>
    /// <param name="number">The preset.</param>
    /// <returns>False for a number that names none, or the one playing: nothing changes.</returns>
    public bool SetPreset(int number)
    {
        if (number < 0 || number >= presets.Count || number == Number)
        {
            return false;
        }

        float fade = presets[Number].Fade;
        Before = presets[Number].Duration > 0f ? Before : Number;

        (_leaving, _left) = (_chain, Number);
        (_chain, Number) = (Made(number), number);
        _squared = fade < 0f;
        _fade = new DspRamp(fade == 0f ? fadeSeconds : Math.Abs(fade), 0, DspMath.One);
        return true;
    }

    /// <summary>Turns the first stage of an ear's preset, where that is a delay that can move (<c>I:0x180036000</c>).</summary>
    /// <param name="ear">0 for the left.</param>
    /// <param name="by">From -1, its whole length, to 1, none of it.</param>
    public void Turn(int ear, float by)
    {
        if (ear < _chain.Length)
        {
            _chain[ear].Turn(by);
        }
    }

    private DspChain[] Made(int number)
    {
        // The engine's `duration` is a count of samples, taken down as they are played.
        _remaining = DspMath.Trunc(presets[number].Duration * SoundPaint.OutputRate);
        DspChain[] made = new DspChain[ears];

        for (int ear = 0; ear < ears; ear++)
        {
            made[ear] = new DspChain(presets[number], random);
        }

        return made;
    }

    /// <summary>Plays a block through the slot, in place. With one preset for both, both ears get the same.</summary>
    /// <param name="block">Left and right in turn.</param>
    public void Process(Span<int> block)
    {
        // The preset left behind is freed as the next block starts, not in the block its fade ends in.
        if (_fade is { Done: true })
        {
            (_fade, _leaving, _left) = (null, [], 0);
        }

        if (Empty)
        {
            return;
        }

        _remaining -= _remaining > 0 ? block.Length / 2 : 0;

        for (int index = 0; index < block.Length; index += 2)
        {
            int along = _fade?.Next() ?? DspMath.One;

            if (ears == 1)
            {
                int mono = (block[index] + block[index + 1]) >> 1;
                int now = Number == 0 ? 0 : _chain[0].Next(mono);
                int was = _left == 0 ? 0 : _leaving[0].Next(mono);
                block[index] = Mixed(block[index], now, was, along);
                block[index + 1] = Mixed(block[index + 1], now, was, along);
                continue;
            }

            for (int ear = 0; ear < ears; ear++)
            {
                int heard = block[index + ear];
                block[index + ear] = Mixed(
                    heard, Number == 0 ? 0 : _chain[ear].Next(heard), _left == 0 ? 0 : _leaving[ear].Next(heard), along);
            }
        }
    }

    /// <summary>One ear's sample between the preset left and the one playing; where either is none, the ear as it is.</summary>
    private int Mixed(int heard, int now, int was, int along)
    {
        int to = Number == 0 ? heard : now;

        if (_fade is null)
        {
            return to;
        }

        int from = _left == 0 ? heard : was;
        int moved = ((to - from) * along) >> 12;

        return from + (_squared ? (moved * along) >> 12 : moved);
    }
}

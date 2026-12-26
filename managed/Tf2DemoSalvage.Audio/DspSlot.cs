using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>One of the mixer's effect slots: the preset it plays, and the one it is leaving (B1020; <c>DspSlotConformanceTests</c>).</summary>
/// <param name="presets">The presets its numbers name.</param>
/// <param name="fadeSeconds">How long a change takes, for a preset that does not say.</param>
/// <param name="random">What moves modulated lines.</param>
/// <remarks>*Not built:* a preset that ends by itself (`duration`), which only the explosions' ringing has, and TF2 never plays.</remarks>
internal sealed class DspSlot(DspPresets presets, float fadeSeconds, UniformRandomStream random)
{
    private DspChain? _chain;
    private DspChain? _leaving;
    private int _left;
    private DspRamp? _fade;
    private bool _squared;

    /// <summary>The preset playing; 0 for none.</summary>
    public int Number { get; private set; }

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
            (_chain, Number) = (new DspChain(presets[number], random), number);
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

        (_leaving, _left) = (_chain, Number);
        (_chain, Number) = (new DspChain(presets[number], random), number);
        _squared = fade < 0f;
        _fade = new DspRamp(fade == 0f ? fadeSeconds : Math.Abs(fade), 0, DspMath.One);
        return true;
    }

    /// <summary>Plays a block through the slot, in place. The effect is one channel: both ears get the same.</summary>
    /// <param name="block">Left and right in turn.</param>
    public void Process(Span<int> block)
    {
        // The preset left behind is freed as the next block starts, not in the block its fade ends in.
        if (_fade is { Done: true })
        {
            (_fade, _leaving, _left) = (null, null, 0);
        }

        if (Empty)
        {
            return;
        }

        for (int index = 0; index < block.Length; index += 2)
        {
            int mono = (block[index] + block[index + 1]) >> 1;
            int now = Number == 0 ? 0 : _chain!.Next(mono);

            if (_fade is null)
            {
                block[index] = block[index + 1] = now;
                continue;
            }

            int was = _left == 0 ? 0 : _leaving!.Next(mono);
            int along = _fade.Next();

            for (int ear = index; ear < index + 2; ear++)
            {
                int from = _left == 0 ? block[ear] : was;
                int moved = (((Number == 0 ? block[ear] : now) - from) * along) >> 12;
                block[ear] = from + (_squared ? (moved * along) >> 12 : moved);
            }
        }
    }
}

using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>How much of a sound goes through the room: the limits it keeps from its start.</summary>
/// <param name="Near">At the listener.</param>
/// <param name="Far">From <see cref="RoomEffect.FarAway"/> on.</param>
internal readonly record struct RoomLimits(float Near, float Far)
{
    /// <summary>The share at a distance (<c>I:0x18002a2de</c>).</summary>
    /// <param name="distance">Whole units, cut down.</param>
    /// <returns>The share.</returns>
    public float At(float distance) =>
        Near + ((Far - Near) * Math.Clamp(DspMath.Trunc(distance), 0, RoomEffect.FarAway) / RoomEffect.FarAway);
}

/// <summary>
/// TF2's room effect (B1020): which preset the room, the automatic room and the water play, and what of each sound goes through them.
/// </summary>
/// <remarks>
/// The rules with their addresses are in <c>RoomEffectConformanceTests</c>. One for every output, as <see cref="SoundMixer"/> is.
///
/// *Not built, since nothing in a demo reaches them*: `dsp_player` (TF2 never sets it), `dsp_facingaway`, `dsp_spatial`,
/// `dsp_speaker`'s preset 50, which is empty, and the wet share's halving on a device of 4 or more speakers (D304).
/// </remarks>
public sealed class RoomEffect
{
    /// <summary>`dsp_dist_max`: from here on a sound has its most of the room.</summary>
    internal const int FarAway = 1440;

    /// <summary>`dsp_room 1`: the room as it is measured, not a preset by number.</summary>
    public const int AutomaticRoom = 1;

    /// <summary>`dsp_water`'s default.</summary>
    private const int WaterPreset = 14;

    private const float RoomFade = 0.2f;

    private const float WaterFade = 0.1f;

    private readonly UniformRandomStream _random = new();

    /// <summary>A slot with the number its ConVar last asked of it, kept whether or not it was refused.</summary>
    private sealed class Asker(DspSlot slot)
    {
        public DspSlot Slot { get; } = slot;

        public int Applied { get; set; }
    }

    private Asker _room;
    private Asker _measured;
    private Asker _water;

    /// <summary>Whether the slots are to be made anew at the next paint, silent and without a fade.</summary>
    private bool _cleared = true;

    /// <summary>`dsp_mix_min`, `dsp_mix_max`, `dsp_db_min` and `dsp_db_mixdrop`, which every change of the room's preset sets.</summary>
    private (float Near, float Far, float Quiet, float Drop) _mix = (0.2f, 0.8f, 80f, 0.5f);

    /// <summary>One with every slot empty.</summary>
    /// <param name="presets">The user's presets.</param>
    internal RoomEffect(DspPresets presets)
    {
        Presets = presets;
        _walk = new RoomWalk(presets);
        _room = New(RoomFade);
        _measured = New(RoomFade);
        _water = New(WaterFade);
    }

    /// <summary>The presets its numbers name.</summary>
    internal DspPresets Presets { get; }

    /// <summary>`dsp_room`: what the soundscape asks for.</summary>
    public int Asked { get; set; }

    /// <summary>`dsp_automatic`: the preset of the measured room, 0 before one is.</summary>
    public int Automatic
    {
        get => _walk.Preset;
        internal set => _walk.Preset = value;
    }

    /// <summary>The level the room is measured in, or null for none, when none is.</summary>
    public RoomTrace? Level { get; set; }

    /// <summary>`host_time`, which paces the walk alone.</summary>
    public double HostTime { get; set; }

    private readonly RoomWalk _walk;

    /// <summary>Whether the listener's ears are under water (`AudioState_t::m_bIsUnderwater`).</summary>
    public bool Underwater { get; set; }

    /// <summary>`dsp_off`.</summary>
    public bool Off { get; set; }

    /// <summary>`dsp_slow_cpu`: no room, but the water still.</summary>
    public bool SlowCpu { get; set; }

    /// <summary>`dsp_volume`.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>Loads the presets, or answers null, which leaves every room dry, and says so.</summary>
    /// <param name="read">Opens a content path, or answers null when absent.</param>
    /// <param name="log">Where a missing or broken script is reported.</param>
    /// <returns>The effect, or null.</returns>
    public static RoomEffect? Load(Func<string, byte[]?> read, Microsoft.Extensions.Logging.ILogger log) =>
        DspPresets.Load(read, log) is { } presets ? new RoomEffect(presets) : null;

    /// <summary>What the room's buffer goes through: the measured room's while `dsp_room` is 1.</summary>
    private DspSlot Current => (Asked == AutomaticRoom && !SlowCpu ? _measured : _room).Slot;

    /// <summary>Whether no sound has a share: off, or no room playing or leaving (<c>G:0x180038860</c>).</summary>
    internal bool Dry => Off || Current.Empty;

    /// <summary>The limits a sound that starts now keeps for good.</summary>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <returns>The limits, less for a quiet one.</returns>
    internal RoomLimits Limits(int soundLevel)
    {
        float drop = SoundGain.ChannelLevel(soundLevel) <= _mix.Quiet ? _mix.Drop : 1f;

        return new RoomLimits(_mix.Near * drop, _mix.Far * drop);
    }

    /// <summary>
    /// A frame's part of the walk that measures the room, before any channel is spatialised (<c>I:0x1800229e0</c>). A room asked for by
    /// number stops it, and it starts over when one is not.
    /// </summary>
    /// <param name="listener">Where the ears are.</param>
    internal void Walk((float X, float Y, float Z) listener)
    {
        if (Level is not { } level || SlowCpu || Asked != AutomaticRoom)
        {
            _walk.Restart();
            return;
        }

        Vector3 ears = new(listener.X, listener.Y, listener.Z);

        if (_cleared)
        {
            _walk.Settle(ears, HostTime, level);
        }
        else
        {
            _walk.Step(ears, HostTime, level);
        }
    }

    /// <summary>
    /// After a jump, before anything starts at its landing: the room there, found at once and playing with no fade, so what starts keeps
    /// its limits. Nothing otherwise.
    /// </summary>
    /// <param name="listener">Where the ears are.</param>
    internal void Land((float X, float Y, float Z) listener)
    {
        if (_cleared)
        {
            Walk(listener);
            Poll();
        }
    }

    /// <summary>`CheckNewDspPresets`, as each paint begins: each slot is changed whose number is not the one last applied.</summary>
    /// <remarks>A slot still fading waits; a number that names no preset is applied once and changes nothing.</remarks>
    internal void Poll()
    {
        int room = SlowCpu ? 0 : Asked;
        int measured = SlowCpu ? 0 : Automatic;

        if (_cleared)
        {
            _cleared = false;
            (_room, _measured, _water) = (New(RoomFade, room), New(RoomFade, measured), New(WaterFade, WaterPreset));

            // The ConVars hold what the room before the clear set; a room found as it ends is a change, which sets its own.
            if (measured > 0 && measured < Presets.Count)
            {
                TakeMix(measured);
            }

            return;
        }

        Change(_room, room, sets: true);
        Change(_measured, measured, sets: true);
        Change(_water, WaterPreset, sets: false);
    }

    /// <summary>The room's buffer through its preset, in place.</summary>
    /// <param name="buffer">Left and right in turn.</param>
    internal void Process(Span<int> buffer)
    {
        if (!Off)
        {
            Current.Process(buffer);
        }
    }

    /// <summary>The whole mix through the water, where the ears are in it.</summary>
    /// <param name="paint">Left and right in turn.</param>
    internal void ProcessWater(Span<int> paint)
    {
        if (!Off && Underwater)
        {
            _water.Slot.Process(paint);
        }
    }

    /// <summary>
    /// `S_StopAllSounds`' part: every line silent, and no measured room until one is again (<c>I:0x18003fde0</c>). The rooms met are kept,
    /// from one level to the next, as the engine keeps them.
    /// </summary>
    internal void Clear()
    {
        Automatic = 0;
        _cleared = true;
    }

    private void Change(Asker asker, int number, bool sets)
    {
        if (asker.Slot.Fading || number == asker.Applied)
        {
            return;
        }

        asker.Applied = number;

        if (asker.Slot.SetPreset(number) && sets)
        {
            TakeMix(number);
        }
    }

    private void TakeMix(int number)
    {
        DspPreset preset = Presets[number];
        _mix = (preset.MixMin, preset.MixMax, preset.DecibelsMin, preset.MixDrop);
    }

    private Asker New(float fade, int number = 0)
    {
        DspSlot slot = new(Presets, fade, _random);
        slot.Start(number);

        return new Asker(slot) { Applied = number };
    }
}

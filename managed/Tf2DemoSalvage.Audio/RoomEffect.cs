using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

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

/// <summary>The watcher's own settings of the room effect.</summary>
/// <param name="Off">`dsp_off`.</param>
/// <param name="SlowCpu">`dsp_slow_cpu`.</param>
/// <param name="EnhanceStereo">`dsp_enhance_stereo`.</param>
/// <param name="Volume">`dsp_volume`.</param>
/// <param name="Room">`dsp_room`.</param>
/// <param name="Water">`dsp_water`.</param>
/// <param name="Spatial">`dsp_spatial`.</param>
/// <param name="Player">`dsp_player`.</param>
public sealed record RoomSettings(
    bool Off,
    bool SlowCpu,
    bool EnhanceStereo,
    float Volume,
    int Room = 0,
    int Water = RoomEffect.WaterPreset,
    int Spatial = RoomEffect.SpatialPreset,
    int Player = 0);

/// <summary>What the soundscapes started so far have set (`c_soundscape.cpp:628-719`, B1020).</summary>
/// <param name="Room">`dsp_room`, or null where none has a `dsp`.</param>
/// <param name="Player">`dsp_player`, likewise.</param>
/// <param name="Volume">`dsp_volume`, which each puts back to 1 but for its own.</param>
/// <param name="Started">How many have started, so that each start is known.</param>
public readonly record struct SoundscapeRoom(int? Room, int? Player, float Volume, int Started);

/// <summary>
/// TF2's room effect (B1020): which preset the room, the automatic room and the water play, and what of each sound goes through them.
/// </summary>
/// <remarks>
/// The rules with their addresses are in <c>RoomEffectConformanceTests</c>. One for every output, as <see cref="SoundMixer"/> is.
///
/// *Not built* (RISKS B1052): `dsp_facingaway`, off by default, and `dsp_speaker`, whose preset 50 is empty. The wet share is not halved for a
/// device of 4 or more speakers (D304).
/// </remarks>
public sealed class RoomEffect
{
    /// <summary>`dsp_dist_max`: from here on a sound has its most of the room.</summary>
    internal const int FarAway = 1440;

    /// <summary>`dsp_room 1`: the room as it is measured, not a preset by number.</summary>
    public const int AutomaticRoom = 1;

    /// <summary>`dsp_water`'s default.</summary>
    internal const int WaterPreset = 14;

    /// <summary>`dsp_spatial`'s: a delay of 100 ms an ear, until the walls turn it.</summary>
    internal const int SpatialPreset = 40;

    private const float SpatialFade = 0.3f;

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
    private Asker _spatial;
    private Asker _player;

    /// <summary>Whether the slots are to be made anew at the next paint, silent and without a fade.</summary>
    private bool _cleared = true;

    /// <summary>`dsp_mix_min`, `dsp_mix_max`, `dsp_db_min` and `dsp_db_mixdrop`, which every change of the room's preset sets.</summary>
    private (float Near, float Far, float Quiet, float Drop) _mix = (0.2f, 0.8f, 80f, 0.5f);

    /// <summary><see cref="_mix"/> as it was where the soundscape began, for the loops a landing starts again; null once it has painted.</summary>
    private (float Near, float Far, float Quiet, float Drop)? _began;

    /// <summary>
    /// Whether the listener is one whose soundscape the recording has, and where he was before it began: the loops a landing starts again
    /// take their share of that room, as they did when they began (B1051).
    /// </summary>
    public (bool Known, (float X, float Y, float Z)? From) Began { get; set; }

    /// <summary>Whether this frame is a skip's landing, ahead or back. One ahead clears nothing, so only this tells it.</summary>
    public bool Landing { get; set; }

    /// <summary>One with every slot empty.</summary>
    /// <param name="presets">The user's presets.</param>
    internal RoomEffect(DspPresets presets)
    {
        Presets = presets;
        _walk = new RoomWalk(presets);
        _room = New(RoomFade);
        _measured = New(RoomFade);
        _water = New(WaterFade);
        _spatial = New(SpatialFade, ears: 2);
        _player = New(WaterFade);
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
    public RoomTrace? Level
    {
        get => _level;
        set
        {
            // Set as a level loads, outside any frame's sounds, while the paint's thread can be in here.
            lock (AudioOutput.Mutex)
            {
                _level = value;

                // A change of level stops every sound (`S_StopAllSounds`), and the first room there is a landing's.
                Clear();
            }
        }
    }

    private RoomTrace? _level;

    /// <summary>`host_time`, which paces the walk alone.</summary>
    public double HostTime { get; set; }

    /// <summary>What is to the listener's right, which the walls beside him are looked for by.</summary>
    public (float X, float Y, float Z) Right { get; set; }

    private readonly RoomWalk _walk;

    private readonly RoomSides _sides = new();

    /// <summary>Whether the listener's ears are under water (`AudioState_t::m_bIsUnderwater`).</summary>
    public bool Underwater { get; set; }

    /// <summary>`dsp_off`.</summary>
    public bool Off { get; set; }

    /// <summary>`dsp_slow_cpu`: no room, but the water still.</summary>
    public bool SlowCpu { get; set; }

    /// <summary>`dsp_volume`.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>`dsp_mix_max`: the most of a far sound that goes through the room, as the last change of room or the recording set it.</summary>
    public float MixMax => _mix.Far;

    /// <summary>`dsp_enhance_stereo`: each ear hears the room later the farther the wall on its side is.</summary>
    public bool EnhanceStereo { get; set; }

    /// <summary>`dsp_player`: what everything but music goes through last, wherever the listener is.</summary>
    public int Player { get; set; }

    /// <summary>`dsp_water` and `dsp_spatial`.</summary>
    private (int Water, int Spatial) _presetsAsked = (WaterPreset, SpatialPreset);

    private RoomSettings _watcher = new(Off: false, SlowCpu: false, EnhanceStereo: false, Volume: 1f);

    private RecordedRoomConVars _recorded;

    private int _soundscapes;

    /// <summary>
    /// The ConVars as they were last written: by the watcher's config and console, by a point-of-view recording as it begins, and
    /// by each soundscape that starts. Whichever changed last holds.
    /// </summary>
    /// <param name="watcher">The watcher's.</param>
    /// <param name="recorded">The recording's, so far.</param>
    /// <param name="soundscape">The soundscapes'.</param>
    public void Obey(RoomSettings watcher, RecordedRoomConVars recorded, SoundscapeRoom soundscape)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        Off = watcher.Off;
        EnhanceStereo = watcher.EnhanceStereo;
        SlowCpu = Last(watcher.SlowCpu, _watcher.SlowCpu, recorded.SlowCpu, _recorded.SlowCpu, SlowCpu);
        Volume = Last(watcher.Volume, _watcher.Volume, recorded.Volume, _recorded.Volume, Volume);

        _presetsAsked = (
            Last(watcher.Water, _watcher.Water, recorded.Water, _recorded.Water, _presetsAsked.Water),
            Last(watcher.Spatial, _watcher.Spatial, recorded.Spatial, _recorded.Spatial, _presetsAsked.Spatial));
        Asked = Last(watcher.Room, _watcher.Room, null, null, Asked);
        Player = Last(watcher.Player, _watcher.Player, recorded.Player, _recorded.Player, Player);

        RecordedRoomConVars was = _recorded;

        if (soundscape.Started != _soundscapes)
        {
            Volume = soundscape.Volume;
            Asked = soundscape.Room ?? Asked;
            Player = soundscape.Player ?? Player;
        }

        (_watcher, _recorded, _soundscapes) = (watcher, recorded, soundscape.Started);

        // Each ConVar that is set changes its own limit, and the room's others stand.
        if (recorded != was)
        {
            (float near, float far, float quiet, float drop) = MixUnmeasured();
            _mix = (
                Nullable.Equals(recorded.MixMin, was.MixMin) ? _mix.Near : near,
                Nullable.Equals(recorded.MixMax, was.MixMax) ? _mix.Far : far,
                Nullable.Equals(recorded.DecibelsMin, was.DecibelsMin) ? _mix.Quiet : quiet,
                Nullable.Equals(recorded.MixDrop, was.MixDrop) ? _mix.Drop : drop);
        }
    }

    /// <summary>
    /// The limits where no room has been measured: the recording's, and what it does not say from `dsp_room`'s own preset, or where that is none the
    /// ConVars' defaults. So a recording's go with it, where TF2 keeps the last demo's until a room is found (docs/ABOVE-VALVE.md).
    /// </summary>
    private (float Near, float Far, float Quiet, float Drop) MixUnmeasured()
    {
        (float near, float far, float quiet, float drop) = Asked > 0 && Asked < Presets.Count ? MixOf(Asked) : (0.2f, 0.8f, 80f, 0.5f);

        return (_recorded.MixMin ?? near, _recorded.MixMax ?? far, _recorded.DecibelsMin ?? quiet, _recorded.MixDrop ?? drop);
    }

    /// <summary>The value written last. A recording that says nothing is another recording, and the watcher's own holds again.</summary>
    private static T Last<T>(T watcher, T watcherWas, T? recorded, T? recordedWas, T now)
        where T : struct, IEquatable<T>
    {
        if (!watcher.Equals(watcherWas))
        {
            return watcher;
        }

        return Nullable.Equals(recorded, recordedWas) ? now : recorded ?? watcher;
    }

    /// <summary>Loads the presets, or answers null, which leaves every room dry, and says so.</summary>
    /// <param name="read">Opens a content path, or answers null when absent.</param>
    /// <param name="log">Where a missing or broken script is reported.</param>
    /// <returns>The effect, or null.</returns>
    public static RoomEffect? Load(Func<string, byte[]?> read, Microsoft.Extensions.Logging.ILogger log) =>
        DspPresets.Load(read, log) is { } presets ? new RoomEffect(presets) : null;

    /// <summary>What the room's buffer goes through: the measured room's while `dsp_room` is 1.</summary>
    private DspSlot Current => (Asked == AutomaticRoom && !SlowCpu ? _measured : _room).Slot;

    /// <summary>Whether no sound has a share: off, or no room playing or leaving (<c>I:0x180039100</c>).</summary>
    internal bool Dry => Off || Current.Empty;

    /// <summary>The limits a sound that starts now keeps for good.</summary>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <param name="soundscape">Whether it is a soundscape's loop.</param>
    /// <returns>The limits, less for a quiet one.</returns>
    internal RoomLimits Limits(int soundLevel, bool soundscape = false)
    {
        (float Near, float Far, float Quiet, float Drop) mix = soundscape ? _began ?? _mix : _mix;
        float drop = SoundGain.ChannelLevel(soundLevel) <= mix.Quiet ? mix.Drop : 1f;

        return new RoomLimits(mix.Near * drop, mix.Far * drop);
    }

    /// <summary>
    /// A frame's part of the walk that measures the room, before any channel is spatialised (<c>I:0x1800229e0</c>). A room asked for by
    /// number stops it, and it starts over when one is not.
    /// </summary>
    /// <param name="listener">Where the ears are.</param>
    internal void Walk((float X, float Y, float Z) listener)
    {
        // A landing's soundscape has started by now: this is the frame's own thread, after its starts, where the paint's can come before them.
        _began = null;
        Look(listener);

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

    /// <summary>The walls beside him, before the room (<c>I:0x18003141f</c>), whatever `dsp_enhance_stereo` says.</summary>
    private void Look((float X, float Y, float Z) listener)
    {
        if (Level is not { } level || _presetsAsked.Spatial == 0)
        {
            return;
        }

        (Vector3 ears, Vector3 right) = (new(listener.X, listener.Y, listener.Z), new(Right.X, Right.Y, Right.Z));

        if (_cleared)
        {
            // For the slot the next poll makes.
            _landing = slot => _sides.Settle(ears, right, level, slot.Turn);
        }
        else
        {
            _sides.Step(ears, right, HostTime, level, _spatial.Slot.Turn);
        }
    }

    /// <summary>What turns the two delays of the slot made after a jump.</summary>
    private Action<DspSlot>? _landing;

    /// <summary>
    /// After a jump, before anything starts at its landing: the room there, found at once and playing with no fade, so what starts keeps
    /// its limits. Nothing otherwise.
    /// </summary>
    /// <param name="listener">Where the ears are.</param>
    internal void Land((float X, float Y, float Z) listener)
    {
        if (!(_cleared || Landing) || Level is not { } level)
        {
            return;
        }

        (float Near, float Far, float Quiet, float Drop)? began = null;

        if (Began.Known && !SlowCpu)
        {
            began = MixBegan(level);
        }

        // Before the landing's own room is found, which is then the one measured last.
        int setIn = Set is { } set && Asked == AutomaticRoom && !SlowCpu ? RoomAt(set.From, level) : 0;

        if (_cleared)
        {
            Walk(listener);
            Poll();
            Keep(setIn, Automatic);
        }
        else
        {
            // Nothing was cleared: the slot fades to the landing's room, and the ears' two slide to its walls, as they would on foot.
            Vector3 ears = new(listener.X, listener.Y, listener.Z);

            if (_presetsAsked.Spatial != 0)
            {
                _sides.Settle(ears, new Vector3(Right.X, Right.Y, Right.Z), level, _spatial.Slot.Turn);
            }

            if (Asked == AutomaticRoom && !SlowCpu)
            {
                _walk.Settle(ears, HostTime, level);
            }

            // Its limits now, for what starts this frame: the change itself, which sets them, is the paint's, after the starts.
            // The room it already has is no change, and what a recording set over its limits stands, as in playing there.
            (int landing, Asker asker) = Asked == AutomaticRoom ? (Automatic, _measured) : (Asked, _room);

            if (!SlowCpu && landing != asker.Applied && landing > 0 && landing < Presets.Count)
            {
                _mix = MixOf(landing);
                Keep(setIn, landing);
            }
        }

        _began = began;
        Landing = false;
    }

    /// <summary>The limits current where the soundscape began: its room's, or where none is found those of `dsp_room`'s own preset and the recording.</summary>
    private (float Near, float Far, float Quiet, float Drop) MixBegan(RoomTrace level)
    {
        int there = Began.From is { } from ? RoomAt(from, level) : 0;

        return there > 0 && there < Presets.Count ? MixOf(there) : MixUnmeasured();
    }

    /// <summary>The preset of the room at another place, which does not become the one measured; 0 where none is found.</summary>
    private int RoomAt((float X, float Y, float Z) from, RoomTrace level)
    {
        int here = Automatic;
        Automatic = 0;
        _walk.Settle(new Vector3(from.X, from.Y, from.Z), HostTime, level);
        int there = Automatic;
        Automatic = here;

        return there;
    }

    /// <summary>What a recording set of the limits after its opening, and where: in that room it stands over the room's own (`DemoHost.RoomSet`).</summary>
    public (RecordedRoomConVars Values, (float X, float Y, float Z) From)? Set { get; set; }

    /// <summary>A landing's limits: its room's, but for what the recording set in that same room, as playing there leaves them (D270).</summary>
    /// <param name="setIn">The room it was set in, or 0.</param>
    /// <param name="landing">The room landed in.</param>
    private void Keep(int setIn, int landing)
    {
        if (setIn > 0 && setIn == landing && Set is { } set)
        {
            _mix = (set.Values.MixMin ?? _mix.Near, set.Values.MixMax ?? _mix.Far, set.Values.DecibelsMin ?? _mix.Quiet, set.Values.MixDrop ?? _mix.Drop);
        }
    }

    /// <summary>`CheckNewDspPresets`, as each paint begins: each slot is changed whose number is not the one last applied.</summary>
    /// <remarks>A slot still fading waits; a number that names no preset is applied once and changes nothing.</remarks>
    internal void Poll()
    {
        // A preset that ends by itself sets its ConVar back to the one before (I:0x18003fa40), for these two alone.
        Asked = !SlowCpu && Over(_room, Asked) ? _room.Slot.Before : Asked;
        Player = Over(_player, Player) ? _player.Slot.Before : Player;

        int room = SlowCpu ? 0 : Asked;
        int measured = SlowCpu ? 0 : Automatic;
        int spatial = SlowCpu ? 0 : _presetsAsked.Spatial;

        if (_cleared)
        {
            _cleared = false;

            // The engine's is vstdlib's own, which the whole process draws from: no two runs of TF2 move a line alike. Begun again here, so that a seek,
            // and a second take of a movie, has the sound the first had (D270).
            _random.SetSeed(0);
            (_room, _measured, _water) = (New(RoomFade, room), New(RoomFade, measured), New(WaterFade, _presetsAsked.Water));
            _spatial = New(SpatialFade, spatial, ears: 2);
            _player = New(WaterFade, Player);
            _landing?.Invoke(_spatial.Slot);
            _landing = null;

            // A room found as the clear ends is a change, which sets its own. Without one it is as the demo's opening leaves it, which a seek back
            // plays again.
            _mix = measured > 0 && measured < Presets.Count ? MixOf(measured) : MixUnmeasured();

            return;
        }

        Change(_room, room, sets: true);
        Change(_measured, measured, sets: true);
        Change(_water, _presetsAsked.Water, sets: false);
        Change(_spatial, spatial, sets: false);
        Change(_player, Player, sets: false);
    }

    private static bool Over(Asker asker, int number) => number == asker.Applied && !asker.Slot.Fading && asker.Slot.Ended;

    /// <summary>The room's buffer through its preset, in place.</summary>
    /// <param name="buffer">Left and right in turn.</param>
    internal void Process(Span<int> buffer)
    {
        if (Off)
        {
            return;
        }

        Current.Process(buffer);

        if (EnhanceStereo && !Current.Empty)
        {
            _spatial.Slot.Process(buffer);
        }
    }

    /// <summary>The whole mix through the water, where the ears are in it, and through the player's own.</summary>
    /// <param name="paint">Left and right in turn.</param>
    internal void ProcessAll(Span<int> paint)
    {
        if (Off)
        {
            return;
        }

        if (Underwater)
        {
            _water.Slot.Process(paint);
        }

        _player.Slot.Process(paint);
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
            _mix = MixOf(number);
        }
    }

    private (float Near, float Far, float Quiet, float Drop) MixOf(int number)
    {
        DspPreset preset = Presets[number];

        return (preset.MixMin, preset.MixMax, preset.DecibelsMin, preset.MixDrop);
    }

    private Asker New(float fade, int number = 0, int ears = 1)
    {
        DspSlot slot = new(Presets, fade, _random, ears);
        slot.Start(number);

        return new Asker(slot) { Applied = number };
    }
}

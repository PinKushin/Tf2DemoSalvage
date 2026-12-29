using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CSoundEnvelope` (`soundenvelope.cpp:31-141`): a ramp to a target at a rate.</summary>
public record struct SoundEnvelope
{
    private float _target;
    private float _rate;

    /// <summary>`SetValue`: there, and staying.</summary>
    /// <param name="value">The value.</param>
    public SoundEnvelope(float value) => (Value, _target, _rate) = (value, value, 0f);

    /// <summary>`Value()`.</summary>
    public float Value { get; private set; }

    /// <summary>`SetTarget`: there in <paramref name="seconds"/>, at a tenth a second at least; at once for none.</summary>
    /// <param name="target">The value to reach.</param>
    /// <param name="seconds">How long it takes.</param>
    public void SetTarget(float target, float seconds)
    {
        float delta = target - Value;
        _target = target;

        if (delta is not 0f && seconds > 0f)
        {
            _rate = MathF.Max(0.1f, MathF.Abs(delta / seconds));
            return;
        }

        Value = target;
        _rate = 0f;
    }

    /// <summary>`Update`.</summary>
    /// <param name="seconds">The time passed.</param>
    public void Update(float seconds) => Value = MinigunBarrel.Approach(_target, Value, _rate * seconds);
}

/// <summary>One `CSoundPatch` a weapon plays: a sound on the weapon with a volume and a pitch that ramp.</summary>
/// <param name="id">What tells it from every other patch of its client.</param>
/// <param name="weapon">The weapon's entity index, `entindex()`.</param>
/// <param name="slot">The `GetShootSound` slot it was named by, or null for a script named outright.</param>
/// <param name="script">The script, or null for a slot's.</param>
/// <param name="tick">The playback tick of the frame that started it.</param>
/// <param name="volume">`Play`'s volume.</param>
/// <param name="pitch">`Play`'s pitch.</param>
public sealed class SoundPatch(int id, int weapon, string? slot, string? script, int tick, float volume, float pitch = 100f)
{
    private SoundEnvelope _volume = new(volume);
    private SoundEnvelope _pitch = new(pitch);

    /// <summary>What tells it from every other patch of its client.</summary>
    public int Id => id;

    /// <summary>The weapon's entity index.</summary>
    public int Weapon => weapon;

    /// <summary>The slot it was named by, or null.</summary>
    public string? Slot => slot;

    /// <summary>The script it was named by, or null.</summary>
    public string? Script => script;

    /// <summary>The playback tick it started on.</summary>
    public int Tick => tick;

    /// <summary>
    /// `Play`'s volume, which with <see cref="StartPitch"/> is what it starts at: what its maker changes in the same frame is sent by the next
    /// one's `SystemUpdate` (`StartSound`, `:569-593`; `:500-556`).
    /// </summary>
    public float StartVolume => volume;

    /// <summary>`Play`'s pitch.</summary>
    public int StartPitch => (int)pitch;

    /// <summary>Its volume, 0 to 1, which multiplies its script's (`GetVolumeForEngine`, `:469-472`).</summary>
    public float Volume => _volume.Value;

    /// <summary>`ep.m_nPitch = (int)m_pitch.Value()` (`:549`).</summary>
    public int Pitch => (int)_pitch.Value;

    /// <summary>`ChangeVolume` (`:415-421`), which nothing takes above 1.</summary>
    internal void ChangeVolume(float target, float seconds) => _volume.SetTarget(MathF.Min(target, 1f), seconds);

    /// <summary>`ChangePitch` (`:402-406`).</summary>
    internal void ChangePitch(float target, float seconds) => _pitch.SetTarget(target, seconds);

    internal void Update(float seconds)
    {
        _pitch.Update(seconds);
        _volume.Update(seconds);
    }
}

/// <summary>One thing a frame did to a weapon's sounds, in order.</summary>
/// <param name="Weapon">The weapon's entity index.</param>
/// <param name="Phase">Where in the frame.</param>
/// <param name="Patch">The patch started or destroyed; null for a plain `EmitSound`.</param>
/// <param name="Stops">Whether it is `SoundDestroy`.</param>
/// <param name="Slot">For a plain `EmitSound`, its `GetShootSound` slot.</param>
public readonly record struct WeaponSoundAct(int Weapon, ClientSoundPhase Phase, SoundPatch? Patch, bool Stops = false, string? Slot = null);

/// <summary>
/// `CSoundEnvelopeController` (`soundenvelope.cpp`) for the weapons' own sounds (B1023): the patches playing, whose ramps are state that
/// a checkpoint copies, and what this frame started and ended.
/// </summary>
/// <remarks>
/// <code>
/// Play          volume and pitch at once; StartSound                                       (:795-815)
/// SystemUpdate  each frame, on curtime's step, none for a clock gone back: every ramp       (:885-937)
/// SoundDestroy  StopSound at once                                                           (:480-497, :1089-1096)
/// </code>
/// A ramp's `SND_CHANGE_VOL` and `SND_CHANGE_PITCH` are not acts: the listener reads the patches as they stand. `CommandAdd`'s queue has
/// no user here.
/// </remarks>
public sealed class SoundPatches
{
    private readonly List<SoundPatch> _playing = [];
    private readonly List<WeaponSoundAct> _acts = [];
    private float? _lastTime;
    private int _made;

    /// <summary>The patches playing.</summary>
    public IReadOnlyList<SoundPatch> Playing => _playing;

    /// <summary>What this frame started, ended and emitted, in order.</summary>
    public IReadOnlyList<WeaponSoundAct> Acts => _acts;

    /// <summary>A new host frame: the last one's acts were its own.</summary>
    internal void ForgetActs() => _acts.Clear();

    /// <summary>`SystemUpdate`, from `UpdateAllSystems` before the frame renders (`cdll_client_int.cpp:1308`).</summary>
    /// <param name="curtime">`g_pEffects->Time()`.</param>
    internal void Update(float curtime)
    {
        float seconds = MathF.Max(0f, curtime - (_lastTime ?? curtime));
        _lastTime = curtime;

        foreach (SoundPatch patch in _playing)
        {
            patch.Update(seconds);
        }
    }

    /// <summary>`SoundCreate` then `Play( patch, volume, pitch )`.</summary>
    internal SoundPatch Play(int weapon, string? slot, int tick, ClientSoundPhase phase, float volume = 1f, string? script = null, float pitch = 100f)
    {
        SoundPatch patch = new(_made++, weapon, slot, script, tick, volume, pitch);
        _playing.Add(patch);
        _acts.Add(new WeaponSoundAct(weapon, phase, patch));

        return patch;
    }

    /// <summary>`SoundDestroy( patch ); patch = NULL`, if there is one.</summary>
    internal void Destroy(ref SoundPatch? patch, ClientSoundPhase phase)
    {
        if (patch is { } held)
        {
            _playing.Remove(held);
            _acts.Add(new WeaponSoundAct(held.Weapon, phase, held, Stops: true));
            patch = null;
        }
    }

    /// <summary>`EmitSound( filter, entindex(), GetShootSound( slot ) )`.</summary>
    internal void Emit(int weapon, string slot, ClientSoundPhase phase) =>
        _acts.Add(new WeaponSoundAct(weapon, phase, Patch: null, Slot: slot));
}

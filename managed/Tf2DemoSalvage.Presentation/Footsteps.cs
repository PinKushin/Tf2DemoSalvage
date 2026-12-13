using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a footstep needs of a surface: `surfacegameprops_t.material` and its two step sounds.</summary>
/// <param name="Material">The `gamematerial` character, such as <c>'C'</c>.</param>
/// <param name="Left">`stepleft`.</param>
/// <param name="Right">`stepright`.</param>
public readonly record struct StepSurface(int Material, string? Left, string? Right);

/// <summary>
/// TF2's footsteps: animation event 7001 → `UpdateStepSound` → `PlayStepSound` — sound no demo carries (B172).
/// </summary>
/// <remarks>
/// **`C_TFPlayer::FireEvent`** (`c_tf_player.cpp:9066`) zeroes `m_flStepSoundTime` and calls `UpdateStepSound`
/// with the ground surface, the abs origin and the estimated velocity, so every 7001 the walk crosses is a step and
/// the step timer never gates one. `C_TFPlayer::UpdateStepSound` (`:9206`) first refuses a taunting player and one in
/// a Halloween kart.
/// </remarks>
public sealed class Footsteps
{
    /// <summary>`CHAN_BODY`, the channel `PlayStepSound` plays on.</summary>
    private const int BodyChannel = 4;

    private const int OnGround = 1 << 0;
    private const int Ducking = 1 << 1;

    private const int Taunting = 7;
    private const int HalloweenKart = 82;

    /// <summary>`WL_Feet` and `WL_Waist`.</summary>
    private const int FeetInWater = 1;
    private const int WaistInWater = 2;

    private const int Dirt = 'D';
    private const int Vent = 'V';

    /// <summary>`m_Local.m_nStepside`, per player: 0 plays `stepright`, 1 `stepleft`.</summary>
    private readonly Dictionary<int, int> _side = [];

    /// <summary>`m_StepSoundCache[ 2 ]`, per player: the step name and the parameters drawn for it, by foot.</summary>
    private readonly Dictionary<(int Entity, int Side), (string Name, SceneSound Parameters)> _cache = [];

    /// <summary>`UpdateStepSound`'s `static int iSkipStep` — one counter shared by every player, as in the engine.</summary>
    private int _skipStep;

    /// <summary>
    /// Every foot's side, step cache and the shared skip counter, copied (D270; review 7, GLM R1): they carry every step
    /// since the level loaded, and the steps are animation events walked whether drawn or not, so a camera-free checkpoint
    /// keeps them exactly.
    /// </summary>
    /// <returns>The copy, which <see cref="Restore"/> puts back.</returns>
    public SavedFootsteps Save() => new(new Dictionary<int, int>(_side), new Dictionary<(int, int), (string, SceneSound)>(_cache), _skipStep);

    /// <summary>
    /// Forgets each player's foot and step cache and keeps the skip counter, as a new demo does (review round 18): the side is
    /// `m_Local.m_nStepside` (`C_PlayerLocalData`, c_playerlocaldata.h:56) and the cache `C_BasePlayer::m_StepSoundCache`
    /// (c_baseplayer.h:634), both gone with the entities, and `iSkipStep` is `UpdateStepSound`'s function static
    /// (baseplayer_shared.cpp:589), which lives for the process.
    /// </summary>
    public void ForgetPlayers()
    {
        _side.Clear();
        _cache.Clear();
    }

    /// <summary>The feet as <see cref="Save"/> copied them; null forgets every foot, as a level's start.</summary>
    /// <param name="saved">The copy, or null.</param>
    public void Restore(SavedFootsteps? saved)
    {
        ForgetPlayers();
        _skipStep = saved?.SkipStep ?? 0;

        if (saved is null)
        {
            return;
        }

        foreach (KeyValuePair<int, int> pair in saved.Sides)
        {
            _side[pair.Key] = pair.Value;
        }

        foreach (KeyValuePair<(int, int), (string, SceneSound)> pair in saved.Cache)
        {
            _cache[pair.Key] = pair.Value;
        }
    }

    /// <summary>One animation event 7001 on a player: the footstep it makes, or null where the engine makes none.</summary>
    /// <param name="tick">When.</param>
    /// <param name="player">The player, with `m_fFlags`, `m_nWaterLevel`, `m_flMaxspeed` and speed.</param>
    /// <param name="ground">`GetGroundSurface()`: what a hull trace 64 units down found, or null for nothing.</param>
    /// <param name="named">A surface by name, for `wade` and `water`.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="layout">The demo's `m_fFlags` list (`DemoTimeline.FlagLayout`) — required, so a caller cannot fall back to the current list (B501).</param>
    /// <returns>The step, or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public SceneSound? Step(
        int tick,
        ScenePlayer player,
        StepSurface? ground,
        Func<string, StepSurface?> named,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        PlayerFlagLayout layout)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(scripts);

        int flags = player.Flags ?? 0;

        // `GetFlags() & (FL_FROZEN|FL_ATCONTROLS)` (baseplayer_shared.cpp:530), in the list the demo was written with.
        if (player.Conditions.Has(Taunting) || player.Conditions.Has(HalloweenKart) || (flags & (layout.Frozen | layout.AtControls)) != 0)
        {
            return null;
        }

        // `GetStepSoundVelocities`. ponytail: the humiliated loser's zero walk speed is not carried; add it with
        // `IsLoser` when a round-end demo needs it. Speed stands for both `speed` and `groundspeed`: on the ground they
        // differ only by the vertical part, which is what makes one zero.
        float maximum = player.MaxSpeed ?? 0f;
        bool ducked = (flags & Ducking) != 0;
        float walk = maximum * (ducked ? 0.25f : 0.3f);
        float run = maximum * (ducked ? 0.3f : 0.8f);
        float speed = player.Speed;

        if (speed < walk || (flags & OnGround) == 0 || speed <= 0.0001f)
        {
            return null;
        }

        bool walking = speed < run;
        float volume;
        StepSurface? surface;

        switch (player.WaterLevel ?? 0)
        {
            case WaistInWater:
                // Every fourth step is skipped, starting with the first: 0 skips, then 1, 2, 3 play and 3 resets.
                if (_skipStep == 0)
                {
                    _skipStep++;
                    return null;
                }

                if (_skipStep++ == 3)
                {
                    _skipStep = 0;
                }

                surface = named("wade");
                volume = 0.65f;
                break;

            case FeetInWater:
                surface = named("water");
                volume = walking ? 0.2f : 0.5f;
                break;

            default:
                surface = ground;
                volume = surface?.Material switch
                {
                    Dirt => walking ? 0.25f : 0.55f,
                    Vent => walking ? 0.4f : 0.7f,
                    _ => walking ? 0.2f : 0.5f,
                };
                break;
        }

        if (surface is not { } found)
        {
            return null;
        }

        if (ducked)
        {
            volume *= 0.65f;
        }

        return Play(tick, player.EntityIndex, (player.X, player.Y, player.Z), found, volume, scripts);
    }

    /// <summary>
    /// A predicted landing (B172): `PlayerRoughLandingEffects` calls `PlayStepSound( origin, m_pSurfaceData, fvol, true )`
    /// (`gamemovement.cpp:3995`), on the same `m_nStepside` a footstep turns.
    /// </summary>
    /// <param name="tick">When.</param>
    /// <param name="entityIndex">The player.</param>
    /// <param name="origin">Where the move left him.</param>
    /// <param name="surface">`m_pSurfaceData`, or null for none, which plays nothing.</param>
    /// <param name="volume">`fvol`, as `CheckFalling` chose it.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <returns>The landing, or null.</returns>
    public SceneSound? Land(
        int tick,
        int entityIndex,
        (float X, float Y, float Z) origin,
        StepSurface? surface,
        float volume,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts) =>
        surface is { } found ? Play(tick, entityIndex, origin, found, volume, scripts) : null;

    /// <summary>`PlayStepSound`: this foot's sound, then the other foot next time.</summary>
    private SceneSound? Play(
        int tick,
        int entityIndex,
        (float X, float Y, float Z) origin,
        StepSurface surface,
        float volume,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        ArgumentNullException.ThrowIfNull(scripts);

        _side.TryGetValue(entityIndex, out int side);

        if ((side != 0 ? surface.Left : surface.Right) is not { } name)
        {
            return null;
        }

        _side[entityIndex] = side ^ 1;

        // `m_StepSoundCache[ nSide ]` (`baseplayer_shared.cpp:693-713`): a name with ONE wave keeps its first
        // `CSoundParameters` for that foot, so its pitch and soundlevel are drawn once, not per step.
        SceneSound drawn;

        if (_cache.TryGetValue((entityIndex, side), out (string Name, SceneSound Parameters) cached) && cached.Name == name)
        {
            drawn = cached.Parameters with { Tick = tick, OriginX = origin.X, OriginY = origin.Y, OriginZ = origin.Z };
        }
        else if (EntitySounds.Emit(tick, entityIndex, name, origin, scripts, emitted: false, ClientSoundPhase.Simulate) is { } fresh)
        {
            drawn = fresh;

            if (scripts.TryGetValue(name, out SoundScriptEntry entry) && entry.Waves.Count == 1)
            {
                _cache[(entityIndex, side)] = (name, fresh);
            }
        }
        else
        {
            return null;
        }

        // `ep.m_flVolume = fvol` outside Mann vs. Machine: the script's own volume is drawn and thrown away.
        return drawn with { Channel = BodyChannel, Volume = volume };
    }
}

/// <summary>Every foot at one tick (<see cref="Footsteps.Save"/>, D270).</summary>
/// <param name="Sides">`m_nStepside` per player.</param>
/// <param name="Cache">`m_StepSoundCache` per player and foot.</param>
/// <param name="SkipStep">`UpdateStepSound`'s shared `iSkipStep`.</param>
public sealed record SavedFootsteps(
    IReadOnlyDictionary<int, int> Sides,
    IReadOnlyDictionary<(int Entity, int Side), (string Name, SceneSound Parameters)> Cache,
    int SkipStep)
{
    /// <summary>The feet as text, in key order, for a test comparing two.</summary>
    /// <returns>The text.</returns>
    public string Fingerprint() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"steps skip {SkipStep} sides {string.Join(' ', Sides.OrderBy(static pair => pair.Key).Select(static pair => $"{pair.Key}={pair.Value}"))} " +
            $"cache {string.Join(' ', Cache.OrderBy(static pair => pair.Key).Select(static pair => $"{pair.Key.Entity}/{pair.Key.Side}={pair.Value.Name}"))}");
}

using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Every crit-boosted player's `Weapon_General.CritPower` loop, started and stopped as frames reach it (B903).</summary>
/// <remarks>
/// <code>
/// UpdateCritBoostEffect, display ended or a refresh:  SoundDestroy( m_pCritBoostSoundLoop )            (:7541-7547)
///                        displayed, a TF weapon held, no loop:
///                            SoundCreate( CLocalPlayerFilter, entindex(), "Weapon_General.CritPower" )
///                            Play( loop, 1.0, 100 )                                                    (:7603-7611)
/// </code>
/// (`tf_player_shared.cpp`). Which loops live at a tick is <see cref="CritBoostEffects.Loops"/>'s; this turns their changes
/// into starts and stops. **A loop is state, not an event**, so after a seek the playthrough's loops play (D270): a seek
/// back reloads, which silences everything (`SoundPresenter.StopForReload`), and every loop alive is started again; a seek
/// ahead stops nothing, so what plays on is kept and only the skipped ticks' changes are made. **Not on the landing frame
/// itself**, whose emitted sounds the sound presenter deals and does not start after a pre-roll (`DealRebuiltLanding`) or
/// drops after a jump, but on the frame after — on every landing alike, though one with neither would have started them. *Interpolated:* one frame late, in a seek that is ours (D221); the wave is drawn from the loop's
/// own start either way. `SoundCreate`'s vision-filter translation (`soundenvelope.cpp:1050-1053`) changes
/// nothing: `CTFGameRules`'s table names no `Weapon_General.CritPower` (`tf_gamerules.cpp:17124-17410`).
/// </remarks>
public sealed class CritPowerSounds
{
    /// <summary>The script `UpdateCritBoostEffect` names.</summary>
    public const string ScriptName = "Weapon_General.CritPower";

    /// <summary>Each player's loop playing, with the tick it was made.</summary>
    private readonly Dictionary<int, (int Made, SceneSound Playing)> _playing = [];

    /// <summary>What <see cref="Step"/> hands back, reused.</summary>
    private readonly List<SceneSound> _changed = [];

    /// <summary>Players whose loop ended this frame; reused.</summary>
    private readonly List<int> _ended = [];

    /// <summary>The last tick a heard frame stepped, which a seek's landing is compared with, or null before one.</summary>
    private int? _heardTo;

    /// <summary>Whether a seek has been taken and its landing not yet heard.</summary>
    private bool _seeking;

    /// <summary>
    /// A rebuild lands on the next frame, whose emitted sounds the sound presenter deals without starting
    /// (`DealRebuiltLanding`): a paused snap, which takes no skip (B903 review 14, Fable), lands as a seek does.
    /// </summary>
    public void Land() => _seeking = true;

    /// <summary>Whether a landing is held for the next heard frame.</summary>
    public bool Landing => _seeking;

    /// <summary>
    /// A frame heard without stepping the loops, which change nothing there: it is still the tick a later seek's landing is
    /// compared with, so a seek back after it reloads (B903 review 18, Sonnet).
    /// </summary>
    /// <param name="tick">The frame's tick.</param>
    public void Hear(int tick) => _heardTo = tick;

    /// <summary>The last tick a heard frame reached, or null before one.</summary>
    public int? HeardTo => _heardTo;

    /// <summary>
    /// Forgets every loop without stopping it: a new recording, whose sounds start from silence. A landing held stays held:
    /// the new recording's opening rebuild lands before its first frame forgets (B903 review 15, Fable).
    /// </summary>
    public void Forget()
    {
        _playing.Clear();
        _heardTo = null;
    }

    /// <summary>One frame: the loops that ended stopped, then the loops that began started.</summary>
    /// <param name="tick">The frame's tick.</param>
    /// <param name="loops">The loops alive at it (<see cref="CritBoostEffects.Loops"/>).</param>
    /// <param name="at">Where a player is drawn.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="silent">Whether this is a seek's replay, which nobody hears and which changes nothing.</param>
    /// <param name="seeked">Whether the frame landed by a seek, which silenced every loop playing.</param>
    /// <returns>The stops and starts, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<SceneSound> Step(
        int tick,
        IReadOnlyList<CritPowerLoop> loops,
        Func<int, (float X, float Y, float Z)> at,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        bool silent,
        bool seeked)
    {
        ArgumentNullException.ThrowIfNull(loops);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(scripts);

        _changed.Clear();
        _seeking |= seeked;

        if (silent)
        {
            return _changed;
        }

        // The landing: a seek back has reloaded and silenced every loop; one ahead left them playing. Nothing goes out.
        if (_seeking)
        {
            if (_heardTo is not { } heard || tick < heard)
            {
                _playing.Clear();
            }

            _seeking = false;
            _heardTo = tick;

            return _changed;
        }

        _heardTo = tick;

        // `SoundDestroy` before `SoundCreate`, as a refresh runs them.
        _ended.Clear();

        foreach ((int entity, (int made, SceneSound _)) in _playing)
        {
            if (!Alive(loops, new CritPowerLoop(entity, made)))
            {
                _ended.Add(entity);
            }
        }

        foreach (int entity in _ended)
        {
            _changed.Add(_playing[entity].Playing with { Tick = tick, IsStop = true });
            _playing.Remove(entity);
        }

        // By index: a list's enumerator through the interface is an allocation per frame.
        for (int index = 0; index < loops.Count; index++)
        {
            CritPowerLoop loop = loops[index];

            if (_playing.ContainsKey(loop.Entity))
            {
                continue;
            }

            // Drawn from the loop's own start, so a seek's landing hears the wave playing through would have.
            if (EntitySounds.PlayedPatch(
                    EntitySounds.Emit(loop.Made, loop.Entity, ScriptName, at(loop.Entity), scripts, emitted: false, ClientSoundPhase.DataChanged),
                    kept: true) is { } started)
            {
                SceneSound now = started with { Tick = tick };
                _playing[loop.Entity] = (loop.Made, now);
                _changed.Add(now);
            }
        }

        return _changed;
    }

    /// <summary>Whether a loop is among those alive, by index without an enumerator.</summary>
    private static bool Alive(IReadOnlyList<CritPowerLoop> loops, CritPowerLoop loop)
    {
        for (int index = 0; index < loops.Count; index++)
        {
            if (loops[index] == loop)
            {
                return true;
            }
        }

        return false;
    }
}

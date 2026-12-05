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
/// ahead stops nothing, so what plays on is kept and only the skipped ticks' changes are made. **Which it was is the sound
/// side's decision, carried here as its reload count** (`SoundPresenter.Reloads`), never worked out a second time from the
/// ticks this class happened to see — the second route kept going stale on frames it did not step (B903 reviews 16-21,
/// merge review). **Not on the landing frame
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

    /// <summary>The sound side's reload count the loops playing were started under (<see cref="SoundPresenter.Reloads"/>).</summary>
    private int _reloadsHeard;

    /// <summary>Whether a seek has been taken and its landing not yet heard.</summary>
    private bool _seeking;

    /// <summary>
    /// A rebuild lands on the next frame, whose emitted sounds the sound presenter deals without starting
    /// (`DealRebuiltLanding`): a paused snap, which takes no skip (B903 review 14, Fable), lands as a seek does.
    /// </summary>
    public void Land() => _seeking = true;

    /// <summary>Whether a landing is held for the next heard frame.</summary>
    public bool Landing => _seeking;

    /// <summary>The sound side's reload count last heard.</summary>
    public int ReloadsHeard => _reloadsHeard;

    /// <summary>
    /// Forgets every loop without stopping it: a new recording, whose sounds start from silence. A landing held stays held:
    /// the new recording's opening rebuild lands before its first frame forgets (B903 review 15, Fable).
    /// </summary>
    public void Forget()
    {
        _playing.Clear();
        _chargesHeardTo = null;
    }

    /// <summary>One frame: the demo charges' crit sounds reached, the loops that ended stopped, then the loops that began started.</summary>
    /// <param name="tick">The frame's tick.</param>
    /// <param name="loops">The loops alive at it (<see cref="CritBoostEffects.Loops"/>).</param>
    /// <param name="at">Where a player is drawn.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="silent">Whether this is a seek's replay, which nobody hears and which changes nothing.</param>
    /// <param name="seeked">Whether the frame landed by a seek, whose emitted sounds are not started.</param>
    /// <param name="reloads">
    /// The sound side's reload count (<see cref="SoundPresenter.Reloads"/>): a change since the last heard frame silenced
    /// every loop playing — carried from where the reload was decided, never worked out again here (B903 merge review).
    /// </param>
    /// <param name="charges">
    /// Every demo charge's crit added or removed so far, in tick order (<see cref="CritBoostEffects.ChargeCrits"/>), or null
    /// for none: those after the last heard frame, up to this one, go out first (B906).
    /// </param>
    /// <returns>The stops and starts, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<SceneSound> Step(
        int tick,
        IReadOnlyList<CritPowerLoop> loops,
        Func<int, (float X, float Y, float Z)> at,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        bool silent,
        bool seeked,
        int reloads = 0,
        IReadOnlyList<ChargeCritEdge>? charges = null)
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

        // A reload since the last heard frame stopped every loop (`S_StopAllSounds`); a seek ahead left them playing.
        if (reloads != _reloadsHeard)
        {
            _playing.Clear();
            _reloadsHeard = reloads;
        }

        // The landing: nothing goes out, because its emitted sounds are dealt or dropped, not started. A charge passed by
        // the seek is an emitted sound nobody heard, so none before the landing goes out later.
        if (_seeking)
        {
            _seeking = false;
            _chargesHeardTo = tick;

            return _changed;
        }

        // `OnAddDemoCharge`/`OnRemoveDemoCharge` run in `OnConditionAdded`/`…Removed`, before their `UpdateCritBoostEffect`.
        EmitCharges(tick, charges, scripts);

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

    /// <summary>
    /// A frame whose effects do not run and so hands no charges: the changes up to it are passed, never heard on a later
    /// frame in one burst (review). A seek's replay hears nothing and passes nothing.
    /// </summary>
    /// <param name="tick">The frame's tick.</param>
    /// <param name="silent">Whether the frame is a seek's replay.</param>
    public void PassCharges(int tick, bool silent)
    {
        if (!silent)
        {
            _chargesHeardTo = tick;
        }
    }

    /// <summary>`m_pOuter->StopSound( "DemoCharge.ChargeCritOn" )` then `EmitSound` of `…On` or `…Off` for each charge reached.</summary>
    private void EmitCharges(
        int tick,
        IReadOnlyList<ChargeCritEdge>? charges,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        // A first heard frame hears its own tick's; a frame behind the last hears none.
        int after = _chargesHeardTo ?? tick - 1;
        _chargesHeardTo = tick;

        if (charges is null)
        {
            return;
        }

        for (int index = 0; index < charges.Count; index++)
        {
            ChargeCritEdge charge = charges[index];

            if (charge.Tick <= after || charge.Tick > tick)
            {
                continue;
            }

            // From where his record had him at the change: a deleted player is drawn nowhere now (review).
            (float X, float Y, float Z) from = charge.At;

            // `StopSoundByHandle` stops every wave the script names, on its channel (`SoundEmitterSystem.cpp:865-879`). In the
            // emit's own phase, so the frame's stable sort keeps each stop before its own emit and after the edge before it
            // (review, Fable): in the network phase every stop of a frame went first, and an Off never cut its On.
            if (scripts.TryGetValue(ChargeCritOn, out SoundScriptEntry on))
            {
                foreach (string wave in on.Waves)
                {
                    _changed.Add(new SceneSound(
                        tick, wave, ExplosionSounds.NotPrecached, charge.Entity, on.Channel, 0f, 0, 0, 0f, from.X, from.Y, from.Z)
                    {
                        IsStop = true,
                        Order = new ClientSoundOrder(ClientSoundPhase.DataChanged, 0, 0),
                    });
                }
            }

            if (EntitySounds.Emit(
                    charge.Tick, charge.Entity, charge.Added ? ChargeCritOn : ChargeCritOff, from, scripts, emitted: true,
                    ClientSoundPhase.DataChanged) is { } emitted)
            {
                _changed.Add(emitted with { Tick = tick });
            }
        }
    }

    /// <summary>The script `OnAddDemoCharge` emits and both hooks stop.</summary>
    public const string ChargeCritOn = "DemoCharge.ChargeCritOn";

    /// <summary>The script `OnRemoveDemoCharge` emits.</summary>
    public const string ChargeCritOff = "DemoCharge.ChargeCritOff";

    /// <summary>The last heard frame's tick the charges were emitted up to, or null before any.</summary>
    private int? _chargesHeardTo;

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

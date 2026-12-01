using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// **The deck a seek lands with is the playthrough's** (D270, B876 item 4; the lead's call: per script). A script's flags
/// are dealt by the checkpoint pass and a seek's pre-roll one frame a tick, silently, from the same schedule a played frame
/// reads, and kept in the scene's checkpoints; the window's deck adopts the pre-roll's at the landing.
/// </summary>
/// <remarks>
/// **The checkpoint holds the deck exactly as the camera-free pass deals it** (B876 review 7 H, the lead's design): the
/// schedule and the world's animation sounds, nothing a view decides. The view's own deals — the HUD's script sounds, a
/// client bullet's landing, a first-person viewmodel's sounds — are added on top by the window's camera ticks, so the deck a
/// seek lands with is a function of its tick and its camera alone; a free camera's path before the window is not part of
/// the picture at T (D270). It replaced a set of scripts "heard by the view", left out of every checkpoint, which grew with
/// what the session heard, so one seek landed two decks.
/// </remarks>
public sealed partial class SoundPresenter
{
    /// <summary>The tick a seek's pre-roll dealt the deck through, for the update that lands it; null otherwise.</summary>
    private int? _rebuiltTo;

    /// <summary>A presenter that only deals, starting nothing, over its own cursor into <paramref name="sounds"/> (B876).</summary>
    /// <param name="scripts">The level's catalog, which the window's presenter deals with.</param>
    /// <param name="sounds">The window's schedule's sounds.</param>
    /// <returns>The presenter.</returns>
    public static SoundPresenter DealsOnly(SoundScriptCatalog scripts, IReadOnlyList<SceneSound> sounds) =>
        new(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance)
        {
            Scripts = scripts,
            Schedule = new SoundSchedule(sounds),
        };

    /// <summary>The deck's flags, copied: what a checkpoint keeps.</summary>
    /// <returns>The copy.</returns>
    public SavedScriptWaves SaveDeck() => _deck.Save();

    /// <summary>A checkpoint's flags put back, every patch forgotten: a pre-roll's own deck.</summary>
    /// <param name="saved">The copy, or null for a deck that has dealt nothing.</param>
    public void RestoreDeck(SavedScriptWaves? saved) => _deck.Restore(saved);

    /// <summary>
    /// Adopts a pre-roll's deck (B876): its flags, the patches playing here kept; the next <see cref="Update"/> deals what a
    /// played frame at its tick deals, silently, and none of a skip's batches.
    /// </summary>
    /// <param name="from">The pre-roll's presenter.</param>
    /// <param name="dealtThrough">The last tick it dealt.</param>
    public void AdoptDeck(SoundPresenter from, int dealtThrough)
    {
        ArgumentNullException.ThrowIfNull(from);

        _deck.ReplaceWaves(from._deck.Save());
        _rebuiltTo = dealtThrough;
    }

    /// <summary>Puts the cursor at a tick dealing nothing, as if a played frame had just dealt it: a pre-roll from a checkpoint.</summary>
    /// <param name="tick">The checkpoint's tick.</param>
    public void PositionAt(int tick)
    {
        Schedule?.Advance(tick, skipped: true);
        _playedTo = tick;
        _emitted.Clear();
    }

    /// <summary>The `AE_CL_PLAYSOUND`s of a pre-roll tick's events, emitted for its <see cref="DealOnly"/>.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="fired">The events its pose fired.</param>
    public void EmitAnimationSounds(int tick, IReadOnlyList<FiredAnimationEvent> fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (Scripts is not { } scripts)
        {
            return;
        }

        foreach (FiredAnimationEvent one in fired)
        {
            // Where it plays decides nothing the deck keeps: its stream is seeded by tick and entity (`EntitySounds`).
            if (PlaySoundOf(tick, one, one.Origin, scripts) is { } sound)
            {
                Emit(sound);
            }
        }
    }

    /// <summary>
    /// Deals what a played frame at <paramref name="tick"/> deals — the schedule's sounds and those emitted since — starting
    /// nothing: one tick of the pass or of a seek's pre-roll (B876). The first call is the opening's skip from the start,
    /// as a played frame's is.
    /// </summary>
    /// <param name="tick">The tick.</param>
    public void DealOnly(int tick)
    {
        if (Schedule is not { } schedule)
        {
            _emitted.Clear();
            return;
        }

        IReadOnlyList<SceneSound> starting = schedule.Advance(tick);

        if (schedule.Repositioned)
        {
            Skip(schedule, _playedTo, tick);
        }

        _playedTo = tick;
        DealSilently(schedule.Repositioned ? [] : starting, schedule.Jumped ? [] : _emitted);
        _emitted.Clear();
    }

    /// <summary>Deals one frame's sounds in its order (<see cref="InFrameOrder"/>), starting none: <see cref="Update"/>'s deal without its start.</summary>
    private void DealSilently(IReadOnlyList<SceneSound> scheduled, List<SceneSound> emitted)
    {
        foreach ((SceneSound next, _) in InFrameOrder(scheduled, emitted))
        {
            if (Dealt(next) is null)
            {
                NotInCatalog(next);
            }
        }
    }

    /// <summary>
    /// The landing of a seek whose pre-roll dealt the deck (<see cref="AdoptDeck"/>): what a played frame at the tick deals —
    /// the schedule's sounds after the pre-roll's last tick and those emitted since — dealt silently and taken out of the
    /// update, which goes on to dispatch what a skip dispatches and deals none of its batches.
    /// </summary>
    /// <returns>Whether the update lands such a seek.</returns>
    private bool DealRebuiltLanding(SoundSchedule schedule, int tick)
    {
        if (_rebuiltTo is not { } rebuilt)
        {
            return false;
        }

        _rebuiltTo = null;

        List<SceneSound> scheduled = [];

        foreach (SceneSound sound in schedule.Through(tick))
        {
            if (sound.Tick > rebuilt)
            {
                scheduled.Add(sound);
            }
        }

        DealSilently(scheduled, _emitted);
        _emitted.Clear();

        return true;
    }
}

using System;
using System.Collections.Generic;
using System.Numerics;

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
    /// <param name="world">The map and install a footstep's ground trace and surfaces read (review 7 I); null finds no ground.</param>
    /// <param name="timeline">The demo, whose flag list a footstep reads; null steps no foot.</param>
    /// <returns>The presenter.</returns>
    internal static SoundPresenter DealsOnly(
        SoundScriptCatalog scripts, IReadOnlyList<SceneSound> sounds, ClientSoundWorld? world = null, DemoTimeline? timeline = null) =>
        new(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance)
        {
            Scripts = scripts,
            Schedule = new SoundSchedule(sounds),
            _dealsTimeline = timeline,
            _world = world ?? NoWorld,
        };

    /// <summary>The demo a deals-only presenter's footsteps read their flag list from (<see cref="DealsOnly"/>).</summary>
    private DemoTimeline? _dealsTimeline;

    /// <summary>The deck's flags and every foot, copied: what a checkpoint keeps (review 7 I: one mechanism for both).</summary>
    /// <returns>The copy.</returns>
    public SavedDeals SaveDeck() => new(_deck.Save(), _footsteps.Save());

    /// <summary>A checkpoint's flags and feet put back, every patch forgotten: a pre-roll's own deck.</summary>
    /// <param name="saved">The copy, or null for a deck that has dealt nothing.</param>
    public void RestoreDeck(SavedDeals? saved)
    {
        _deck.Restore(saved?.Waves);
        _footsteps.Restore(saved?.Feet);
    }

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
        _footsteps.Restore(from._footsteps.Save());
        _rebuiltTo = dealtThrough;
        _checkpointDeck = null;
    }

    /// <summary>The deck a checkpoint kept, taken in place of this one's from the first sound past its tick (B876 review 8 item 2).</summary>
    private (SavedDeals Deck, int Through)? _checkpointDeck;

    /// <summary>
    /// **An approximate seek made exact while playing** (B876 review 8 item 2): the feet are the checkpoint's now, and the
    /// deck's flags are from the first sound this frame deals past <paramref name="keptAt"/> — the ones up to it were dealt by
    /// the deck playing built, the checkpoint's deck having dealt them already — so nothing is dealt twice and nothing stops.
    /// </summary>
    /// <param name="saved">The checkpoint's deck, or null with none kept (no schedule): nothing changes.</param>
    /// <param name="keptAt">The checkpoint's tick.</param>
    public void AdoptCheckpointDeck(SavedDeals? saved, int keptAt)
    {
        if (saved is null)
        {
            return;
        }

        _footsteps.Restore(saved.Feet);
        _checkpointDeck = (saved, keptAt);
    }

    /// <summary>Takes the checkpoint's deck before a sound of <paramref name="tick"/> is dealt, once past its tick.</summary>
    private void TakeCheckpointDeckBefore(int tick)
    {
        if (_checkpointDeck is { } adopted && tick > adopted.Through)
        {
            _deck.ReplaceWaves(adopted.Deck.Waves);
            _checkpointDeck = null;
        }
    }

    /// <summary>Puts the cursor at a tick dealing nothing, as if a played frame had just dealt it: a pre-roll from a checkpoint.</summary>
    /// <param name="tick">The checkpoint's tick.</param>
    public void PositionAt(int tick)
    {
        Schedule?.Advance(tick, skipped: true);
        _playedTo = tick;
        _emitted.Clear();
    }

    /// <summary>
    /// The sounds of a pre-roll tick's events, emitted for its <see cref="DealOnly"/>: its `AE_CL_PLAYSOUND`s and footsteps
    /// (event 7001, which turns each foot), by the walk a played frame runs (review 7 I, GLM R1). A played frame of the
    /// playthrough, so its players are sampled playing.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="fired">The events its pose fired.</param>
    /// <param name="source">Where the tick's players come from, for a footstep.</param>
    /// <remarks>
    /// With no posed entities here, an `AE_CL_PLAYSOUND` plays from the event's origin: where it plays decides nothing the
    /// deck keeps, since its stream is seeded by tick and entity (`EntitySounds`).
    /// </remarks>
    public void EmitAnimationSounds(int tick, IReadOnlyList<FiredAnimationEvent> fired, IMomentSource? source)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (Scripts is not { } scripts)
        {
            return;
        }

        _frame = new ClientSoundFrame(_dealsTimeline, null, null, tick, Vector3.Zero, source, tick, Playing: true, Silent: false, 0d);
        SoundEvents(tick, Vector3.Zero, fired, scripts);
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

/// <summary>What a checkpoint keeps of the sounds (<see cref="SoundPresenter.SaveDeck"/>, B876): the deck's flags and every foot.</summary>
/// <param name="Waves">The deck's flags.</param>
/// <param name="Feet">Every foot's side, step cache and the shared skip counter.</param>
public sealed record SavedDeals(SavedScriptWaves Waves, SavedFootsteps Feet)
{
    /// <summary>
    /// The demo camera's deck beside this camera-free one (D272; B876 fix 8c item 2): the same deals plus the view's — client
    /// bullet landings and a first-person viewmodel's `AE_CL_PLAYSOUND`s — as that camera saw them; null when none was kept.
    /// </summary>
    public SavedDeals? View { get; init; }

    /// <summary>The deck a seek restores: the demo camera's for a seek watched with it, the camera-free one otherwise.</summary>
    /// <param name="demoCamera">Whether the seek is watched with the demo's own camera.</param>
    /// <returns>The deck.</returns>
    public SavedDeals Under(bool demoCamera) => demoCamera && View is { } view ? view : this;

    /// <summary>Both as text, for a test comparing two.</summary>
    /// <returns>The text.</returns>
    public string Fingerprint() => $"{Waves.Fingerprint()} {Feet.Fingerprint()}{(View is { } view ? " view " + view.Fingerprint() : string.Empty)}";
}

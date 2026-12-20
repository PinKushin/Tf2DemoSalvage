using System;
using System.Collections.Generic;
using System.Linq;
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
    /// <param name="explosionSound">The window's blast picker (<see cref="ExplosionSound"/>), or null to sound no blast.</param>
    /// <param name="medigunMode">The window's medigun type reader (<see cref="MedigunMode"/>), or null for the stock type.</param>
    /// <returns>The presenter.</returns>
    internal static SoundPresenter DealsOnly(
        SoundScriptCatalog scripts,
        IReadOnlyList<SceneSound> sounds,
        ClientSoundWorld? world = null,
        DemoTimeline? timeline = null,
        Func<SceneExplosion, string>? explosionSound = null,
        Func<int, int>? medigunMode = null) =>
        new(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance)
        {
            Scripts = scripts,
            ExplosionSound = explosionSound,
            MedigunMode = medigunMode,
            Schedule = new SoundSchedule(sounds),
            _dealsTimeline = timeline,
            _world = world ?? NoWorld,
            _logsEveryDeal = true,
        };

    /// <summary>The demo a deals-only presenter's footsteps read their flag list from (<see cref="DealsOnly"/>).</summary>
    private DemoTimeline? _dealsTimeline;

    /// <summary>The whiz decision this deck's tracers are heard through (B876 fix 11): kept, restored and adopted with the deck.</summary>
    public TracerWhizGate Whizzes { get; } = new();

    /// <summary>
    /// The deals an adoption may deal again (L4), in deal order, each with the frame that dealt it: a deals-only presenter's
    /// every deal since the last checkpoint tick (<see cref="SavedDeals.Window"/>), the window's the view's alone.
    /// </summary>
    private readonly List<(int Frame, SceneSound Sound)> _dealtLog = [];

    /// <summary>Whether every deal is logged — a deals-only presenter's, whose checkpoints keep them — or only the view's.</summary>
    private bool _logsEveryDeal;

    /// <summary>The adopted pre-roll's waiting decapitations, which its landing takes (<see cref="AdoptDeck"/>).</summary>
    private readonly List<SceneSound> _rebuiltWaiting = [];

    /// <summary>A deals-only presenter's flags at the last checkpoint tick it dealt past, or null with none: a window's start.</summary>
    private SavedScriptWaves? _windowStart;

    /// <summary>Logs a deal an adoption may deal again: one that clears a wave (emitted), the view's or every one.</summary>
    private void NoteDealt(SceneSound sound, bool view, int frame)
    {
        if ((_logsEveryDeal || view) && Deals(sound) && sound.WaveDraw is { Emitted: true })
        {
            _dealtLog.Add((frame, sound));
        }
    }

    /// <summary>Forgets the logged deals from the front, up to the first of a frame after <paramref name="through"/>.</summary>
    private void ForgetDealtThrough(int through)
    {
        int stale = 0;

        while (stale < _dealtLog.Count && _dealtLog[stale].Frame <= through)
        {
            stale++;
        }

        _dealtLog.RemoveRange(0, stale);
    }

    /// <summary>
    /// The deck's flags and every foot, copied: what a checkpoint keeps (review 7 I: one mechanism for both); with a
    /// deals-only presenter's window (L4) and the whiz decision's wait (fix 11).
    /// </summary>
    /// <returns>The copy.</returns>
    public SavedDeals SaveDeck() =>
        new(_deck.Save(), _footsteps.Save())
        {
            Whiz = Whizzes.Save(),
            WindowStart = _windowStart,
            Window = _logsEveryDeal ? [.. _dealtLog] : null,
        };

    /// <summary>A checkpoint's flags, feet and whiz wait put back, every patch forgotten: a pre-roll's own deck.</summary>
    /// <param name="saved">The copy, or null for a deck that has dealt nothing.</param>
    public void RestoreDeck(SavedDeals? saved)
    {
        _deck.Restore(saved?.Waves);
        _footsteps.Restore(saved?.Feet);
        Whizzes.Restore(saved?.Whiz);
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

        // The pre-roll's whiz wait, its window heard under this camera (fix 11); and no view deal of before the seek is
        // dealt again by a later adoption.
        Whizzes.Restore(from.Whizzes.Save());
        _dealtLog.Clear();
        _rebuiltWaiting.Clear();
        _rebuiltWaiting.AddRange(from._unreadDecapitations);
        _rebuiltTo = dealtThrough;
        _checkpointDeck = null;
    }

    /// <summary>
    /// The deck a checkpoint kept, taken in place of this one's from the first sound past its tick (B876 review 8 item 2), and
    /// whether the view's deals of its window are dealt onto it again (L4: another camera than the demo's).
    /// </summary>
    private (SavedDeals Deck, int Through, bool WithTheView)? _checkpointDeck;

    /// <summary>
    /// **An approximate seek made exact while playing** (B876 review 8 item 2): the feet are the checkpoint's now, and the
    /// deck's flags are from the first sound this frame deals past <paramref name="keptAt"/> — the ones up to it were dealt by
    /// the deck playing built, the checkpoint's deck having dealt them already — so nothing is dealt twice and nothing stops.
    /// </summary>
    /// <param name="saved">The checkpoint's decks, or null with none kept (no schedule): nothing changes.</param>
    /// <param name="keptAt">The checkpoint's tick.</param>
    /// <param name="demoCamera">
    /// Whether the frame is watched with the demo's own camera (D272): its deck, the view's sounds included; otherwise the
    /// camera-free deck with this view's own deals of the pre-roll before <paramref name="keptAt"/> dealt on it again in the
    /// playthrough's order (<see cref="WithTheViewsDeals"/>; L4).
    /// </param>
    public void AdoptCheckpointDeck(SavedDeals? saved, int keptAt, bool demoCamera = false)
    {
        if (saved is null)
        {
            return;
        }

        _footsteps.Restore(saved.Feet);
        _checkpointDeck = (saved.Under(demoCamera), keptAt, !demoCamera);
    }

    /// <summary>Takes the checkpoint's deck before a sound of <paramref name="tick"/> is dealt, once past its tick.</summary>
    private void TakeCheckpointDeckBefore(int tick)
    {
        if (_checkpointDeck is { } adopted && tick > adopted.Through)
        {
            _deck.ReplaceWaves(adopted.WithTheView ? WithTheViewsDeals(adopted.Deck, adopted.Through) : adopted.Deck.Waves);
            _checkpointDeck = null;
        }
    }

    /// <summary>
    /// **The deck a seek to <paramref name="at"/> under this camera lands with** (B876 fix 11, L4): the camera-free deck at the
    /// window's start, then the window's deals — the camera-free pass's (<see cref="SavedDeals.Window"/>) and this view's, which
    /// playing logged — merged into one sequence in the playthrough's order, as the seek's window deals them one frame a tick.
    /// </summary>
    /// <remarks>
    /// **One deck is one sequence of deals**, and a pick depends on the flags it meets, so the two halves cannot be dealt one
    /// after the other: for a script both deal in the window the order decides the flags. The window's order, read in the
    /// frame code: a tick's frame deals `InFrameOrder` over its scheduled sounds and then its emitted ones in emission order,
    /// a stable sort by phase, tick, temp entity and place, scheduled first; a pre-roll tick emits its fired events' sounds
    /// first — the world pass's before the viewmodel's, `MomentScene.Pose` posing the world (`_models.Instances`) before
    /// `AddViewmodel` — then the client bullets' landings, then the HUD's, then the whizzes (`FramePresenter.StepRebuild`).
    /// So across ticks the frame decides, within one the sort's key, and on a tie the camera-free deal comes first: the
    /// stable merge of the two sequences below. A view deal is placed at its own tick's frame (a played frame may cover
    /// several), as the window would make it. Exact for a script only one half deals, and for both.
    /// </remarks>
    private SavedScriptWaves WithTheViewsDeals(SavedDeals deck, int at)
    {
        int from = at - SceneCheckpoints.SpacingTicks;

        // Stable: a played frame covering several ticks dealt them phase first.
        List<(int Frame, SceneSound Sound)> view = [.. _dealtLog.Where(dealt => dealt.Frame > from && dealt.Frame <= at).OrderBy(static dealt => dealt, DealOrder.Instance)];

        if (view.Count == 0 || Scripts is not { } scripts)
        {
            return deck.Waves;
        }

        // A checkpoint saved without its window (a presenter that is not deals-only): its flags, the view's dealt on top.
        (SavedScriptWaves? start, IReadOnlyList<(int Frame, SceneSound Sound)> window) = deck.Window is { } kept ? (deck.WindowStart, kept) : (deck.Waves, []);
        ScriptWaveDeck merged = new();

        merged.Restore(start);

        int next = 0;

        foreach ((int Frame, SceneSound Sound) heard in view)
        {
            for (; next < window.Count && DealOrder.Instance.Compare(window[next], heard) <= 0; next++)
            {
                merged.Deal(window[next].Sound, scripts.Entries);
            }

            merged.Deal(heard.Sound, scripts.Entries);
        }

        for (; next < window.Count; next++)
        {
            merged.Deal(window[next].Sound, scripts.Entries);
        }

        return merged.Save();
    }

    /// <summary>The playthrough's deal order (<see cref="WithTheViewsDeals"/>): the frame, then `InFrameOrder`'s key.</summary>
    private sealed class DealOrder : IComparer<(int Frame, SceneSound Sound)>
    {
        public static DealOrder Instance { get; } = new();

        public int Compare((int Frame, SceneSound Sound) x, (int Frame, SceneSound Sound) y)
        {
            int byFrame = x.Frame.CompareTo(y.Frame);

            if (byFrame != 0)
            {
                return byFrame;
            }

            int byPhase = x.Sound.Order.Phase.CompareTo(y.Sound.Order.Phase);

            if (byPhase != 0)
            {
                return byPhase;
            }

            int byTick = x.Sound.Tick.CompareTo(y.Sound.Tick);

            if (byTick != 0)
            {
                return byTick;
            }

            int byEntity = x.Sound.Order.TempEntity.CompareTo(y.Sound.Order.TempEntity);

            return byEntity != 0 ? byEntity : x.Sound.Order.Within.CompareTo(y.Sound.Order.Within);
        }
    }

    /// <summary>Puts the cursor at a tick dealing nothing, as if a played frame had just dealt it: a pre-roll from a checkpoint.</summary>
    /// <param name="tick">The checkpoint's tick.</param>
    public void PositionAt(int tick)
    {
        Schedule?.Advance(tick, skipped: true);
        _playedTo = tick;
        ClearEmitted();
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
    /// <param name="drawn">
    /// The drawn corpses of the window's frame at the tick (<c>TimelineMoments.CorpsesAt</c>), or null outside a seek's window:
    /// with them a decapitation waits for the frame that builds its corpse, as <see cref="Update"/> holds it, and the landing
    /// adopts what still waits (round 15, Fable); without, the timeline's corpses decide (<see cref="Built"/>).
    /// </param>
    /// <param name="host">What this pass's host, landed on the tick, read and fired; null sounds no blast.</param>
    public void DealOnly(int tick, IReadOnlyList<SceneRagdoll>? drawn = null, HostReads? host = null)
    {
        if (Schedule is not { } schedule)
        {
            ClearEmitted();
            return;
        }

        // **A checkpoint's window starts at the checkpoint tick before it** (L4): the frame after one, the flags are the
        // window's start and the log begins again, so a checkpoint kept at the end of the window holds both
        // (`SavedDeals.Window`). `SpacingTicks` is `PreRollTicks`, so the window is an adoption's pre-roll.
        if ((tick - 1) % SceneCheckpoints.SpacingTicks == 0)
        {
            _windowStart = _deck.Save();
            _dealtLog.Clear();
        }

        IReadOnlyList<SceneSound> starting = schedule.Advance(tick);

        if (schedule.Repositioned)
        {
            Skip(schedule, _playedTo, tick, host);
        }

        int? after = _playedTo;
        _playedTo = tick;
        IReadOnlyList<SceneSound> kept = drawn is null
            ? Built(starting, _dealsTimeline?.Corpses)
            : DecapitationSounds.Kept(drawn, starting, _unreadDecapitations, schedule.Repositioned);

        // The host's blasts, merged as a played frame merges them (`FromHost`).
        if (!schedule.Repositioned && after is { } played && HostMade(host, played, tick) is { Count: > 0 } blasts)
        {
            kept = ExplosionSounds.Merged(blasts, kept);
        }

        DealSilently(schedule.Repositioned ? [] : kept, schedule.Jumped ? [] : _emitted, tick);
        ClearEmitted();
    }

    /// <summary>
    /// The scheduled sounds a played frame deals: a decapitation only for a corpse the list built, as <see cref="Update"/>
    /// plays it (<see cref="DecapitationSounds.Kept"/>; D270, round 10). A deals-only presenter's list is its timeline's,
    /// one read tick a frame as the pre-roll's ticks are, which holds every corpse by its tick: one it does not hold built is
    /// never built. Null keeps every sound, as the played frame does with no list.
    /// </summary>
    private static IReadOnlyList<SceneSound> Built(IReadOnlyList<SceneSound> scheduled, IReadOnlyList<SceneRagdoll>? corpses)
    {
        if (corpses is null)
        {
            return scheduled;
        }

        List<SceneSound>? built = null;
        for (int i = 0; i < scheduled.Count; i++)
        {
            bool deals = DecapitationSounds.BuildOf(corpses, scheduled[i]) == DecapitationSounds.CorpseBuild.Built;
            if (deals)
            {
                built?.Add(scheduled[i]);
                continue;
            }

            built ??= [.. scheduled.Take(i)];
        }

        return built ?? scheduled;
    }

    /// <summary>Deals one frame's sounds in its order (<see cref="InFrameOrder"/>), starting none: <see cref="Update"/>'s deal without its start.</summary>
    private void DealSilently(IReadOnlyList<SceneSound> scheduled, List<(SceneSound Sound, bool View)> emitted, int frame)
    {
        foreach ((SceneSound next, _, bool view) in InFrameOrder(scheduled, emitted))
        {
            if (Dealt(next) is null)
            {
                NotInCatalog(next);
                continue;
            }

            NoteDealt(next, view, _logsEveryDeal ? frame : next.Tick);
        }
    }

    /// <summary>
    /// The landing of a seek whose pre-roll dealt the deck (<see cref="AdoptDeck"/>): what a played frame at the tick deals —
    /// the schedule's sounds after the pre-roll's last tick and those emitted since — dealt silently and taken out of the
    /// update, which goes on to dispatch what a skip dispatches and deals none of its batches.
    /// </summary>
    /// <param name="schedule">The schedule.</param>
    /// <param name="tick">The landing's tick.</param>
    /// <param name="corpses">The drawn corpses, whose decapitations alone are dealt (<see cref="DecapitationSounds.Kept"/>), or null for every sound.</param>
    /// <param name="host">What the landed host read and fired, whose blasts after the pre-roll's last tick are dealt, or null for none.</param>
    /// <returns>Whether the update lands such a seek.</returns>
    private bool DealRebuiltLanding(SoundSchedule schedule, int tick, IReadOnlyList<SceneRagdoll>? corpses, HostReads? host)
    {
        if (_rebuiltTo is not { } rebuilt)
        {
            return false;
        }

        _rebuiltTo = null;

        // **The waiting decapitations are the pre-roll's** (round 15, Fable): its window's frames waited on the drawn list as
        // the playthrough's do (`DealOnly`), so what waits at its last tick is what the playthrough's frame there left
        // waiting. Taken in place of whatever waited here before the landing: a seek's skip forgot that already, and a
        // paused snap, which lands with no skip (`CritPowerSounds`), forgets it only here. The landing's frame then waits or
        // deals as a played frame does.
        _unreadDecapitations.Clear();
        _unreadDecapitations.AddRange(_rebuiltWaiting);
        _rebuiltWaiting.Clear();
        List<SceneSound> scheduled = [];

        foreach (SceneSound sound in schedule.Through(tick))
        {
            if (sound.Tick > rebuilt)
            {
                scheduled.Add(sound);
            }
        }

        IReadOnlyList<SceneSound> kept = DecapitationSounds.Kept(corpses, scheduled, _unreadDecapitations, repositioned: false);

        if (HostMade(host, rebuilt, tick) is { Count: > 0 } blasts)
        {
            kept = ExplosionSounds.Merged(blasts, kept);
        }

        DealSilently(kept, _emitted, tick);
        ClearEmitted();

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

    /// <summary>The whiz decision's wait (B876 fix 11): the demo camera's in <see cref="View"/>, none heard in the camera-free deck.</summary>
    public SavedWhiz? Whiz { get; init; }

    /// <summary>
    /// A deals-only deck's every deal of the window before this checkpoint, in deal order with its frame (L4): what an adoption
    /// under another camera merges this view's deals into (`SoundPresenter.WithTheViewsDeals`); null for any other deck.
    /// </summary>
    public IReadOnlyList<(int Frame, SceneSound Sound)>? Window { get; init; }

    /// <summary>The flags at that window's start, or null for a deck that dealt nothing before it (L4).</summary>
    public SavedScriptWaves? WindowStart { get; init; }

    /// <summary>The deck a seek restores: the demo camera's for a seek watched with it, the camera-free one otherwise.</summary>
    /// <param name="demoCamera">Whether the seek is watched with the demo's own camera.</param>
    /// <returns>The deck.</returns>
    public SavedDeals Under(bool demoCamera) => demoCamera && View is { } view ? view : this;

    /// <summary>Both as text, for a test comparing two.</summary>
    /// <returns>The text.</returns>
    public string Fingerprint() => $"{Waves.Fingerprint()} {Feet.Fingerprint()}{(View is { } view ? " view " + view.Fingerprint() : string.Empty)}";
}

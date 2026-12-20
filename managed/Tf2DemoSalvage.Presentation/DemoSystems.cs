using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Tells every system about a newly-opened demo.</summary>
/// <remarks>
/// **This was the wiring half of <c>MainForm.Apply</c>** (B188, D90), and it is the shape that broke
/// three times: `MomentScene.Viewmodels`, `MomentScene.Upload` and `SpectatorView.Eyes` were each an
/// assignment written inline, and each became a property nobody set. Two of the three shipped, with
/// 620 viewer tests green. Gathering them here does not make that impossible, but it makes it ONE
/// place to read and one place to test.
///
/// **This is the demo mirror of <see cref="LevelSystems"/>, and it is OURS rather than Valve's —
/// which was checked rather than assumed.** In the engine, playing a demo IS loading a level:
/// `playdemo` runs the ordinary level-load path, so every system gets `LevelInitPreEntity` and there
/// is no separate "a demo was opened" event to copy.
///
/// **Why that does not bind here**, which is the other half the owner's test requires. This viewer
/// opens a demo BEFORE it knows whether the map exists — the map is named by the demo, may not be
/// installed, and may have to be downloaded. So demo-apply necessarily precedes level-load and
/// cannot be a level hook. The engine never faces that because a client cannot play a demo whose map
/// it lacks; ours must, because being able to is the point of the program (B201).
///
/// **The order matters and is not alphabetical.** Sound is silenced before the schedule is replaced,
/// or the loops still in flight belong to the previous demo and keep playing over the new one.
/// </remarks>
public sealed class DemoSystems
{
    private readonly SpectatorView _spectator;
    private readonly MomentScene _moment;
    private readonly MomentPresenter _moments;
    private readonly PlayerAppearances _appearances;
    private readonly SoundPresenter _sound;
    private readonly PlaybackPresenter _playback;
    private readonly ActiveLoops _loops;
    private readonly ILogger _audioLog;
    private readonly ILogger _demoLog;

    /// <summary>Binds the systems that will be told about demos.</summary>
    /// <param name="spectator">Whose eyes can be borrowed.</param>
    /// <param name="moment">The scene rebuilt for each tick.</param>
    /// <param name="moments">What samples that scene's contents out of the demo.</param>
    /// <param name="appearances">The player appearance, whose demo half is set here.</param>
    /// <param name="sound">The sound emitter.</param>
    /// <param name="playback">The transport, which owns the clock.</param>
    /// <param name="loops">The looping sounds in flight.</param>
    /// <param name="loggers">Where each system reports.</param>
    /// <exception cref="ArgumentNullException">A collaborator is null.</exception>
    public DemoSystems(
        SpectatorView spectator,
        MomentScene moment,
        MomentPresenter moments,
        PlayerAppearances appearances,
        SoundPresenter sound,
        PlaybackPresenter playback,
        ActiveLoops loops,
        ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(spectator);
        ArgumentNullException.ThrowIfNull(moment);
        ArgumentNullException.ThrowIfNull(moments);
        ArgumentNullException.ThrowIfNull(appearances);
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentNullException.ThrowIfNull(playback);
        ArgumentNullException.ThrowIfNull(loops);
        ArgumentNullException.ThrowIfNull(loggers);

        _spectator = spectator;
        _moment = moment;
        _moments = moments;
        _appearances = appearances;
        _sound = sound;

        // The demo's tick interval has one owner, the spectator's clock, which `Open` sets; the sound asks it (B732).
        _sound.SecondsPerTick = () => _spectator.SecondsPerTick;
        _playback = playback;
        _loops = loops;
        _audioLog = loggers.CreateLogger("audio");
        _demoLog = loggers.CreateLogger("demo");
    }

    /// <summary>The watcher's own ConVar values — their TF2 configs, then this viewer's settings — or null where unset (D190).</summary>
    public Func<string, string?>? ClientConVars { get; set; }

    /// <summary>The <c>demo_*</c> ConVars <c>InterpolateViewpoint</c> reads, from the watcher's config, read on every interpolation (B450).</summary>
    /// <remarks><c>demo_retimeview</c> beside them is ours (D238), read the same way so a config line or the console flips it mid-play.</remarks>
    internal DemoViewConVars ViewConVars() => ViewConVarsFrom(ClientConVars);

    /// <summary>The <c>demo_*</c> ConVars as <see cref="ViewConVars"/> reads them, from a watcher's values.</summary>
    /// <param name="client">The watcher's own ConVar values, or null where unset.</param>
    /// <returns>Each one in force, its declared default where unset.</returns>
    /// <remarks>Internal for the probe that times one read (D238, round 4); the frame reads it through <see cref="ViewConVars"/>.</remarks>
    internal static DemoViewConVars ViewConVarsFrom(Func<string, string?>? client)
    {
        Scene.Hud.HudConVars vars = new(null, client);

        return new DemoViewConVars(
            vars.GetBool(DemoViewConVars.InterpolateViewName),
            vars.GetFloat(DemoViewConVars.InterpLimitName),
            vars.GetFloat(DemoViewConVars.AvelLimitName),
            vars.GetBool(DemoViewConVars.LegacyRollbackName),
            vars.GetBool(DemoViewConVars.RetimeViewName));
    }

    /// <summary>
    /// Adds what the client emits itself to the demo's schedule (B415), and sets the picker each blast the host fires is
    /// sounded with (<see cref="SoundPresenter.ExplosionSound"/>, D283).
    /// </summary>
    /// <param name="game">The install, or null when none is open.</param>
    /// <returns>The client's sounds, every blast's included, which a precache wants; empty when the demo or the install is missing.</returns>
    /// <remarks>
    /// **Two lifetimes meet here, as they do for the appearance.** The blasts are the demo's; their sounds come from
    /// the install's weapon scripts, item schema and soundscripts. So this runs once both are known — after the map
    /// read that opens the install — and it rebuilds the schedule from the demo's own list, so a second call replaces
    /// rather than doubles.
    ///
    /// **The listener's team is the local player's as each blast fires** (<see cref="SceneExplosion.LocalTeam"/>). A
    /// SourceTV recording has one too, the SourceTV client's; with none, `TFExplosionCallback` skips an item's replacement
    /// (`ExplosionEffects.SoundFor`).
    /// </remarks>
    public IReadOnlyList<SceneSound> AddEffectSounds(GameContent? game) => AddEffectSounds(game, []);

    /// <summary>As <see cref="AddEffectSounds(GameContent?)"/>, with every bullet's landing sounds too.</summary>
    /// <param name="game">The install, or null when none is open.</param>
    /// <param name="landings">Where the demo's bullets land, in tick order — the map's to know.</param>
    /// <returns>The sounds added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="landings"/> is null.</exception>
    public IReadOnlyList<SceneSound> AddEffectSounds(GameContent? game, IReadOnlyList<BulletLanding> landings)
    {
        ArgumentNullException.ThrowIfNull(landings);

        // An earlier install's picker sounds nothing of this one's.
        _sound.ExplosionSound = null;

        if (game is null || _appearances.Timeline is not { } timeline || _sound.Scripts is not { } scripts)
        {
            return [];
        }

        ItemSchema? items = game.Weapons.Items;

        // **Each blast sounds from the host that fired it** (D283), with the local team it fired under.
        _sound.ExplosionSound = ExplosionSounds.Picker(new ExplosionEffects(game.Archives.Read), items);

        // ponytail: the whole demo's blast sounds only for the precache (B570), each under the recorder's team at its tick, until
        // weapons precache as the host creates them (`CTFWeaponBase::Precache`, tf_weaponbase.cpp:465-467).
        IReadOnlyList<SceneSound> sounds = ExplosionSounds.For(
            [.. timeline.Explosions.All.Select(blast => blast with { LocalTeam = timeline.RecorderTeamAt(blast.Tick) })],
            _sound.ExplosionSound,
            scripts.Entries);

        IReadOnlyList<SceneSound> impacts = ImpactSounds.For(landings, scripts.Entries);
        // **Where the medic is DRAWN on that tick** (B531): `EmitSound` on an entity starts at its abs origin, the
        // interpolated one, which trails the newest recorded frame by the interpolation delay.
        List<ScenePlayer> drawn = [];

        IReadOnlyList<SceneSound> mediguns = MedigunSounds.For(
            timeline.HealBeams.All,
            (entity, tick) =>
            {
                timeline.PlayersAt((double)tick, drawn);

                foreach (ScenePlayer player in drawn)
                {
                    if (player.EntityIndex == entity)
                    {
                        return (player.X, player.Y, player.Z);
                    }
                }

                return (0f, 0f, 0f);
            },
            scripts.Entries,
            timeline.HealBeams.HealingStops,

            // `GetMedigunType`: `CALL_ATTRIB_HOOK_INT( iMode, set_weapon_mode )` from 0.
            item => (int)(items?.HookValue(item, "set_weapon_mode", 0f) ?? 0f));

        IReadOnlyList<SceneSound> scheduled = ClientMade(timeline, scripts.Entries, [], impacts, mediguns);

        _audioLog.LogInformation(
            "{Message}",
            $"{mediguns.Count} medigun sounds from {timeline.HealBeams.All.Count} beams and {timeline.HealBeams.HealingStops.Count} healing stops " +
            $"(first: {string.Join(' ', timeline.HealBeams.HealingStops.Take(6).Select(stop => $"{stop.Medigun}@{stop.Tick}"))}; " +
            $"beam ends: {string.Join(' ', timeline.HealBeams.All.Take(6).Select(beam => $"{beam.Medigun}@{beam.End}"))})");

        _sound.Schedule = new SoundSchedule(ExplosionSounds.Merged(timeline.Sounds, scheduled));

        _audioLog.LogInformation(
            "{Message}",
            $"{sounds.Count} of {timeline.Explosions.All.Count} explosions given a sound; {impacts.Count} impact sounds from " +
            $"{landings.Count} landings");

        return ExplosionSounds.Merged(sounds, scheduled);
    }

    /// <summary>
    /// The sounds the client makes from the demo's own records, merged in tick order: the blasts', the bullets' landings,
    /// the mediguns', and the decapitated corpses' (B762).
    /// </summary>
    /// <param name="timeline">The demo, for its corpses.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="explosions">The blasts' sounds.</param>
    /// <param name="impacts">The landings' sounds.</param>
    /// <param name="mediguns">The mediguns' sounds.</param>
    /// <returns>All of them.</returns>
    internal static IReadOnlyList<SceneSound> ClientMade(
        DemoTimeline timeline,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        IReadOnlyList<SceneSound> explosions,
        IReadOnlyList<SceneSound> impacts,
        IReadOnlyList<SceneSound> mediguns) =>
        ExplosionSounds.Merged(
            ExplosionSounds.Merged(ExplosionSounds.Merged(explosions, impacts), mediguns),
            DecapitationSounds.For(timeline.Corpses, scripts));

    /// <summary>Hands a newly-opened demo to everything that reads one.</summary>
    /// <param name="timeline">The decoded demo, or null when it carried no schema.</param>
    /// <param name="lastTick">The demo's final tick, for the clock.</param>
    /// <param name="audio">The output to silence, or null when the machine has no device.</param>
    /// <param name="autoPlay">Whether playback starts as soon as the clock exists.</param>
    /// <param name="autoPlayReason">What asked for it, for the log.</param>
    /// <param name="playback">The demo player being rebuilt as TF2's (D283), owned by the caller; null for none.</param>
    /// <param name="player">
    /// The view half of the demo player, made from the demo's pre-read (D283 group G, 3c); unused without a timeline.
    /// </param>
    /// <returns>The playback clock, or null when there is no timeline to run one over.</returns>
    /// <remarks>
    /// **Every source is set on BOTH paths, including the null one.** A demo whose schema failed to
    /// decode still has to clear the previous demo's eyes, viewmodels and schedule — leaving them is
    /// how a closed demo goes on being spectated. That is why each is a conditional expression
    /// rather than an `if` that only assigns when there is something to assign.
    ///
    /// **A schedule holds a cursor into ONE timeline's sound list**, so it is replaced rather than
    /// updated; carrying one across a load indexes the previous demo's sounds.
    /// </remarks>
    public void Open(
        DemoTimeline? timeline,
        int lastTick,
        AudioOutput? audio,
        bool autoPlay,
        string autoPlayReason,
        DemoPlayback? playback = null,
        DemoPlayer? player = null)
    {
        // **Silenced BEFORE the schedule changes.** Loops in flight belong to the demo being closed;
        // replacing the schedule first leaves them playing over the new one with no owner.
        audio?.StopAll();
        _loops.Clear();

        // **One demo player, shared by the camera and the recorder's body** (B56), as the engine has one `demoplayer`.
        DemoPlayer? viewing = timeline is null ? null : player;
        Bind(_moment, _moments, _appearances, timeline, viewing, playback);

        // The eyes are borrowed from the players the host places (D283 step 6, group A players, step 5).
        _spectator.Eyes = timeline is { } eyes && viewing is not null
            ? new TimelineEyes(eyes, viewing, _moments.Source as TimelineMoments)
            : null;
        _spectator.SecondsPerTick =
            timeline is { IntervalPerTick: > 0f } timed ? timed.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick;
        _sound.Schedule = timeline is { } withSound ? new SoundSchedule(withSound.Sounds) : null;

        _audioLog.LogInformation(
            "{Message}",
            $"{timeline?.Sounds.Count ?? 0} sounds on the timeline; " +
            (audio is null ? "no audio device, so none will play" : "output is open"));

        OpenPlayback(timeline, lastTick, autoPlay, autoPlayReason, playback);
    }

    /// <summary>
    /// What a demo hands a moment, its presenter and the appearance: the one wiring of a posing pipeline to a recording, the
    /// window's and the background checkpoint pass's alike (D271), so the pass cannot keep a checkpoint of a differently wired
    /// scene.
    /// </summary>
    /// <param name="moment">The moment.</param>
    /// <param name="moments">Its presenter, whose source this sets.</param>
    /// <param name="appearances">The appearance, whose demo half this sets.</param>
    /// <param name="timeline">The demo, or null for none.</param>
    /// <param name="player">The demo player over <paramref name="timeline"/>, or null.</param>
    /// <param name="playback">
    /// The demo player being rebuilt as TF2's (D283), which draws the classes it has taken over; null draws all of them off
    /// <paramref name="timeline"/>, as the background checkpoint pass does until step 6.
    /// </param>
    /// <remarks>
    /// The source's delegates read this instance's level and install halves (<see cref="World"/>, <see cref="GroundSurface"/>,
    /// the corpses') as the window's does: reads of a loaded map's and an install's tables, which nothing writes after their
    /// load. The moment it names for the appearance and the cull's answer is <paramref name="moment"/>, never the window's.
    /// </remarks>
    public void Bind(
        MomentScene moment,
        MomentPresenter moments,
        PlayerAppearances appearances,
        DemoTimeline? timeline,
        DemoPlayer? player,
        DemoPlayback? playback = null)
    {
        ArgumentNullException.ThrowIfNull(moment);
        ArgumentNullException.ThrowIfNull(moments);
        ArgumentNullException.ThrowIfNull(appearances);

        // **Which era's sequence lists the demo's numbers index** (B380, D160), from its protocol.
        // Null for a protocol the shipped table has no era for, which reads against today's models.
        moment.SequenceEra = timeline is { } era ? SequenceEras.Shipped.EraFor(era.NetworkProtocol) : null;
        // What `modelinfo->GetModelIndex` finds by a tick, for a draw-time model swap such as the TF2VRH's (D283 group D).
        moment.ModelTables = timeline is { } tables ? MomentScene.FirstModelArrivals(tables.Precached) : null;
        // **The recorder's prediction** (D205), against the map the viewer has loaded, asked per frame: the host predicts its
        // local player with it (B862), reading only the host's own state (D283 group G).
        Prediction = timeline is not null
            ? new RecorderPrediction(() => World?.Invoke())
            {
                Hooks = RecorderHooks,
                GroundSurface = trace => GroundSurface?.Invoke(trace),
            }
            : null;

        // **The corpses need the install half too**, which `_appearances` already carries on its own
        // lifecycle — so the source reads it per call rather than being given a table now (B315).
        moments.Source = timeline is { } recording
            ? new TimelineMoments(recording)
            {
                Player = player,
                Playback = playback,
                Jumps = () => _playback.Jumps,
                ClassModels = CorpseModels,
                Items = CorpseItems,
                Gibs = Gibs,

                // **The watcher's cvars, read per frame as `GetVisionFilterFlags` reads `tf_spectate_pyrovision`** (B873 review
                // 6, item 3): through the property, so a store attached later is the one read.
                WatcherConVar = name => ClientConVars?.Invoke(name),

                // **The corpse's own bodygroups** (B395). `_moment.Appearance` is replaced when the
                // archives open — the level's precache fills it, or failing that the first moment
                // (B933) — so this reads the property per call rather than capturing today's value, which
                // would be `DemoAppearance.None` for the life of the demo.
                Appearance = () => moment.Appearance,
                Bodygroups = () => Bodygroups,

                // **The cull's answer, for the corpse fade and nothing else** (B385). It used to reach
                // the sampler as the interpolation list too, and the two questions are not the same
                // one: `IsRagdollVisible` wants a frustum (`c_tf_player.cpp:1350`) and
                // `ShouldInterpolate` wants leaf-system membership, which involves none.
                InView = () => moment.InView,
            }
            : null;

        // The viewmodels the host animates (D283 step 6, group A players, step 5).
        moment.Viewmodels = timeline is { } weapons ? new TimelineViewmodels(weapons, moments.Source as TimelineMoments) : null;

        // **Forgotten rather than rebuilt.** The archives open later than this, so building the
        // appearance now reads nothing and caches that nothing for the life of the demo — the first
        // attempt did exactly that. The level's precache fills it once the install is open (B933),
        // and failing that the first moment that can answer.
        moment.Appearance = DemoAppearance.None;

        // **The demo half of the appearance.** The install half is set by `LevelSystems.Install`,
        // which happens on the first map read and never again — two lifetimes, so two setters. This
        // one is nulled on the failure path with everything else, or a closed demo would go on
        // supplying the weapon-role table for the next one.
        appearances.Timeline = timeline;
    }

    /// <summary>The transport half of <see cref="Open"/>: the length, the clock and the autoplay.</summary>
    private void OpenPlayback(DemoTimeline? timeline, int lastTick, bool autoPlay, string autoPlayReason, DemoPlayback? playback)
    {
        // **The transport's length is set HERE, and moving it here is the whole of B223.** It was
        // the window's job, one line after this call — and because sizing the controls also clears
        // the playing flag, it silently undid the autoplay below. Nothing logged it: the flag's
        // setter deliberately does not raise, so the viewer wrote "playback started at load" and
        // then sat paused for ever, which is exactly what the owner reported.
        //
        // **Before the early return, because a demo has a length even when it has no clock.** A
        // recording whose schema failed to decode still has a tick count in its header, and its
        // scrub bar has to come alive — that is the ordinary case while decoding is still being
        // finished, not an edge one.
        //
        // This is the same argument the autoplay block below already made about ordering, applied
        // to the step that was outside the method. The remarks there claimed the shape "removes
        // rather than documents" the hazard; it removed the half that was inside.
        _playback.SetDemoLength(lastTick);

        // Stryker disable once : a mutant that empties the guard body leaves 'demo'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (timeline is not { } demo)
        {
            // **The clock is a source like the others and was the one this method did not clear.**
            // Every line above nulls the previous demo's state; the presenter kept the previous
            // demo's clock, so `HasDemo` stayed true and `Position` went on answering from a
            // recording that had been closed.
            //
            // It was masked until 2026-08-29 by `TransportBar.SetDemoLength` switching playback off
            // as a side effect — nothing ever advanced the stale clock, so nothing showed. Taking
            // that side effect out (D55: the View decides nothing) is what made it reachable, and
            // `DemoSystemsTests` could not have caught it either way: its existing case asserts
            // `HasDemo` is false on a presenter that was never loaded, so the precondition already
            // equalled the assertion.
            _playback.Load(null);

            return;
        }

        // **The rate the recording server ran, not a constant.** It is a server setting, so a box
        // left at its default runs 33 where a configured one runs 66, and replaying at the wrong
        // rate reads as a slow or fast server rather than as a defect.
        //
        // **Played on until the host reads `dem_stop`** (B937): the engine has no stop at a tick count.
        PlaybackClock clock = new(demo.IntervalPerTick, lastTick, playback is { } player ? () => player.Host.Stopped : null);

        // The presenter owns playback over this clock from here (D62).
        _playback.Load(clock);

        // **Autoplay lives INSIDE this method because its ordering was a real bug, twice.** It has
        // to happen after the clock exists: `PlayingChanged` starts the stopwatch only
        // `if (playing && _clock is not null)`, so started earlier the button showed playing while
        // no time was fed to a clock that did not exist, and the demo sat still until the user
        // paused and played again. A separate public method would let a caller get that order
        // wrong, which is the hazard this shape removes rather than documents.
        //
        // **Through the presenter, not by assigning the flag** — which is what the first version
        // did. `TransportBar.Playing`'s setter deliberately does not raise `PlayPauseToggled` (it
        // would make the presenter re-enter its own handler), so assigning it relabelled the button
        // and left the elapsed clock stopped. The owner: "the ui says its playing but the demo is
        // not actually playing, no ticks go by, i have to 'pause' which does nothing then hit play
        // again to get it started". It came back a second time because nothing tested it.
        //
        // **Why the environment can start playback at all:** a demo's first tick is before the match
        // begins — no capture points, no holograms, nobody carrying anything. A launch-and-log run,
        // the only way to ask the renderer a question with nobody at the keyboard, otherwise
        // measures an almost empty scene and reports "never drawn" for models that had not appeared.
        //
        // **A bool rather than the environment variable's VALUE, since 2026-08-29.** It used to take
        // the string so the window could hand it straight from `Environment`, which read as tidy and
        // was the reason the feature could not be tested: the only way to exercise it was to set a
        // process-wide variable for the whole run. `--autoplay` is an option now, so the decision is
        // made where the command line is read and this is told the answer.
        if (autoPlay)
        {
            _playback.Play();

            _demoLog.LogInformation("{Message}", $"{autoPlayReason}; playback started at load");
        }

        // **Returned the clock until 2026-08-26, and nothing in production used it.** `MainForm`
        // stored it in a field that duplicated the one `_playback.Load` had just been given, and
        // once that copy was removed the return value's only readers were tests — which is the
        // shape B206 and B207 were both about. Ask `PlaybackPresenter` instead: it owns the clock,
        // and `HasDemo` and `Position` are the questions a caller actually has.
    }

    /// <summary>Where a model's gib list comes from, set by whoever owns the models (B371).</summary>
    /// <remarks>
    /// **A property rather than a constructor argument, because the two live on different
    /// clocks.** A gib list is a fact about a LOADED MODEL, not about the install — so it cannot
    /// come from `PlayerAppearances` with the class table and the item schema, and it is not
    /// available when this type is built. The owner of `EntityModelSet` sets it once and it is read
    /// per call, so a demo opened before its models still gibs when they arrive.
    ///
    /// **Null draws no pieces at all, which is deliberate.** A gibbed corpse's body has already
    /// been removed by the engine's own rule, so falling back to drawing it would be a divergence
    /// rather than a graceful degradation.
    /// </remarks>
    public Func<string, IReadOnlyList<PhysicsBreakPiece>>? Gibs { get; set; }

    /// <summary>
    /// The recorder's prediction <see cref="Bind"/> made (D205), which the host's local player is predicted by too (B862);
    /// null before a demo is bound or for none.
    /// </summary>
    public RecorderPrediction? Prediction { get; private set; }

    /// <summary>The loaded map's world, which prediction moves the recorder through (D205); null before a map is read.</summary>
    public Func<MapLevel?>? World { get; set; }

    /// <summary>
    /// The surface data a ground trace through <see cref="World"/> stands on — <c>GetSurfaceData( pm.surface.surfaceProps )</c>,
    /// which prediction's <c>CategorizeGroundSurface</c> reads (B450); null, or a null answer, before the map and the install.
    /// </summary>
    public Func<BspTrace, VphysicsSurface?>? GroundSurface { get; set; }

    /// <summary>The attribute hooks over <see cref="CorpseItems"/>, rebuilt when the schema changes.</summary>
    private AttributeHooks? RecorderHooks()
    {
        ItemSchema? items = CorpseItems();

        if (!ReferenceEquals(items, _hooksSchema))
        {
            _hooksSchema = items;
            _hooks = items is null ? null : new AttributeHooks(items);
        }

        return _hooks;
    }

    private ItemSchema? _hooksSchema;
    private AttributeHooks? _hooks;

    /// <summary>The model set, for a corpse's bodygroup arithmetic (B395).</summary>
    /// <remarks>
    /// **Set by whoever owns `EntityModelSet`, exactly as <see cref="Gibs"/> is, and for the same
    /// two-clock reason.** Turning a cosmetic's declared part NAME into an index needs the loaded
    /// `.mdl`, which is not available when this type is built. Null leaves a corpse at body 0 —
    /// every part's first alternative, which is what it drew before B395.
    /// </remarks>
    public IModelBodygroups? Bodygroups { get; set; }

    /// <summary>The class table a corpse's model comes from, null while the install is unread.</summary>
    /// <returns>An index in, a model path out — <c>PlayerClassModels.Model</c>.</returns>
    /// <remarks>
    /// **A method rather than a lambda, and not only because a lambda cannot be a nullable
    /// delegate** (CS8978). Reading it per call is the point: the archives open on their own
    /// schedule, so a demo loaded before them has to start showing corpses when they arrive rather
    /// than never — the same two-lifetime problem `PlayerAppearances` was built for, which is why
    /// it is asked rather than a table being captured at `Open`.
    /// </remarks>
    private Func<int, string?>? CorpseModels() =>
        _appearances.Game?.Classes is { } classes ? classes.Model : null;

    /// <summary>The econ schema a corpse's cosmetics are filtered by, or null before the install.</summary>
    /// <returns><c>items_game.txt</c>, parsed once and shared with the weapon path.</returns>
    /// <remarks>
    /// **Asked per call rather than captured**, for the reason <see cref="CorpseModels"/> gives: the
    /// archives open on their own schedule, and a demo opened first would keep a null schema for its
    /// whole life — quietly drawing the cosmetics the engine drops.
    /// </remarks>
    private ItemSchema? CorpseItems() => _appearances.Game?.Weapons.Items;
}

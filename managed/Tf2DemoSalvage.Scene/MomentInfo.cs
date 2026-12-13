using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Everything a scene rebuild is TOLD, rather than reaching back for.</summary>
/// <param name="Tick">The moment being drawn, fractional so animation advances between ticks.</param>
/// <param name="CurrentTick">The whole tick the transport sits on, which entity lookups key off.</param>
/// <param name="FirstPerson">Whether the view is through a player's eyes.</param>
/// <param name="Followed">Which entity that is, when one is followed.</param>
/// <param name="EyeCamera">Where that eye is, or null when there is none to draw from.</param>
/// <param name="IntervalPerTick">Seconds per tick, from the demo rather than an assumed 66.67.</param>
/// <param name="ViewmodelFieldOfView">The first-person weapon's own FOV, which is not the world's.</param>
/// <param name="DrawViewmodel">
/// Whether the weapon in hand is drawn at all — Valve's <c>r_drawviewmodel</c>, which
/// <c>ClientModeTFNormal::ShouldDrawViewModel</c> checks before anything else (B166). Defaulted to
/// true because Valve ships it at <c>"1"</c>, which also keeps every existing construction valid.
/// </param>
/// <param name="RoundState">
/// <c>m_iRoundState</c> from the game rules, or null when the demo carries none.
/// <c>GR_STATE_TEAM_WIN</c> is 5, and it is the state in which a spawn's team wall is drawn to
/// nobody (<c>c_func_respawnroom.cpp:47</c>). Null is "the demo did not say" rather than a state.
/// </param>
/// <param name="Recorder">
/// The player the demo was recorded from, whose vision filters decide which items are drawn at all
/// (B354). Null is a SourceTV recording, whose viewer is a spectator carrying nothing.
/// </param>
/// <param name="HolidayVisionFlags">`TF_VISION_FILTER_HALLOWEEN` while Halloween or a full moon is active, else 0.</param>
/// <param name="ServerTime">The server clock in seconds, which the cloak ramp is timed on.</param>
/// <param name="HalloweenScenario">`m_halloweenScenario`, which caps the Hightower stealth spell.</param>
/// <param name="LightAverage">The watcher's `r_lightaverage` (B676).</param>
/// <param name="LightInterp">The watcher's `r_lightinterp` (B676).</param>
/// <param name="WorldLights">The watcher's `r_worldlights` (B676).</param>
/// <param name="AmbientBoost">The watcher's `r_ambientboost`, `r_ambientmin` and `r_ambientfraction` (B672); null is their defaults.</param>
/// <param name="DormantPlayers">The players out of the PVS, which `UpdateLookAt` still finds by index (B725); null is none.</param>
/// <param name="RealTime">`gpGlobals->realtime`, which jiggle bones step on (B615); null steps them on demo time.</param>
/// <remarks>
/// **This is <c>SetupRenderInfo_t</c>'s shape, and the shape is the point.** Valve's renderables-list
/// builder takes one:
///
/// <code>
/// struct SetupRenderInfo_t
/// {
///     WorldListInfo_t *m_pWorldListInfo;
///     CClientRenderablesList *m_pRenderList;
///     Vector m_vecRenderOrigin;
///     Vector m_vecRenderForward;
///     int m_nRenderFrame;
///     ...
/// };
///
/// virtual void BuildRenderablesList( const SetupRenderInfo_t &amp;info ) = 0;
/// </code>
///
/// — <c>clientleafsystem.h:75</c> and <c>:169</c>. The builder is **told** where the camera is and
/// which frame it is; it does not hold a pointer to the window and ask. <c>MainForm.ShowMoment</c>
/// did the opposite: it read the camera mode, the followed entity, the transport's tick and the
/// settings straight off the form, and that coupling is the whole reason a scene rebuild needed a
/// window at all (B188, D90).
///
/// **What is deliberately NOT here: the render list.** Valve passes one in because its leaf system
/// is stateless between frames; ours keeps the packed set and the instance lists alive across
/// frames, because packing an MDL is expensive and the set stops growing seconds into playback.
/// Stated because it is a real difference rather than an oversight.
///
/// **Nor the followed player's arms and weapon**, which were fields here for one commit. They came
/// from the window computing two lookups to fill them in — a shim in everything but name. The scene
/// already holds the roster this moment sampled, so it finds the followed player and asks
/// <see cref="IPlayerAppearance.Hands"/> and <see cref="WeaponModels"/> itself. **A parameter that
/// exists because the CALLER happened to know the answer is the coupling this record was created to
/// remove.**
/// </remarks>
/// <param name="FlipViewModels">The watcher's own <c>cl_flipviewmodels</c> (B515).</param>
/// <param name="UseMinViewmodels">The watcher's own <c>tf_use_min_viewmodels</c> (B525).</param>
/// <param name="Playing">Whether playback is running, which the viewmodel's bob steps on (B525).</param>
/// <param name="EntityDormant">Whether an entity is dormant at this moment, its own <c>IsDormant()</c> (B69); null for none kept.</param>
/// <param name="EntityModel">The model an entity's occupant names at this moment, or null for an empty slot (D283 group D); null for none kept.</param>
public readonly record struct MomentInfo(
    double Tick,
    int CurrentTick,
    bool FirstPerson,
    int? Followed,
    FreeCamera? EyeCamera,
    float IntervalPerTick,
    float ViewmodelFieldOfView,
    bool DrawViewmodel = true,

    // **The round, because two drawing rules ask about it and neither can derive it.** A spawn's
    // team wall is drawn to nobody once the round is won (`C_FuncRespawnRoomVisualizer::DrawModel`,
    // `c_func_respawnroom.cpp:47`), which is what lets the winners chase the losers into their
    // spawn.
    //
    // Null means the demo carries no game rules entity — every pre-2009 era specimen — and is NOT
    // a state: a consumer that read absent as `GR_STATE_TEAM_WIN` would blank every spawn wall on
    // every one of those recordings.
    int? RoundState = null,

    // **Who the demo was recorded from, because the viewer of a demo is its recorder** (B354).
    // `ShouldHideForVisionFilterFlags` (`econ_entity.cpp:1812`) hides a Pyroland item from anyone
    // without Pyrovision, and the vision it asks about belongs to the local player — which during
    // playback is whoever pressed record.
    //
    // Null is a SourceTV recording, whose viewer is a spectator carrying nothing, and that is a
    // real answer rather than a missing one: a live spectator sees no Pyroland either, because
    // `tf_spectate_pyrovision` defaults to 0.
    int? Recorder = null,

    // The holiday half of the recorder's vision filter flags (c_tf_player.cpp:8090-8095).
    int HolidayVisionFlags = 0,

    // **The server's clock**, which `m_flInvisChangeCompleteTime` is stamped on — what `InvisibilityThink` compares
    // `curtime` against to ramp a cloak (tf_player_shared.cpp:7977). Zero for a caller that has none.
    float ServerTime = 0f,

    // `m_halloweenScenario` — Hightower's stealth spell caps a cloak even for its enemies (c_tf_player.cpp:6849).
    int HalloweenScenario = 0,

    // The watcher's own `cl_flipviewmodels` (B515), which decides when no spectated player's preference does.
    bool FlipViewModels = false,

    // The watcher's `tf_use_min_viewmodels` (B525): each weapon at its item's min-mode offset from the eye.
    bool UseMinViewmodels = false,

    // Whether playback is running — `gpGlobals->frametime` is not zero — which is all the viewmodel's bob asks of a
    // frame before it steps (`CalcViewModelBobHelper`, tf_weaponbase.cpp:4735; B525).
    bool Playing = true,

    // The watcher's `r_lightaverage` and `r_lightinterp` (B676): defaults as `engine.dll` registers them.
    bool LightAverage = true,
    float LightInterp = 5f,

    // The watcher's `r_worldlights` (B676), default "4" as `FUN_180010150` registers it.
    int WorldLights = 4,

    // The watcher's `r_ambientboost`, `r_ambientmin` and `r_ambientfraction` (B672); null is their defaults.
    AmbientBoostSettings? AmbientBoost = null,

    // The players out of the PVS, which `UpdateLookAt` still finds by index (B725); null is none.
    IReadOnlyList<SceneDormantPlayer>? DormantPlayers = null,

    // `gpGlobals->realtime`: the window's wall clock, which jiggle bones step on (B615). Null is a caller with no
    // wall clock, a test or a headless build, which then steps on demo time.
    double? RealTime = null,

    // Whether any entity is dormant at this moment — its own `IsDormant()` (B69: an econ item's effects). Null is a caller
    // that keeps none, which then answers from `DormantPlayers` alone.
    Func<int, bool>? EntityDormant = null,

    // The model an entity's occupant names at this moment, or null when nothing occupies the slot (D283 group D): an entity
    // the frame does not draw keeps its model's reference while it lives. Null is a caller that knows of none.
    Func<int, string?>? EntityModel = null)
{
    /// <summary>
    /// The tick an entity's dormant spell holding this moment began — he was last received awake before it — or null when
    /// awake or for a caller that keeps none (B69 review 6: a seek finds a dormant owner's record there, as play-through
    /// carried it).
    /// </summary>
    public Func<int, int?>? DormantSince { get; init; }

    /// <summary>
    /// A no-draw entity's prop this moment — a holstered weapon (<see cref="IMomentSource.HiddenPropAt"/>) — or null for a
    /// caller that keeps none: a crit-boosted player's holstered weapons are posed, never drawn (B903).
    /// </summary>
    public Func<int, SceneProp?>? HiddenPropAt { get; init; }

    /// <summary>
    /// The tick this frame's reading began at (`MomentPresenter`'s frame start): negative infinity for a jump — a seek's
    /// first frame, or a demo opened part-way — else the position it read on from, a forward skip's batches included (B876
    /// session 5m, item 3); null for a caller that does not say.
    /// </summary>
    public double? ReadFrom { get; init; }

    /// <summary>
    /// The frame's local vision flags as the engine computes them, for `ValidateModelIndex` at the draw (B873 review 6,
    /// item 2); null for a caller with no recording, which validates nothing.
    /// </summary>
    public VisionFrame? Vision { get; init; }

    /// <summary>The local player's charge-glow cool-down, `flGlow` of `ModelGlowColor`'s two fade branches (B903); null for none.</summary>
    public float? LocalChargeGlow { get; init; }

    /// <summary>Whether the viewer is paused, which holds every jiggle bone (D279, above Valve; B912).</summary>
    /// <remarks>The viewer's own transport, never a pause recorded in the demo, which TF2 plays through.</remarks>
    public bool HoldsJiggle { get; init; }

    /// <summary>The transport's count of jumps, after which a held jiggle bone re-seeds on its goal (D279 review 3).</summary>
    public int JiggleJumps { get; init; }

    /// <summary>`gpGlobals->curtime` at this moment, in seconds.</summary>
    /// <remarks>
    /// **From the demo's own tick interval rather than an assumed 66.67.** **On the client's clock** (B880 reviews 13c, 14):
    /// a server pause holds it, and a slam moves it — curtime is the client tick, which `SetServerTick` sets (item 5,
    /// <c>ClientClock.CurTickAt</c>). A client-animated cycle runs on <see cref="CycleSeconds"/>, `FrameAdvance`'s
    /// restamped clock; the stamps it is measured from (<c>m_flAnimTime = curtime</c>, `DemoTimeline`'s `RecordProp`) on the same.
    /// </remarks>
    public double Seconds => Clock.CurTickAt(Tick) * SecondsPerTick;

    /// <summary>The time the client has run, in seconds: the sum of `gpGlobals->frametime`, which no slam moves (<c>ClientClock.ClientTickAt</c>).</summary>
    public double RunSeconds => Clock.ClientTickAt(Tick) * SecondsPerTick;

    /// <summary>
    /// `FrameAdvance`'s restamped clock for an entity, in seconds: the highest curtime drawn since it joined the client-side
    /// animation list (<c>ClientClock.HighestCurTickBetween</c>, B880 review 15, item 4) — the rule `MomentScene` hands the
    /// models as a delegate (B880 review 16, item 8; review 17, item 9 cut the instance form only tests read).
    /// </summary>
    /// <param name="clock">The client's clocks.</param>
    /// <param name="joined">The demo tick the entity joined the client-side animation list.</param>
    /// <param name="tick">The moment drawn.</param>
    /// <param name="secondsPerTick">Seconds per tick.</param>
    /// <returns>The seconds.</returns>
    public static double CycleSeconds(ClientClock clock, int joined, double tick, double secondsPerTick)
    {
        ArgumentNullException.ThrowIfNull(clock);

        return clock.HighestCurTickBetween(joined, tick) * secondsPerTick;
    }

    /// <summary>
    /// The client's clocks (run time, curtime, the highest curtime): one object, so no consumer can take a stamp on one and
    /// "now" on another; <see cref="ClientClock.None"/> for a caller with no recorded clock, which runs on the demo's.
    /// </summary>
    /// <remarks>A struct's default skips initializers, so an unset clock reads as <see cref="ClientClock.None"/> here.</remarks>
    public ClientClock Clock { get => _clock ?? ClientClock.None; init => _clock = value; }

    private readonly ClientClock? _clock;

    /// <summary>The clock a caller set, or null when none was — so a consumer with a clock of its own keeps it (B876).</summary>
    public ClientClock? SetClock => _clock;

    /// <summary>Seconds per tick: the demo's own, or TF2's where it gave none.</summary>
    public double SecondsPerTick => IntervalPerTick > 0f ? IntervalPerTick : PlaybackClock.DefaultIntervalPerTick;}

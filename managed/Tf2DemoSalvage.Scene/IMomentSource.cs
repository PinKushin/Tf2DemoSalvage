using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Where the players and props at a moment come from.</summary>
/// <remarks>
/// **The third of these, and deliberately the same shape as the other two.** `IEyeSource` supplies
/// the first-person camera and `IViewmodelSource` the held weapon; both are implemented over a
/// `DemoTimeline` and set when a demo opens. This one supplies the scene's contents.
///
/// **It exists because a `DemoTimeline` cannot be constructed in a test.** Its constructor is
/// private and `Build` takes the bytes of a real file, so anything that samples one directly can
/// only be exercised by shipping a demo into the test project — which is why the sampling sat
/// untested inside `MainForm.ShowMoment` for as long as it did.
///
/// **Buffers are passed in rather than returned**, matching `DemoTimeline`'s own signatures: a
/// moment is rebuilt every frame while playing, and returning fresh lists would allocate two per
/// frame for the garbage collector to find again.
/// </remarks>
public interface IMomentSource
{
    /// <summary>Seconds per tick, as the recording server ran.</summary>
    /// <remarks>
    /// **A server setting rather than a constant.** A box left at its default runs 33 where a
    /// configured one runs 66, and interpolating at the wrong rate reads as a slow or fast server
    /// rather than as a defect.
    /// </remarks>
    public float IntervalPerTick { get; }

    /// <summary>Fills a buffer with the players at a moment, fraction included.</summary>
    /// <param name="tick">The moment, which may fall between ticks.</param>
    /// <param name="into">The buffer to fill; cleared first.</param>
    /// <param name="interpolating">
    /// <c>C_BaseEntity::IsInterpolationEnabled()</c>, which a paused client clears
    /// (`c_baseentity.cpp:3226`) so every entity draws its last received position (B399).
    /// </param>
    public void PlayersAt(
        double tick, ICollection<ScenePlayer> into, bool interpolating = true);

    /// <summary>One player at an earlier moment, for the seek scan that recovers when his activity began (D233).</summary>
    /// <param name="tick">The moment.</param>
    /// <param name="entityIndex">The player.</param>
    /// <returns>The player as playback samples him, or null when the moment lists no such player.</returns>
    /// <remarks>
    /// **Must not disturb <see cref="PlayersAt"/>**, which the scan runs between two calls of: the production source keeps
    /// per-frame caches keyed on the last tick asked. The default samples through it for a source that keeps none.
    /// </remarks>
    public ScenePlayer? ActivityPlayerAt(double tick, int entityIndex)
    {
        List<ScenePlayer> players = [];
        PlayersAt(tick, players);
        return players.Find(player => player.EntityIndex == entityIndex);
    }

    /// <summary><c>FRAME_START</c>: the frame about to be sampled had read the recording through this tick (B860).</summary>
    /// <param name="lastRead">The tick the previous frame was drawn at, or negative infinity after a jump.</param>
    /// <param name="frameTick">The tick this frame draws; a sample at any other tick is not this frame's.</param>
    /// <remarks>A source with no interpolation delay that changes has nothing to do.</remarks>
    public void FrameStart(double lastRead, double frameTick)
    {
    }

    /// <summary>The players' feet as the frames so far turned them, copied for a seek's checkpoint (D270); null for none carried.</summary>
    /// <returns>The copy, or null.</returns>
    public SavedFeet? SaveFeet() => null;

    /// <summary>The feet put back as a checkpoint kept them, or forgotten for null (D270).</summary>
    /// <param name="saved">The checkpoint's feet, or null.</param>
    public void RestoreFeet(SavedFeet? saved)
    {
    }

    /// <summary>Fills a buffer with the props at a moment, fraction included.</summary>
    /// <param name="tick">The moment, which may fall between ticks.</param>
    /// <param name="into">The buffer to fill; cleared first.</param>
    /// <param name="viewEntity">
    /// <c>render-&gt;GetViewEntity()</c> — the one clause of <c>ShouldInterpolate</c> a recording cannot
    /// answer for itself (B385). The other three are the source's, because <c>IsVisible()</c> is
    /// leaf-system membership rather than anything the renderer decides.
    /// </param>
    /// <param name="interpolating">
    /// False while paused, per <see cref="PlayersAt"/> — the engine's flag is one global, so props
    /// and players hold together (B399).
    /// </param>
    public void PropsAt(
        double tick,
        ICollection<SceneProp> into,
        int? viewEntity = null,
        bool interpolating = true);

    /// <summary>Which entities a drawn frame set bones up for (B878), told after that frame was posed.</summary>
    /// <param name="entities">Their indices.</param>
    /// <param name="tick">The frame's tick.</param>
    /// <remarks>
    /// **The engine sets bones up on demand, so which updates reset a cycle history depends on what was drawn**
    /// (`docs/RISKS.md` B878). A source with no cycle histories has nothing to do.
    /// </remarks>
    public void BonesSetUp(IReadOnlySet<int> entities, double tick)
    {
    }

    /// <summary>The round the game rules were in, or null when the demo does not say.</summary>
    /// <param name="tick">The moment being shown.</param>
    /// <returns><c>m_iRoundState</c>; <c>GR_STATE_TEAM_WIN</c> is 5.</returns>
    /// <remarks>
    /// **Asked because two drawing rules need it and neither can derive it.** A spawn's team wall
    /// is drawn to nobody once the round is won (<c>c_func_respawnroom.cpp:47</c>). Null is "the
    /// demo did not say" rather than a state — every pre-2009 era specimen carries no game rules
    /// entity at all.
    /// </remarks>
    public int? RoundStateAt(double tick);

    /// <summary>The holiday half of the local player's `GetVisionFilterFlags` (c_tf_player.cpp:8090-8095) at a tick.</summary>
    /// <param name="tick">The moment being shown.</param>
    /// <returns>`TF_VISION_FILTER_HALLOWEEN` (2) during Halloween or a full moon, else 0.</returns>
    public int HolidayVisionFlagsAt(double tick) => 0;

    /// <summary>
    /// The local player's vision flags for the frame drawing a tick, the watcher's `tf_spectate_pyrovision` read now (B873
    /// review 6, items 2-3); null for a source with no recording.
    /// </summary>
    /// <param name="frameRead">
    /// The tick the frame had read through before its own packets (`FRAME_START`, B860): a packet above it is this frame's,
    /// which draws with that packet's receiving flags (B873 review 7, item 9c).
    /// </param>
    /// <param name="tick">The moment being drawn; asked once per drawn frame, in playback order.</param>
    /// <param name="hostFrame">The host frame showing it (B873 review 14, item 1); null outside one.</param>
    /// <returns>The frame's flags, or null.</returns>
    public VisionFrame? VisionFrameAt(double frameRead, double tick, long? hostFrame = null) => null;

    /// <summary>
    /// The local player's vision flags a game event found on the playthrough one frame a tick — for the events a seek's HUD
    /// hears from a window it did not play: a rewind's, a forward skip's, a cold seek's (D270, above Valve; B876).
    /// </summary>
    /// <param name="fired">The event.</param>
    /// <returns>`g_nLocalPlayerVisionFlags` as the frame drawing the tick before it left them; null for a source with no recording.</returns>
    public int? VisionPlayedBefore(SceneGameEvent fired) => null;

    /// <summary>`m_halloweenScenario` at a tick (<see cref="SceneGameRules.HalloweenScenario"/>); 0 with no game rules.</summary>
    /// <param name="tick">The moment being shown.</param>
    /// <returns>The scenario; 4 is Hightower.</returns>
    public int HalloweenScenarioAt(double tick) => 0;

    /// <summary>The player the demo was recorded from, or null for a SourceTV recording.</summary>
    /// <remarks>
    /// **Asked because the viewer of a demo IS its recorder, and one drawing rule turns on that**
    /// (B354). `CEconEntity::ShouldHideForVisionFilterFlags` (<c>econ_entity.cpp:1812</c>) hides a
    /// Pyroland item from anyone without Pyrovision, and the vision it asks about is the local
    /// player's — which during playback is whoever recorded the demo.
    ///
    /// **Not a tick function, unlike the round.** The recorder is a property of the file.
    /// </remarks>
    public int? Recorder { get; }

    /// <summary>The server's clock at a moment, in seconds — `gpGlobals->curtime` for a networked server time.</summary>
    /// <param name="tick">The demo tick, fractional while playing.</param>
    /// <returns>The demo's own clock where it carries no server tick.</returns>
    public float ServerTimeAt(double tick) => (float)(tick * IntervalPerTick);

    /// <summary>The client's clocks the recording's packets ran (<see cref="MomentInfo.Clock"/>); one that never lags for a source with none.</summary>
    public ClientClock Clock => ClientClock.None;

    /// <summary>The local player's charge-glow cool-down at a moment (<see cref="LocalChargeGlow"/>); none for a source with no recording.</summary>
    /// <param name="tick">The demo tick, fractional while playing.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches, or null.</param>
    /// <returns>The cool-down's `flGlow`, or null.</returns>
    public float? LocalChargeGlowAt(double tick, Func<ScenePlayer, bool>? weaponCrits) => null;

    /// <summary>A no-draw entity's prop at a moment, such as a holstered weapon, which the props leave out; none for a source with no recording.</summary>
    /// <param name="entity">The entity's slot.</param>
    /// <param name="tick">The demo tick, fractional while playing.</param>
    /// <returns>Its prop, hidden, or null when nothing occupies the slot.</returns>
    public SceneProp? HiddenPropAt(int entity, double tick) => null;

    /// <summary>The model an entity's occupant names at a moment, drawn or not (D283 group D); none for a source with no recording.</summary>
    /// <param name="entity">The entity's slot.</param>
    /// <param name="tick">The demo tick, fractional while playing.</param>
    /// <returns>The model path, or null when nothing occupies the slot.</returns>
    public string? ModelAt(int entity, double tick) => null;

    /// <summary>Every precache arrival the recording read, in read order (D283 group D); none for a source with no recording.</summary>
    public IReadOnlyList<PrecacheArrival> Precached => [];

    /// <summary>
    /// The viewer's own pause as the next samples read it (<c>DemoTimeline.ViewerResumedAt</c>; B880 review 15, item 7);
    /// nothing for a source that does not interpolate.
    /// </summary>
    /// <param name="resumedAt">
    /// The tick after the viewer's last paused frame, or null (review 16, item 3b): that frame is <c>resumedAt − 1</c>.
    /// </param>
    public void ViewerPause(int? resumedAt)
    {
    }

    /// <summary>The players out of the PVS at a moment, which no one draws and `UpdateLookAt` still finds (B725).</summary>
    /// <param name="tick">The moment being shown.</param>
    /// <returns>Each one's index, last origin and life; empty for a source that keeps none.</returns>
    public IReadOnlyList<SceneDormantPlayer> DormantPlayersAt(double tick) => [];

    /// <summary>Whether an entity is dormant at a moment — out of the snapshot, still on the client (<c>IsDormant()</c>).</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="tick">The moment being shown.</param>
    /// <returns>False for a source that keeps no dormancy.</returns>
    public bool IsDormantAt(int entity, double tick) => false;

    /// <summary>The tick an entity's dormant spell holding a moment began, or null when awake (B69 review 6).</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="tick">The moment being shown.</param>
    /// <returns>Null for a source that keeps no dormancy.</returns>
    public int? DormantSinceAt(int entity, double tick) => null;

    /// <summary>Tells the source what an entity's model says about its pose parameters.</summary>
    /// <param name="entityIndex">The entity whose model has been resolved.</param>
    /// <param name="serial">The entity's serial: with its index, the object the engine runs <c>OnNewModel</c> on.</param>
    /// <param name="model">
    /// The model drawn, which the facts are of: for a TF weapon its item's world model, not the wire's (D294 review 4).
    /// </param>
    /// <param name="looping">Which of its pose parameters wrap, by index.</param>
    /// <remarks>
    /// **This is <c>C_BaseAnimating::OnNewModel</c>'s pose-parameter half** — the engine walks the
    /// studio header there and calls <c>m_iv_flPoseParameter.SetLooping( Pose.loop != 0.0f, i )</c>
    /// (<c>c_baseanimating.cpp:1130</c>), teaching the interpolator which elements may not be
    /// blended the short way. It has to be told rather than to look, because only the model knows
    /// and the interpolation happens where models cannot be opened.
    ///
    /// **The direction of the call is what makes it worth having on this interface.** Everything
    /// else here is the presenter ASKING the demo for a moment; this is the one fact that travels
    /// the other way, and it exists because a wrapping parameter interpolated the plain way sweeps
    /// the long way round — for a sentry crossing due south, 358 degrees backwards over an
    /// interpolation window.
    /// </remarks>
    /// <param name="staticProp">
    /// Whether the model carries <c>STUDIOHDR_FLAGS_STATIC_PROP</c>, which exempts it from the cycle
    /// history's reset on a new sequence (<c>c_baseanimating.cpp:4740</c>). It travels the same way and
    /// for the same reason: only the model says it.
    /// </param>
    /// <param name="sequenceLoops">
    /// Whether a sequence of the model loops — <c>IsSequenceLooping</c>, which <c>Interpolate</c> sets the cycle
    /// interpolator's flag from every frame (<c>c_baseanimating.cpp:4471-4472</c>, B726). Null is the engine's no-model
    /// answer: nothing loops (<c>game/shared/animation.cpp:572-580</c>).
    /// </param>
    public void OnNewModel(
        int entityIndex, int serial, string model, IReadOnlyList<bool> looping, bool staticProp,
        Func<int, bool>? sequenceLoops = null);
}

/// <summary>A demo's timeline, as a moment source.</summary>
/// <param name="timeline">The decoded demo.</param>
/// <remarks>
/// **The production implementation, and it is a pass-through by design** — the same shape as
/// `TimelineEyes` and `TimelineViewmodels`. Everything interesting is in `DemoTimeline`; this only
/// names which of its many questions the scene asks.
/// </remarks>
public sealed class TimelineMoments(DemoTimeline timeline) : IMomentSource
{
    /// <summary>
    /// Where the class table a corpse's model is derived from comes from, or null to draw none.
    /// </summary>
    /// <remarks>
    /// **A corpse is the one thing in the scene whose model is not in the demo** — `DT_TFRagdoll` is
    /// `NOBASE` and sends no model index, so the client derives the path from `m_iClass` through the
    /// game's own `scripts/playerclasses/*.txt` (`c_tf_player.cpp:689-696`). That needs the install,
    /// which `DemoTimeline` deliberately does not have.
    ///
    /// **Read per call rather than captured, because the install arrives on its own schedule.**
    /// `PlayerAppearances` exists for exactly this and already says why: *"Two settable properties,
    /// because there are genuinely two lifecycles"* — the demo can open before the archives or after
    /// them. Taking `Game.Classes` once, here, would cache whichever half happened to be missing at
    /// construction, and a demo opened first would show no corpses for its whole life.
    ///
    /// **Null draws nothing, and that is the honest answer rather than a fallback.** With no game
    /// folder there is no way to know which model a class wears — guessing `models/player/spy.mdl`
    /// from the class name would be this project inventing a path that the era it is decoding may
    /// not even use.
    /// </remarks>
    /// <remarks>
    /// **A supplier rather than the holder, which is Interface Segregation doing real work here.**
    /// What this needs is "a class table when one exists"; taking `PlayerAppearances` would drag in
    /// the weapon roles, the timeline and the log, and would make every test of the corpse wiring
    /// require a TF2 install to construct a `GameContent`. Production passes
    /// <c>() =&gt; appearances.Game?.Classes?.Model</c>, which is the same per-call read.
    /// </remarks>
    public Func<Func<int, string?>?>? ClassModels { get; set; }

    /// <summary>
    /// Where the econ item schema comes from, for the two wearable skips that need it.
    /// </summary>
    /// <remarks>
    /// **A supplier, and read per call, for the same reason <see cref="ClassModels"/> is** — the
    /// archives open on their own schedule and a demo opened first would otherwise keep a null
    /// schema for its whole life, quietly drawing cosmetics the engine drops.
    /// </remarks>
    public Func<ItemSchema?>? Items { get; set; }

    /// <summary>Which entities the cull accepted last frame, for the corpse fade only (B385).</summary>
    /// <remarks>
    /// **A different question from the interpolation list, and separating them is the point.** This was
    /// the same set — `MomentScene.PosedEntities` — serving both, and only one of the two ever wanted
    /// it. `ShouldInterpolate` asks `IsVisible()`, which is leaf-system membership and involves no
    /// frustum at all; the corpse fade asks `C_TFRagdoll::IsRagdollVisible`, which is
    /// <c>engine-&gt;IsBoxInViewCluster</c> and then <c>engine-&gt;CullBox</c> around a ±1 box at the
    /// corpse's origin (`c_tf_player.cpp:1350`). A frustum is exactly what that one needs, so it keeps
    /// getting one and the sampler stops getting one.
    ///
    /// **Still the PREVIOUS frame's cull, which the engine's is not** — `IsRagdollVisible` runs live in
    /// `ClientThink`. Filed as the remaining divergence in B385 rather than papered over: a corpse in
    /// its last second could expire one frame late.
    ///
    /// **A supplier read per call, for the same reason <see cref="ClassModels"/> is.** Null means no
    /// renderer has reported yet, and every corpse then fades on the long unseen timer, which is the
    /// answer a headless caller should get.
    /// </remarks>
    public Func<IReadOnlySet<int>?>? InView { get; set; }

    /// <summary>Where a model's <c>break</c> pieces come from — its gib list (B371).</summary>
    /// <remarks>
    /// **A supplier read per call, for the same reason <see cref="ClassModels"/> is**: the model
    /// carrying the list is opened on the archives' own schedule, so a source bound once would hold
    /// an empty answer for the life of the demo. Null until the renderer sets it, which is the
    /// state in which a gibbed corpse draws nothing at all.
    /// </remarks>
    public Func<string, IReadOnlyList<PhysicsBreakPiece>>? Gibs { get; set; }

    /// <summary>What each worn item hides, for a corpse's own <c>m_nBody</c> (B395).</summary>
    /// <remarks>
    /// **Read per call, for the reason every other supplier here is**: the item schema arrives with
    /// the archives, long after a demo can be opened, so a source given a table at construction
    /// would answer "no cosmetics hide anything" for the life of the demo. Null is the no-install
    /// answer and draws every part's first alternative.
    /// </remarks>
    public Func<IPlayerAppearance?>? Appearance { get; set; }

    /// <summary>The class model's part table, which turns a bodygroup name into an index.</summary>
    /// <remarks>
    /// **Its own supplier rather than a second use of <see cref="Appearance"/>**, because the two
    /// come from different owners on different clocks: the schema belongs to the install and the
    /// part table to the loaded model, exactly the split <see cref="Gibs"/> exists for.
    /// </remarks>
    public Func<IModelBodygroups?>? Bodygroups { get; set; }

    /// <summary>
    /// What the drawn host's shots made as they fired (D283 group G): tracers, impacts and arrows, the playthrough's to
    /// this host's tick. Not gated on a landing, unlike <see cref="LandedHost"/>: it is the whole history, read by window.
    /// </summary>
    public ClientShots? Shots => Playback?.Host.Entities?.TempEntities as ClientShots;

    /// <summary>
    /// The doors as the drawn host's entities stand (D283 group G): what a footstep's ground trace and a decal riding a door
    /// meet now.
    /// </summary>
    /// <param name="models">The map's models, or null with no map.</param>
    /// <returns>The doors; none without a host or a map.</returns>
    public SolidBrushEntities DoorsOn(IReadOnlyList<Content.Bsp.BspModel>? models) =>
        Playback?.Host is { Table: { } table } host && models is not null
            ? SolidBrushEntities.From(table, entity => host.Entities?.Get(entity)?.ModelPath, models)
            : SolidBrushEntities.None;

    /// <summary>The watcher's own cvars, read each frame — `tf_spectate_pyrovision` (B873 review 6, item 3); null for defaults.</summary>
    public Func<string, string?>? WatcherConVar { get; set; }

    /// <summary>`tf_spectate_pyrovision` as each update was played, for a TF weapon's translation (B873 review 6, item 3).</summary>
    private readonly ConVarPlayback _spectatePyrovision = new();

    /// <summary>The renders this source's playback made, for a test of the whole frame path (B873 review 13c).</summary>
    internal ConVarPlayback Played => _spectatePyrovision;

    /// <inheritdoc />
    /// <remarks>
    /// The cvar is read every frame, as `GetVisionFilterFlags` reads it (`c_tf_player.cpp:8083`): a console change takes
    /// effect at the next frame, with no decode (B873 review 6, item 3; review 5's re-decode is gone).
    /// </remarks>
    public VisionFrame? VisionFrameAt(double frameRead, double tick, long? hostFrame = null)
    {
        // **The host's own `OnRenderStart` computed this render's flags** (`cdll_client_int.cpp:2151`, D295), with the watcher's
        // cvar as its client read it there: a frame it drew reads them. Its props carry no update to replay.
        if (Playback is { Host: { VisionFlags: not null } host } && Drew(tick))
        {
            (int vision, int weaponVision) = host.RenderVision;
            return new VisionFrame(vision, weaponVision, _spectatePyrovision);
        }

        bool spectatePyrovision = LocalVisionHistory.IsTrue(WatcherConVar?.Invoke(SpectatePyrovision));

        // A timeline built without the install's facts computed no flags: no frame, so the scene falls back to the holiday.
        if (!timeline.LocalVision.Computed)
        {
            return null;
        }


        return timeline.LocalVision.FrameAt(frameRead, tick, spectatePyrovision, _spectatePyrovision, hostFrame);
    }

    /// <inheritdoc />
    /// <remarks>The cvar as read now, as a played frame's events find it.</remarks>
    public int? VisionPlayedBefore(SceneGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        return timeline.LocalVision.Computed
            ? timeline.LocalVision.PlayedBefore(fired.Tick, _playthrough).With(LocalVisionHistory.IsTrue(WatcherConVar?.Invoke(SpectatePyrovision))).Vision
            : null;
    }

    /// <summary>
    /// The flags a corpse took its gear's models with, whichever list drew it (D283 group F, B873): the drawn render's before
    /// its first tick, with the cvar as that render read it (<see cref="LocalVisionHistory.DrawnBefore"/>); none before the
    /// install computes them.
    /// </summary>
    /// <remarks>
    /// **Baked, as the engine bakes them, by the render that came before.** `CreateBoneAttachmentsFromWearables` copies the
    /// wearable's model NAME into a `C_EconWearableGib` (`c_tf_player.cpp:10219`, `:10232`), a `CEconEntity` with no
    /// overrides, so its own per-draw `ValidateModelIndex` keeps that model: a later vision change, or a later
    /// <c>tf_spectate_pyrovision</c>, never reaches it. The model is what the wearable's last validation chose, the draw of
    /// the render before. **A rewind or a jump makes that render again** (TF2 reloads and replays the file), so the answer is
    /// the drawn playback's since its last reload, with the cvar of its replay: nothing is kept across one.
    ///
    /// **One thread** (round 3): the presenter's frame thread is the only caller, through <see cref="PropsAt"/> after
    /// <see cref="VisionFrameAt"/> in each frame, and the HUD's <see cref="VisionPlayedBefore"/> runs on that thread too
    /// (<c>FramePresenter.Hud.cs</c>); the HUD's background step builds no vision. So neither takes a lock.
    /// </remarks>
    /// <param name="corpse">The corpse; one whose dead spy's `UpdateWearables` ran in its own frame (<see cref="SceneRagdoll.GearRevalidated"/>)
    /// takes that frame's render (D283 group F round 4).</param>
    /// <returns><c>g_nLocalPlayerVisionFlags</c> and <c>…WeaponsCheck</c>; 0 without the install's facts.</returns>
    public (int Vision, int WeaponVision) CorpseGearVision(SceneRagdoll corpse)
    {
        // A host's corpse carries the flags its host baked at its creation (D283 group G).
        if (corpse.GearVision is { } baked)
        {
            return baked;
        }

        if (!timeline.LocalVision.Computed)
        {
            return (0, 0);
        }

        return corpse.GearRevalidated
            ? timeline.LocalVision.DrawnAt(corpse.FirstTick, _spectatePyrovision)
            : timeline.LocalVision.DrawnBefore(corpse.FirstTick, _spectatePyrovision);
    }

    /// <summary><see cref="CorpseGearVision"/> as the delegate <see cref="PropsAt"/> hands on, made once.</summary>
    private Func<SceneRagdoll, (int Vision, int WeaponVision)>? _corpseGearVision;

    /// <summary>The playthrough's renders, never drawn: what a seek's HUD events found (B876).</summary>
    private readonly ConVarPlayback _playthrough = new();

    private const string SpectatePyrovision = LocalVisionFlags.SpectatePyrovision;

    /// <summary>The viewer's demo player, whose viewpoint places a point-of-view demo's recorder (B56, B442).</summary>
    /// <remarks>
    /// The same instance <c>TimelineEyes</c> holds, so the camera and the recorder's body read one
    /// <c>InterpolateViewpoint</c> per frame, as the engine's single <c>demoplayer</c> does. Null draws the
    /// recorder on his networked track like anyone else.
    /// </remarks>
    public DemoPlayer? Player { get; init; }

    /// <summary>
    /// The demo player being rebuilt as TF2's (D283), whose host draws the classes in <see cref="PlayedClasses"/>; null
    /// draws every class off the timeline.
    /// </summary>
    public DemoPlayback? Playback { get; init; }

    /// <summary>
    /// The transport's count of jumps (a seek, a scrub, a load: <c>PlaybackPresenter.Jumps</c>), read each frame: a change
    /// makes the frame a jump, which <see cref="Playback"/> replays to, where a played frame is one frame (B931). Null plays
    /// every frame.
    /// </summary>
    public Func<int>? Jumps { get; init; }

    /// <summary>The jump count when the last frame landed: a jump that waits on the walk is not taken until it lands.</summary>
    private int _jumps;

    /// <summary>The tick a playing show last ran the host to, exactly as asked, or null before the first: the frame drawn.</summary>
    private double? _asked;

    /// <summary>Whether a host frame is open (<see cref="HostFrame"/>).</summary>
    private bool _inHostFrame;

    /// <summary>The jump count this open host frame found waiting on the walk, or null: it waits for the rest of the frame.</summary>
    private int? _waitingThisFrame;

    /// <summary>Opens or closes one host frame, inside which every reader sees one moment (D270, round 8).</summary>
    /// <param name="open">True at the frame's start, false at its end.</param>
    /// <remarks>
    /// The walk runs on its own thread, so a jump its first reader found waiting (D284) could land at a later reader of the
    /// same frame: the bodies drawn off the timeline, the camera and the callouts off the host. The engine's frame shows one
    /// moment (`demo_gototick` lands inside one `_Host_RunFrame`), so the frame's first answer holds to its end. Outside a
    /// host frame (a test, a scrub on the window thread) every reader asks again.
    /// </remarks>
    public void HostFrame(bool open)
    {
        _inHostFrame = open;
        _waitingThisFrame = null;
    }

    /// <summary>
    /// Whether a seek is before its window: from its start until its window's first tick, its light ticks and the frames held
    /// meanwhile included. While true no show moves the host or takes the jump (D292); the seek path sets it.
    /// </summary>
    public bool SeekHolds { get; set; }

    /// <summary>
    /// Whether a seek is held before it begins (D292) and the host drew the frame shown (<see cref="Drew"/>), so its corpses
    /// are the host's too; a held frame the timeline drew keeps the timeline's (step 2a review 5).
    /// Not a begun seek's light ticks, which pose the timeline's (Sonnet, Fable, the lead, Gemini, step 2a reviews 3-4).
    /// </summary>
    public bool HoldsFrame { get; set; }

    /// <summary>
    /// Whether the host drew the frame shown at <paramref name="tick"/>: it has a frame, and the tick is within the whole tick
    /// up to the one it last landed (a moment past it in the same tick is not drawn yet; B944 reviews 3-5). A seek holds the
    /// host's frame only when this is so (D292; Fable, the lead, step 2a review 5).
    /// </summary>
    /// <param name="tick">The fractional tick shown.</param>
    /// <returns>Whether that frame is the host's.</returns>
    public bool Drew(double tick) =>
        Playback is { Host.Frame: not null } && _asked is { } last && tick <= last && tick >= Math.Floor(last);

    /// <summary>
    /// Whether a jump not yet landed would wait on the walk to land at <paramref name="tick"/> (D284), or already waited this
    /// host frame: the seek path holds the frame drawn while it would, as TF2's skip freezes the screen (D292).
    /// </summary>
    /// <param name="tick">The tick the jump would land at.</param>
    /// <returns>Whether the jump waits; false with no jump pending or no host.</returns>
    public bool JumpWaits(double tick) =>
        Playback is { } playback && Jumps?.Invoke() is { } jumps && jumps != _jumps &&
        (_waitingThisFrame == jumps || playback.WaitsFor(tick));

    /// <summary>
    /// The classes <see cref="Playback"/> draws: doors first (D283 step 5), then the projectiles whose client code is their
    /// base's spawn rules alone (step 6, group A), then the dynamic props, whose client code is `C_BaseAnimating`'s
    /// per-frame `FrameAdvance` under `C_DynamicProp`'s list flags (`c_props.cpp:104-117`; `C_BasePropDoor::OnDataChanged`
    /// moves only its physics shadow, `:150-163`), then the arrow family, whose `ClientThink` hides a dormant arrow
    /// (`c_tf_projectile_arrow.cpp:98-140`; the grappling hook's rope is not drawn), then the fireball, energy ring and arm
    /// orb, whose drawn state is the server's render mode and model as received (`tf_projectile_dragons_fury.cpp:65-70`,
    /// `tf_projectile_energy_ring.cpp:182-189`, `tf_weapon_mechanical_arm.cpp:586-596`). Their client-made temp entities,
    /// particles and the fireball's dynamic light are not drawn here. Then the players, posed by the host's anim state
    /// (`PlayPlayers`, which names the players still drawn off the timeline).
    /// </summary>
    public IReadOnlySet<string> PlayedClasses { get; init; } = new HashSet<string>(StringComparer.Ordinal)
    {
        PlayerClass,
        SolidBrushEntities.DoorClass,
        "CDynamicProp",
        "CBasePropDoor",
        "CTFProjectile_Rocket",
        "CTFProjectile_SentryRocket",
        "CTFProjectile_Flare",
        "CTFProjectile_EnergyBall",
        "CTFGrenadePipebombProjectile",
        "CTFProjectile_Jar",
        "CTFProjectile_JarMilk",
        "CTFProjectile_JarGas",
        "CTFProjectile_Cleaver",
        "CTFStunBall",
        "CTFBall_Ornament",
        "CTFProjectile_Arrow",
        "CTFProjectile_HealingBolt",
        "CTFProjectile_GrapplingHook",
        "CTFProjectile_BallOfFire",
        "CTFProjectile_EnergyRing",
        "CTFProjectile_MechanicalArmOrb",
    };

    /// <summary>
    /// Runs <see cref="Playback"/> to the drawn tick and moves each played class's prop to where its host entity is drawn.
    /// A paused frame draws the host's last received positions (B399, <see cref="DemoPlayback.DrawPaused"/>); a jump the
    /// walk has yet to reach keeps the timeline's (D284).
    /// </summary>
    private void Play(double tick, ICollection<SceneProp> into, bool interpolating)
    {
        if (into is not IList<SceneProp> drawn || !Advance(tick, interpolating) || Playback is not { } playback)
        {
            return;
        }

        for (int index = drawn.Count - 1; index >= 0; index--)
        {
            SceneProp prop = drawn[index];
            if (!PlayedClasses.Contains(prop.ClassName))
            {
                drawn[index] = HostModel(prop, playback.Host);
                continue;
            }

            // The host is the client's entity list: no entity of the prop's class at its index is nothing for TF2 to draw,
            // whatever the timeline's track holds (f12 `cp_process`: door 428's index taken by a `CSceneEntity` at 34486).
            // Only an entity `UpdateVisibility` put in the render list is drawn (`c_baseentity.cpp:1370`): an arrow's think
            // hides it client-side. A projectile's `DrawModel` draws nothing for its first moments (`ClientEntity.HidesItsModel`).
            if (playback.Host.Table?.TryGet(prop.EntityIndex, out EntityState? state) == true &&
                string.Equals(state.ClassName, prop.ClassName, StringComparison.Ordinal) &&
                playback.Host.Entities?.Get(prop.EntityIndex) is { HasRenderHandle: true } entity &&
                !entity.HidesItsModel(playback.Host.CurTime))
            {
                // The host ran this frame's `FrameAdvance` (`ClientEntityList.UpdateClientSideAnimations`), so the renderer
                // takes the cycle as drawn and advances nothing more.
                drawn[index] = HostModel(prop, playback.Host) with { Pose = entity.Placed(prop.Pose), ClientSideAnimated = false };
            }
            else
            {
                drawn.RemoveAt(index);
            }
        }
    }

    /// <summary>
    /// A prop whose model the host chooses (D295), whoever places it: a TF weapon, whose own `UpdateModelIndex`
    /// and `OnDataChanged` set it (`tf_weaponbase.cpp:3455-3484`, `c_basecombatweapon.cpp:157-164`), or an entity with
    /// per-draw choices (<see cref="ClientEntity.Vision"/>), which the scene resolves by this render's flags
    /// (<see cref="VisionFrameAt"/>). The host's entity of the prop's class at its index, or the prop unchanged.
    /// </summary>
    private static SceneProp HostModel(SceneProp prop, DemoHost host)
    {
        if (host.Entities?.Get(prop.EntityIndex) is not { } entity
            || !(entity.IsTfWeapon || entity.Vision is not null)
            || host.Table is not { } table
            || !table.TryGet(prop.EntityIndex, out EntityState? state)
            || !string.Equals(state.ClassName, prop.ClassName, StringComparison.Ordinal))
        {
            return prop;
        }

        string model = entity.ModelPath ?? string.Empty;
        return string.Equals(model, prop.ModelPath, StringComparison.Ordinal) && Equals(entity.Vision, prop.Vision)
            ? prop
            : prop with { ModelPath = model, Kind = ScenePropTrack.Classify(model), Vision = entity.Vision };
    }

    /// <summary>
    /// Runs <see cref="Playback"/> to the drawn tick, for every reader of the host's frame: whether the host draws it. The
    /// second reader of a frame finds the tick drawn, which `AdvanceTo` answers without playing. A paused show of the frame
    /// drawn holds it as TF2 draws one (<see cref="DemoPlayback.DrawPaused"/>, B399) and runs nothing; any other paused show
    /// is not the host's. A seek before its window (<see cref="SeekHolds"/>) holds the frame drawn the same way and takes no
    /// jump (D292). False while a jump waits on the walk (D284): the seek path holds before its window meanwhile, so only a
    /// seek wanted in one call draws the timeline then.
    /// </summary>
    private bool Advance(double tick, bool interpolating)
    {
        if (Playback is not { } playback)
        {
            return false;
        }

        // A jump (a seek, a scrub, a load) since the frame that last landed replays; a played frame is one frame (B931). A
        // jump the walk ahead has yet to reach waits until it does (D284) and stays a jump until then: taken as landed while
        // waiting, the next frame would run the whole distance as one frame (B931 review 1).
        int jumps = Jumps?.Invoke() ?? 0;
        bool jumped = jumps != _jumps;

        // **A seek before its window holds the frame drawn, as TF2's skip freezes the screen** (D292): no show moves the host
        // or takes the jump, playing or paused, so the window's first tick takes it. Asked at the frame drawn (a held frame's
        // camera, sounds and bodies), it is that frame, untouched; asked anywhere else (a light tick) it is not the host's.
        // Taken at the frame drawn, the jump would land where it started and the window would play the whole distance as one
        // frame (Sonnet, the lead, step 2a review 1).
        // Held as a paused frame is (Gemini, review 2): a frame played up to the jump would otherwise draw its released gates.
        if (SeekHolds)
        {
            if (!Drew(tick))
            {
                return false;
            }

            playback.DrawPaused(true);
            return true;
        }

        // **A paused show never moves the host** (D279: the viewer's pause plays nothing). It is the frame drawn, held as TF2
        // holds one, or it is not the host's. The frame drawn is from the whole tick of the tick last played to up to that
        // tick itself (a moment past it in the same tick is not drawn yet; Sonnet, review 5): a pause asks for the whole tick
        // (`ClientFrameTime.Of`; Sonnet, B944 review 1), and the host's own `DrawnTick` lands a hair short of a whole tick
        // through the float frame time (Sonnet, Fable, review 3; B954). Any other paused show, a
        // seek's model-decal replay, a jump while paused, reverse or forward play through a recorded pause, keeps the timeline's
        // as before the host drew a pause, and a jump stays pending for the playing show that takes it: which moment a
        // paused show is, the presenter knows and the reader does not, and four review rounds of reader rules each opened
        // another of its paths (B944 reviews 1-4, D269). The seek path, which owns that, replaces them (group G).
        if (!interpolating)
        {
            if (jumped || !Drew(tick))
            {
                return false;
            }

            playback.DrawPaused(true);
            return true;
        }

        // A playing show gives back a pause's hold first, whatever it then draws: a resume into a jump still waiting on the
        // walk would otherwise render the held positions (Gemini, B944 review 3).
        playback.DrawPaused(false);

        // A jump this frame's first reader found waiting waits for every later reader of the frame too (HostFrame).
        // Rendered later, with the gates the frame's own view decides (`DemoPlayback.Render`, after `SetUpViews`).
        if (_waitingThisFrame == jumps || !playback.AdvanceTo(tick, jumped))
        {
            _waitingThisFrame = _inHostFrame ? jumps : null;
            return false;
        }

        _jumps = jumps;
        _asked = tick;
        return true;
    }

    /// <summary>
    /// Puts each player the host holds where it draws him, with the eyes it sees through (step 5, `ClientEntityList.Placed`),
    /// and when <paramref name="posed"/> gives him the pose it left him in (D283 step 6, group A players, step 4). Every
    /// player the host has is posed by it, a custom model included. The recorder of a point-of-view demo is posed on his
    /// `EyeAngles()` (`ClientEntityList.LocalEyeAngles`, B936), built from the `pl.v_angle` the host's own demo player hands
    /// him (finding 68).
    /// </summary>
    /// <param name="tick">The drawn tick.</param>
    /// <param name="into">The timeline's players, replaced in place.</param>
    /// <param name="interpolating">False while paused, drawn at the host's last received positions (B399).</param>
    /// <param name="posed">Whether to hand over the pose too; the eye view reads none.</param>
    internal void PlayPlayers(double tick, ICollection<ScenePlayer> into, bool interpolating, bool posed = true)
    {
        if (!PlayedClasses.Contains(PlayerClass) || into is not IList<ScenePlayer> drawn || !Advance(tick, interpolating) ||
            Playback is not { Host.Entities: { } list } playback)
        {
            return;
        }

        for (int index = 0; index < drawn.Count; index++)
        {
            ScenePlayer player = drawn[index];
            if (playback.Host.Table?.TryGet(player.EntityIndex, out EntityState? state) == true &&
                string.Equals(state.ClassName, PlayerClass, StringComparison.Ordinal))
            {
                ScenePlayer placed = list.Placed(player);
                drawn[index] = posed && list.Get(player.EntityIndex)?.PlayerPose() is { } pose ? placed with { HostPose = pose } : placed;
            }
        }
    }

    /// <summary>
    /// The recorder's `EyeAngles()` on <paramref name="viewAngles"/>, his `pl.v_angle`: turned by his move parent's
    /// `EntityToWorldTransform` in the host (`ClientEntityList.EyeAngles`, B936), the frame landed first as
    /// <see cref="PlayPlayers"/> lands it: the frame drawn or paused (B399), whose `pl.v_angle` the view's own
    /// <c>ViewpointAt</c> hands in. A jump the walk has yet to reach, no host frame, or no local player in it gives the
    /// angles themselves; a viewer seek holds the last frame landed instead while its jump waits (D292, <see cref="SeekHolds"/>).
    /// </summary>
    /// <param name="tick">The drawn frame's playback position.</param>
    /// <param name="viewAngles">His `pl.v_angle` this frame.</param>
    /// <param name="interpolating">False while paused.</param>
    /// <returns>His eyes in the world.</returns>
    internal (float Pitch, float Yaw, float Roll) RecorderEyeAngles(
        double tick, (float Pitch, float Yaw, float Roll) viewAngles, bool interpolating) =>
        Advance(tick, interpolating) && Playback is { Host.Entities: { } list } && list.Get(list.LocalPlayer) is { } local
            ? ClientEntityList.EyeAngles(local, viewAngles)
            : viewAngles;

    private const string PlayerClass = "CTFPlayer";

    /// <summary>
    /// A viewmodel as the host animated it this frame (D283 step 6, group A players, step 5): its sequence, rate and the cycle
    /// `C_BaseViewModel::Interpolate` left, once the host has landed on <paramref name="tick"/> and holds the same model in
    /// that slot. Handing it over is its draw, whose `STUDIO_RENDER` tail catches its parity up
    /// (`c_baseviewmodel.cpp:364-369`).
    /// </summary>
    /// <param name="held">The timeline's viewmodel.</param>
    /// <param name="tick">The drawn tick.</param>
    /// <returns>The host's, or <paramref name="held"/> where the host has none to give.</returns>
    internal SceneViewmodel HostViewmodel(SceneViewmodel held, int tick)
    {
        if (Playback is not { Host: { Entities: { } list } host } || host.PlaybackTick != tick ||
            held.EntityIndex is not { } index || list.Get(index) is not { IsViewModel: true } entity ||
            !string.Equals(entity.ModelPath, held.ModelPath, StringComparison.OrdinalIgnoreCase))
        {
            return held;
        }

        entity.ViewModelDrawn();
        return held with { Sequence = entity.Sequence, PlaybackRate = entity.PlaybackRate, HostCycle = entity.CurrentCycle };
    }

    /// <summary>
    /// The host the HUD reads once it has landed on <paramref name="tick"/> (D283 group B): its entities' frame state
    /// (<see cref="DemoHost.Frame"/>) and what its messages left. Null where it has not, which leaves the timeline's record.
    /// </summary>
    /// <param name="tick">The HUD's tick.</param>
    /// <returns>The host, or null.</returns>
    public DemoHost? LandedHost(int tick) =>
        Playback is { Host: { Frame: not null } host } && host.PlaybackTick == tick ? host : null;

    /// <summary>Every drawn player's anim-state feet, turned per frame: the recorder's from the viewpoint (B450), the rest from their drawn eyes (B750).</summary>
    private readonly PlayerFeet _playerFeet = new();

    /// <inheritdoc />
    public float IntervalPerTick => timeline.IntervalPerTick;

    /// <inheritdoc />
    public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
    {
        // The viewpoint first: it advances the host, whose inputs prediction then reads once landed (D283 group E).
        // The recorder's velocity and ground are what the landed host's prediction left on him (D283 group G); where no
        // host has landed he keeps the packet's, as prediction is the host's alone.
        Core.Container.RecordedView? viewpoint = ViewpointAt(tick, interpolating);
        PredictedMotion? motion = LandedHost((int)Math.Floor(tick)) is { Entities: { } list } ? list.LocalMotion : null;
        timeline.PlayersAt(tick, into, interpolating, viewpoint, _playerFeet, motion, Clock);
        PlayPlayers(tick, into, interpolating);
    }

    /// <summary>
    /// The frame's `InterpolateViewpoint` answer from the client's one `demoplayer` (finding 68): the host's frame drawn or
    /// paused (B399); <see cref="Player"/>'s where the host does not draw it (a jump the walk has yet to reach, D284).
    /// </summary>
    /// <param name="tick">The drawn tick.</param>
    /// <param name="interpolating">False while paused.</param>
    /// <returns>The viewpoint, or null where the engine sets none.</returns>
    internal Core.Container.RecordedView? ViewpointAt(double tick, bool interpolating = true) =>
        Advance(tick, interpolating) && Playback is { } playback ? playback.Host.Viewpoint : Player?.InterpolateViewpoint(tick);

    /// <inheritdoc />
    /// <remarks>
    /// The timeline's own sampler, never the viewpoint, prediction or carried feet <see cref="PlayersAt"/> reads, whose
    /// caches the scan would reset. **A viewed recorder still moves as the frame moves him** (B584, batch-31 review 7):
    /// his speed is <c>LocalPlayer</c>'s, the velocity a landed host's prediction left on him or the networked one, and
    /// whether he is viewed is <see cref="DemoPlayer.ViewsAt"/>; read off his track instead, the scan judged him on
    /// differenced positions and could break an activity the frame never left. A tick no host has landed on has no
    /// prediction since prediction became the host's alone (D283 group G, 3b); the scan goes in step 4.
    /// </remarks>
    public ScenePlayer? ActivityPlayerAt(double tick, int entityIndex)
    {
        int whole = (int)Math.Floor(tick);

        return entityIndex == timeline.RecorderEntityIndex && Player?.ViewsAt(whole) == true
            ? timeline.PlayerAt(tick, entityIndex, recorderViewed: true, LandedHost(whole)?.Entities?.LocalMotion?.Velocity)
            : timeline.PlayerAt(tick, entityIndex);
    }

    /// <inheritdoc />
    public void FrameStart(double lastRead, double frameTick) => timeline.FrameStart(lastRead, frameTick);

    /// <inheritdoc/>
    public SavedFeet? SaveFeet() => _playerFeet.Save();

    /// <inheritdoc/>
    /// <remarks>
    /// **And the view's bone setups forgotten** (B876 review 7 E): a seek's window sets them up again as playing through it
    /// would (each is remembered for less than the window), where a setup kept from after the target would judge the window's
    /// samples against a frame the playthrough never drew. Made again at the next report, as a new source's.
    /// </remarks>
    public void RestoreFeet(SavedFeet? saved)
    {
        _playerFeet.Restore(saved);
        _setups = null;
    }

    /// <summary>
    /// The drawing view's bone setups (B878), made at the first report: until then nothing has said what is drawn, and a
    /// reader that never reports samples as before.
    /// </summary>
    private BoneSetups? _setups;

    /// <inheritdoc />
    public void BonesSetUp(IReadOnlySet<int> entities, double tick)
    {
        _setups ??= new BoneSetups();
        timeline.NoteBonesSetUp(_setups, entities, tick);
    }

    /// <inheritdoc />
    public void PropsAt(
        double tick,
        ICollection<SceneProp> into,
        int? viewEntity = null,
        bool interpolating = true)
    {
        ArgumentNullException.ThrowIfNull(into);

        timeline.PropsAt(tick, into, viewEntity, interpolating, _setups, Clock);
        Play(tick, into, interpolating);
        InformOccupants(tick, into);

        // **A rewind forgets every corpse's timer**, for the reason `DemoTimeline.PropsAt`
        // rebuilds its whole sample on one: state carried across frames is wrong the moment the
        // clock runs backwards, and a corpse expired on the way forward would otherwise be
        // missing from a scrub back past its own death (D131).
        bool rewound = tick < _lastTick;

        // **Recorded whether or not there are corpses to fade** (B389). It was assigned inside the
        // `ClassModels` branch, so a caller without a class list left it at zero for ever — and
        // `OnNewModel` now uses it to say WHICH occupant of a reused slot the model resolved for.
        // A tick that never advances would send every stamp to whichever track happens to be alive
        // at zero, silently.
        _lastTick = tick;

        // **Temp models are drawn by the client like any studio model**, so they join the props after the timeline's.
        if (Shots?.Arrows is { Count: > 0 } arrows)
        {
            BoltImpacts.Fill(arrows, tick, timeline.IntervalPerTick, into, Clock);
        }

        // **After, because `PropsAt` clears the buffer first.** Corpses are not prop tracks and
        // never reach that walk — see `RagdollProps` for why the layering puts them here.
        if (ClassModels?.Invoke() is { } classes)
        {
            if (rewound)
            {
                _fade.Rewound();
            }

            // **`interpolate` IS the previous frame's visible set** — the interface says so, and
            // both uses come from the same place in the engine: `g_InterpolationList` membership
            // and `IsRagdollVisible` are each gated on what the last render could see. Reusing it
            // is not a shortcut but the avoidance of a second copy that the presenter would have to
            // remember to set, which is precisely the wiring this project has shipped unset three
            // times. Null is the first frame, where treating every corpse as unseen is right: their
            // timers have only just started.
            RagdollProps.Fill(
                CorpsesAt(),
                tick,
                classes,
                into,
                _fade,
                InView?.Invoke(),
                Items?.Invoke(),
                Gibs,
                timeline.IntervalPerTick,

                // **Both or neither** (B395). A corpse's `m_nBody` needs the item schema's view of
                // what each cosmetic hides AND the model's own part table to turn a name into an
                // index; one without the other answers nothing, so they are asked for together
                // and `BodyAtDeath` treats either being null as "no install".
                Appearance?.Invoke(),
                Bodygroups?.Invoke(),
                timeline.RecorderEntityIndex,
                Clock,
                _corpseGearVision ??= CorpseGearVision);
        }
    }

    /// <summary>
    /// The corpses drawn (D283 group F): those the host's entity list has created (<see cref="DemoHost.Corpses"/>) once it has
    /// read anything, whether or not it stands on the drawn tick — past `dem_stop`, a frame held across a tick, a step back
    /// inside one; the timeline's only before any host has (a seek's own host is group G's). Every per-frame reader takes
    /// this one list — the drawn bodies, the blood, the death camera, the freeze cam's callouts — and the decapitation sound
    /// is held to it (`DecapitationSounds.Kept`), because a host frame spanning ticks builds only what its entity list holds
    /// at its end: a corpse made and deleted inside one is a placeholder there, ending before it starts, with the player and
    /// feign death it was made with, which the timeline built in full. Only
    /// the whole-demo corpse record stays on the timeline (<see cref="RecordedCorpses"/>, D181), which is above Valve. A jump
    /// the host has yet to land (D284) keeps the timeline's, as the props do, rather than the stale list it jumped from (D270),
    /// except while a seek is held before it begins (<see cref="HoldsFrame"/>, D292), whose frame drawn is the host's (Fable,
    /// step 2a review 2); a begun seek's light ticks keep the timeline's (reviews 3-4).
    /// </summary>
    /// <returns>The corpses.</returns>
    public IReadOnlyList<SceneRagdoll> CorpsesAt() =>
        Playback is { Host: { Frame: not null } host } && (HoldsFrame || (Jumps?.Invoke() ?? 0) == _jumps) ? host.Corpses.All : timeline.Corpses;

    /// <summary>Every body the demo's corpses simulate as, from the same suppliers <see cref="PropsAt"/> draws them with (D181).</summary>
    /// <returns>The corpses and gibs, or none when there is no class table yet.</returns>
    public IReadOnlyList<RecordedCorpse> RecordedCorpses() =>
        ClassModels?.Invoke() is { } classes
            ? RagdollProps.Recorded(
                timeline.Corpses,
                classes,
                Items?.Invoke(),
                Gibs,
                timeline.IntervalPerTick,
                Appearance?.Invoke(),
                Bodygroups?.Invoke(),
                timeline.Clock)
            : [];

    /// <inheritdoc />
    public int? RoundStateAt(double tick) =>
        LandedHost((int)Math.Floor(tick)) is { Frame: { } frame } ? frame.RoundState : timeline.RoundStateAt(tick);

    /// <inheritdoc />
    public int HolidayVisionFlagsAt(double tick)
    {
        int at = (int)Math.Floor(tick);
        DemoHost? host = LandedHost(at);

        return TfHolidays.IsHalloweenOrFullMoonActive(
            (host?.ConVars ?? timeline.ServerConVarsAt(at)).Value,
            (host?.Frame?.Rules ?? timeline.RulesAt(at)).MapHolidayType,
            TfHolidays.WatcherClock)
            ? VisionVisibility.HalloweenFlag
            : 0;
    }

    /// <summary>`TF_IsHolidayActive( kHoliday_Christmas )` at a tick: the server's ConVars and rules as of it (B848).</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="tick">The tick asked about.</param>
    /// <returns>Whether Christmas is active then, by the server or the watcher's calendar.</returns>
    public static bool ChristmasActiveAt(DemoTimeline timeline, int tick)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        return TfHolidays.IsChristmasActive(
            timeline.ServerConVarsAt(tick).Value, timeline.RulesAt(tick).MapHolidayType, TfHolidays.WatcherClock);
    }

    /// <summary>`IsFixedWeaponSpreadEnabled()` for a shot at a tick (`tf_fx_shared.cpp:415-434`), B848.</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="tick">The shot's tick.</param>
    /// <returns>Whether the shot's pellets take the fixed pattern.</returns>
    /// <remarks>`GetInt`, so 0.5 is off and `1 x` on (B823 review 1, Fable). The weapon attribute branch is dead for a
    /// demo's shot, which `FX_FireBullets` runs with no weapon.</remarks>
    public static bool FixedWeaponSpreadAt(DemoTimeline timeline, int tick)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        return FixedWeaponSpreadFor(timeline.RulesAt(tick).MatchGroup, timeline.ServerConVarsAt(tick).GetBool("tf_use_fixed_weaponspreads"));
    }

    /// <summary>
    /// The match group's word over `tf_use_fixed_weaponspreads`: `BUsesFixedWeaponSpread()` wherever
    /// `GetMatchGroupDescription` finds a description (`tf_fx_shared.cpp:419-423`). The ladder description sets it
    /// (`tf_match_description_comp.cpp:42`), registered for 6v6 ladder (2, `:224`) and inherited by the event placeholder
    /// (8, `:226-266`); MvM (0, 1) and casual 12v12 (7) keep the base's false (`tf_match_description.h:167`). Any other
    /// group has no description, so the ConVar stands.
    /// </summary>
    /// <param name="matchGroup">`m_nMatchGroupType`.</param>
    /// <param name="conVar">`tf_use_fixed_weaponspreads`.</param>
    /// <returns>Whether fixed spread is on.</returns>
    public static bool FixedWeaponSpreadFor(int matchGroup, bool conVar) => matchGroup switch
    {
        2 or 8 => true,
        0 or 1 or 7 => false,
        _ => conVar,
    };

    /// <inheritdoc />
    public int HalloweenScenarioAt(double tick) =>
        (LandedHost((int)Math.Floor(tick))?.Frame?.Rules ?? timeline.RulesAt((int)Math.Floor(tick))).HalloweenScenario;

    /// <inheritdoc />
    public IReadOnlyList<SceneDormantPlayer> DormantPlayersAt(double tick) => timeline.DormantPlayersAt((int)Math.Floor(tick));

    /// <inheritdoc />
    public bool IsDormantAt(int entity, double tick) => timeline.Dormancy.IsDormant(entity, (int)Math.Floor(tick));

    /// <inheritdoc />
    public int? DormantSinceAt(int entity, double tick) => timeline.Dormancy.DormantSince(entity, (int)Math.Floor(tick));

    /// <inheritdoc />
    public int? Recorder => timeline.RecorderEntityIndex;

    /// <inheritdoc />
    /// <remarks>The playthrough's on every path, a seek's included (D270, above Valve).</remarks>
    public ClientClock Clock => timeline.Clock;

    /// <inheritdoc />
    public void ViewerPause(int? resumedAt) => timeline.ViewerResumedAt = resumedAt;

    /// <inheritdoc />
    /// <remarks>Stepped from the recorded ticks on every path, so a seek's is a playthrough's (D270).</remarks>
    public float? LocalChargeGlowAt(double tick, Func<ScenePlayer, bool>? weaponCrits) =>
        _localChargeGlow.At(
            tick,
            _localAt ??= at => PlayerLookup.Of(timeline.PlayersAt(at), timeline.RecorderEntityIndex),
            _packetTimeAt ??= ChargePacketTimeAt,
            _frameTimeAt ??= ChargeFrameTimeAt,
            weaponCrits);

    /// <summary>The packet curtime <see cref="LocalChargeGlowAt"/> steps `UpdateChargeMeter` on; public so a probe prints the value used.</summary>
    public float ChargePacketTimeAt(double tick) => timeline.PacketTimeAt((int)tick);

    /// <summary>The frame curtime <see cref="LocalChargeGlowAt"/> binds the proxy at; public so a probe prints the value used.</summary>
    public float ChargeFrameTimeAt(double tick) => (float)(timeline.CurTickAt(tick) * timeline.IntervalPerTick);

    /// <summary>The local player's cool-down, kept from frame to frame.</summary>
    private readonly LocalChargeGlow _localChargeGlow = new();

    /// <summary>The local player on a tick, which <see cref="LocalChargeGlowAt"/> hands on, made once rather than each frame.</summary>
    private Func<int, ScenePlayer?>? _localAt;

    /// <summary>A packet's curtime on the frame clock's base, which <see cref="LocalChargeGlowAt"/> hands on, made once.</summary>
    private Func<double, float>? _packetTimeAt;

    /// <summary>The frame's curtime at a moment — the client clock the HUD reads too — which <see cref="LocalChargeGlowAt"/> hands on, made once.</summary>
    private Func<double, float>? _frameTimeAt;

    /// <inheritdoc/>
    /// <remarks>The landed host's last `net_Tick` once it has reached the tick (D283 group B), the timeline's record otherwise.</remarks>
    public float ServerTimeAt(double tick)
    {
        int whole = (int)Math.Floor(tick);

        return LandedHost(whole) is { Frame: { } frame }
            ? (float)(((frame.ServerTick ?? whole) + (tick - whole)) * timeline.IntervalPerTick)
            : timeline.ServerTimeAt(tick);
    }

    /// <inheritdoc/>
    public SceneProp? HiddenPropAt(int entity, double tick) => timeline.HiddenPropAt(entity, tick);

    /// <inheritdoc/>
    /// <remarks>The occupant covering the tick (<see cref="DemoTimeline.TrackFor(int, double)"/>), dormant or no-draw included.</remarks>
    public string? ModelAt(int entity, double tick) => timeline.TrackFor(entity, tick)?.FactsAt(tick).ModelPath;

    /// <inheritdoc/>
    public IReadOnlyList<PrecacheArrival> Precached => timeline.Precached;

    /// <inheritdoc />
    public void OnNewModel(
        int entityIndex, int serial, string model, IReadOnlyList<bool> looping, bool staticProp,
        Func<int, bool>? sequenceLoops = null)
    {
        // **The occupant of that slot at the frame being drawn, not whichever was written last**
        // (B389). An edict index does not name a track: the engine recycles slots, so
        // `TrackFor(entityIndex)` hands back the LAST object to hold the index and a model resolving
        // mid-match stamped a track that will not exist for another twenty thousand ticks. The same
        // lookup produced B375's invisible rocket trails and B389's probe reporting a player for a
        // door — it fails by answering, never by throwing.
        //
        // **No fallback to the index-only lookup when nothing is alive.** A model resolves during a
        // frame, so if no occupant of the slot covers that frame then nothing of that entity is being
        // drawn and there is no track this belongs to — a guess would be the failure again with an
        // extra step (`docs/memory/fallbacks-do-not-make-guesses-safe.md`).
        //
        // **A drawn model states the flags and nothing else, and only for a track the build named no model for** (B870,
        // D294; `ScenePropTrack.Describe`): the history's resize is `OnNewModel`'s, which
        // the build ran inside the update that set the model. Resizing here, at view time, seeded the end of the
        // recording after entries that arrived later. `Describe` keys it by the model DRAWN (D294 review 4): the build's
        // `FactsUnknown` names the pointer, which for a TF weapon is its item's world model, not the wire's.
        //
        // **Kept for its object whether or not a track covers the frame** (D294 review 7): the model set reports once, so a
        // report dropped here, or overwritten by another object's in the same slot, is never heard again.
        ModelFacts facts = new(looping, staticProp, sequenceLoops);

        _modelFacts[(entityIndex, serial)] = (model, facts);

        if (timeline.TrackFor(entityIndex, _lastTick) is { } track && track.Continues(serial))
        {
            Inform(track, model, facts);
        }
    }

    /// <summary>
    /// Each object's last report (B726), by slot and serial: the model the view drew, and its facts.
    /// </summary>
    /// <remarks>
    /// **The object, not a path** (D294 reviews 5-7): the engine runs `OnNewModel` on an entity, which it identifies by
    /// index and serial (`C_BaseEntity::Init( entnum, iSerialNum )`, `c_baseentity.cpp:1088`). A new serial is reported by
    /// the model set itself (`Occupy`, B727); what is left for the source is another track of the same object, which the
    /// model set cannot see, as a re-entry may make. Matched by a source path, a weapon's wire model and the item drawn
    /// from it were two strings that had to agree. One entry per object drawn, for the source's life; each holds its
    /// model's flags and a closure over the model, so an unloaded model stays referenced until the demo closes.
    /// </remarks>
    private readonly Dictionary<(int Entity, int Serial), (string Drawn, ModelFacts Facts)> _modelFacts = [];

    /// <summary>The tracks told about a model, by a report or by <see cref="InformOccupants"/>.</summary>
    private readonly HashSet<ScenePropTrack> _informed = [];

    /// <summary>The occupant each slot was last seen with, so a frame asks <c>TrackFor</c> only when it may have changed.</summary>
    private readonly Dictionary<int, ScenePropTrack> _occupants = [];

    /// <summary>Tells every drawn track never told a model its object's last report (B726).</summary>
    /// <remarks>
    /// **The engine runs `OnNewModel` on each new entity** (`c_baseanimating.cpp:1124-1178`), which the model set reports
    /// for each new serial itself (B727). A second track of the same object, which the model set sees as the same entity,
    /// would otherwise never be told and would blend its cycle with the no-model answer. **One frame late**: this runs after the frame's
    /// sample, and the engine tells the entity before its first `Interpolate`; that first frame of a track holds one sample,
    /// where the flag makes no difference.
    ///
    /// **Only a track never told** (D294 review 7): a told track of the same object may draw another model than the last
    /// report (a caber before and after it is spent), and a change of model on a drawn track is reported by the model set
    /// itself, whose last path for the slot then differs. That holds going back too, because every backward move rebuilds
    /// and `ForgetEntities` clears the model set's last paths (D294 review 8). The track found is the prop's object: the
    /// report is keyed by the prop's serial, and one track of a slot is `Alive` at a tick, the bound its sample applies.
    /// </remarks>
    private void InformOccupants(double tick, ICollection<SceneProp> drawn)
    {
        if (_modelFacts.Count == 0)
        {
            return;
        }

        foreach (SceneProp prop in drawn)
        {
            if (!_modelFacts.TryGetValue((prop.EntityIndex, prop.SerialNumber), out (string Drawn, ModelFacts Facts) reported))
            {
                continue;
            }

            if (!_occupants.TryGetValue(prop.EntityIndex, out ScenePropTrack? track) || !track.Alive(tick))
            {
                if (timeline.TrackFor(prop.EntityIndex, tick) is not { } alive)
                {
                    continue;
                }

                _occupants[prop.EntityIndex] = track = alive;
            }

            if (!_informed.Contains(track))
            {
                Inform(track, reported.Drawn, reported.Facts);
            }
        }
    }

    /// <summary>One track told one drawn model's flags (B870: never its history's shape).</summary>
    private void Inform(ScenePropTrack track, string model, ModelFacts facts)
    {
        track.Describe(model, facts.PoseParameterLoops, facts.StaticProp, facts.SequenceLoops);
        _informed.Add(track);
    }

    /// <summary>When each corpse expires — <c>C_TFRagdoll::ClientThink</c>'s rule.</summary>
    private readonly RagdollFade _fade = new(timeline.IntervalPerTick);

    /// <summary>The last tick asked for, so a rewind can be noticed.</summary>
    private double _lastTick;
}

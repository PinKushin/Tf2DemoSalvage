using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>An open demo as the scene draws it: TF2's demo player, moved to the frame shown and read where it stands (D283).</summary>
/// <param name="playback">The demo player, whose <see cref="DemoPlayback.Host"/> is the client: its entity list, its clocks, its HUD.</param>
/// <param name="preRead">What the open read of the whole file: its first and last ticks, its interval, whether it carries a camera.</param>
/// <remarks>
/// The one object a presenter holds for "the demo that is open": its identity is the demo's, and <see cref="Run"/> is the one
/// place the frame's tick moves the host.
/// </remarks>
public sealed class DemoMoments(DemoPlayback playback, DemoPreRead preRead) : IMomentSource
{
    /// <summary>The demo player.</summary>
    public DemoPlayback Playback { get; } = playback;

    /// <summary>
    /// The client as the frame drawn left it, or null before its first packet's entities. The object changes on every landing
    /// (<see cref="DemoPlayback"/>), so it is read fresh.
    /// </summary>
    public DemoHost? Host => Playback.Host is { Frame: not null } host ? host : null;

    /// <inheritdoc />
    public float IntervalPerTick { get; } =
        preRead.IntervalPerTick > 0f ? preRead.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick;

    /// <summary>The playback tick the first packet is read on.</summary>
    public int FirstTick { get; } = preRead.FirstTick;

    /// <summary>The transport's end (<see cref="DemoPreRead.StopTick"/>).</summary>
    public int StopTick { get; } = preRead.StopTick;

    /// <summary><c>gpGlobals->maxClients</c>.</summary>
    public int MaxClients { get; } = preRead.MaxClients;

    /// <summary><c>engine->IsHLTV()</c>.</summary>
    public bool IsSourceTv { get; } = preRead.IsSourceTv;

    /// <summary>Whether the recording carries a camera of its own (<see cref="DemoPreRead.HasRecordedView"/>).</summary>
    public bool HasRecordedView { get; } = preRead.HasRecordedView;

    /// <inheritdoc />
    public IReadOnlyList<PrecacheArrival> Precached { get; } = preRead.Precached;

    /// <summary>The names of the server's classes (<see cref="DemoPreRead.ServerClasses"/>).</summary>
    public IReadOnlySet<string> ServerClasses { get; } = preRead.ServerClasses;

    /// <summary>
    /// Where the class table a corpse's model is derived from comes from, or null to draw none.
    /// </summary>
    /// <remarks>
    /// `DT_TFRagdoll` is `NOBASE` and sends no model index, so the client derives the path from `m_iClass` through
    /// `scripts/playerclasses/*.txt` (`c_tf_player.cpp:689-696`). That needs the install, which can open before the demo or
    /// after it, so this and every supplier below is read per call. Null draws nothing: guessing a path would invent one.
    /// </remarks>
    public Func<Func<int, string?>?>? ClassModels { get; set; }

    /// <summary>Where the econ item schema comes from, for the two wearable skips that need it.</summary>
    public Func<ItemSchema?>? Items { get; set; }

    /// <summary>What each item's own `GetSkin()` says, for a corpse's gear (B1002); null before the install.</summary>
    public Func<ItemSkin?>? Skins { get; set; }

    /// <summary>Which entities the cull accepted last frame, for the corpse fade only (B385).</summary>
    /// <remarks>
    /// `C_TFRagdoll::IsRagdollVisible` is <c>engine-&gt;IsBoxInViewCluster</c> and then <c>engine-&gt;CullBox</c> around a ±1
    /// box at the corpse's origin (`c_tf_player.cpp:1350`). **Still the PREVIOUS frame's cull, which the engine's is not**:
    /// filed as B385's remaining divergence. Null means no renderer has reported yet, and every corpse then fades on the long
    /// unseen timer.
    /// </remarks>
    public Func<IReadOnlySet<int>?>? InView { get; set; }

    /// <summary>`cl_ragdoll_forcefade`, the watcher's own; null is off, as shipped.</summary>
    public Func<bool>? ForcesCorpseFade { get; set; }

    /// <summary>Where a model's <c>break</c> pieces come from: its gib list (B371). Null draws a gibbed corpse as nothing.</summary>
    public Func<string, IReadOnlyList<PhysicsBreakPiece>>? Gibs { get; set; }

    /// <summary>What each worn item hides, for a corpse's own <c>m_nBody</c> (B395).</summary>
    public Func<IPlayerAppearance?>? Appearance { get; set; }

    /// <summary>The class model's part table, which turns a bodygroup name into an index: the loaded model's, not the install's.</summary>
    public Func<IModelBodygroups?>? Bodygroups { get; set; }

    /// <summary>What the host's shots made as they fired: tracers, impacts and arrows, the whole history, read by window.</summary>
    public ClientShots? Shots => ShotsOf(Host);

    /// <summary><see cref="Shots"/> of any host.</summary>
    /// <param name="host">The host, or null.</param>
    /// <returns>Its shots; null with no host.</returns>
    public static ClientShots? ShotsOf(DemoHost? host) => host?.Entities?.TempEntities as ClientShots;

    /// <summary>Every one-shot temp entity the host fired, each at its fire tick, read by window like <see cref="Shots"/>.</summary>
    public EffectFeeds? Effects => Host?.Effects;

    /// <summary>The doors as the host's entities stand: what a footstep's ground trace and a decal riding a door meet now.</summary>
    /// <param name="models">The map's models, or null with no map.</param>
    /// <returns>The doors; none without a host or a map.</returns>
    public SolidBrushEntities DoorsOn(IReadOnlyList<Content.Bsp.BspModel>? models) => DoorsOf(Host, models);

    /// <summary><see cref="DoorsOn"/> of any host.</summary>
    /// <param name="host">The host, or null.</param>
    /// <param name="models">The map's models, or null with no map.</param>
    /// <returns>The doors; none without a host or a map.</returns>
    public static SolidBrushEntities DoorsOf(DemoHost? host, IReadOnlyList<Content.Bsp.BspModel>? models) =>
        host is { Table: { } table } && models is not null
            ? SolidBrushEntities.From(table, entity => host.Entities?.Get(entity)?.ModelPath, models)
            : SolidBrushEntities.None;

    /// <summary>
    /// The transport's count of jumps (a seek, a scrub, a load: <c>PlaybackPresenter.Jumps</c>), read each frame: a change
    /// makes the frame a jump, which <see cref="Playback"/> replays to, where a played frame is one frame (B931). Null plays
    /// every frame.
    /// </summary>
    public Func<int>? Jumps { get; set; }

    /// <summary>The jump count when the last frame landed: a jump that waits on the walk is not taken until it lands.</summary>
    private int _jumps;

    /// <summary>The tick a playing show last ran the host to, exactly as asked, or null before the first: the frame drawn.</summary>
    private double? _asked;

    /// <summary>The tick shown: <see cref="_asked"/>, or the whole tick a pause then holds it at (`ClientFrameTime.Of`).</summary>
    private double _shown;

    /// <summary>Whether a host frame is open (<see cref="HostFrame"/>).</summary>
    private bool _inHostFrame;

    /// <summary>The jump count this open host frame found waiting on the walk, or null: it waits for the rest of the frame.</summary>
    private int? _waitingThisFrame;

    /// <summary>Opens or closes one host frame, inside which every reader sees one moment (D270, round 8).</summary>
    /// <param name="open">True at the frame's start, false at its end.</param>
    /// <remarks>
    /// The walk runs on its own thread, so a jump the frame first found waiting (D284) could land at a later show of the same
    /// frame. The engine's frame shows one moment (`demo_gototick` lands inside one `_Host_RunFrame`), so the frame's first
    /// answer holds to its end. Outside a host frame (a test, a scrub on the window thread) every show asks again.
    /// </remarks>
    public void HostFrame(bool open)
    {
        _inHostFrame = open;
        _waitingThisFrame = null;
    }

    /// <summary>
    /// Whether a seek is before its pre-roll: from its start until its first tick, the frames held meanwhile included. While
    /// true no show moves the host or takes the jump (D292); the seek path sets it.
    /// </summary>
    public bool SeekHolds { get; set; }

    /// <summary>
    /// Whether a jump not yet landed would wait on the walk to land at <paramref name="tick"/> (D284), or already waited this
    /// host frame: the seek path holds the frame drawn while it would, as TF2's skip freezes the screen (D292).
    /// </summary>
    /// <param name="tick">The tick the jump would land at.</param>
    /// <returns>Whether the jump waits; false with no jump pending.</returns>
    public bool JumpWaits(double tick) =>
        Jumps?.Invoke() is { } jumps && jumps != _jumps && (_waitingThisFrame == jumps || Playback.WaitsFor(tick));

    /// <summary>
    /// Waits until a jump not yet landed can land at <paramref name="tick"/>, for a seek wanted in one call: `demo_gototick`
    /// returns with its target reached (D292).
    /// </summary>
    /// <param name="tick">The tick the jump lands at.</param>
    public void AwaitJump(double tick)
    {
        if (JumpWaits(tick))
        {
            Playback.AwaitWalk(tick);
            _waitingThisFrame = null;
        }
    }

    /// <summary>
    /// Runs the host to the drawn tick. A second show of the same tick finds it drawn, which `AdvanceTo` answers without
    /// playing.
    /// </summary>
    /// <param name="tick">The moment.</param>
    /// <param name="playing">
    /// False while the viewer pauses: nothing plays and the frame drawn holds (<see cref="DemoPlayback.DrawPaused"/>, B399,
    /// D279). A jump taken while paused is the seek path's, whose window plays.
    /// </param>
    /// <remarks>
    /// **A seek before its pre-roll holds the frame drawn, as TF2's skip freezes the screen** (D292): no show moves the host or
    /// takes the jump, playing or paused, so the pre-roll's first tick takes it. A jump still waiting on the walk leaves the
    /// host where it stands too (D284). The host's render comes later, with the gates the frame's own view decides
    /// (<see cref="DemoPlayback.Render"/>, after `SetUpViews`).
    /// </remarks>
    public void Run(double tick, bool playing)
    {
        if (SeekHolds || !playing)
        {
            Playback.DrawPaused(true);
            if (_asked is { } drawn && tick <= drawn && tick >= Math.Floor(drawn))
            {
                _shown = tick;
            }

            return;
        }

        int jumps = Jumps?.Invoke() ?? 0;

        // A playing show gives back a pause's hold first, whatever it then draws.
        Playback.DrawPaused(false);
        if (_waitingThisFrame == jumps || !Playback.AdvanceTo(tick, jumps != _jumps))
        {
            _waitingThisFrame = _inHostFrame ? jumps : null;
            return;
        }

        _jumps = jumps;
        _asked = _shown = tick;
    }

    /// <inheritdoc />
    public void PlayersInto(IList<ScenePlayer> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        FillPlayers(into, Host?.PlayersNow());
    }

    private void FillPlayers(IList<ScenePlayer> into, IReadOnlyList<ScenePlayer>? held)
    {
        into.Clear();
        for (int at = 0; at < held?.Count; at++)
        {
            into.Add(Playback.FirstStated.Fill(held[at]));
        }
    }

    /// <summary>The players as the client holds them now, in a list refilled when they have moved.</summary>
    /// <returns>The players; none before the first packet's entities.</returns>
    /// <remarks>Every camera, the HUD and the sound ask several times a frame, and each fill copied every player.</remarks>
    public IReadOnlyList<ScenePlayer> Players()
    {
        // Asked first: it is what builds them, and the count of builds says whether these are the ones held.
        IReadOnlyList<ScenePlayer>? held = Host?.PlayersNow();
        (DemoHost? Host, long Builds, long Stated) now = (Host, Host?.PlayersBuilds ?? 0, Playback.FirstStated.Version);
        if (now != _playersOf)
        {
            FillPlayers(_players, held);
            _playersOf = now;
        }

        return _players;
    }

    /// <summary><see cref="Players"/>' buffer.</summary>
    private readonly List<ScenePlayer> _players = [];

    /// <summary>What <see cref="_players"/> was filled from.</summary>
    private (DemoHost? Host, long Builds, long Stated) _playersOf;

    /// <inheritdoc />
    /// <remarks>
    /// The host is the client's entity list, and what its leaf system draws is the props: an entity in the render list
    /// (`UpdateVisibility`, `c_baseentity.cpp:1370`), placed and posed as the host's frame left it, with the model its own
    /// `ValidateModelIndex` chose (D295). The client's temp models and its corpses join them.
    /// </remarks>
    public void PropsInto(IList<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();
        if (Host is not { } host)
        {
            return;
        }

        host.PropsInto(into);

        // A rewind forgets every corpse's timer (D131): one expired on the way forward would be missing from a scrub back
        // past its own death.
        if (_shown < _filled)
        {
            _fade.Rewound();
        }

        _filled = _shown;
        if (Shots?.Arrows is { Count: > 0 } arrows)
        {
            BoltImpacts.Fill(arrows, _shown, IntervalPerTick, into, Clock);
        }

        if (host.Entities is { } entities)
        {
            host.Shields.Fill(entities, _shown, IntervalPerTick, Clock, into);
        }

        ClientShells.Of(host)?.Fill(into, host.CurTime, _shown, Playback.Walked?.Thrown as ClientShells);

        if (ClassModels?.Invoke() is { } classes)
        {
            _fade.Forced = ForcesCorpseFade?.Invoke() is true;
            _fade.FadeTime = SceneRagdoll.FadeTimeOf(host.Entities?.ClientConVars);
            RagdollProps.Fill(
                host.Corpses.All, _shown, classes, into, _fade, InView?.Invoke(), Items?.Invoke(), Gibs, IntervalPerTick,
                Appearance?.Invoke(), Bodygroups?.Invoke(), Recorder, Clock, CorpseGearVision, Skins?.Invoke());
        }
    }

    /// <summary>The flags a corpse took its gear's models with, baked at its creation by the render before (B873).</summary>
    /// <remarks>
    /// `CreateBoneAttachmentsFromWearables` copies the wearable's model NAME into a `C_EconWearableGib`
    /// (`c_tf_player.cpp:10219`, `:10232`), so a later vision change never reaches it.
    /// </remarks>
    private static readonly Func<SceneRagdoll, (int Vision, int WeaponVision)> CorpseGearVision =
        static corpse => corpse.GearVision ?? (0, 0);

    /// <summary>The tick <see cref="PropsInto"/> last filled at.</summary>
    private double _filled;

    private readonly RagdollFade _fade =
        new(preRead.IntervalPerTick > 0f ? preRead.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick);

    /// <summary>
    /// The corpses the host's entity list has created: the one list every per-frame reader takes, whose places the simulated
    /// bodies are keyed by.
    /// </summary>
    public IReadOnlyList<SceneRagdoll> Corpses => Host?.Corpses.All ?? [];

    /// <summary>
    /// Every body the demo's corpses simulate as, from the same suppliers <see cref="PropsInto"/> draws them with (D181, above
    /// Valve): the finished walk's corpses, whose list the host's is a prefix of.
    /// </summary>
    /// <returns>
    /// The corpses and gibs, none lasting past the demo: one still there at its end is <see cref="CorpseFeed.Open"/> to the
    /// client, and a record keeps a slot for every tick it is told of. None before the walk ends or with no class table yet.
    /// </returns>
    public IReadOnlyList<RecordedCorpse> RecordedCorpses() =>
        ClassModels?.Invoke() is { } classes && Playback.Walked is { } walked
            ?
            [
                .. RagdollProps.Recorded(
                        walked.Corpses, classes, Items?.Invoke(), Gibs, IntervalPerTick, Appearance?.Invoke(), Bodygroups?.Invoke(), walked.Clock)
                    .Concat((walked.Thrown as ClientShells)?.Recorded(IntervalPerTick, walked.Clock) ?? [])
                    .Select(body => body with { LastTick = Math.Max(body.Corpse.FirstTick ?? 0, Math.Min(body.LastTick, StopTick)) }),
            ]
            : [];

    /// <inheritdoc />
    public int? RoundState => Host?.Frame?.RoundState;

    /// <inheritdoc />
    public int HolidayVisionFlags =>
        Host is { Frame: { } frame } host &&
        TfHolidays.IsHalloweenOrFullMoonActive(host.ConVars.Value, frame.Rules.MapHolidayType, TfHolidays.WatcherClock)
            ? VisionVisibility.HalloweenFlag
            : 0;

    /// <inheritdoc />
    public (int Vision, int WeaponVision)? Vision => Host is { VisionFlags: not null } host ? host.RenderVision : null;

    /// <summary>
    /// `IsFixedWeaponSpreadEnabled()` for a demo's shot (`tf_fx_shared.cpp:415-434`), whose weapon attribute branch is dead
    /// because `FX_FireBullets` runs it with no weapon: the match group's word over `tf_use_fixed_weaponspreads`: `BUsesFixedWeaponSpread()` wherever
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
    public int HalloweenScenario => Host?.Frame?.Rules.HalloweenScenario ?? 0;

    /// <inheritdoc />
    public IReadOnlyList<SceneDormantPlayer> DormantPlayers
    {
        get
        {
            _dormant.Clear();
            Host?.DormantPlayersInto(_dormant);
            return _dormant;
        }
    }

    /// <summary><see cref="DormantPlayers"/>' buffer.</summary>
    private readonly List<SceneDormantPlayer> _dormant = [];

    /// <inheritdoc />
    public bool IsDormant(int entity) => Host?.Entities?.Get(entity) is { IsDormant: true };

    /// <inheritdoc />
    public ScenePlayer? LastReceived(int entity) => Host is { Entities: { } list } host && list.Get(entity) is { } held ? host.PlayerOf(held) : null;

    /// <inheritdoc />
    public int? Recorder => Playback.Host.LocalPlayer;

    /// <inheritdoc />
    public ClientClock Clock => Playback.Host.Table?.Clock ?? ClientClock.None;

    /// <inheritdoc />
    public float ServerTime => Playback.Host.CurTime;

    /// <inheritdoc />
    public float? LocalChargeGlow => Host?.ChargeGlow;

    /// <inheritdoc />
    public SceneProp? HiddenProp(int entity) => Host?.HiddenProp(entity);

    /// <inheritdoc />
    public string? ModelOf(int entity) => Host?.Entities?.Get(entity)?.ModelPath;

    /// <summary>`CDemoPlayer::InterpolateViewpoint`'s view this frame, or null when it set none (B56).</summary>
    public RecordedView? Viewpoint => Playback.Host.Viewpoint;

    /// <summary>
    /// The recorder's `EyeAngles()` on <paramref name="viewAngles"/>, his `pl.v_angle`: turned by his move parent's
    /// `EntityToWorldTransform` (`ClientEntityList.EyeAngles`, B936).
    /// </summary>
    /// <param name="viewAngles">His `pl.v_angle` this frame.</param>
    /// <returns>His eyes in the world; the angles themselves with no local player.</returns>
    public (float Pitch, float Yaw, float Roll) RecorderEyeAngles((float Pitch, float Yaw, float Roll) viewAngles) =>
        Host is { Entities: { } list } && list.Get(list.LocalPlayer) is { } local
            ? ClientEntityList.EyeAngles(local, viewAngles)
            : viewAngles;
}

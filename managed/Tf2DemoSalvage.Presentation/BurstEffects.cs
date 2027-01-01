using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What one frame's one-shot particle effects are stepped against.</summary>
/// <param name="Loaded">The loaded map, or null.</param>
/// <param name="Game">The game's content, or null without an install.</param>
/// <param name="Tick">The whole tick being shown.</param>
/// <param name="Viewing">The frame's camera.</param>
/// <param name="Players">The players as the frame drew them — interpolated while playing, last received while paused.</param>
/// <param name="Source">Where the frame's players came from, for a bullet's hull test.</param>
/// <param name="ShownTick">The moment the frame showed, fraction included.</param>
/// <param name="Playing">Whether playback is running.</param>
/// <param name="FirstPerson">Whether the view is in a player's eyes.</param>
/// <param name="Followed">The entity the camera follows, or null.</param>
/// <param name="DrawViewmodel">`r_drawviewmodel`.</param>
/// <param name="HealTargetMarker">`hud_medichealtargetmarker`.</param>
/// <param name="Scripts">The soundscripts the game loaded, or null.</param>
/// <param name="Seeked">Whether this frame landed by a seek, the frame's one skip decision, a transport jump (`FrameSkip`) — what rebuilds a burst (D221).</param>
/// <param name="Reloads">The sound side's reload count (`SoundPresenter.Reloads`), which the CritPower loops read (B903).</param>
/// <param name="Effects">The one-shot temp entities the drawn host fired (D283 group G); null starts none.</param>
/// <param name="HealBeams">The medigun beams the drawn host received (D283 group G); null draws none.</param>
/// <param name="MuzzleFlashes">The muzzle flashes the drawn host received (D283 group G); null starts none.</param>
/// <param name="Dormancy">When each entity was dormant or deleted, as the drawn host received it (D283 group G); null for none.</param>
/// <param name="Overheals">The overheal pluses the drawn host's players carry (D283 group G); null draws none.</param>
/// <param name="Crits">Their crit boosts (D283 group G); null draws and plays none.</param>
/// <param name="Entities">The drawn host's entities, for where one with no model stands (B986); null for none.</param>
/// <param name="UndrawnPoint">An attachment, by number, of a player the scene does not pose (<see cref="HostBodies.UndrawnPlayerPoint"/>); null for none.</param>
public readonly record struct BurstFrame(
    LoadedMap? Loaded,
    GameContent? Game,
    int Tick,
    FreeCamera Viewing,
    IReadOnlyList<ScenePlayer> Players,
    IMomentSource? Source,
    double ShownTick,
    bool Playing,
    bool FirstPerson,
    int? Followed,
    bool DrawViewmodel,
    bool HealTargetMarker,
    SoundScriptCatalog? Scripts,
    bool Seeked = false,
    int Reloads = 0,
    EffectFeeds? Effects = null,
    HealBeamFeed? HealBeams = null,
    MuzzleFlashFeed? MuzzleFlashes = null,
    EntityDormancy? Dormancy = null,
    IReadOnlyList<OverhealRun>? Overheals = null,
    CritBoosts? Crits = null,
    ClientEntityList? Entities = null,
    Func<int, int, ParticleControlPoint?>? UndrawnPoint = null);

/// <summary>What the drawn host's crit-boosted players carry (<see cref="CritBoostGlow"/>).</summary>
/// <param name="Glows">Every glow that still has particles.</param>
/// <param name="Loops">Every `Weapon_General.CritPower` loop alive.</param>
/// <param name="Charges">Every demo charge's crit added or removed so far, in tick order (B906).</param>
public readonly record struct CritBoosts(IReadOnlyList<CritBoostRun> Glows, IReadOnlyList<CritPowerLoop> Loops, IReadOnlyList<ChargeCritEdge> Charges);

/// <summary>What a frame's map and game hold that the bursts read, as data (D214): a test supplies it by hand.</summary>
/// <param name="Systems">The map's particle systems by name.</param>
/// <param name="Tracers">Every tracer the map's shots draw.</param>
/// <param name="Impacts">Every bullet the map stops.</param>
/// <param name="Level">The map's collision.</param>
/// <param name="Read">Opens a path out of the game's content; null without a game.</param>
/// <param name="Items">The item schema.</param>
/// <param name="Scripts">The soundscripts the game loaded.</param>
internal readonly record struct BurstWorld(
    IReadOnlyDictionary<string, ParticleSystem>? Systems,
    IReadOnlyList<ShotTracer>? Tracers,
    IReadOnlyList<ShotImpact>? Impacts,
    MapLevel? Level,
    Func<string, byte[]?>? Read,
    ItemSchema? Items,
    IReadOnlyDictionary<string, SoundScriptEntry>? Scripts);

/// <summary>
/// Every one-shot particle effect a demo starts — explosions, tracers, blood, splashes, muzzle flashes, dispatched
/// effects, medigun beams and overheal pluses — offered to <see cref="ParticleEffects.Bursts"/> each frame (B415).
/// </summary>
/// <remarks>
/// **Moved out of `MainForm` whole** (D214, thin view slice 1), where it was `StepExplosions` and the fourteen methods
/// it called: the same arithmetic, the same order, the same seeds. The view's side is the constructor, one
/// <see cref="Step"/> a frame, and <see cref="ClearMap"/>.
///
/// **A presenter (D90): it decides WHICH effects are shown and where their control points are.** Stepping them is
/// <see cref="ParticleEffects"/>, which is Scene's; turning them into quads is the same class's `Build`.
///
/// **It emits no sound itself** (D92: presenters do not reach sideways). A tracer's near-miss whiz is returned from
/// <see cref="Step"/> for the caller to hand to the sound presenter, in the order it was decided.
/// </remarks>
public sealed class BurstEffects
{
    /// <summary>How long a blast's effect is given before the window stops offering it.</summary>
    /// <remarks>
    /// **A bound on the replay, not a lifetime.** A burst runs until its own system says it is finished
    /// (`ParticleEffect.Finished`), and this only decides how far back the viewer looks when it arrives at a tick
    /// — which is what a seek costs. Three seconds at 66 ticks; `ExplosionCore_MidAir`'s own emitters run well
    /// inside that, so nothing is cut short. The same shape as the corpse fade capping a seek's replay
    /// (`docs/memory/a-parity-rule-may-bound-the-cost.md`).
    /// </remarks>
    private const int ExplosionWindowTicks = 200;

    /// <summary>How long a tracer is offered: its longest trip, 8192 units at 5000 a second, is 1.64 s.</summary>
    private const int TracerWindowTicks = 120;

    /// <summary>Tracer keys sit above every explosion's, which are their indices in the feed.</summary>
    private const long TracerKeys = 1L << 32;

    /// <summary>Blood keys sit above the tracers': two bursts per event, its impact and its spray.</summary>
    private const long BloodKeys = 2L << 32;

    /// <summary>Splash keys sit above the heal beams': one per bullet into water.</summary>
    private const long SplashKeys = 8L << 32;

    /// <summary>How long a blood event is offered — a second, well past `blood_spray_red_01`'s own life.</summary>
    private const int BloodWindowTicks = 66;

    /// <summary>Muzzle flash keys sit above the blood's.</summary>
    private const long MuzzleFlashKeys = 3L << 32;

    /// <summary>How long a muzzle flash is offered — a second, far past `muzzle_sentry`'s own life.</summary>
    private const int MuzzleFlashWindowTicks = 66;

    /// <summary>Medigun beam keys sit above the TF particle effects'.</summary>
    private const long HealBeamKeys = 7L << 32;

    /// <summary>How long a stopped beam is still offered, fading — two seconds, past its particles' lives.</summary>
    private const int HealBeamFadeTicks = 132;

    /// <summary>Overheal keys sit above the splashes'.</summary>
    private const long OverhealKeys = 9L << 32;

    /// <summary>Weapon muzzle flash keys sit above the dispatched particles'; two a flash, the muzzle and the backblast.</summary>
    private const long WeaponFlashKeys = 5L << 32;

    /// <summary>How long a weapon's flash is offered and followed — a second.</summary>
    private const int WeaponFlashWindowTicks = 66;

    /// <summary>Dispatched particle keys sit above the muzzle flashes'.</summary>
    private const long ParticleDispatchKeys = 4L << 32;

    /// <summary>How long a dispatched particle effect is offered and followed — ten seconds.</summary>
    /// <remarks>Nothing on the client stops `rocketjump_smoke`; it ends when its own definition does.</remarks>
    private const int ParticleDispatchWindowTicks = 660;

    /// <summary>`PARTICLE_DISPATCH_FROM_ENTITY`.</summary>
    private const int DispatchFromEntity = 1 << 0;

    /// <summary>`ParticleAttachment_t` (`particle_parse.h:20-34`).</summary>
    private const int AttachAbsOrigin = 0, AttachAbsOriginFollow = 1, AttachCustomOrigin = 2, AttachPoint = 3, AttachPointFollow = 4,
        AttachWorldOrigin = 5, AttachRootBoneFollow = 6;

    /// <summary>A decapitated corpse's `blood_decap` keys sit above the overheals', one per corpse.</summary>
    private const long DecapitationKeys = 10L << 32;

    /// <summary>A corpse's flames, cold and shocks sit above what the client created itself, up to four a corpse (B1092).</summary>
    private const long CorpseKeys = 14L << 32;

    /// <summary>The decapitation's spurt (`c_tf_player.cpp:1256`).</summary>
    private const string DecapitationBlood = "blood_decap";

    /// <summary>`CTETFParticleEffect` keys sit above the weapon flashes'.</summary>
    private const long TfParticleKeys = 6L << 32;

    /// <summary>Overhead icon keys sit above all but the econ items': start, icon and player (B765), more than a block of 32 bits holds.</summary>
    private const long OverheadKeys = 1L << 40;

    /// <summary>Crit-boost glow keys sit above the decapitations': start and player (B903).</summary>
    private const long CritBoostKeys = 12L << 32;

    /// <summary>What the client created on an entity itself sits above the glows' (B963).</summary>
    private const long CreatedKeys = 13L << 32;

    /// <summary>A corpse's splashes in slime (B1074).</summary>
    private const long SlimeKeys = 15L << 32;

    /// <summary>
    /// An econ item's attached effects sit above every other burst's, in a space wide enough for start, entry and entity
    /// whole (<see cref="EconKey"/>; B69 g, review F).
    /// </summary>
    internal const long EconKeys = 1L << 62;

    /// <summary>Each econ entity's created state and effects (B69 g).</summary>
    private readonly EconParticleRuns _econRuns = new();

    /// <summary>The tick an item's fast-cull bit was last cleared by a created effect, for the placement that follows (B69 g, h).</summary>
    /// <param name="entity">The item.</param>
    /// <returns>The tick, or null.</returns>
    public int? FastCullClearedAt(int entity) => _econRuns.ClearedAt(entity);

    /// <summary>Where each overhead icon stands and since when (B765).</summary>
    private readonly OverheadIcons _overheadIcons = new();

    /// <summary>How many of each player's icons have a loaded system this frame, reused.</summary>
    private readonly Dictionary<int, int> _overheadShown = [];

    /// <summary>The dormant players this frame, by entity, reused.</summary>
    private readonly Dictionary<int, SceneDormantPlayer> _dormantNow = [];

    /// <summary>A system's `control point to disable rendering if it is the camera`, `m_nSkipRenderControlPoint`.</summary>
    private const string SkipRenderControlPoint = "control point to disable rendering if it is the camera";

    private readonly ParticleEffects _particles;

    private readonly IPosedEntities _models;

    private readonly ILogger _renderLog;

    /// <summary>The frame being stepped, for the methods <see cref="Step"/> calls.</summary>
    private BurstFrame _frame;

    /// <summary>What that frame's map and game hold.</summary>
    private BurstWorld _world;

    /// <summary>The game <see cref="_read"/> was made for.</summary>
    private GameContent? _readOf;

    /// <summary>That game's file reader, or null without one.</summary>
    private Func<string, byte[]?>? _read;

    /// <summary>Every blast whose effect should be running this tick, reused to avoid a per-frame allocation.</summary>
    private readonly List<(int Index, SceneExplosion Blast)> _blastsNow = [];

    /// <summary>The same, as bursts.</summary>
    private readonly List<ParticleBurst> _burstsNow = [];

    /// <summary>The effect chooser, built once the game's content is known.</summary>
    private ExplosionEffects? _explosions;

    /// <summary>Every tracer in the window this tick, reused.</summary>
    private readonly List<(int Index, ShotTracer Tracer)> _tracersNow = [];

    /// <summary>Where each tracer was drawn from and to, by its index in the map's list, fixed at first sight.</summary>
    private readonly Dictionary<int, ((float X, float Y, float Z) From, (float X, float Y, float Z) To)> _tracerStarts = [];

    /// <summary>
    /// The whiz decision a played frame asks (B876 fix 11): the sound presenter's own (`SoundPresenter.Whizzes`, wired by
    /// `FramePresenter`), which a seek's window asks too; one of its own otherwise.
    /// </summary>
    internal TracerWhizGate Whizzes { get; set; } = new();

    /// <summary>
    /// Forgets every tracer's fixed path (B876 fix 11): a seek's pre-roll meets the tracers of its ticks again, each on its own
    /// tick as the playthrough did, and decides their whizzes; a path fixed by playing elsewhere would keep a tracer from it.
    /// </summary>
    /// <param name="from">
    /// The window's first tick. **A tracer fired before it whizzes no more** (B876 review 10, Grok): the playthrough met it on
    /// its own tick and decided its whiz there, with that tick's ears and path; met again a tick later it would be judged from
    /// the next tick's camera, and could whiz where playing did not.
    /// </param>
    public void ForgetTracers(int from)
    {
        _tracerStarts.Clear();
        _tracersHeardFrom = from;
    }

    /// <summary>The first tick whose tracers may still whiz when met (<see cref="ForgetTracers"/>); none before a seek.</summary>
    private int _tracersHeardFrom = int.MinValue;

    /// <summary>The whizzes this frame's tracers made, handed back by <see cref="Step"/>; reused.</summary>
    private readonly List<SceneSound> _whizzes = [];

    /// <summary>The impacts in the splashes' window this tick, reused.</summary>
    private readonly List<(int Index, ShotImpact Impact)> _splashesNow = [];

    /// <summary>Every blood event in the window this tick, reused.</summary>
    private readonly List<(int Index, SceneBlood Blood)> _bloodNow = [];

    /// <summary>Each blood event's two bursts, turned against the view it was first seen under.</summary>
    private readonly Dictionary<int, (BloodBurst Impact, BloodBurst Spray)> _bloodBursts = [];

    /// <summary>Every effect dispatch in the window this tick, reused.</summary>
    private readonly List<(int Index, SceneEffectDispatch Dispatch)> _dispatchesNow = [];

    /// <summary>The tick each beam was first stepped from, fixed at first sight so a seek does not replay minutes of it.</summary>
    private readonly Dictionary<int, int> _healBeamFrom = [];

    /// <summary>The tick the heal beams last ran at, so a backward seek can forget <see cref="_healBeamFrom"/>.</summary>
    private int _healBeamTick = int.MinValue;

    /// <summary>Every player's position this tick by entity, as the frame drew him.</summary>
    private readonly Dictionary<int, Vector3> _playersNow = [];

    /// <summary>The yaw every player is drawn at this tick by entity, which what is merged onto him goes by; filled with <see cref="_playersNow"/>.</summary>
    private readonly Dictionary<int, float> _yawsNow = [];

    /// <summary>Every player's `GetAbsAngles()` this tick by entity, which what follows his origin goes by (<see cref="OnPlayer"/>).</summary>
    private readonly Dictionary<int, (float Pitch, float Yaw, float Roll)> _anglesNow = [];

    /// <summary>Where each played frame drew every player, a seek's window included (<see cref="KeepDrawn"/>).</summary>
    private readonly DrawnPlayerHistory _drawn = new();

    /// <summary>The ticks kept, for a test of who keeps them.</summary>
    internal DrawnPlayerHistory Drawn => _drawn;

    /// <summary>The demo <see cref="_drawn"/> is of.</summary>
    private IMomentSource? _drawnOf;

    /// <summary>The tick each overheal effect was first stepped from.</summary>
    private readonly SteppedFrom _overhealFrom = new(OverhealEffects.FadeTicks);

    /// <summary>The tick each crit glow was first stepped from (B903).</summary>
    private readonly SteppedFrom _critFrom = new(CritBoostGlow.WindowTicks);

    /// <summary>The tick each icon over a head was first stepped from (B1242).</summary>
    private readonly SteppedFrom _overheadFrom = new(OverheadIcons.ReplayTicks);

    /// <summary>
    /// The tick each effect a player carries is stepped from, fixed while it plays: its making, or its particles' lifetime
    /// before a seek met it, and never one its emission was stopped on, which reads as an owner that makes nothing
    /// (ParticleEffects).
    /// </summary>
    private sealed class SteppedFrom(int window)
    {
        private readonly Dictionary<long, int> _from = [];

        /// <summary>The tick last offered at: a clock gone back meets each effect again.</summary>
        private int _tick = int.MinValue;

        /// <summary>A frame begins: a seek or a step back meets every effect again.</summary>
        public void Frame(int tick, bool seeked)
        {
            if (seeked || tick < _tick)
            {
                _from.Clear();
            }

            _tick = tick;
        }

        /// <summary>An effect's first tick, kept once it is placed.</summary>
        public int Of(long key, int made, Func<int, bool>? stopped, bool placed)
        {
            if (_from.TryGetValue(key, out int from))
            {
                return from;
            }

            from = Math.Max(made, _tick - window);

            while (from < _tick && stopped?.Invoke(from) == true)
            {
                from++;
            }

            if (placed)
            {
                _from[key] = from;
            }

            return from;
        }

        /// <summary>One effect is met again when next offered.</summary>
        public void Remove(long key) => _from.Remove(key);

        /// <summary>Every effect is.</summary>
        public void Clear() => _from.Clear();
    }

    /// <summary>The crit glows already logged, by burst key.</summary>
    private readonly HashSet<long> _loggedCritBoosts = [];

    /// <summary>Every weapon flash in the window this tick, reused.</summary>
    private readonly List<(int Index, SceneMuzzleFlash Flash)> _weaponFlashesNow = [];

    /// <summary>Resolves a weapon's flash from its item and script, built on first use.</summary>
    private WeaponMuzzleFlashes? _weaponMuzzles;

    /// <summary>The first-person flashes already logged, by their place in the demo's list.</summary>
    private readonly HashSet<int> _viewmodelFlashesLogged = [];

    /// <summary>Every effect dispatch in the particle window this tick, reused.</summary>
    private readonly List<(int Index, SceneEffectDispatch Dispatch)> _particleDispatchesNow = [];

    /// <summary>The dispatches already logged by key, so each is reported once unplaced and once placed.</summary>
    private readonly HashSet<long> _loggedDispatches = [];

    /// <summary>Where each non-following dispatched effect was created by key, fixed at first sight.</summary>
    private readonly Dictionary<long, ParticleControlPoint> _particleDispatchPoints = [];

    /// <summary>Every `CTETFParticleEffect` in the particle window this tick, reused.</summary>
    private readonly List<(int Index, SceneEffectDispatch Dispatch)> _tfParticlesNow = [];

    /// <summary>The host's dispatches the owned walks were read from; a seek's restored host is another.</summary>
    private EffectDispatchFeed? _ownedOf;

    /// <summary>The `"ParticleEffect"` dispatches made from an entity.</summary>
    private readonly OwnedWalk _dispatched = new(ParticleDispatchKeys);

    /// <summary>What the client created on an entity itself (<see cref="EffectDispatchFeed.Created"/>, B963).</summary>
    private readonly OwnedWalk _created = new(CreatedKeys);

    /// <summary>What an owned effect asks of its owner as it is stepped.</summary>
    /// <param name="DormantAt"><see cref="ParticleBurst.DormantAt"/>.</param>
    /// <param name="Model"><see cref="ParticleBurst.Model"/>: `SetControlPointEntity`, which every attach type but a custom origin makes.</param>
    /// <param name="Colours">Its colors' points (<see cref="ColoursOf"/>), of which a kill streak's color and a laser's end move each frame.</param>
    private readonly record struct OwnerAsked(
        Func<int, bool> DormantAt,
        Func<(IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)?>? Model,
        List<(int Point, ParticleControlPoint At)>? Colours);

    /// <summary>One list of effects made from an entity, each of which runs until Valve ends it.</summary>
    private sealed class OwnedWalk(long keys)
    {
        /// <summary>What its bursts' keys start from.</summary>
        public long Keys => keys;

        /// <summary>How many of the feed's effects <see cref="Owned"/> has looked at.</summary>
        public int Scanned { get; set; }

        /// <summary>The owned effects, by index.</summary>
        public List<int> Owned { get; } = [];

        /// <summary>
        /// The owned effects fired and not yet let go, in fire order (B577): what the walk over <see cref="Owned"/> would
        /// still offer. A played frame only appends what fired and drops what is gone or past its fade, both for good.
        /// </summary>
        public List<int> Live { get; } = [];

        /// <summary>The next index into <see cref="Owned"/> not yet fired into <see cref="Live"/>.</summary>
        public int Fired { get; set; }

        /// <summary>Each owned effect's questions of its owner by its index, made on first offer.</summary>
        public Dictionary<int, OwnerAsked> Asked { get; } = [];

        /// <summary>Starts again on another feed.</summary>
        public void Clear()
        {
            Scanned = 0;
            Owned.Clear();
            Asked.Clear();
            Restart();
        }

        /// <summary>Meets every fired effect again.</summary>
        public void Restart()
        {
            Live.Clear();
            Fired = 0;
        }
    }

    /// <summary>The tick the bursts were last offered at, so a clock gone back offers the finished ones again.</summary>
    private int _offeredTick = int.MinValue;

    /// <summary>Whether this frame was played rather than landed: set once per <see cref="StepOver"/>, before any offer.</summary>
    private bool _played;

    /// <summary>Whether this frame was played and shows no earlier a moment than the last, fraction included: a pause can step back inside its tick.</summary>
    private bool _forward;

    /// <summary>The moment the bursts were last offered at, fraction included.</summary>
    private double _offeredShown = double.MinValue;

    /// <summary>
    /// Offers a let-go one-shot (a muzzle flash, an entity-less or TF dispatch) every played frame, as before B577's
    /// remainder: the reference a state-equivalence test compares with.
    /// </summary>
    internal bool OfferGoneBursts { get; set; }

    /// <summary>Whether a played frame may leave this key out: <see cref="ParticleEffects.IsGone"/> and nothing to rebuild.</summary>
    /// <remarks>
    /// The engine creates a dispatched or muzzle effect once, on arrival (`C_TEEffectDispatch::PostDataUpdate`,
    /// c_te_effect_dispatch.cpp:146 → `DispatchEffectToCallback`, :71), and removes it once `IsFinished`
    /// (particlemgr.cpp:1581-1584); nothing reads it again. Offered after that, ours was found finished and skipped.
    /// </remarks>
    private bool LetGo(long key) => _played && !OfferGoneBursts && _particles.IsGone(key);

    /// <summary>The last burst offered under each one-shot key, for <see cref="Reoffer"/>; for <see cref="_lastOffersOf"/>.</summary>
    /// <remarks>ponytail: grows by one entry per one-shot the demo fires and is cleared per demo; prune by window if a
    /// long demo makes it matter.</remarks>
    private readonly Dictionary<long, ParticleBurst> _lastOffers = [];

    /// <summary>The demo <see cref="_lastOffers"/> holds keys of.</summary>
    private IMomentSource? _lastOffersOf;

    /// <summary>Offers a let-go key's last burst again instead of building it; false when it is not let go.</summary>
    /// <remarks>
    /// **Offered, not left out, so nothing but the work changes**: `ParticleEffects.Bursts` keeps a finished burst that
    /// is still offered and does not step it, never reading its point, so the census and the order of its dictionary
    /// stay exactly what offering a freshly built burst gave. Left out, it was retired sooner and the slot it freed
    /// moved later effects in the draw order.
    ///
    /// **Used only where the cached burst IS the fresh one** (B577 review): an entity-less dispatch, whose point is fixed at
    /// first sight (<see cref="_particleDispatchPoints"/>), and whose definition, end point and stop are functions of the
    /// dispatch alone. So a played frame that still rebuilds it — a shown time moving back within a tick, where
    /// <c>SimulatedTo &gt; wanted</c> — rebuilds from exactly what a fresh build would hand it. Anything whose offer
    /// depends on a pose (sentry and weapon flashes, an entity's TF effect) is always built fresh.
    /// </remarks>
    private bool Reoffer(long key)
    {
        if (!LetGo(key) || !_lastOffers.TryGetValue(key, out ParticleBurst last))
        {
            return false;
        }

        _burstsNow.Add(last);
        Reoffers++;

        return true;
    }

    /// <summary>Bursts offered from cache rather than built, ever, counted where it happens (B243).</summary>
    internal long Reoffers { get; private set; }

    /// <summary>Offers a one-shot's burst and remembers it for <see cref="Reoffer"/>.</summary>
    private void Offer(in ParticleBurst burst)
    {
        _burstsNow.Add(burst);
        _lastOffers[burst.Key] = burst;
    }

    /// <summary>Walks every owned dispatch from the first each frame, as before B577: the reference a test compares with.</summary>
    internal bool WalkEveryOwnedDispatch { get; set; }

    /// <summary>The view's own: the model set it draws with.</summary>
    /// <param name="particles">The effects these bursts are stepped in.</param>
    /// <param name="models">The posed entities, for attachments and hitboxes.</param>
    /// <param name="render">The render log.</param>
    public BurstEffects(ParticleEffects particles, EntityModelSet models, ILogger render)
        : this(particles, (IPosedEntities)models, render)
    {
    }

    /// <summary>Over any posed entities.</summary>
    /// <param name="particles">The effects these bursts are stepped in.</param>
    /// <param name="models">The posed entities, for attachments and hitboxes.</param>
    /// <param name="render">The render log.</param>
    public BurstEffects(ParticleEffects particles, IPosedEntities models, ILogger render)
    {
        _particles = particles;
        _models = models;
        _renderLog = render;
    }

    /// <summary>The bursts the last <see cref="Step"/> offered, for an instrument that names them.</summary>
    public IReadOnlyList<ParticleBurst> Bursts => _burstsNow;

    /// <summary>Forgets what was fixed against the map that is going: tracer paths, blood, dispatch points, beam starts.</summary>
    public void ClearMap()
    {
        // Indexed by the map's own tracer list, which goes with it.
        _tracerStarts.Clear();
        _tracersHeardFrom = int.MinValue;
        _bloodBursts.Clear();
        _particleDispatchPoints.Clear();
        _healBeamFrom.Clear();
        _overhealFrom.Clear();
        _critFrom.Clear();
        _overheadFrom.Clear();
        _lastOffers.Clear();

        // The level's entities go with it, and the next one's reuse their indices: each is made `NOT_VISIBLE` afresh
        // (econ_entity.cpp:1022-1027), with no clear and no effect of the last level's (B69 review).
        _econRuns.Clear();
        _econDecided = [];
    }

    /// <summary>Starts and steps a one-shot effect for every explosion in the window (B415), and every other burst.</summary>
    /// <param name="frame">What this frame is stepped against.</param>
    /// <returns>The near-miss whizzes this frame's tracers made, to be emitted in this order; valid until the next call.</returns>
    /// <remarks>
    /// **`CTETFExplosion` is a temp entity, so there is no entity to follow** — the blast happens at a point and
    /// its effect runs on its own. `ParticleEffects.Bursts` steps each one by the frame's demo time and rebuilds it on a
    /// seek, so it is the same after any seek to a moment (D221).
    ///
    /// **A system this map did not upload a texture for draws nothing rather than the chequer**, which is what
    /// `Build` already does for an unresolved particle material: a missing effect is a missing effect, not a
    /// missing surface.
    /// </remarks>
    public IReadOnlyList<SceneSound> Step(in BurstFrame frame)
    {
        ReadFrom(frame.Game);

        return StepOver(frame, WorldOf(frame));
    }

    /// <summary>The game's reader as one delegate, made when the game changes and not every frame.</summary>
    private void ReadFrom(GameContent? game)
    {
        if (!ReferenceEquals(game, _readOf))
        {
            _readOf = game;
            _read = game is { } content ? content.Archives.Read : null;

            // The game's own, its scripts read before play by `LevelSystems.OpenGame` (B595 part 6).
            _weaponMuzzles = game?.MuzzleFlashes;
        }
    }

    /// <summary>What a test gives in place of a map and a game (tracers without a map); null reads the frame's.</summary>
    internal BurstWorld? Given { get; set; }

    /// <summary>What a frame's map and game hold, as data.</summary>
    private BurstWorld WorldOf(in BurstFrame frame) => Given ?? new BurstWorld(
            frame.Loaded?.Assets?.ParticleSystemsByName,
            (frame.Source as DemoMoments)?.Shots?.Tracers,
            (frame.Source as DemoMoments)?.Shots?.Impacts,
            frame.Loaded?.Level,
            _read,
            frame.Game?.Weapons.Items,
            frame.Scripts?.Entries);

    /// <summary>The rate line's parts under `--measure`, else null.</summary>
    internal FrameParts? Parts { get; set; }

    private long Part(string name, long since) => FrameParts.Lap(Parts, name, since);

    /// <summary>Frames that searched for what to offer, ever (finding 82).</summary>
    internal long Searches { get; private set; }

    /// <summary>Time spent searching for this frame's bursts, in stopwatch ticks (finding 82).</summary>
    internal long SearchTicks { get; private set; }

    /// <summary>Time spent starting and stepping the bursts found, in stopwatch ticks (finding 82).</summary>
    internal long BurstTicks { get; private set; }

    /// <summary>The weapon-script precache's duration and its end, in stopwatch ticks, carried from the precache itself; zero until one ran (B595 part 6).</summary>
    internal long PrecacheTicks => _weaponMuzzles?.PrecacheTicks ?? 0;

    /// <inheritdoc cref="PrecacheTicks"/>
    internal long PrecachedAt => _weaponMuzzles?.PrecachedAt ?? 0;

    /// <summary>The same, over what the frame's map and game hold as data, which a test can supply (D214).</summary>
    /// <param name="frame">What this frame is stepped against; its map, game and scripts are not read here.</param>
    /// <param name="world">What they hold.</param>
    /// <returns>The near-miss whizzes, as <see cref="Step"/> returns them.</returns>
    internal IReadOnlyList<SceneSound> StepOver(in BurstFrame frame, in BurstWorld world)
    {
        _frame = frame;
        _world = world;
        _whizzes.Clear();
        CritPowerSounds = [];

        IMomentSource? source = frame.Source;
        Func<string, byte[]?>? read = world.Read;
        IReadOnlyDictionary<string, ParticleSystem>? systems = world.Systems;

        if (source is null || read is null || systems is null || systems.Count <= 0)
        {
            PassCritPower(frame.Tick, frame.Seeked, frame.Reloads);

            return _whizzes;
        }

        _explosions ??= new ExplosionEffects(read);

        int tick = frame.Tick;
        FreeCamera viewing = frame.Viewing;

        // **Timed, both halves, where they run** (finding 82, B243): finding what the host offers this frame, and
        // stepping the bursts it found.
        long searchingAt = System.Diagnostics.Stopwatch.GetTimestamp();

        _blastsNow.Clear();
        frame.Effects?.Explosions.Between(tick - ExplosionWindowTicks, tick, _blastsNow);

        _burstsNow.Clear();

        foreach ((int index, SceneExplosion blast) in _blastsNow)
        {
            // `bIsPlayer` and `bIsWater` were asked as the blast fired, which is when the client asks.
            string name = _explosions.NameFor(blast, frame.Effects!.Dispatches.ParticleNames.Name);

            if (!systems.TryGetValue(name, out ParticleSystem? definition))
            {
                continue;
            }

            (float pitch, float yaw, float roll) = ExplosionEffects.AnglesFor(blast);

            (float fx, float fy, float fz) = AngleVectors.Forward(pitch, yaw);
            (float px, float py, float pz) = AngleVectors.Right(pitch, yaw, roll);
            (float qx, float qy, float qz) = AngleVectors.Up(pitch, yaw, roll);

            _burstsNow.Add(new ParticleBurst(
                index,
                definition,
                new ParticleControlPoint(
                    new Vector3(blast.X, blast.Y, blast.Z),
                    new Vector3(fx, fy, fz),
                    new Vector3(px, py, pz),
                    new Vector3(qx, qy, qz)),
                blast.Tick));
        }

        // Each offerer timed where it runs, under `camera particles/bursts`; a `/` in a part's name nests it inside the
        // part before it, so nested parts are not added together (finding 86, B243).
        // A played frame, not a landed one: a seek, or a clock gone back, rebuilds from the offer (D221), so only a played
        // frame may leave out what `ParticleEffects` already let go (finding 86).
        _played = !frame.Seeked && tick >= _offeredTick;
        _offeredTick = tick;
        _forward = _played && frame.ShownTick >= _offeredShown;
        _offeredShown = frame.ShownTick;

        // The client's clock, set before any offerer runs, so the heal beams' fade reads it too.
        _particles.Clock = source.Clock;

        if (!ReferenceEquals(source, _lastOffersOf))
        {
            _lastOffersOf = source;
            _lastOffers.Clear();
            _critPower.Forget();

            // A new recording's glows are logged again, even one with the same start and player (B903 merge review).
            _loggedCritBoosts.Clear();
        }

        long partAt = Part("camera particles/bursts/explosions", searchingAt);
        AddTracers(tick, systems, new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z));
        partAt = Part("camera particles/bursts/tracers", partAt);
        AddBlood(tick, systems, viewing);
        partAt = Part("camera particles/bursts/blood", partAt);
        AddSplashes(tick, systems);
        AddSlimeSplashes(tick, systems);
        partAt = Part("camera particles/bursts/splashes", partAt);
        AddSentryMuzzleFlashes(tick, systems);
        partAt = Part("camera particles/bursts/sentries", partAt);
        AddParticleDispatches(tick, systems);
        partAt = Part("camera particles/bursts/dispatches", partAt);
        AddWeaponMuzzleFlashes(source.Recorder, tick, systems);
        partAt = Part("camera particles/bursts/muzzles", partAt);
        AddCorpseEffects((source as DemoMoments)?.Host, tick, systems);
        partAt = Part("camera particles/bursts/decapitations", partAt);

        DrawnPlayers(frame.Players);
        KeepDrawn(source, tick, frame.Players, source.DormantPlayers, frame.Playing);
        partAt = Part("camera particles/bursts/players", partAt);

        AddHealBeams(source, tick, systems);
        partAt = Part("camera particles/bursts/beams", partAt);
        AddOverheals(tick, systems);
        partAt = Part("camera particles/bursts/overheals", partAt);
        AddCritBoosts(tick, systems);
        partAt = Part("camera particles/bursts/crits", partAt);
        AddOverheadIcons(source.Recorder, tick, systems);
        partAt = Part("camera particles/bursts/overhead", partAt);
        // Decided at the start of the frame's pose (`DecideEconParticles`, B69 g); offered here, placed by that pose.
        DrawEconParticles(tick, systems, _frame.Dormancy is { } dormancy ? dormancy.IsDormant : static (_, _) => false);
        _ = Part("camera particles/bursts/econ", partAt);

        long steppingAt = System.Diagnostics.Stopwatch.GetTimestamp();
        SearchTicks += steppingAt - searchingAt;
        Searches++;

        _particles.Bursts(
            _burstsNow,
            source.IntervalPerTick,
            systems,
            tick,
            frame.ShownTick,
            frame.Seeked,
            frame.Playing);

        long steppedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        BurstTicks += steppedAt - steppingAt;
        Parts?.Add("camera particles/bursts/step", steppedAt - steppingAt);

        // **A seek's longest replays, as each counted itself** (B243): one effect replays tick after tick, so these bound the
        // landing frame whatever the threads (docs/measurements/2026-11-08-landing-replay-on-workers.md).
        if (_particles.Landed && _particles.LongestReplays.Count > 0 && _renderLog.IsEnabled(LogLevel.Information))
        {
            System.Text.StringBuilder longest = new();

            foreach ((string name, int steps, long ticks) in _particles.LongestReplays)
            {
                longest.Append(CultureInfo.InvariantCulture,
                    $"{(longest.Length > 0 ? ", " : string.Empty)}'{name}' {steps} steps in {ticks * 1000d / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
            }

            _renderLog.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"particles: a seek to {tick} stepped its bursts in {(steppedAt - steppingAt) * 1000d / System.Diagnostics.Stopwatch.Frequency:0.0} ms; " +
                    $"the longest replays: {longest}"));
        }

        return _whizzes;
    }

    /// <summary>
    /// Keeps where a frame drew the players, for the effects a later landing steps over its tick. A paused frame draws them at
    /// their last received places (B399), which no played frame did, so it is kept only for a tick nothing played.
    /// </summary>
    /// <param name="source">The demo, whose change forgets every tick kept.</param>
    /// <param name="tick">The whole tick shown.</param>
    /// <param name="players">The players as drawn.</param>
    /// <param name="dormant">The players out of the PVS.</param>
    /// <param name="playing">Whether the frame played.</param>
    internal void KeepDrawn(
        IMomentSource source, int tick, IReadOnlyList<ScenePlayer> players, IReadOnlyList<SceneDormantPlayer> dormant, bool playing)
    {
        ForgetOthers(source);

        if (playing || !_drawn.Holds(tick))
        {
            _drawn.Keep(tick, players, dormant);
            _flames.Begin(tick);
            KeepShotsOf((source as DemoMoments)?.Host?.Entities, tick, posed: true);
        }
    }

    /// <summary>
    /// Where every projectile stands on a tick a seek plays before its window, which draws none (<see cref="FramePresenter.ShotTicks"/>):
    /// the host plays the tick as a frame, so its place is the interpolated one the window's ticks draw it at.
    /// </summary>
    internal void KeepShots(DemoMoments source, int tick)
    {
        ForgetOthers(source);
        _drawn.Keep(tick, [], []);
        KeepShotsOf(source.Host?.Entities, tick, posed: false);
    }

    private void ForgetOthers(IMomentSource source)
    {
        if (!ReferenceEquals(source, _drawnOf))
        {
            _drawnOf = source;
            _drawn.Forget();
            _flames.Forget();
        }
    }

    /// <summary>The same of every projectile, for the trails (B1025); undrawn, by its place alone. And of every flame drawn (B1023).</summary>
    internal void KeepShotsOf(ClientEntityList? entities, int tick, bool posed)
    {
        if (entities is null)
        {
            return;
        }

        foreach (ClientEntity entity in entities.All)
        {
            if (entity.Created is { } made && (entity.Projectile != ProjectileKind.None || entity.EffectPoints is not null))
            {
                string tail = entity.Arrow == ArrowFamily.None ? "trail" : "muzzle";

                _drawn.KeepShot(tick, entity.Index, new DrawnShot(
                    made,
                    (posed ? _models.AbsOrigin(entity.Index) : null) ?? StandsAt(entity),
                    posed && entity.Projectile == ProjectileKind.Rocket ? _models.AttachmentPoint(entity.Index, tail) : null)
                {
                    Points = posed && entity.EffectPoints is { Count: > 0 } points
                        ? PointsNow(tick, entity.Index, made, points)
                        : null,
                });
            }
            else if (posed && entity.FlameManager is { Effect: { } effect } flame)
            {
                _flames.Keep(tick, effect, flame, MuzzleOf(flame, entities));
            }
        }

        // And of a gib or a loose prop whose model has effects of its own (B1026), which no list of entities has either.
        if (entities.Physics is ClientPhysics { Effecting.Count: > 0 } physics)
        {
            foreach ((int index, ClientEntity piece) in physics.Effecting)
            {
                if (physics.Standing(index) is { } stands)
                {
                    _drawn.KeepShot(tick, index, new DrawnShot(piece.Created!.Value, StandsAt(stands), null)
                    {
                        Points = posed && piece.EffectPoints is { Count: > 0 } points
                            ? PointsNow(tick, index, piece.Created.Value, points)
                            : null,
                    });
                }
            }
        }

        // And of those the client flies itself (B1032), which no list of entities has.
        // By index: an interface's enumerator is boxed, and a casing lies there for ten seconds of frames.
        if (entities.ClientTempModels is ClientShells { Shells: { } shells })
        {
            for (int index = 0; index < shells.Count; index++)
            {
                if (shells[index] is { Flight: { } flight } shell)
                {
                    _drawn.KeepShot(tick, shell.Entity, new DrawnShot(flight.Born, StandsAt(shell), null));
                }
            }
        }
    }

    /// <summary>
    /// Where the attachments an entity's own effects follow are now (B1026): what was kept for it last where nothing has moved, so a building at
    /// rest costs nothing a frame.
    /// </summary>
    /// <param name="tick">The tick being kept.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="born">When the client made it.</param>
    /// <param name="attachments">The attachments.</param>
    /// <returns>Those that are posed.</returns>
    private (int Attachment, ParticleControlPoint At)[] PointsNow(
        int tick, int entity, (float CurTime, float X, float Y, float Z) born, IReadOnlyList<int> attachments)
    {
        (int Attachment, ParticleControlPoint At)[] last = _drawn.PointsBefore(tick, entity, born) ?? [];
        _placedNow.Clear();

        for (int index = 0; index < attachments.Count; index++)
        {
            if (_models.AttachmentPoint(entity, attachments[index]) is { } at)
            {
                _placedNow.Add((attachments[index], at));
            }
        }

        return last.AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_placedNow)) ? last : [.. _placedNow];
    }

    private readonly List<(int Attachment, ParticleControlPoint At)> _placedNow = [];

    /// <summary>Every flame's points, tick by tick (B1023).</summary>
    private readonly FlameHistory _flames = new();

    /// <summary>
    /// `m_hWeapon->GetAttachment( "muzzle" )` (`tf_flame.cpp:893-918`), which in its holder's eyes is the model on his hands'
    /// (`CEconEntity::GetAttachment`, `econ_entity.cpp:1967-2006`), as a medigun's is (<see cref="WeaponMuzzle"/>).
    /// </summary>
    private ParticleControlPoint? MuzzleOf(ClientFlameManager flame, ClientEntityList entities)
    {
        if (flame.Weapon is not { } weapon)
        {
            return null;
        }

        return WeaponMuzzle(weapon, _frame.FirstPerson && _frame.Followed is { } eyes && entities.Get(eyes)?.ActiveWeapon == weapon);
    }

    /// <summary>
    /// A flamethrower's flame (<see cref="SceneEffectDispatch.Flame"/>), until its manager destroys it; one its manager has let go of, by another
    /// or by its own removal, lives out its particles with its points where they last were.
    /// </summary>
    private void AddFlame(long key, SceneEffectDispatch dispatch, ParticleSystem? definition, int? stop, OwnerAsked? owner)
    {
        // Not offered, it goes at once, as `RemoveAllParticles` has it (`tf_flame.cpp:991-999`, `:1030-1038`).
        if (definition is null || dispatch.Removed || _frame.Entities is not { } entities)
        {
            return;
        }

        int effect = (int)(key - CreatedKeys);
        ClientFlameManager? holder = entities.Get(dispatch.Entity)?.FlameManager;
        if (holder?.Effect != effect)
        {
            holder = null;
        }

        ParticleControlPoint? muzzle = holder is null ? _flames.LastMuzzle(_frame.Tick, effect) : MuzzleOf(holder, entities);
        ParticleControlPoint here = muzzle ?? ParticleControlPoint.Unoriented(Vector3.Zero);

        _burstsNow.Add(new ParticleBurst(key, definition, here, dispatch.Tick, StopTick: stop)
        {
            DormantAt = owner?.DormantAt,
            Undrawn = muzzle is null,
            RemovedWhenUnoffered = true,
            History = then => (_flames.At(then, effect)?.Muzzle ?? here, null),
            PointsAt = Moved,
        });

        ParticlePoints? Moved(int? then)
        {
            if (then is { } tick)
            {
                return _flames.At(tick, effect)?.Points;
            }

            return holder is null ? null : FlameHistory.PointsOf(holder);
        }
    }

    /// <summary>**Where the frame DREW each player** (B523), for the effects that follow one.</summary>
    internal void DrawnPlayers(IReadOnlyList<ScenePlayer> players)
    {
        _playersNow.Clear();
        _yawsNow.Clear();
        _anglesNow.Clear();

        foreach (ScenePlayer player in players)
        {
            _playersNow[player.EntityIndex] = new Vector3(player.X, player.Y, player.Z);
            _yawsNow[player.EntityIndex] = player.Yaw;
            _anglesNow[player.EntityIndex] = player.AbsAngles;
        }
    }

    /// <summary>
    /// A point that follows a player's origin, `PATTACH_ABSORIGIN_FOLLOW`: on the axes of `pPoint->hEntity->GetVectors`
    /// (`particle_property.cpp:633-640`), his `GetAbsAngles()` (`c_baseentity.cpp:1348-1370`), so the map's axes for anyone but the
    /// local player, however he is turned (B1265).
    /// </summary>
    private static ParticleControlPoint OnPlayer(Vector3 at, (float Pitch, float Yaw, float Roll) angles) =>
        Turned(default(SceneEffectDispatch) with { Origin = (at.X, at.Y, at.Z), Angles = angles });

    /// <summary>A tracer's near-miss whiz, when it passes the listener and none has played in the last 0.1 s.</summary>
    private void Whiz(int tick, (float X, float Y, float Z) from, (float X, float Y, float Z) to, Vector3 eye, ClientSoundOrder order)
    {
        IReadOnlyDictionary<string, SoundScriptEntry>? scripts = _world.Scripts;

        if (scripts is null || _frame.Source is not { } source)
        {
            return;
        }

        if (Whizzes.Ask(source.Clock, source.IntervalPerTick, tick, from, to, eye, scripts, order) is { } whiz)
        {
            _whizzes.Add(whiz);
        }
    }

    /// <summary>
    /// **The whizzes the tracers of a tick nobody draws make** (B876 fix 11, D270): a seek's window tick, posed as the played
    /// frame at the tick would be, its tracers met and their paths fixed by the played frame's own walk
    /// (<see cref="AddTracers"/>) and their whizzes decided through <see cref="Whizzes"/>, from <paramref name="frame"/>'s
    /// camera — starting no effect.
    /// </summary>
    /// <param name="frame">The tick, posed; <see cref="BurstFrame.Viewing"/> is the ears.</param>
    /// <returns>The whizzes, valid until the next call.</returns>
    public IReadOnlyList<SceneSound> WhizzesAt(in BurstFrame frame)
    {
        ReadFrom(frame.Game);

        return WhizzesOver(frame, WorldOf(frame));
    }

    /// <summary>The same, over what the frame's map and game hold as data, which a test can supply (D214).</summary>
    /// <param name="frame">The tick.</param>
    /// <param name="world">What its map and game hold.</param>
    /// <returns>The whizzes.</returns>
    internal IReadOnlyList<SceneSound> WhizzesOver(in BurstFrame frame, in BurstWorld world)
    {
        _frame = frame;
        _world = world;
        _whizzes.Clear();

        // The played frame's own guards (`StepOver`): no whiz where it would offer no tracer.
        if (frame.Source is not null && world.Read is not null && world.Systems is { Count: > 0 } systems)
        {
            AddTracers(frame.Tick, systems, new Vector3(frame.Viewing.Origin.X, frame.Viewing.Origin.Y, frame.Viewing.Origin.Z), offer: false);
        }

        return _whizzes;
    }

    /// <summary>Adds a burst for every tracer in the window — `ParticleTracerCallback` (B415).</summary>
    /// <remarks>
    /// **Control point 0 is the start and 1 is the end, with 0 facing the end**: `ParticleTracerCallback` takes
    /// `VectorAngles` of the normalised start-to-end and `ParticleEffectCallback` sets both points and that
    /// orientation before the effect first simulates.
    ///
    /// **The start is the active weapon's `muzzle`** when that weapon is posed here — `FireBullet`'s
    /// `pWeapon->GetAttachment( iAttachment, vecStart )` on the non-dormant branch — and the bullet's own origin
    /// otherwise, which is what the engine keeps when the lookup fails. It is read ONCE, the first time the tracer is
    /// offered, as the engine reads it once when the shot arrives: re-read every frame, a tracer would follow the gun.
    /// A seek that lands mid-flight reads the gun where it is then, which is the nearest pose there is.
    /// </remarks>
    /// <param name="tick">The tick.</param>
    /// <param name="systems">The map's particle systems.</param>
    /// <param name="eye">The ears, for the whiz.</param>
    /// <param name="offer">False for a tick nobody draws (<see cref="WhizzesOver"/>): the paths are fixed and the whizzes
    /// decided as a played frame's, and no burst is offered.</param>
    private void AddTracers(int tick, IReadOnlyDictionary<string, ParticleSystem> systems, Vector3 eye, bool offer = true)
    {
        IReadOnlyList<ShotTracer>? tracers = _world.Tracers;

        if (tracers is null || tracers.Count <= 0)
        {
            return;
        }

        TickWindow.Between(tracers, static tracer => tracer.Tick, tick - TracerWindowTicks, tick, _tracersNow);

        foreach ((int index, ShotTracer tracer) in _tracersNow)
        {
            if (!systems.TryGetValue(tracer.Effect, out ParticleSystem? definition))
            {
                continue;
            }

            ((float X, float Y, float Z) From, (float X, float Y, float Z) To) path = (tracer.Start, tracer.End);
            if (!tracer.IsBeam && !_tracerStarts.TryGetValue(index, out path))
            {
                (float X, float Y, float Z)? muzzle = TracerMuzzle(tracer);

                (float X, float Y, float Z) start = muzzle ?? tracer.Start;

                // "Adjust view model tracers", for any tracer of the local player's (`fx_tracer.cpp:158-171`).
                if (tracer.OwnRight is { } right)
                {
                    start = (start.X + (OwnTracerRight * right.X), start.Y + (OwnTracerRight * right.Y), start.Z + (OwnTracerRight * right.Z) - OwnTracerDrop);
                }

                path = (start, tracer.End);

                // Asked again next frame until a model pass has answered: the first frame after a load or a seek offers
                // tracers before any entity is posed. A muzzle, or the shooter posed, is an answer; a shooter this frame does
                // not show, or a tracer past its own tick, is not waited for.
                if (muzzle is not null || _models.IsPosed(tracer.Weapon) || _models.IsPosed(tracer.Shooter) ||
                    !_playersNow.ContainsKey(tracer.Shooter) || tick > tracer.Tick)
                {
                    _tracerStarts[index] = path;

                    // `ParticleTracerCallback` → `FX_TracerSound`, once, as the tracer is made; a tracer met by a seek
                    // was made in a stretch nobody heard.
                    if (tick - tracer.Tick <= 1 && tracer.Tick >= _tracersHeardFrom)
                    {
                        Whiz(tracer.Tick, path.From, path.To, eye, BulletStrikes.ShotOrder(tracer.Place, tracer.Bullet));
                    }
                }

                if (_renderLog.IsEnabled(LogLevel.Debug))
                {
                    float away = Vector3.Distance(
                        new Vector3(start.X, start.Y, start.Z), new Vector3(tracer.Start.X, tracer.Start.Y, tracer.Start.Z));

                    // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                    _renderLog.LogDebug(
                        "{Message}",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"tracer {index} (shot {tracer.Shot}, weapon entity {tracer.Weapon}) starts at " +
                            $"{(muzzle is null ? "the bullet origin, no muzzle" : "the muzzle")}, {away:0.0} units from the origin" +
                            $"{(_models.IsPosed(tracer.Weapon) ? string.Empty : "; weapon not posed yet")}"));
                }
            }

            if (!offer)
            {
                continue;
            }

            (float X, float Y, float Z) from = path.From;
            (float X, float Y, float Z) to = path.To;

            (float pitch, float yaw, float roll) = AngleVectors.Angles(to.X - from.X, to.Y - from.Y, to.Z - from.Z);

            (float fx, float fy, float fz) = AngleVectors.Forward(pitch, yaw);
            (float px, float py, float pz) = AngleVectors.Right(pitch, yaw, roll);
            (float qx, float qy, float qz) = AngleVectors.Up(pitch, yaw, roll);

            _burstsNow.Add(new ParticleBurst(
                TracerKeys + index,
                definition,
                new ParticleControlPoint(
                    new Vector3(from.X, from.Y, from.Z),
                    new Vector3(fx, fy, fz),
                    new Vector3(px, py, pz),
                    new Vector3(qx, qy, qz)),
                tracer.Tick,
                ParticleControlPoint.Unoriented(new Vector3(to.X, to.Y, to.Z))));
        }
    }

    /// <summary>`VectorMA( data.m_vStart, 4, vright, vecStart ); vecStart[2] -= 0.5f` (`fx_tracer.cpp:169-170`).</summary>
    private const float OwnTracerRight = 4f, OwnTracerDrop = 0.5f;

    /// <summary>
    /// Where `FireBullet` moves a tracer's start (`tf_player_shared.cpp:10556-10592`): the shooter's weapon's `muzzle`, or for the
    /// recorder's own shot seen from his eyes the view model's (`pWpn->GetAppropriateWorldOrViewModel()`), which a shot off
    /// the wire, with no `pWpn`, never asks.
    /// </summary>
    private (float X, float Y, float Z)? TracerMuzzle(ShotTracer tracer) =>
        tracer.OwnRight is not null && _frame.FirstPerson && _frame.Followed == tracer.Shooter
            ? _models.AttachmentPosition(ViewmodelScene.WeaponEntityIndex, "muzzle") ?? _models.AttachmentPosition(ViewmodelScene.ArmsEntityIndex, "muzzle")
            : _models.AttachmentPosition(tracer.Weapon, "muzzle");

    /// <summary>
    /// Starts a splash where each bullet in the window entered water — `ImpactWaterTrace`'s `tf_gunshotsplash`, which
    /// `TFSplashCallbackHelper` draws as its particle system at that point with the world's axes (`tf_fx_impacts.cpp:141`).
    /// </summary>
    private void AddSplashes(int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        IReadOnlyList<ShotImpact>? impacts = _world.Impacts;

        if (impacts is null)
        {
            return;
        }

        TickWindow.Between(impacts, static impact => impact.Tick, tick - BloodWindowTicks, tick, _splashesNow);

        foreach ((int index, ShotImpact impact) in _splashesNow)
        {
            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (impact.WaterEntry is { } entry && impact.Splash is { } name && systems.TryGetValue(name, out ParticleSystem? definition))
            {
                Vector3 at = new(entry.X, entry.Y, entry.Z);

                _burstsNow.Add(new ParticleBurst(SplashKeys + index, definition, ParticleControlPoint.Unoriented(at), impact.Tick));
            }
        }
    }

    /// <summary>`VectorAngles( normal )` of level water: a point that looks straight up (`fx_water.cpp:382-383`).</summary>
    private static ParticleControlPoint StraightUp(Vector3 at) =>
        Turned(default(SceneEffectDispatch) with { Origin = (at.X, at.Y, at.Z), Angles = (270f, 0f, 0f) });

    /// <summary>What a corpse throws up as it falls into slime: `FX_GunshotSlimeSplash`, five in one place (B1074); water's are <see cref="ImpactParticles"/>'.</summary>
    private void AddSlimeSplashes(int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if ((_frame.Entities?.Physics as ClientPhysics)?.Splashes.All is not { Count: > 0 } splashes || !ImpactEffects.ShowSplashes(_frame.Entities) ||
            !systems.TryGetValue(ImpactEffects.SlimeSplash(4f), out ParticleSystem? definition))
        {
            return;
        }

        for (int index = splashes.Count - 1; index >= 0 && splashes[index].Tick >= tick - ParticleDispatchWindowTicks; index--)
        {
            BodySplash splash = splashes[index];

            for (int one = 0; splash is { Slime: true, Hard: true } && splash.Tick <= tick && one < BodySplash.HardSplashes; one++)
            {
                _burstsNow.Add(new ParticleBurst(
                    SlimeKeys + ((long)index * BodySplash.HardSplashes) + one, definition, StraightUp(splash.Center), splash.Tick));
            }
        }
    }

    /// <summary>Adds the impact puff and spray of every blood event in the window — `TFBloodSprayCallback` (B415).</summary>
    /// <remarks>
    /// **The spray is turned against the view when the blood ARRIVES**, as `MainViewOrigin` and `MainViewAngles` are
    /// read inside the callback: fixed the first time an event is offered, so the camera moving afterwards does not
    /// swing it. A seek into the window reads the view where it is then. An effect `DispatchParticleEffect` would
    /// attach to a dormant player is not created; the feed keeps no dormancy, so every event is taken as live.
    /// </remarks>
    private void AddBlood(int tick, IReadOnlyDictionary<string, ParticleSystem> systems, FreeCamera viewing)
    {
        if (_frame.Effects is not { } effects)
        {
            return;
        }

        TickWindow.Between(effects.Blood.All, static blood => blood.Tick, tick - BloodWindowTicks, tick, _bloodNow);

        foreach ((int index, SceneBlood blood) in _bloodNow)
        {
            if (!_bloodBursts.TryGetValue(index, out (BloodBurst Impact, BloodBurst Spray) pair))
            {
                pair = BloodEffects.For(
                    blood,
                    new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z),
                    (viewing.Angles.Pitch, viewing.Angles.Yaw, viewing.Angles.Roll),
                    SeededDraw.For(SeededDraw.Of(index, 0, salt: 2)));

                _bloodBursts[index] = pair;

                if (_renderLog.IsEnabled(LogLevel.Debug))
                {
                    // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                    _renderLog.LogDebug(
                        "{Message}",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"blood {index} at tick {blood.Tick} on entity {blood.Entity}: {pair.Impact.System} " +
                            $"({(systems.ContainsKey(pair.Impact.System) ? "loaded" : "NO DEFINITION")}), {pair.Spray.System} " +
                            $"({(systems.ContainsKey(pair.Spray.System) ? "loaded" : "NO DEFINITION")})"));
                }
            }

            AddBloodBurst(BloodKeys + (index * 2L), pair.Impact, blood.Tick, systems);
            AddBloodBurst(BloodKeys + (index * 2L) + 1, pair.Spray, blood.Tick, systems);
        }
    }

    private void AddBloodBurst(long key, BloodBurst burst, int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        if (systems.TryGetValue(burst.System, out ParticleSystem? definition))
        {
            // `DispatchParticleEffect( name, origin, angles, … )` passes the origin as `vecStart` too: control point 1.
            _burstsNow.Add(new ParticleBurst(
                key, definition, burst.Point, tick, ParticleControlPoint.Unoriented(burst.Point.At)));
        }
    }

    /// <summary>Adds every sentry muzzle flash in the window at its barrel — `TF_3rdPersonMuzzleFlashCallback_SentryGun` (B415).</summary>
    /// <remarks>
    /// **`PATTACH_POINT_FOLLOW`, so the barrel is read every frame**, not once: the flash rides the barrel as the sentry
    /// turns. A sentry not posed here has no barrel to follow and its flash is not started, which stands in for the
    /// callback's `IsDormant` refusal — a sentry outside the recorder's view is not in the table, and one culled
    /// from this view would flash where nobody is looking.
    /// </remarks>
    private void AddSentryMuzzleFlashes(int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        if (_frame.Effects?.Dispatches is not { } dispatches)
        {
            return;
        }

        TickWindow.Between(
            dispatches.All, static dispatch => dispatch.Tick, tick - MuzzleFlashWindowTicks, tick, _dispatchesNow);

        foreach ((int index, SceneEffectDispatch dispatch) in _dispatchesNow)
        {
            // **Always built fresh, never from cache** (B577 review): whether a fresh build offers it at all is whether the
            // barrel resolves, and that is the query a cache would skip — a sentry upgrade swaps the model mid-window.
            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (!string.Equals(
                    dispatches.Names.Name(dispatch.Name), SentryMuzzleFlash.EffectName, StringComparison.Ordinal) ||
                !systems.TryGetValue(SentryMuzzleFlash.System(dispatch.Flags), out ParticleSystem? definition) ||
                _models.AttachmentPoint(dispatch.Entity, dispatch.Attachment) is not { } barrel)
            {
                continue;
            }

            _burstsNow.Add(new ParticleBurst(MuzzleFlashKeys + index, definition, barrel, dispatch.Tick));
        }
    }

    /// <summary>What a corpse is made with: its flames, its cold, its shocks (B1092) and a decapitated one's spurt (B762).</summary>
    /// <remarks>
    /// <code>
    /// // C_TFRagdoll::CreateTFRagdoll, c_tf_player.cpp:735-740, :928-940
    /// if ( m_bIceRagdoll )    ParticleProp()->Create( "xms_icicle_impact_dryice", PATTACH_ABSORIGIN_FOLLOW );
    /// if ( m_bBurning )       ParticleProp()->Create( "burningplayer_corpse", PATTACH_ABSORIGIN_FOLLOW );
    /// if ( m_bElectrocuted )  ParticleProp()->Create( m_iTeam == TF_TEAM_RED ? "electrocuted_red" : "electrocuted_blue", PATTACH_ABSORIGIN_FOLLOW );
    /// // C_TFRagdoll::OnDataChanged, :1242-1257, when the ragdoll is created rather than gibbed
    /// if ( IsDecapitation() ) { …; bBlood = !( UseSillyGibs() || ( MvM &amp;&amp; player on TF_TEAM_PVE_INVADERS ) );
    ///                          if ( bBlood ) ParticleProp()->Create( "blood_decap", PATTACH_POINT_FOLLOW, "head" ); }
    /// </code>
    /// The ragdoll owns each, so the spurt follows the `head` attachment of the drawn body, which a decapitated corpse answers with
    /// the head left on (`GetAttachment`, `:1321-1333`), and it is offered while the body is posed. **The others follow the entity's origin**, which goes with a body
    /// that falls (<see cref="Fallen"/>). A finished one is not
    /// offered while playing, as an owned dispatch is not (finding 86). **The corpses are the client's.** The effects
    /// are listed as the list grows, so a frame walks only them; a list replaced or shorter is listed again.
    /// *Interpolated:* `UseSillyGibs` is false (no `-sillygibs`, an ordinary client's violence, and no Pyrovision, which is
    /// not built), and the corpse's own team stands for its found player's.
    /// </remarks>
    private void AddCorpseEffects(
        DemoHost? host, int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        IReadOnlyList<SceneRagdoll> corpses = host?.Corpses.All ?? [];
        bool mannVsMachine = host?.Frame?.Rules.MannVsMachine == true;

        if (!ReferenceEquals(_bleedingOf, corpses) || corpses.Count < _bleedingListed)
        {
            _bleedingOf = corpses;
            _bleedingListed = 0;
            _corpseEffects.Clear();
        }

        for (; _bleedingListed < corpses.Count; _bleedingListed++)
        {
            SceneRagdoll made = corpses[_bleedingListed];
            long next = CorpseKeys + ((long)_bleedingListed << 2);
            bool halloween = made.Bombinomicon && host is not null &&
                TfHolidays.IsHalloweenActive(host.ConVars.Value, host.Frame?.Rules.MapHolidayType ?? 0, TfHolidays.WatcherClock);
            foreach (string system in MadeWith(made, halloween))
            {
                _corpseEffects.Add((_bleedingListed, system, next++));
            }

            if (Bleeds(mannVsMachine, made))
            {
                _corpseEffects.Add((_bleedingListed, DecapitationBlood, DecapitationKeys + _bleedingListed));
            }
        }

        foreach ((int index, string system, long key) in _corpseEffects)
        {
            SceneRagdoll corpse = corpses[index];
            if (corpse.FirstTick > tick || (_played && _particles.IsGone(key)) || !systems.TryGetValue(system, out ParticleSystem? definition))
            {
                continue;
            }

            // `DispatchParticleEffect( name, origin, GetAbsAngles() )`: the world's, where the blast went off.
            if (corpse.Gib)
            {
                if (ClientPhysics.Of(host)?.Corpses.Blasts.TryGetValue(index, out Vector3 blast) == true)
                {
                    _burstsNow.Add(new ParticleBurst(key, definition, ParticleControlPoint.Facing(blast, 0f), corpse.FirstTick));
                }

                continue;
            }

            // Past the corpses' own range nothing is drawn, and the index is the arms' (`RagdollProps.Fill`).
            int body = RagdollProps.FirstCorpseEntityIndex + index;
            if (body >= ViewmodelScene.ArmsEntityIndex)
            {
                break;
            }

            // `StopParticlesNamed( "drg_fiery_death", true, true )`: all but that, and at once. One that dissolved stops them, and they go out (B1303).
            (int Tick, bool Ash)? hidden = ClientPhysics.Of(host)?.Dissolves.HiddenAt(body);

            if (hidden is { Ash: true } && system != AshEffect)
            {
                continue;
            }

            int? stops = hidden is { Ash: false } gone ? gone.Tick : null;
            // One who blows up first stops them all as it goes, and they go out (`EndFadeOut`, `c_tf_player.cpp:1634-1650`).
            bool atOnce = corpse is { Ash: true, Bombinomicon: false } && system != AshEffect;

            if (system == DecapitationBlood)
            {
                if (_models.AttachmentPoint(body, "head") is { } head)
                {
                    _burstsNow.Add(new ParticleBurst(key, definition, head, corpse.FirstTick, StopTick: stops) { RemovedWhenUnoffered = atOnce });
                }
            }
            else if (((Animates(host, body) ? _models.AbsOrigin(body) : Fallen(body)) ?? Lying(host, body, hidden is not null || corpse.Ash)) is { } at)
            {
                _burstsNow.Add(new ParticleBurst(key, definition, at, corpse.FirstTick, StopTick: stops)
                {
                    RemovedWhenUnoffered = atOnce,

                    // The boxes are on the bones, and the prop's own pose is where he died: they were posed with this point.
                    Model = () => _models.PosedHitboxes(body) is { } posed ? (posed.Boxes, at.At) : null,
                });
            }
        }
    }

    /// <summary>Whether a corpse still plays its death animation, an entity standing at its origin and no ragdoll.</summary>
    private static bool Animates(DemoHost? host, int body) =>
        ClientPhysics.Of(host)?.Corpses.Bodies.TryGetValue(body, out CorpseBody? made) == true && made.Ragdoll is null;

    /// <summary>`GetRagdollOrigin()` and no angles, which `RagdollMoved` puts the entity at (`c_baseanimating.cpp:4608-4609`).</summary>
    private ParticleControlPoint? Fallen(int body) => _models.RootBone(body) is { } root ? ParticleControlPoint.Facing(root.At, 0f) : null;

    /// <summary>
    /// The same by the physics, for one that is hidden, whose bones nothing sets up any more, and one to be ash, whose flames are to go as it is
    /// hidden and at no frame before that posed none; null for any other.
    /// </summary>
    private static ParticleControlPoint? Lying(DemoHost? host, int body, bool hidden) =>
        hidden && ClientPhysics.Of(host)?.Corpses.Place(body) is { } root ? ParticleControlPoint.Facing(root, 0f) : null;

    /// <summary>
    /// The effects `CreateTFRagdoll` makes on a corpse, in its order; on one in pieces, which it never makes, only the blast of the Bombinomicon
    /// (`CreateTFGibs`, `c_tf_player.cpp:1092-1098`, B1305).
    /// </summary>
    /// <param name="corpse">The corpse.</param>
    /// <param name="halloween">`IsHolidayActive( kHoliday_Halloween )`.</param>
    internal static IEnumerable<string> MadeWith(SceneRagdoll corpse, bool halloween = false)
    {
        if (corpse.Gib)
        {
            if (corpse.Bombinomicon)
            {
                yield return halloween ? "bombinomicon_burningdebris_halloween" : "bombinomicon_burningdebris";
            }

            yield break;
        }

        if (corpse.Ice)
        {
            yield return "xms_icicle_impact_dryice";
        }

        if (corpse.Burning)
        {
            yield return "burningplayer_corpse";
        }

        if (corpse.Electrocuted)
        {
            yield return corpse.Team == SceneTeams.Red ? "electrocuted_red" : "electrocuted_blue";
        }

        if (corpse.Ash)
        {
            yield return AshEffect;
        }
    }

    /// <summary>What one that burns to ash is made with, and is all that is left of it (`c_tf_player.cpp:941-945`, `:1447-1448`, B1303).</summary>
    private const string AshEffect = "drg_fiery_death";

    /// <summary>
    /// Whether a corpse spurts: made as a ragdoll, a decapitation, and not an invading robot in Mann vs. Machine
    /// (`!pPlayer` bleeds, so only a found player is an invader).
    /// </summary>
    internal static bool Bleeds(bool mannVsMachine, SceneRagdoll corpse) =>
        !corpse.Gib && RagdollProps.IsDecapitation(corpse) &&
        !(corpse.PlayerIndex is not null && corpse.Team == SceneTeams.Blu && mannVsMachine);

    /// <summary>The corpse list <see cref="_corpseEffects"/> lists.</summary>
    private IReadOnlyList<SceneRagdoll>? _bleedingOf;

    /// <summary>How many of <see cref="_bleedingOf"/>'s corpses have been asked what they were made with.</summary>
    private int _bleedingListed;

    /// <summary>What the corpses were made with, each by its corpse's place in the list, its system and its key.</summary>
    private readonly List<(int Corpse, string System, long Key)> _corpseEffects = [];

    /// <summary>Draws every medigun beam at this tick — `CWeaponMedigun::UpdateEffects` (B396).</summary>
    /// <remarks>
    /// Control point 0 follows the medigun's `muzzle`; control point 1 the target's origin plus 50 up
    /// (`PATTACH_ABSORIGIN_FOLLOW`, offset `( 0, 0, 50 )`), both read every frame. A stopped beam fades.
    /// **A seek into a beam replays at most two seconds of it**, from where it was first met: the beam's own particles
    /// live well under that, so the picture is the same as replaying from its start. *Not built:* the revive marker's
    /// `healbeam` (MvM). In the medic's own eyes control point 0 is the hands' muzzle (<see cref="MedigunMuzzle"/>, B539).
    /// </remarks>
    private void AddHealBeams(IMomentSource source, int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        ItemSchema? items = _world.Items;
        ClientEntityList? entities = (source as DemoMoments)?.Host?.Entities;

        AddHealBeams(
            _frame.HealBeams?.All ?? [],
            source.Recorder,
            _drawn.PlayersAt,
            beam => beam.Item is { } item ? items?.CustomParticle(item, beam.Team) : null,
            !_frame.Playing,
            _frame.HealTargetMarker,
            tick,
            systems,
            _frame.FirstPerson ? _frame.Followed : null,
            beam => beam.Owner is { } owner && entities?.Get(owner)?.ActiveWeapon == beam.Medigun,
            _particles.Clock);
    }

    /// <summary>The same over the demo's beams as data, which a test can supply (D214).</summary>
    /// <param name="beams">Every beam of the demo.</param>
    /// <param name="recorder">The recording player's entity, or null.</param>
    /// <param name="playedAt">Every player as a playing frame at a tick draws him, by entity.</param>
    /// <param name="customParticle">A beam's item's `custom_particlesystem`, or null.</param>
    /// <param name="paused">Whether playback is paused.</param>
    /// <param name="healTargetMarker">`hud_medichealtargetmarker`.</param>
    /// <param name="tick">The tick being shown.</param>
    /// <param name="systems">The loaded particle systems by name.</param>
    /// <param name="inEyesOf">The player whose eyes the view is in, or null for any other camera.</param>
    /// <param name="handsHold">Whether the beam's medic holds THIS medigun in his hands; null for never.</param>
    /// <param name="clock">
    /// The client's clock the fade window is counted on (B880 review 14, item 1): a stopped beam's particles live out their
    /// lives on `gpGlobals->frametime`, which a server pause holds; null for one that never pauses.
    /// </param>
    internal void AddHealBeams(
        IReadOnlyList<SceneHealBeam> beams,
        int? recorder,
        Func<int, Dictionary<int, ScenePlayer>> playedAt,
        Func<SceneHealBeam, string?> customParticle,
        bool paused,
        bool healTargetMarker,
        int tick,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        int? inEyesOf = null,
        Func<SceneHealBeam, bool>? handsHold = null,
        ClientClock? clock = null)
    {
        clock ??= ClientClock.None;
        double now = clock.ClientTickAt(tick);

        if (tick < _healBeamTick)
        {
            _healBeamFrom.Clear();
        }

        _healBeamTick = tick;

        // **A paused frame keeps the effect where playing left it** (B538): the client simulates no particle while
        // paused (`ParticleMgr()->Simulate( gpGlobals->frametime )`, cdll_client_int.cpp:2234, on a frame time of 0),
        // so a beam stays between the INTERPOLATED positions the last playing frame drew, while every entity snaps
        // to its last received one (B399). A seek that lands paused is caught up the same way and left there.
        // ponytail: a scan over every beam, 1,211 on f12; an interval index if a demo ever carries far more.
        for (int index = 0; index < beams.Count; index++)
        {
            SceneHealBeam beam = beams[index];

            if (beam.Start > tick || (beam.End is { } end && now >= clock.ClientTickAt(end) + HealBeamFadeTicks))
            {
                continue;
            }

            // `bHealTargetMarker && pFiringPlayer == pLocalPlayer`: only the recording medic's own beam, and only when
            // the config asks. A SourceTV recording's local player is never a medic.
            bool targeted = healTargetMarker && beam.Owner is { } medic && medic == recorder;
            string name = HealBeamFeed.EffectName(beam.Team, beam.ChargeRelease, targeted);

            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (!systems.TryGetValue(name, out ParticleSystem? definition) ||
                MedigunMuzzle(beam, inEyesOf, handsHold) is not { } muzzle)
            {
                continue;
            }

            // **Where the frame DREW them** (B523): `UpdateControlPoint` reads the patient's `GetAbsOrigin()`
            // (particle_property.cpp:637), interpolated while playing. This read the newest recorded frame, which leads
            // the drawn player by the interpolation delay — the beam ended ahead of anyone running.
            if (!_playersNow.TryGetValue(beam.Target, out Vector3 target))
            {
                continue;
            }

            if (!_healBeamFrom.TryGetValue(index, out int from))
            {
                from = Math.Max(beam.Start, (int)clock.DemoTickAt(now - HealBeamFadeTicks));
                _healBeamFrom[index] = from;
            }

            // The patient's own axes, which the trail's `bias in local system` lays its sphere in (B529): his entity's, not those
            // he is drawn at (B1265).
            ParticleControlPoint patient = OnPlayer(target + new Vector3(0f, 0f, 50f), _anglesNow.GetValueOrDefault(beam.Target));

            // **A beam met by a seek is caught up along the path its two ends were DRAWN on while playing** (B527,
            // B538), not between where they stand now: asked only for the ticks a catch-up steps and for a paused frame.
            Vector3? medicDrawn = beam.Owner is { } owner && _playersNow.TryGetValue(owner, out Vector3 drawn) ? drawn : null;
            float medicYaw = beam.Owner is { } healer ? _yawsNow.GetValueOrDefault(healer) : 0f;
            Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> history =
                HealBeamHistory(playedAt, beam, muzzle, medicDrawn, medicYaw, patient);

            (ParticleControlPoint at, ParticleControlPoint? far) = paused ? history(tick) : (muzzle, patient);

            _burstsNow.Add(new ParticleBurst(HealBeamKeys + (2L * index), definition, at, from, far, beam.End, history));

            // The item's `custom_particlesystem`, created beside the beam on the same two points (`:2469-2479`).
            if (customParticle(beam) is { } custom &&
                systems.TryGetValue(custom, out ParticleSystem? added))
            {
                _burstsNow.Add(new ParticleBurst(HealBeamKeys + (2L * index) + 1, added, at, from, far, beam.End, history));
            }
        }
    }

    /// <summary>A live beam's <see cref="HealBeamThen"/> as a burst's history.</summary>
    /// <remarks>
    /// Its own method because a lambda in the loop body captured the loop's locals, so the compiler allocated the
    /// closure at the top of EVERY iteration over all the demo's beams, live or not (B574).
    /// </remarks>
    private static Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> HealBeamHistory(
        Func<int, Dictionary<int, ScenePlayer>> playedAt,
        SceneHealBeam beam,
        ParticleControlPoint muzzle,
        Vector3? medicDrawn,
        float medicYaw,
        ParticleControlPoint patient) =>
        then => HealBeamThen(playedAt(then), beam, muzzle, medicDrawn, medicYaw, patient);

    /// <summary>Control point 0 of a beam — the medigun's `muzzle` as `CEconEntity::GetAttachment` answers it (B539).</summary>
    /// <remarks>
    /// <code>
    /// // econ_entity.cpp:1135-1178 — a c_model whose owner is not drawn (the view in his eyes) gets a
    /// // C_ViewmodelAttachmentModel on his viewmodel; :1978-1984 — GetAttachment answers from it when it exists.
    /// // particle_property.cpp:608-611 — a failed GetAttachment falls back to the weapon's own C_BaseAnimating one.
    /// </code>
    /// So in the medic's own eyes the beam starts at the hands' muzzle, on the hands' axes, which the path's bulge
    /// (bulge control 1, the start point's forward) follows: TF2's beam swings out along the first-person gun.
    ///
    /// The hands' model is the one `SetOuter( this )` tied to THIS medigun (`:1157`), so it is used only while the hands
    /// hold it; holding anything else, the hands model here is that weapon's and the world muzzle stands.
    /// `r_drawviewmodel` is not consulted: `UpdateAttachmentModels` creates the model on `!ShouldDrawThisPlayer()` alone,
    /// and `GetAttachment` poses it whether or not it is drawn. `FlashPoint` differs on purpose:
    /// `CreateMuzzleFlashEffects` itself returns under `r_drawviewmodel 0`. A medigun that IS its own viewmodel (not
    /// attached to hands) gets no attachment model (`:1135` tests `ShouldAttachToHands`), so `GetAttachment` is the
    /// world weapon's — where `FlashPoint` takes the arms' muzzle because `GetAppropriateWorldOrViewModel` returns
    /// the viewmodel itself. The two differ because the engine's two calls do.
    /// </remarks>
    private ParticleControlPoint? MedigunMuzzle(SceneHealBeam beam, int? inEyesOf, Func<SceneHealBeam, bool>? handsHold) =>
        WeaponMuzzle(beam.Medigun, inEyesOf is { } eyes && beam.Owner == eyes && handsHold is not null && handsHold(beam));

    /// <summary>A weapon's `muzzle` as `CEconEntity::GetAttachment` answers it (`econ_entity.cpp:1967-2006`).</summary>
    /// <param name="weapon">The weapon.</param>
    /// <param name="inHands">Whether the view is in its holder's eyes and his hands hold it.</param>
    private ParticleControlPoint? WeaponMuzzle(int weapon, bool inHands) =>
        (inHands ? _models.AttachmentPoint(ViewmodelScene.WeaponEntityIndex, "muzzle") : null) ?? _models.AttachmentPoint(weapon, "muzzle");

    /// <summary>
    /// Where a beam's two ends were drawn by a playing frame at a tick — <see cref="FollowedPoint"/>, the muzzle carried
    /// with its medic as this frame posed him.
    /// </summary>
    internal static (ParticleControlPoint At, ParticleControlPoint? End) HealBeamThen(
        Dictionary<int, ScenePlayer> played,
        SceneHealBeam beam,
        ParticleControlPoint muzzle,
        Vector3? medicDrawn,
        float medicYaw,
        ParticleControlPoint patient)
    {
        ParticleControlPoint at = muzzle;
        ParticleControlPoint end = patient;

        if (medicDrawn is { } drawn && beam.Owner is { } owner && played.TryGetValue(owner, out ScenePlayer medic))
        {
            at = FollowedPoint.Then(muzzle, drawn, drawn, medicYaw, new Vector3(medic.X, medic.Y, medic.Z), medic.Yaw);
        }

        // `PATTACH_ABSORIGIN_FOLLOW` with an offset: the patient's end has no lever arm to turn, only his movement.
        if (played.TryGetValue(beam.Target, out ScenePlayer target))
        {
            end = OnPlayer(new Vector3(target.X, target.Y, target.Z + 50f), target.AbsAngles);
        }

        return (at, end);
    }

    /// <summary>Draws the pluses on every overhealed player — `C_TFPlayer::UpdateOverhealEffect` (B538).</summary>
    /// <remarks>
    /// `overhealedplayer_blue_pluses` or its red twin on the player's origin (`PATTACH_ABSORIGIN_FOLLOW`), born on his
    /// hitboxes and riding them. The definition's "control point to disable rendering if it is the camera" is 0, so the
    /// player whose eyes the view is in shows none (`CNewParticleEffect::DrawModel`, particles_new.cpp:541-571).
    /// </remarks>
    private void AddOverheals(int tick, IReadOnlyDictionary<string, ParticleSystem> systems) =>
        AddOverheals(
            _frame.Overheals ?? [],
            _drawn.PlayersAt,
            !_frame.Playing,
            _frame.FirstPerson ? _frame.Followed : null,
            tick,
            systems,
            _frame.Seeked,
            _frame.Dormancy is { } dormancy ? dormancy.IsDormant : null);

    /// <summary>The same over the host's effects as data, which a test can supply (D214).</summary>
    /// <param name="runs">Every player's effects that still have particles (`DemoHost.OverhealsInto`).</param>
    /// <param name="playedAt">Every player as a playing frame at a tick draws him, by entity.</param>
    /// <param name="paused">Whether playback is paused.</param>
    /// <param name="inEyes">The player whose eyes the view is in, or null.</param>
    /// <param name="tick">The tick being shown.</param>
    /// <param name="systems">The loaded particle systems by name.</param>
    /// <param name="seeked">Whether the frame landed by a seek, which steps every effect again.</param>
    /// <param name="dormantAt">Whether an entity was dormant on a tick, or null for never.</param>
    internal void AddOverheals(
        IReadOnlyList<OverhealRun> runs,
        Func<int, Dictionary<int, ScenePlayer>> playedAt,
        bool paused,
        int? inEyes,
        int tick,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        bool seeked = false,
        Func<int, int, bool>? dormantAt = null)
    {
        _overhealFrom.Frame(tick, seeked);

        for (int index = 0; index < runs.Count; index++)
        {
            OverhealRun run = runs[index];
            int entity = run.Entity;
            long key = OverhealKeys + ((long)run.Made << 7) + entity;

            if (entity == inEyes)
            {
                // Not drawn there; out of his eyes again, it is met as a seek meets it.
                _overhealFrom.Remove(key);
                continue;
            }

            if (OverhealEffects.EffectName(run.Team) is not { } name || !systems.TryGetValue(name, out ParticleSystem? definition))
            {
                continue;
            }

            bool shown = _playersNow.TryGetValue(entity, out Vector3 drawn);
            (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? posed = _models.PosedHitboxes(entity);

            // Not drawn or not posed: offered undrawn on its last points (ParticleEffects), never left out.
            bool undrawn = !shown || posed is null;

            // His dormancy stops its emission from his first wake after the make (`OwnerSetDormantTo`,
            // particle_property.cpp:465-475), and none is stepped from a tick it had stopped on.
            Func<int, bool>? dormant = dormantAt is null
                ? null
                : DormantFrom(dormantAt, entity, AwakeFrom(dormantAt, entity, run.Made, tick));

            int from = _overhealFrom.Of(key, run.Made, dormant, placed: !undrawn);
            ParticleControlPoint now = OnPlayer(drawn, _anglesNow.GetValueOrDefault(entity));
            Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> history = then =>
                (playedAt(then).TryGetValue(entity, out ScenePlayer was)
                    ? OnPlayer(new Vector3(was.X, was.Y, was.Z), was.AbsAngles)
                    : now,
                 null);

            _burstsNow.Add(
                new ParticleBurst(
                    key,
                    definition,
                    paused ? history(tick).At : now,
                    from,
                    null,
                    run.Stop,
                    history)
                {
                    Model = posed is { } boxes ? () => boxes : null,
                    Undrawn = undrawn,
                    DormantAt = dormant,
                });
        }
    }

    /// <summary>Draws the glow on every crit-boosted player's weapon — `CTFPlayerShared::UpdateCritBoostEffect` (B903).</summary>
    /// <remarks>
    /// `critgun_weaponmodel_red` or `_blu` on the weapon the run began with (`PATTACH_ABSORIGIN_FOLLOW`: a bone-merged
    /// weapon's origin is its owner's), born on and locked to that weapon's hitboxes, a holstered one's included, which the
    /// moment poses in its hidden pass (`MomentScene.NoDrawWeapons`, `Holstered`, `UndrawnHeldWeapons`). Offered undrawn while the weapon is not posed.
    /// </remarks>
    private void AddCritBoosts(int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        CritBoosts boosts = _frame.Crits ?? new CritBoosts([], [], []);

        AddCritBoosts(
            boosts.Glows,
            _frame.Players,
            _drawn.PlayersAt,
            !_frame.Playing,
            tick,
            systems,
            _frame.Seeked,
            _frame.Dormancy is { } dormancy ? dormancy.IsDormant : null);

        StepCritPower(tick, boosts, _world.Scripts, _frame.Seeked, _frame.Reloads);
    }

    /// <summary>
    /// The players' `Weapon_General.CritPower` loops started and stopped this frame, after the demo charges' crit sounds it
    /// reached (<see cref="CritPowerSounds"/>, B906).
    /// </summary>
    internal IReadOnlyList<SceneSound> CritPowerSounds { get; private set; } = [];

    /// <summary>The CritPower loops playing.</summary>
    private readonly CritPowerSounds _critPower = new();

    /// <summary>
    /// The loops alive on the drawn host, from where each player is drawn — the loop plays from his entity (`entindex()`).
    /// </summary>
    /// <param name="tick">The frame's tick.</param>
    /// <param name="boosts">What the drawn host's players carry.</param>
    /// <param name="scripts">The sound scripts, or null without an install, which starts nothing.</param>
    /// <param name="seeked">Whether the frame landed by a seek.</param>
    /// <param name="reloads">The sound side's reload count (<see cref="SoundPresenter.Reloads"/>).</param>
    /// <remarks>
    /// Stepped without scripts too, against none, so a landing held there is heard and never left for a later recording's
    /// first frame (B903 review 16, Sonnet); none starts nothing.
    /// </remarks>
    internal void StepCritPower(
        int tick, CritBoosts boosts, IReadOnlyDictionary<string, SoundScriptEntry>? scripts, bool seeked, int reloads = 0) =>
        CritPowerSounds = _critPower.Step(
            tick, boosts.Loops, _critPowerAt ??= CritPowerAt, scripts ?? NoScripts, seeked, reloads, boosts.Charges);

    /// <summary>The scripts of no install.</summary>
    private static readonly Dictionary<string, SoundScriptEntry> NoScripts = [];

    /// <summary>A rebuild lands on the next frame: the loops hold their changes until the frame after (<see cref="CritPowerSounds.Land"/>).</summary>
    internal void LandCritPower() => _critPower.Land();

    /// <inheritdoc cref="CritPowerSounds.Landing"/>
    internal bool CritPowerLanding => _critPower.Landing;

    /// <inheritdoc cref="CritPowerSounds.ReloadsHeard"/>
    internal int CritPowerReloadsHeard => _critPower.ReloadsHeard;

    /// <summary>
    /// A frame whose effects do not run — no demo, no game, no particle systems or no trail definition — and so steps no
    /// loop: a landing held or a seek is still taken there, reading no loops, so none stops and none is left for a later
    /// recording's first frame (B903 reviews 16, 17, 20). Nothing else changes: a missing effect never destroys the loop,
    /// which only the display ending or a refresh does (`tf_player_shared.cpp:7541-7547`).
    /// </summary>
    /// <param name="tick">The frame's tick.</param>
    /// <param name="seeked">Whether the frame landed by a seek.</param>
    /// <param name="reloads">The sound side's reload count (<see cref="SoundPresenter.Reloads"/>).</param>
    internal void PassCritPower(int tick, bool seeked, int reloads)
    {
        if (_critPower.Landing || seeked)
        {
            CritPowerSounds = _critPower.Step(tick, [], _critPowerAt ??= CritPowerAt, NoScripts, seeked, reloads);
        }
        else
        {
            _critPower.PassCharges(tick);
        }
    }

    /// <summary><see cref="CritPowerAt"/>, made once rather than each frame.</summary>
    private Func<int, (float X, float Y, float Z)>? _critPowerAt;

    /// <summary>
    /// Where the frame drew a player, else where he went dormant: the loop names his entity (`tf_player_shared.cpp:7608`),
    /// and a dormant entity keeps its last origin. *Interpolated:* one in neither plays from the world's origin.
    /// </summary>
    private (float X, float Y, float Z) CritPowerAt(int entity)
    {
        if (_playersNow.TryGetValue(entity, out Vector3 drawn))
        {
            return (drawn.X, drawn.Y, drawn.Z);
        }

        // By index: a list's enumerator through the interface is an allocation per frame.
        IReadOnlyList<SceneDormantPlayer> dormant = _drawn.DormantAt(_frame.Tick);

        for (int index = 0; index < dormant.Count; index++)
        {
            if (dormant[index].EntityIndex == entity)
            {
                return (dormant[index].X, dormant[index].Y, dormant[index].Z);
            }
        }

        return default;
    }

    /// <summary>
    /// A drawn player's eye height, ducked (`FL_DUCKING`) or standing (`g_TFClassViewVectors`). *Interpolated:* one not
    /// drawn takes `TF_CLASS_UNDEFINED`'s standing height, never his feet.
    /// </summary>
    private static float EyeHeight(IReadOnlyList<ScenePlayer> players, int entity)
    {
        for (int index = 0; index < players.Count; index++)
        {
            ScenePlayer player = players[index];

            if (player.EntityIndex == entity)
            {
                int playerClass = player.PlayerClass ?? 0;

                return player.IsCrouched ? PlayerEye.Ducking(playerClass) : PlayerEye.Standing(playerClass);
            }
        }

        return PlayerEye.Standing(0);
    }

    /// <summary>
    /// The ticks <see cref="WarmUpCritBoosts"/> runs the crit path for, from the boost's first: a replay step, then two
    /// played ones. Not <see cref="ParticleEffects.WarmUpTicks"/>, whose steps follow a creation frame.
    /// </summary>
    private const int CritWarmUpTicks = 3;

    /// <summary>
    /// Runs the crit glow's own path once at level load on scratch state, so the first crit-boosted frame compiles none of
    /// it (B909): its glow offer, its `Weapon_General.CritPower` loop and that loop's deal.
    /// </summary>
    /// <param name="systems">The loaded particle systems by name.</param>
    /// <param name="scripts">The level's sound scripts, or null without an install, which deals nothing.</param>
    /// <param name="log">Where a throw is named.</param>
    /// <returns>
    /// How many glows were offered, how many effects the scratch scene built for them, the steps the last glow took
    /// (a replay step, then played ones) and the particles it holds, and how many sounds the scratch deck dealt; null
    /// when it threw.
    /// </returns>
    /// <remarks>
    /// **Parity of readiness, as <see cref="ParticleEffects.WarmUp"/>.** After that warm-up the glow's first frame on
    /// `b903_local.dem` still held 229 methods and 17.0 ms of main-thread tier-0 JIT, all crit-only, and it put the first
    /// `crit_power` start at tick 178 for 177. TF2 has nothing to compile.
    ///
    /// **The glow is offered drawn, as playback's first is**: the weapon is posed with one box (<see cref="OneWeaponPosed"/>),
    /// so the offer takes its model and history, and the scratch scene builds and steps the effect. The loop's start runs
    /// `EntitySounds.Emit` inside <see cref="StepCritPower"/>, and its deal here is <see cref="ScriptWaveDeck.Deal"/>. Which
    /// player glows is the host's (<see cref="CritBoostGlow"/>), whose walk ahead of playback compiles it off this thread.
    ///
    /// **No playback state is touched**: a new <see cref="BurstEffects"/> over a new <see cref="ParticleEffects"/>
    /// and a posed set of its own, a new <see cref="ScriptWaveDeck"/>, a null log, and the particle births left out of the
    /// `--measure` tally (<see cref="ParticleEffect.Uncounted"/>). Process-wide caches are shared: the glow's
    /// material name is filled into <see cref="ParticleEffects.MaterialOf"/>'s table here, the same value playback
    /// would compute. The sounds are made and dealt, not played. A throw is logged and passed over, since this runs
    /// inside the map load.
    /// </remarks>
#pragma warning disable CA1031 // The warm-up is not needed for playback; any failure in it must not fail the map load (above).
    internal static (int Glows, int Built, int Steps, int Particles, int Sounds)? WarmUpCritBoosts(
        IReadOnlyDictionary<string, ParticleSystem> systems,
        IReadOnlyDictionary<string, SoundScriptEntry>? scripts,
        ILogger log)
    {
        ArgumentNullException.ThrowIfNull(systems);
        ArgumentNullException.ThrowIfNull(log);

        try
        {
            using IDisposable uncounted = ParticleEffect.Uncounted();

            const int Entity = 1;
            const int Weapon = 2;
            const int From = 1;

            EntityModelSet models = new();
            ParticleEffects particles = new();
            ILogger nowhere = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
            BurstEffects bursts = new(particles, new OneWeaponPosed(Weapon), nowhere);
            ScriptWaveDeck deck = new();
            IReadOnlyList<ScenePlayer> players = [new(Entity, 0f, 0f, 0f, 2, 150, 1) { ActiveWeapon = Weapon }];
            int glows = 0;
            int sounds = 0;

            // Three steps, not the particle warm-up's creation frame plus three played steps: the scratch
            // scene has shown no earlier tick (`_burstShown` is NaN), and the glow was made at tick 0, one
            // before `From`, so the first offer replays it for one step rather than taking a creation frame,
            // then two played steps follow. The count is what the measured runs ran.
            CritBoosts boosts = new([new CritBoostRun(Entity, Weapon, 2, From - 1)], [new CritPowerLoop(Entity, From - 1)], []);

            for (int tick = From; tick < From + CritWarmUpTicks; tick++)
            {
                // Each tick's offer alone, as `StepOver` clears it.
                bursts._burstsNow.Clear();
                bursts.DrawnPlayers(players);
                bursts.AddCritBoosts(boosts.Glows, players, static _ => [], paused: false, tick, systems);
                glows = Math.Max(glows, bursts.Bursts.Count);
                bursts.StepCritPower(tick, boosts, scripts, seeked: false);
                particles.Bursts(bursts.Bursts, PlaybackClock.DefaultIntervalPerTick, systems, tick);

                foreach (SceneSound sound in bursts.CritPowerSounds)
                {
                    sounds += scripts is not null && deck.Deal(sound, scripts) is not null ? 1 : 0;
                }
            }

            // Playback asks the model set itself, which the stand-in above is not: its weapon boxes, and the view model's glow
            // its origin (`PATTACH_ABSORIGIN_FOLLOW`), asked only once it is posed. Empty here, each compiles and answers null.
            _ = models.PosedHitboxes(Weapon);
            _ = models.AbsOrigin(Weapon);

            // The last offer's glow: how many steps it took (replay and played alike) and how many particles it holds.
            long glowKey = bursts.Bursts.Count > 0 ? bursts.Bursts[0].Key : -1L;

            int born = particles.BurstParticles(glowKey)?.Count ?? 0;

            return (glows, particles.BurstBuilds, particles.BurstSteps(glowKey), born, sounds);
        }
        catch (Exception failure)
        {
            log.LogWarning(failure, "{Message}", "warming the crit glow's path failed; its first frame compiles it");

            return null;
        }
    }
#pragma warning restore CA1031

    /// <summary>
    /// <see cref="WarmUpCritBoosts"/>'s posed entities: one weapon posed with one box at the world's origin, and nothing else
    /// posed — so the glow takes the drawn branch with no model loaded.
    /// </summary>
    private sealed class OneWeaponPosed(int weapon) : IPosedEntities
    {
        private readonly (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt) _posed =
            ([ModelHitbox.At(-Vector3.One, Vector3.One, Vector3.Zero)], Vector3.Zero);

        public CollationView? WorldView => null;

        public (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? PosedHitboxes(int entity) => entity == weapon ? _posed : null;

        public bool IsPosed(int entity) => entity == weapon;

        public (float X, float Y, float Z)? AttachmentPosition(int entity, string name) => null;

        public (float X, float Y, float Z)? AttachmentPosition(int entity, int number) => null;

        public (float X, float Y, float Z)? AttachmentPositionOnDemand(int entity, int number) => null;

        public ParticleControlPoint? AttachmentPoint(int entity, int number) => null;

        public ParticleControlPoint? AttachmentPoint(int entity, string name) => null;

        public int AttachmentIndex(int entity, string name) => 0;

        public int ModelAttachmentIndex(string model, string name) => 0;

        public ParticleControlPoint? AbsOrigin(int entity) => null;

        public ParticleControlPoint? HeadBone(int entity) => null;

        public void SetUpUnposed(int entity)
        {
            // One weapon, posed as it is made.
        }

        public ParticleControlPoint? RootBone(int entity) => null;

        public ParticleControlPoint ViewModelEffectPoint(ParticleControlPoint point) => point;

        public float? TraceHitboxes(int entity, Vector3 start, Vector3 delta, int mask) => null;

        public Vector3? HitboxPointNearest(int entity, int number, Vector3 viewer) => null;

        public ScenePose? PlaceOf(SceneProp prop) => prop.AttachedTo is null ? prop.Pose : null;

        public (Vector3 Min, Vector3 Max) RenderBoundsWorldspace(SceneProp prop) => default;
    }

    /// <summary>The same over the host's effects as data, which a test can supply (D214).</summary>
    /// <param name="runs">Every player's glows that still have particles (`DemoHost.CritBoostsInto`).</param>
    /// <param name="players">The players as the frame drew them.</param>
    /// <param name="playedAt">Every player as a playing frame at a tick draws him, by entity.</param>
    /// <param name="paused">Whether playback is paused.</param>
    /// <param name="tick">The tick being shown.</param>
    /// <param name="systems">The loaded particle systems by name.</param>
    /// <param name="seeked">Whether the frame landed by a seek, which steps every effect again.</param>
    /// <param name="dormantAt">Whether an entity was dormant at a tick, or null for never.</param>
    /// <remarks>
    /// Every run is offered, undrawn when its player or weapon is not posed this frame, since one unoffered is removed: the
    /// engine's every end of the glow is `StopEmissionAndDestroyImmediately` (`tf_player_shared.cpp:7530`). The exception is
    /// a weapon deleted under it, whose property releases it (`particle_property.cpp:69-74`, :259-279): drawn on the weapon's
    /// last points, stopped and released, it goes at once when asleep; restarted, it emits there again; stopped by a refresh
    /// or the display ending, it fades.
    /// </remarks>
    internal void AddCritBoosts(
        IReadOnlyList<CritBoostRun> runs,
        IReadOnlyList<ScenePlayer> players,
        Func<int, Dictionary<int, ScenePlayer>> playedAt,
        bool paused,
        int tick,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        bool seeked = false,
        Func<int, int, bool>? dormantAt = null)
    {
        _critFrom.Frame(tick, seeked);

        for (int index = 0; index < runs.Count; index++)
        {
            CritBoostRun run = runs[index];
            int entity = run.Entity;
            long key = CritBoostKeys + ((long)run.Made << 7) + entity;
            bool loaded = systems.TryGetValue(CritBoostEffects.EffectName(run.Team), out ParticleSystem? definition);
            bool shown = _playersNow.TryGetValue(entity, out Vector3 drawn);
            (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? posed = _models.PosedHitboxes(run.Weapon);

            // The local player's is on his view model (`tf_player_shared.cpp:7555-7557`), posed only in the first person on
            // him, when he himself is not: it stands at the view model's origin (`PATTACH_ABSORIGIN_FOLLOW`).
            ParticleControlPoint? viewModelAt = run.OnViewModel && posed is not null ? _models.AbsOrigin(run.Weapon) : null;
            shown = run.OnViewModel ? viewModelAt is not null : shown;

            // Once per run, at Information: the viewer logs no Debug, and whether a glow was offered is the first question.
            if (_renderLog.IsEnabled(LogLevel.Information) && _loggedCritBoosts.Add(key))
            {
                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                _renderLog.LogInformation(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"crit glow from tick {run.Made} on player {entity}, weapon {run.Weapon}: " +
                        $"{(loaded ? "loaded" : "NO DEFINITION")}, {(shown ? "player drawn" : "player NOT DRAWN")}, " +
                        $"{(posed is { Boxes.Count: > 0 } boxes ? $"{boxes.Boxes.Count} boxes posed at {boxes.PosedAt}, first box at {boxes.Boxes[0].Within(new Vector3(0.5f))}" : "weapon NOT POSED")}, " +
                        $"player at {drawn}"));
            }

            if (!loaded)
            {
                continue;
            }

            // Unposed, the view model is still where each frame puts it, the view's eye (`CViewRender::SetUpViews`,
            // view.cpp:690-693, :764-767), which playing his recording is his. *Interpolated:* facing his yaw, not his pitch;
            // without `CalcViewModelView`'s bob and offset (:767); and no eye height mid-duck, only standing or ducked.
            ParticleControlPoint now = viewModelAt ?? ParticleControlPoint.Facing(
                run.OnViewModel ? drawn + new Vector3(0f, 0f, EyeHeight(players, entity)) : drawn, _yawsNow.GetValueOrDefault(entity));

            // *Interpolated:* the view model keeps no history here, so a replay takes its point as it is now.
            Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> history = run.OnViewModel
                ? _ => (now, null)
                : then =>
                    (playedAt(then).TryGetValue(entity, out ScenePlayer was)
                        ? ParticleControlPoint.Facing(new Vector3(was.X, was.Y, was.Z), was.Yaw)
                        : now,
                     null);

            // Released, its weapon deleted: its property is gone, so nothing moves its points from the weapon's last tick.
            // It is drawn all the same — `CNewParticleEffect::DrawModel` asks nothing of an owner (particles_new.cpp:509-601).
            // *Interpolated:* its control point's entity is taken to read null, giving no boxes (the hitbox initializers
            // over a deleted entity are not read), and a tick no playing frame drew him takes where he is now.
            ParticleControlPoint here = now;

            if (run.Released is { } released)
            {
                (ParticleControlPoint At, ParticleControlPoint? End) last = history(released - 1);
                Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> owned = history;

                history = then => then < released ? owned(then) : last;
                here = last.At;
                posed = null;
            }

            // Not posed or the player not drawn: offered undrawn on its last points (ParticleEffects), never left out.
            bool undrawn = run.Released is null && (!shown || posed is null);
            Func<int, bool>? weaponDormant = dormantAt is null || run.OnViewModel
                ? null
                : DormantFrom(dormantAt, run.Weapon, AwakeFrom(dormantAt, run.Weapon, run.Made, tick), run.Released);

            // The weapon's property holds it, so the weapon's dormancy stops its emission (`OwnerSetDormantTo`,
            // particle_property.cpp:465-475), from the weapon's first wake after the make, as for an econ effect —
            // the make, not the window a seek steps from (D270). A released glow's property was destroyed with its
            // weapon (`~CParticleProperty`, particle_property.cpp:69-74), so a later dormancy of the index never
            // reaches it: held as it was. Restarted, it was stopped from the deletion to the restart, which
            // `SetDormant` is too (`StopEmission`/`StartEmission`). The view model is the scene's own, never dormant.
            Func<int, bool>? stopped = run is { Released: { } stop, Rearmed: { } restart }
                ? StoppedBetween(weaponDormant, stop, restart)
                : weaponDormant;

            _burstsNow.Add(
                new ParticleBurst(
                    key,
                    definition!,
                    paused ? history(tick).At : here,
                    _critFrom.Of(key, run.Made, stopped, placed: !undrawn),
                    null,

                    // A released glow stops at the deletion, or, restarted, where a refresh or the display ending stops it.
                    run.Rearmed is null ? run.Released : run.Stop,
                    history)
                {
                    Model = posed is { } weaponBoxes ? () => weaponBoxes : null,
                    Undrawn = undrawn,

                    // Every end of an owned glow is `StopEmissionAndDestroyImmediately` (:7530); a released one's only
                    // stops it (:7533-7536), and it fades.
                    RemovedWhenUnoffered = run.Released is null,

                    // Its property's release: removed at once if asleep, which only a glow still stopped since can be.
                    Released = run.Released is not null && run.Rearmed is null,

                    // The local player's: `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (:7587-7593), drawn in the view-model pass.
                    ViewModel = run.OnViewModel,
                    DormantAt = stopped,
                });
        }
    }

    /// <summary>
    /// A restarted glow's emission: stopped from its release to its restart, and by its weapon's dormancy before.
    /// </summary>
    /// <remarks>
    /// The weapon's dormancy stops nothing from the release on: its property is gone (`~CParticleProperty`,
    /// particle_property.cpp:69-74), and `StartEmission` (`tf_player_shared.cpp:7595-7598`) re-arms a glow it had stopped.
    /// </remarks>
    private static Func<int, bool> StoppedBetween(Func<int, bool>? weaponDormant, int stop, int restart) =>
        then => then < stop ? weaponDormant?.Invoke(then) ?? false : then < restart;

    /// <summary>An owner's dormancy from a tick on, awake before it, and held from the tick before a release on.</summary>
    private static Func<int, bool> DormantFrom(Func<int, int, bool> dormantAt, int owner, int awake, int? released = null) =>
        then =>
        {
            int asked = released is { } stop ? Math.Min(then, stop - 1) : then;

            return asked >= awake && dormantAt(owner, asked);
        };

    /// <summary>
    /// Draws the icons over players' heads — `C_TFPlayer::AddOverheadEffect` and `UpdateOverheadEffects` (B765): each at his
    /// origin (`PATTACH_ABSORIGIN_FOLLOW`) plus <see cref="OverheadIcons.Offset"/>, spaced across the line from the
    /// recorder's eyes to his.
    /// </summary>
    private void AddOverheadIcons(int? recorder, int tick, IReadOnlyDictionary<string, ParticleSystem> systems) =>
        AddOverheadIcons(
            _ => _frame.Players,
            _drawn.DormantAt,
            recorder,
            _drawn.PlayersAt,
            !_frame.Playing,
            _frame.FirstPerson ? _frame.Followed : null,
            new Vector3(_frame.Viewing.Origin.X, _frame.Viewing.Origin.Y, _frame.Viewing.Origin.Z),
            tick,
            systems,
            _frame.Seeked);

    /// <summary>The same over the demo's players as data, which a test can supply (D214).</summary>
    /// <param name="recordedAt">The recorded players on a tick.</param>
    /// <param name="dormantAt">The dormant players on a tick.</param>
    /// <param name="recorder">The local player's entity, or null.</param>
    /// <param name="playedAt">Every player as a playing frame at a tick draws him, by entity.</param>
    /// <param name="paused">Whether playback is paused.</param>
    /// <param name="inEyes">The player whose eyes the view is in, or null.</param>
    /// <param name="camera">The view's origin.</param>
    /// <param name="tick">The tick being shown.</param>
    /// <param name="systems">The loaded particle systems by name.</param>
    /// <param name="seeked">Whether the frame was reached by a seek, after which each icon is met again.</param>
    internal void AddOverheadIcons(
        Func<int, IReadOnlyList<ScenePlayer>> recordedAt,
        Func<int, IReadOnlyList<SceneDormantPlayer>> dormantAt,
        int? recorder,
        Func<int, Dictionary<int, ScenePlayer>> playedAt,
        bool paused,
        int? inEyes,
        Vector3 camera,
        int tick,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        bool seeked = false)
    {
        IReadOnlyList<SceneDormantPlayer> dormantNow = dormantAt(tick);
        IReadOnlyList<OverheadIconRun> runs = _overheadIcons.At(recordedAt(tick), dormantNow);

        _overheadFrom.Frame(tick, seeked);

        _dormantNow.Clear();

        foreach (SceneDormantPlayer dormant in dormantNow)
        {
            _dormantNow[dormant.EntityIndex] = dormant;
        }

        // **An icon whose system did not load never entered the map**: `AddOverheadEffect` inserts only what
        // `ParticleProp()->Create` made (c_tf_player.cpp:11578-11586), so the rest are spaced without it.
        _overheadShown.Clear();

        foreach (OverheadIconRun run in runs)
        {
            if (systems.ContainsKey(run.Name))
            {
                _overheadShown[run.Entity] = _overheadShown.GetValueOrDefault(run.Entity) + 1;
            }
        }

        int placed = 0;
        int placing = -1;

        foreach (OverheadIconRun shown in runs)
        {
            if (shown.Entity != placing)
            {
                (placing, placed) = (shown.Entity, 0);
            }

            int entity = shown.Entity;

            // One effect for as long as he wears it, and gone with its particles when he does not: `m_mapOverheadEffects` holds it, and
            // `RemoveOverheadEffect` is `StopEmissionAndDestroyImmediately` (c_tf_player.cpp:11570-11610). *Until 2026-12-29* one worn for longer than the
            // window was another effect each tick, whose last ones faded where they had stood: a trail of skulls behind a robot (B1242).
            long key = OverheadKeys + ((long)shown.From << 13) + ((long)OverheadIconKey(shown.Name) << 7) + entity;

            // A dormant player's icons stand at his last place: his think keeps them, and nothing moves him (B765).
            SceneDormantPlayer? asleep = _dormantNow.TryGetValue(entity, out SceneDormantPlayer dormant) ? dormant : null;
            Vector3? where = asleep is { } still ? new Vector3(still.X, still.Y, still.Z) : null;

            if (_playersNow.TryGetValue(entity, out Vector3 drawnHere))
            {
                where = drawnHere;
            }

            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (!systems.TryGetValue(shown.Name, out ParticleSystem? definition) || where is not { } drawn)
            {
                // Not drawn this frame; there again, it is met as a seek meets it, as an overheal is.
                _overheadFrom.Remove(key);
                continue;
            }

            OverheadIconRun run = shown with { Index = placed++, Count = _overheadShown[entity] };

            // `m_nSkipRenderControlPoint`: a system drawn on the entity the view is in is skipped in first person
            // (particles_new.cpp:541-571), the overheal pluses' own rule.
            if (entity == inEyes &&
                definition.Parameters.TryGetValue(SkipRenderControlPoint, out DmxValue skip) && skip.Number == 0d)
            {
                _overheadFrom.Remove(key);
                continue;
            }

            // His drawn place this frame, or a played sample of another tick (or of this one, paused), as the pluses do; at
            // his last place for a tick he was dormant on.
            ParticleControlPoint At(int then, bool asDrawn)
            {
                Dictionary<int, ScenePlayer> played = playedAt(then);
                SceneDormantPlayer? sleeping = then == tick ? asleep : DormantIn(dormantAt(then), entity);
                ScenePlayer? wearer = sleeping is null && played.TryGetValue(entity, out ScenePlayer worn) ? worn : null;
                Vector3 him = drawn;

                if (sleeping is { } slept)
                {
                    him = new Vector3(slept.X, slept.Y, slept.Z);
                }
                else if (!asDrawn && wearer is { } sampled)
                {
                    him = new Vector3(sampled.X, sampled.Y, sampled.Z);
                }

                (float Pitch, float Yaw, float Roll) angles =
                    asDrawn || wearer is null ? _anglesNow.GetValueOrDefault(entity) : wearer.Value.AbsAngles;
                Vector2? toHim = recorder is { } own && own != entity && LocalEye(own, played, asDrawn, camera) is { } eyes
                    ? new Vector2(him.X - eyes.X, him.Y - eyes.Y)
                    : null;
                float eyeHeight = sleeping is { } dormantThen
                    ? OverheadIcons.EyeHeight(dormantThen.PlayerClass, dormantThen.ModelScale ?? 1f)
                    : OverheadIcons.EyeHeight(wearer?.PlayerClass, wearer?.ModelScale ?? 1f);
                Vector3 offset = OverheadIcons.Offset(run.Index, run.Count, eyeHeight, toHim);

                return OnPlayer(him + offset, angles);
            }

            _burstsNow.Add(
                new ParticleBurst(
                    key,
                    definition,
                    At(tick, asDrawn: !paused),
                    _overheadFrom.Of(key, run.From, stopped: null, placed: true),
                    null,
                    null,
                    then => (At(then, asDrawn: false), null))
                {
                    RemovedWhenUnoffered = true,
                });
        }
    }

    /// <summary>One entity among the dormant players of a tick, or null.</summary>
    private static SceneDormantPlayer? DormantIn(IReadOnlyList<SceneDormantPlayer> dormant, int entity)
    {
        for (int at = 0; at < dormant.Count; at++)
        {
            if (dormant[at].EntityIndex == entity)
            {
                return dormant[at];
            }
        }

        return null;
    }

    /// <summary>
    /// `pLocalPlayer-&gt;EyePosition()` across the ground: the view's origin for a local observer in chase or point of
    /// interest (`CBasePlayer::EyePosition`, baseplayer_shared.cpp:343-351), his place otherwise, drawn this frame or played.
    /// </summary>
    private Vector3? LocalEye(int local, Dictionary<int, ScenePlayer> played, bool asDrawn, Vector3 camera)
    {
        if (!played.TryGetValue(local, out ScenePlayer him))
        {
            return asDrawn && _playersNow.TryGetValue(local, out Vector3 drawnOnly) ? drawnOnly : null;
        }

        if (him.ObserverMode is ObserverModes.Chase or ObserverModes.PointOfInterest)
        {
            return camera;
        }

        return asDrawn && _playersNow.TryGetValue(local, out Vector3 drawn) ? drawn : new Vector3(him.X, him.Y, him.Z);
    }

    /// <summary>
    /// An icon's place in <see cref="OverheadEffects.Icons"/>, the key's six bits between the start and the
    /// player's seven: <c>OverheadEffectsConformanceTests</c> holds the table under sixty-four.
    /// </summary>
    internal static int OverheadIconKey(string name)
    {
        for (int index = 0; index < OverheadEffects.Icons.Count; index++)
        {
            if (string.Equals(OverheadEffects.Icons[index], name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        throw new ArgumentException($"'{name}' is not an overhead icon", nameof(name));
    }

    /// <summary>
    /// Draws every econ item's attached effects — an unusual's, a weapon's own — as <see cref="EconParticleRuns"/> created them
    /// (B69 g): <c>ParticleProp()-&gt;Create</c> on the item, or on the local view model (<c>econ_entity.cpp:1742-1759</c>).
    /// </summary>
    /// <remarks>
    /// Control point 0 follows the effect's owner each frame (<c>UpdateControlPoint</c>, particle_property.cpp:527-640): the
    /// named attachment for <c>PATTACH_POINT_FOLLOW</c>, the root bone for <c>PATTACH_ROOTBONE_FOLLOW</c>
    /// (<see cref="IPosedEntities.RootBone"/>), else its abs origin. An owner the frame cannot place (not posed, not in the
    /// frame, a merge that matched no bone) leaves the effect undrawn on its last point. A catch-up steps at the point the
    /// frame drew.
    /// Control points 1..6 follow the item's own attachments (<see cref="ControlPointsOf"/>); one the item lacks stopped the
    /// effect as it was made (<see cref="EconParticleCreate.StoppedAsMade"/>), which offers nothing. A stopped effect is removed at once, as the engine's
    /// <c>StopParticlesNamed( name, true )</c> does (<see cref="ParticleBurst.RemovedWhenUnoffered"/>).
    /// The decision and the offer in one call (<see cref="DecideEconParticles"/>, <see cref="DrawEconParticles"/>), for a
    /// caller with no pose between them; the frame decides at its pose (B69 g).
    /// </remarks>
    /// <param name="items">The frame's econ items, <see cref="MomentScene.EconItems"/>.</param>
    /// <param name="tick">The tick shown.</param>
    /// <param name="seeked">Whether the frame landed by a seek.</param>
    /// <param name="systems">The level's particle systems by name.</param>
    /// <param name="dormantAt">
    /// Whether an entity was dormant at a tick, for each effect's owner (<c>OwnerSetDormantTo</c>); null for never.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void AddEconParticles(
        IReadOnlyList<EconParticleItem> items,
        int tick,
        bool seeked,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        Func<int, int, bool>? dormantAt = null)
    {
        ArgumentNullException.ThrowIfNull(systems);

        DecideEconParticles(items, tick, seeked, systems.ContainsKey);
        DrawEconParticles(tick, systems, dormantAt);
    }

    /// <summary>The runs the last <see cref="DecideEconParticles"/> answered, which <see cref="DrawEconParticles"/> offers.</summary>
    private IReadOnlyList<EconParticleRun> _econDecided = [];

    /// <summary>What <see cref="DrawEconParticles"/> would offer, for a test.</summary>
    internal IReadOnlyList<EconParticleRun> EconDecided => _econDecided;

    /// <summary>A frame that decided nothing — a skip's, a replay's, one with no systems — offers nothing (B69 review).</summary>
    public void ForgetEconDecision() => _econDecided = [];

    /// <summary>
    /// Steps every econ item's <c>SetParticleSystemsVisible</c> to a tick (<see cref="EconParticleRuns"/>): its stops, its
    /// creates and so its fast-cull clears (B69 g). Called before the frame's bones, as the engine's <c>OnDataChanged</c> and
    /// <c>ClientThink</c> run before <c>ThreadedBoneSetup</c> (cdll_client_int.cpp:2193-2239).
    /// </summary>
    /// <param name="items">The frame's econ items, <see cref="MomentScene.EconItems"/>.</param>
    /// <param name="tick">The tick shown.</param>
    /// <param name="landed">Whether the frame landed by a seek.</param>
    /// <param name="found"><c>FindParticleSystem( name ) != NULL</c> over the level's systems.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// The attachment is the owner's <c>LookupAttachment</c>, read from its model (<see cref="IPosedEntities.AttachmentIndex"/>):
    /// asked before this frame's pose, a posed attachment would be last frame's.
    /// </remarks>
    public void DecideEconParticles(IReadOnlyList<EconParticleItem> items, int tick, bool landed, Func<string, bool> found)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(found);

        _econAttachmentIndex ??= (owner, _, name) => _models.AttachmentIndex(owner, name);
        _econModelAttachmentIndex ??= _models.ModelAttachmentIndex;
        _econDecided = _econRuns.At(tick, landed, items, found, _econAttachmentIndex, _econModelAttachmentIndex);
    }

    /// <summary>The decision's <c>LookupAttachment</c>, made once (B69 review: no per-frame delegate).</summary>
    private Func<int, bool, string, int>? _econAttachmentIndex;

    /// <summary>The decision's <c>LookupAttachment</c> on a hands model by path (B69 review D), made once.</summary>
    private Func<string, string, int>? _econModelAttachmentIndex;

    /// <summary>Each offered econ effect's reused points and callbacks, by its key (B69 review: none made per run per frame).</summary>
    private readonly Dictionary<long, EconOffer> _econOffers = [];

    /// <summary>The keys of <see cref="_econOffers"/> not offered by the last draw, reused.</summary>
    private readonly List<long> _econStale = [];

    /// <summary>Which draw an offer was last made in, to forget the rest.</summary>
    private int _econDraw;

    /// <summary>
    /// One econ effect's offer, reused frame to frame: its control points, and the history, model and owner's dormancy the
    /// burst asks, each made once over fields this frame sets. `ParticleEffects.Bursts` asks them only inside the frame's call.
    /// </summary>
    private sealed class EconOffer
    {
        public EconOffer(IPosedEntities models)
        {
            History = _ => (At, null);
            Model = () => models.PosedHitboxes(Owner);
            Dormant = at => at > Awake && AsleepAt!(Owner, at);
        }

        public ParticleControlPoint At { get; set; }

        public int Owner { get; set; }

        /// <summary>The owner's first awake tick at or after the create, which <see cref="Dormant"/> answers after.</summary>
        public int Awake { get; set; }

        public Func<int, int, bool>? AsleepAt { get; set; }

        public int Draw { get; set; }

        public List<(int Point, ParticleControlPoint At)> Points { get; } = [];

        public Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> History { get; }

        public Func<(IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)?> Model { get; }

        public Func<int, bool> Dormant { get; }
    }

    /// <summary>Offers what <see cref="DecideEconParticles"/> last decided, placed by this frame's pose (B69 g).</summary>
    /// <param name="tick">The tick shown.</param>
    /// <param name="systems">The level's particle systems by name.</param>
    /// <param name="dormantAt">Whether an entity was dormant at a tick, for each effect's owner; null for never.</param>
    /// <exception cref="ArgumentNullException"><paramref name="systems"/> is null.</exception>
    public void DrawEconParticles(int tick, IReadOnlyDictionary<string, ParticleSystem> systems, Func<int, int, bool>? dormantAt = null)
    {
        ArgumentNullException.ThrowIfNull(systems);

        _econDraw++;

        // Indexed, not `foreach` over the interface, which boxes an enumerator each frame (B69 review).
        for (int each = 0; each < _econDecided.Count; each++)
        {
            EconParticleRun run = _econDecided[each];

            // Stopped as it was made (a control point the item lacks): it never emits, so there is nothing to draw.
            if (run.Effect.StoppedAsMade || !systems.TryGetValue(run.Effect.System, out ParticleSystem? definition))
            {
                continue;
            }

            // **Released in the frame its owner's dormancy changed: removed, not faded** (B69 d). `StopEmission`'s
            // `bRemoveInstantly` is `m_iDormancyChangedAtFrame == gpGlobals->framecount` (particle_property.cpp:251-281), the
            // stamp `OwnerSetDormantTo` writes (:465-475). Left unoffered, its instant stop removes it. *Interpolated:* a frame
            // is read as the tick it shows, the dormancy as the host holds it there.
            if (run.Released && dormantAt is not null && dormantAt(run.Owner, tick) != dormantAt(run.Owner, tick - 1))
            {
                continue;
            }

            // The item, its extra wearable, or the view model (B69 part 4). A view-model effect's attachment is taken back
            // into the view model's projection, as every point-attached point of one is (particle_property.cpp:625-628) —
            // marked by the create for `bIsVM`, or a view-model effect by its definition wherever it was made
            // (`m_bViewModelEffect` starts as the definition's, particles_new.cpp:68; B69 a).
            int owner = run.Owner;
            bool viewModel = run.Effect.OnViewModel;
            bool formatted = viewModel || ParticleEffects.IsViewModelEffect(definition);

            // The item's head point, read once for every point on the item (B69 review 4): `GetBone` is the same bone each ask.
            ParticleControlPoint? head = run.HeadOrigin ? HeadPoint(run) : null;
            ParticleControlPoint? point = run.Effect switch
            {
                _ when run.HeadOrigin && owner == run.Entity => head,

                // An extra wearable holding control point 0 asks its OWN hook and stands on its own head bone (B69 review 3).
                _ when run.OwnerHeadOrigin && owner != run.Entity => HeadPoint(owner, run.OwnerVerticalOffset, run.MetRunning),
                { Attachment: { } attachment } => ViewModelFormatted(_models.AttachmentPoint(run.AttachmentsOf(owner), attachment), formatted),
                { Attach: EconParticleAttach.RootBoneFollow } => _models.RootBone(owner),
                _ => _models.AbsOrigin(owner),
            };
            bool undrawn = point is null;

            // **An owner the frame does not hold is offered undrawn, never left out**: unoffered, the effect is removed
            // (below), and offered again it would be replayed from its create. Undrawn, one running keeps its last point
            // and one never built waits (ParticleEffects).
            ParticleControlPoint at = point ?? _models.AbsOrigin(owner) ?? default;

            long key = EconKey(run);

            if (!_econOffers.TryGetValue(key, out EconOffer? offer))
            {
                offer = new EconOffer(_models);
                _econOffers[key] = offer;
            }

            offer.Draw = _econDraw;
            offer.At = at;
            offer.Owner = owner;
            offer.AsleepAt = dormantAt;
            // A run a seek met running was made before its window, so a dormant spell in the window pauses it from the
            // transition, as playing through did (`OwnerSetDormantTo`, particle_property.cpp:465-475; B69 review). Its
            // window's start is not a create and answers awake: the particle system's "none is made on a dormant owner"
            // asks the burst's own tick, and an effect that already exists is not refused there (B69 review A).
            offer.Awake = run.From;

            if (dormantAt is not null && !run.MetRunning)
            {
                offer.Awake = AwakeFrom(dormantAt, owner, run.From, tick);
            }

            _burstsNow.Add(
                new ParticleBurst(key, definition, at, run.From, null, run.Released ? tick : null, offer.History)
                {
                    Model = offer.Model,
                    Undrawn = undrawn,
                    Points = ControlPointsOf(run, formatted, head, offer.Points),

                    // `SetIsViewModelEffect( true )`, filed `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (econ_entity.cpp:1771-1775).
                    ViewModel = viewModel,

                    // The OWNER's dormancy reaches every effect it holds (`OwnerSetDormantTo`, particle_property.cpp:465-475):
                    // an extra wearable gone dormant stops emitting the weapon's effect on it until it wakes (B69).
                    DormantAt = dormantAt is null ? null : offer.Dormant,

                    // Every way an econ effect ends — the state change that ends its run, the item's dormancy, its
                    // `Release` — stops it with `bForceRemoveInstantly` (econ_entity.cpp:946-1001, :1695-1720); except an
                    // extra wearable's going, which releases it to fade or, asleep, to go (particle_property.cpp:251-281).
                    RemovedWhenUnoffered = !run.Released,
                    Released = run.Released,
                });
        }

        // An offer this draw did not make is forgotten; a burst still holding its callbacks keeps them as they were.
        _econStale.Clear();

        foreach ((long key, EconOffer offer) in _econOffers)
        {
            if (offer.Draw != _econDraw)
            {
                _econStale.Add(key);
            }
        }

        foreach (long key in _econStale)
        {
            _econOffers.Remove(key);
        }
    }

    /// <summary>
    /// An econ effect's burst key: its item, its entry's index — not its place in the list, which a run released or stopped
    /// before it would change — and its start, each in a field of its own, so two effects never share a key, and so never an
    /// offer or a running burst (B69 review F). The whole 32-bit start, an index below 1024 and an entity below 2048
    /// (<c>MAX_EDICT_BITS</c> 11) fit 53 bits, under a prefix above every other burst's.
    /// </summary>
    /// <param name="run">The effect.</param>
    /// <returns>Its key.</returns>
    internal static long EconKey(in EconParticleRun run) =>
        EconKeys | ((long)(uint)run.From << 21) | ((long)(run.Index & 0x3FF) << 11) | (long)(run.Entity & 0x7FF);

    /// <summary>
    /// An econ effect's control points 1..6 on the ITEM's attachments, <c>PATTACH_POINT_FOLLOW</c> (econ_entity.cpp:1762-1770);
    /// one the frame cannot place this frame is left where it was. Null when it has none.
    /// </summary>
    /// <remarks>
    /// **A view-model effect's are taken back into the view model's projection** like its control point 0:
    /// <c>UpdateControlPoint</c> applies <c>FormatViewModelAttachment( vecOrigin, true )</c> to every <c>PATTACH_POINT</c>
    /// point of an effect that is <c>GetIsViewModelEffect()</c> (particle_property.cpp:598-628), the item's world attachment
    /// included, though the world item's attachments were never corrected the other way.
    /// *Interpolated:* the engine marks the effect after its first <c>UpdateParticleEffect</c> (econ_entity.cpp:1759-1775), so
    /// the create's own initialising pass is unformatted; every simulation after it is formatted, and so is every frame here.
    /// </remarks>
    private List<(int Point, ParticleControlPoint At)>? ControlPointsOf(
        in EconParticleRun run, bool viewModelEffect, ParticleControlPoint? head, List<(int Point, ParticleControlPoint At)> points)
    {
        if (run.Effect.ControlPoints.Count == 0)
        {
            return null;
        }

        points.Clear();

        for (int each = 0; each < run.Effect.ControlPoints.Count; each++)
        {
            (int point, string attachment) = run.Effect.ControlPoints[each];

            // Control points 1..6 are on the item, so its head origin takes them all — unformatted: the view-model
            // correction is the attachment branch's alone (particle_property.cpp:558-628; B69 review K).
            ParticleControlPoint? placed = run.HeadOrigin
                ? head
                : ViewModelFormatted(_models.AttachmentPoint(run.AttachmentsOf(run.Entity), attachment), viewModelEffect);

            if (placed is { } at)
            {
                points.Add((point, at));
            }
        }

        return points;
    }

    /// <summary>
    /// Where an econ effect's dormancy starts (<see cref="EconOffer.Dormant"/>): its owner's, but only after the owner's first
    /// wake from the effect's making — <c>OwnerSetDormantTo</c> runs on a CHANGE (particle_property.cpp:465-475), and
    /// <c>Create</c> never asks (:116-163), so one made on an owner already dormant emits until the owner next goes dormant.
    /// </summary>
    /// <remarks>ponytail: walks the owner's dormancy from the create each frame while it has slept since then; a cached
    /// wake per run if an owner dormant for a long spell shows in a profile.</remarks>
    private static int AwakeFrom(Func<int, int, bool> dormantAt, int owner, int from, int tick)
    {
        int awake = from;

        while (awake <= tick && dormantAt(owner, awake))
        {
            awake++;
        }

        return awake;
    }

    /// <summary>
    /// The item's head bone with its vertical offset added to the height — <c>vecOrigin + Vector( 0, 0, flOffset )</c>, the
    /// orientation the bone's (particle_property.cpp:583-588, :661-665; B69 review K) — or null when it cannot be placed.
    /// </summary>
    private ParticleControlPoint? HeadPoint(in EconParticleRun run) => HeadPoint(run.Entity, run.VerticalOffset, run.MetRunning);

    /// <summary><see cref="HeadPoint(in EconParticleRun)"/> for any entity holding a point, with its own offset.</summary>
    private ParticleControlPoint? HeadPoint(int entity, float offset, bool metRunning)
    {
        // One made while playing stands at the map's origin until something draws it, as in TF2; one a seek met was drawn
        // before the seek's window, which poses only what its camera sees (B1014).
        if (metRunning)
        {
            _models.SetUpUnposed(entity);
        }

        return _models.HeadBone(entity) is { } head ? head with { At = head.At + new Vector3(0f, 0f, offset) } : null;
    }

    /// <summary>A point-attached control point, through <see cref="IPosedEntities.ViewModelEffectPoint"/> for a view-model effect.</summary>
    private ParticleControlPoint? ViewModelFormatted(ParticleControlPoint? point, bool viewModel) =>
        viewModel && point is { } at ? _models.ViewModelEffectPoint(at) : point;

    /// <summary>Starts every weapon's muzzle flash in the window — `CTFWeaponBase::CreateMuzzleFlashEffects` (B415).</summary>
    /// <remarks>
    /// **Only for a weapon posed here**, which stands in for `DoAnimationEvents`' own gate: it returns before looking at
    /// the parity for an entity that is not visible, and a first-person weapon is the viewmodel's business. Nothing
    /// starts unless the model has a `muzzle` attachment; the particle then follows it, as the backblast follows the
    /// weapon's own `backblast`. **No muzzle flash MODEL, as in TF2:** only the medigun's script names one, and nothing
    /// raises a medigun's parity (B415). The first-person flash arrives on the viewmodel's own counter and starts on the
    /// viewmodel — <see cref="FlashPoint"/>.
    /// </remarks>
    private void AddWeaponMuzzleFlashes(int? recorder, int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        Func<string, byte[]?>? read = _world.Read;

        if (read is null)
        {
            return;
        }

        _weaponMuzzles ??= new WeaponMuzzleFlashes(read, _world.Items);

        TickWindow.Between(
            _frame.MuzzleFlashes?.All ?? [], static flash => flash.Tick, tick - WeaponFlashWindowTicks, tick, _weaponFlashesNow);

        foreach ((int index, SceneMuzzleFlash flash) in _weaponFlashesNow)
        {
            // The recorder's own weapon is not drawn in his first person, so `bIsInvisible` returns before the parity is read
            // (`c_baseanimating.cpp:3567-3572`): his view model's own flash is the one seen (B945). A weapon a spectator
            // watches in-eye is hidden in `DrawModel` instead (`c_basecombatweapon.cpp:484-493`) and does flash.
            if (flash.Viewmodel is null && _frame.FirstPerson && _frame.Followed == recorder && flash.Owner is { } own && own == recorder)
            {
                continue;
            }

            long muzzleKey = WeaponFlashKeys + (index * 2L);
            WeaponMuzzleFlash what = _weaponMuzzles.For(flash.Item, flash.Team, flash.Charged);

            // "Don't do backblast effects in first person" — the test is `pOwner->IsLocalPlayer()`, so the recorder's own launcher
            // never has one, in any view (`tf_weapon_rocketlauncher.cpp:383`).
            bool backblasts = what.Backblast && flash.Viewmodel is null && flash.Owner != recorder;

            // **A flash with nothing under it — no muzzle particle and no backblast — offers nothing, so it asks for no
            // muzzle** (B577); a fresh build offered nothing too. Every other flash is built fresh, never from cache (B577
            // review): whether it is offered is whether the muzzle resolves, which is the query a cache would skip. The
            // first-person log line still gets its frame while debug is on.
            if (what.Particle is null && !backblasts && (flash.Viewmodel is null || !_renderLog.IsEnabled(LogLevel.Debug)))
            {
                continue;
            }

            ParticleControlPoint? point = FlashPoint(flash);

            // One line per first-person flash, the first frame it is offered: what started, or why nothing did. Debug, and
            // guarded so the string is never built otherwise: at Information it was flushed per shot on the main thread
            // (B591, the B191 shape).
            if (flash.Viewmodel is not null && _renderLog.IsEnabled(LogLevel.Debug) && _viewmodelFlashesLogged.Add(index))
            {
                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                string where = point is { } p
                    ? string.Create(CultureInfo.InvariantCulture, $"at ({p.At.X:0} {p.At.Y:0} {p.At.Z:0})")
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"no muzzle (first person {_frame.FirstPerson}, followed {_frame.Followed}, owner {flash.Owner})");

                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                _renderLog.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"viewmodel muzzle flash tick {flash.Tick} weapon {flash.Weapon} item {flash.Item}: particle {what.Particle ?? "none"}, {where}"));
            }

            if (point is null)
            {
                continue;
            }

            ParticleControlPoint muzzle = point.Value;

            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (what.Particle is { } particle && systems.TryGetValue(particle, out ParticleSystem? definition))
            {
                _burstsNow.Add(new ParticleBurst(muzzleKey, definition, muzzle, flash.Tick)
                {
                    Points = what.Colored ? ColorPoints(ParticleColors(flash)) : null,
                });
            }

            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (backblasts &&
                systems.TryGetValue(WeaponMuzzleFlashes.BackblastSystem, out ParticleSystem? backblast) &&
                _models.AttachmentPoint(flash.Weapon, WeaponMuzzleFlashes.BackblastAttachment) is { } behind)
            {
                _burstsNow.Add(new ParticleBurst(muzzleKey + 1, backblast, behind, flash.Tick));
            }
        }
    }

    /// <summary>
    /// `GetParticleColor( 1 )` and `( 2 )` (`tf_weaponbase.cpp:6592-6634`): his team's who holds it, and black for nobody's. The item's tint is not asked, which
    /// none of these guns has.
    /// </summary>
    private ((float X, float Y, float Z) One, (float X, float Y, float Z) Two) ParticleColors(SceneMuzzleFlash flash) => flash.Owner is { } holder
        ? ProjectileTrails.TeamColours(_frame.Entities?.Get(holder)?.Team ?? flash.Team, other: true)
        : default;

    /// <summary>Where a flash starts — `GetAppropriateWorldOrViewModel`'s `muzzle` — or null where the engine starts none.</summary>
    /// <remarks>
    /// A viewmodel flash (`CTFViewModel::ProcessMuzzleFlashEvent`) shows only in its owner's first-person view, and
    /// `CreateMuzzleFlashEffects` returns under `r_drawviewmodel 0`. It starts on the weapon attached to the hands when there is
    /// one, else on the viewmodel itself. A world weapon's flash starts on the weapon, when it is in the scene.
    /// </remarks>
    private ParticleControlPoint? FlashPoint(SceneMuzzleFlash flash)
    {
        if (flash.Viewmodel is null)
        {
            return _models.AttachmentPoint(flash.Weapon, "muzzle");
        }

        if (!_frame.FirstPerson || !_frame.DrawViewmodel || flash.Owner is null || _frame.Followed != flash.Owner)
        {
            return null;
        }

        return _models.AttachmentPoint(ViewmodelScene.WeaponEntityIndex, "muzzle") ??
               _models.AttachmentPoint(ViewmodelScene.ArmsEntityIndex, "muzzle");
    }

    /// <summary>Adds every `"ParticleEffect"` dispatch in the window — `ParticleEffectCallback` (B415).</summary>
    /// <remarks>
    /// <code>
    /// // c_particle_system.cpp:181
    /// name = GetParticleSystemNameFromIndex( m_nHitBox )
    /// if FROM_ENTITY:  entity non-dormant → ParticleProp()->Create( name, (attach) m_nDamageType, m_nAttachmentIndex, offset )
    ///                  CUSTOMORIGIN: control point 0 = m_vOrigin, 1 = m_vStart, 0 oriented by m_vAngles
    /// else:            Create( name ): control point 0 = m_vOrigin, 1 = m_vStart, 0 oriented by m_vAngles
    /// m_bControlPoint1 → control point 1 = m_ControlPoint1.m_vecOffset
    /// </code>
    /// **A following effect is offered its attachment's pose every frame**, which is `PATTACH_POINT_FOLLOW`. An entity
    /// not posed here starts nothing, standing in for the dormancy refusal. **Not built**, and absent from f12's 1,309:
    /// a following effect's `m_vStart` offset, and the Pyrovision translation.
    /// </remarks>
    private void AddParticleDispatches(int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        if (_frame.Effects is not { } effects)
        {
            return;
        }

        EffectDispatchFeed dispatches = effects.Dispatches;

        TickWindow.Between(
            dispatches.All, static dispatch => dispatch.Tick, tick - ParticleDispatchWindowTicks, tick, _particleDispatchesNow);

        // **An entity's effect runs until Valve's own stop reaches it** — `ParticleEffectStop`, a later dispatch on the
        // entity with RESET, or the owner's deletion (`EffectDispatchFeed.Stops`, written by the host as each happens) — so
        // one stopped later than the window is still offered until it is. A restored host is another feed: start again.
        if (!ReferenceEquals(_ownedOf, dispatches))
        {
            _ownedOf = dispatches;
            _dispatched.Clear();
            _created.Clear();

            // An event's effect has no number of its own in the demo: another host's frames may fall elsewhere and number
            // it otherwise, so a point fixed for the last host's is not this one's.
            foreach (long key in _particleDispatchPoints.Keys)
            {
                if (key >= CreatedKeys)
                {
                    _particleDispatchPoints.Remove(key);
                }
            }
        }

        ScanOwned(_dispatched, dispatches.All, dispatches);
        ScanOwned(_created, dispatches.Created, dispatches);

        // **An effect from no entity ends by itself** (`CNewParticleEffect::Create( NULL, … )`): offered over the window,
        // which is only how far back a seek replays it.
        foreach ((int index, SceneEffectDispatch dispatch) in _particleDispatchesNow)
        {
            // One the server sends in slime (B1074); in water they are <see cref="ImpactParticles"/>'.
            if ((dispatch.Flags & ImpactEffects.InSlime) != 0 && ImpactEffects.IsSplash(dispatches.Names.Name(dispatch.Name)) &&
                ImpactEffects.ShowSplashes(_frame.Entities) && systems.TryGetValue(ImpactEffects.SlimeSplash(dispatch.Scale), out ParticleSystem? slime))
            {
                Vector3 splashed = new(dispatch.Origin.X, dispatch.Origin.Y, dispatch.Origin.Z);
                _burstsNow.Add(new ParticleBurst(ParticleDispatchKeys + index, slime, StraightUp(splashed), dispatch.Tick));
                continue;
            }

            // Finished, it is offered as it last was (B577): a point fixed at first sight, so a fresh build offers the same.
            if ((dispatch.Flags & DispatchFromEntity) == 0 &&
                !Reoffer(ParticleDispatchKeys + index) &&
                string.Equals(dispatches.Names.Name(dispatch.Name), "ParticleEffect", StringComparison.Ordinal))
            {
                AddParticleEffect(ParticleDispatchKeys + index, dispatch, dispatches.ParticleNames, systems, remember: true);
            }
        }

        AddOwned(_dispatched, dispatches.All, dispatches.Stops, dispatches.ParticleNames, tick, systems);
        AddOwned(_created, dispatches.Created, dispatches.CreatedStops, dispatches.ParticleNames, tick, systems);

        // `C_TETFParticleEffect::PostDataUpdate` is the same dispatch, built on the client as the host fires it.
        TickWindow.Between(
            effects.TfParticleEffects.All, static dispatch => dispatch.Tick, tick - ParticleDispatchWindowTicks, tick, _tfParticlesNow);

        foreach ((int index, SceneEffectDispatch dispatch) in _tfParticlesNow)
        {
            // From no entity, finished, it is offered as it last was (B577): the same burst a fresh build makes, as for the
            // entity-less dispatches above. From an entity it is built fresh: its offer depends on the entity's pose.
            bool fromNoEntity = (dispatch.Flags & DispatchFromEntity) == 0;

            if (fromNoEntity && Reoffer(TfParticleKeys + index))
            {
                continue;
            }

            AddParticleEffect(TfParticleKeys + index, dispatch, effects.Dispatches.ParticleNames, systems, remember: fromNoEntity);
        }
    }

    /// <summary>Finds the effects made from an entity among what the feed has gained.</summary>
    private static void ScanOwned(OwnedWalk walk, IReadOnlyList<SceneEffectDispatch> all, EffectDispatchFeed feed)
    {
        for (; walk.Scanned < all.Count; walk.Scanned++)
        {
            SceneEffectDispatch dispatch = all[walk.Scanned];

            if ((dispatch.Flags & DispatchFromEntity) != 0 &&
                (dispatch.System is not null || string.Equals(feed.Names.Name(dispatch.Name), "ParticleEffect", StringComparison.Ordinal)))
            {
                // The walk stops at the first effect not yet fired, which is only right in fire order.
                if (walk.Owned.Count > 0 && dispatch.Tick < all[walk.Owned[^1]].Tick)
                {
                    throw new InvalidOperationException(
                        string.Create(CultureInfo.InvariantCulture, $"dispatch {walk.Scanned} at tick {dispatch.Tick} is out of fire order"));
                }

                walk.Owned.Add(walk.Scanned);
            }
        }
    }

    /// <summary>
    /// **An entity's effect runs until Valve ends it** — a `ParticleEffectStop`, a later RESET dispatch on it, an animation
    /// event naming it, or the owner's deletion (`EffectDispatchFeed.Stops`) — and is offered until its fade is past, so a
    /// seek into the fade builds it fading exactly as playing through does. **Dormancy stops its emission, and does not end
    /// it** (`OwnerSetDormantTo`, particle_property.cpp:465; `CParticleCollection::SetDormant`, particles.obj).
    /// </summary>
    /// <remarks>
    /// In fire order, so the first not yet fired ends the walk.
    ///
    /// **A finished one is not offered while playing** (finding 86): `ProcessPSystem` flags an effect for removal once
    /// `IsFinished` (particlemgr.cpp:1581-1584) and nothing reads its owner again. Offered, it cost an attachment query
    /// and a burst every frame for the rest of the demo, to be skipped. A seek, or a clock gone back, offers it again,
    /// since that frame rebuilds from the offer (D221).
    ///
    /// **Each frame visits only what is live, not every owned dispatch since the first** (B577): the engine creates an
    /// effect once, when its dispatch arrives (`C_TEEffectDispatch::PostDataUpdate`, c_te_effect_dispatch.cpp:146-154),
    /// and updates only the effects it holds (`CParticleProperty::UpdateParticleEffect`, particle_property.cpp:507-519).
    /// Both drops are for good while playing: gone stays gone until a landed frame clears `_spent`, and a tick past the
    /// fade only grows. A landed frame — or a new demo, which cleared the walk — starts again from the first.
    /// </remarks>
    private void AddOwned(
        OwnedWalk walk,
        IReadOnlyList<SceneEffectDispatch> all,
        IReadOnlyList<int?> stops,
        NameTable names,
        int tick,
        IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        if (!_played || WalkEveryOwnedDispatch)
        {
            walk.Restart();
        }

        while (walk.Fired < walk.Owned.Count && all[walk.Owned[walk.Fired]].Tick <= tick)
        {
            walk.Live.Add(walk.Owned[walk.Fired++]);
        }

        int kept = 0;

        for (int live = 0; live < walk.Live.Count; live++)
        {
            int index = walk.Live[live];

            SceneEffectDispatch dispatch = all[index];
            int? stopped = stops[index];

            bool gone = _played
                ? _particles.IsGone(walk.Keys + index)
                : dispatch.System is not null && IsOver(dispatch, names, tick, systems);

            // `StopEmissionAndDestroyImmediately` (B1102): seen no more, and gone with what it had when it is not offered again.
            if (dispatch.Removed && !gone && !dispatch.Flame && _particles.BurstParticles(walk.Keys + index) is not null)
            {
                AddParticleEffect(walk.Keys + index, dispatch, names, systems, stopped, walk.Asked.GetValueOrDefault(index));
            }

            if (gone || dispatch.Removed || (stopped is { } stop && tick >= stop + ParticleDispatchWindowTicks))
            {
                walk.Asked.Remove(index);
                continue;
            }

            walk.Live[kept++] = index;

            if (!walk.Asked.TryGetValue(index, out OwnerAsked asked))
            {
                walk.Asked[index] = asked = new OwnerAsked(
                    DormancyOf(_frame.Dormancy, dispatch.Entity),
                    dispatch.DamageType == AttachCustomOrigin ? null : () => _models.PosedHitboxes(dispatch.Entity),
                    ColoursOf(dispatch));
            }

            // `ClientKillStreakBuffThink` moves the color of the eyes he holds (`tf_player_shared.cpp:6539-6546`, B1056).
            if (dispatch.EyeGlow && stopped is null && asked.Colours is { } colors &&
                _frame.Entities?.Get(dispatch.Entity)?.KillStreakEyes?.Color is { } eyes)
            {
                colors[0] = (colors[0].Point, ParticleControlPoint.Unoriented(new Vector3(eyes.X, eyes.Y, eyes.Z)));
            }

            // `C_ObjectSentrygun::ClientThink` moves the end of the beam it holds, and a Short Circuit's follows who holds it (B1310).
            if (dispatch.Laser is not null && stopped is null && asked.Colours is { } beam && _frame.Entities?.Get(dispatch.Entity) is { } shines &&
                (shines.Sentry?.LaserEnd ?? shines.Held?.BeamEnd) is { } end)
            {
                beam[0] = (beam[0].Point, ParticleControlPoint.Unoriented(end));
            }

            AddParticleEffect(walk.Keys + index, dispatch, names, systems, stopped, asked);
        }

        walk.Live.RemoveRange(kept, walk.Live.Count - kept);
    }

    /// <summary>
    /// The system a created effect is of: its own, or for a view model's what its weapon's `ModifyEventParticles` makes of it
    /// (`tf_viewmodel.cpp:406-414`); null for none.
    /// </summary>
    /// <remarks>
    /// Mad Milk, Gas Passer and the Crit-a-Cola's drinks (`tf_weapon_jar.cpp:863`, `tf_weapon_jar_gas.cpp:214`,
    /// `tf_weapon_lunchbox.cpp:545`) splash as their item's `custom_particlesystem`; of the drinks only a mini-crit one's
    /// item names one, so its mode is not asked. The cleaver (`tf_weapon_jar.cpp:946`) and a throwable
    /// (`tf_weapon_throwable.h:51`) make none.
    /// </remarks>
    private string? CreatedSystem(SceneEffectDispatch dispatch)
    {
        if (dispatch.OnViewModel is not { } held)
        {
            return dispatch.System;
        }

        return held.WeaponClass switch
        {
            "CTFCleaver" or "CTFThrowable" => null,
            "CTFJarMilk" or "CTFJarGas" or "CTFLunchBox_Drink"
                when string.Equals(dispatch.System, "energydrink_splash", StringComparison.OrdinalIgnoreCase) && held.Item is { } item =>
                _world.Items?.CustomParticle(item, held.Team) ?? dispatch.System,
            _ => dispatch.System,
        };
    }

    /// <summary>
    /// Where a view model's effect is while its owner's eyes are the view, by name on the weapon attached to the hands, else on
    /// the view model (<see cref="FlashPoint"/>); null otherwise.
    /// </summary>
    /// <remarks>
    /// There with the view model hidden too (B1270), but for a minigun's, which asks `ShouldDrawViewModel` as it starts
    /// (`tf_weapon_minigun.cpp:1214`, `:1246`). *Interpolated*: here it is asked each frame, so a view model hidden in the middle of a burst takes it.
    /// </remarks>
    private ParticleControlPoint? ViewModelPoint(ViewModelEffect held)
    {
        if (!_frame.FirstPerson || _frame.Followed != held.Owner || (!_frame.DrawViewmodel && held.WeaponClass is "CTFMinigun"))
        {
            return null;
        }

        return held.Attachment is { } name
            ? _models.AttachmentPoint(ViewmodelScene.WeaponEntityIndex, name) ?? _models.AttachmentPoint(ViewmodelScene.ArmsEntityIndex, name)
            : _models.AbsOrigin(ViewmodelScene.ArmsEntityIndex);
    }

    /// <summary>An owned dispatch's dormancy question, made once per dispatch and demo rather than once a frame (B577).</summary>
    private static Func<int, bool> DormancyOf(EntityDormancy? dormancy, int owner) =>
        dormancy is null ? static _ => false : at => dormancy.IsDormant(owner, at);

    /// <summary>One `"ParticleEffect"` dispatch's burst, under a key unique across both sources.</summary>
    private void AddParticleEffect(
        long key,
        SceneEffectDispatch dispatch,
        NameTable particleNames,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        int? stop = null,
        OwnerAsked? owner = null,
        bool remember = false)
    {
        string? name = dispatch.System is null ? particleNames.Name(dispatch.HitBox) : CreatedSystem(dispatch);
        ParticleSystem? definition = name is null ? null : systems.GetValueOrDefault(name);

        if (dispatch.Flame)
        {
            AddFlame(key, dispatch, definition, stop, owner);
            return;
        }

        bool unplaced = false;
        ParticleControlPoint? point = definition is null ? null : DispatchedPoint(key, dispatch, out unplaced);

        if (dispatch.OnViewModel?.Attachment is not null)
        {
            // Every point-attached point of a view-model effect (`particle_property.cpp:625-628`), one here by its definition.
            point = ViewModelFormatted(point, definition is not null && ParticleEffects.IsViewModelEffect(definition));
        }

        // Once unplaced and once placed: the first frame after a load or seek comes before any pose pass.
        if (_renderLog.IsEnabled(LogLevel.Debug) && _loggedDispatches.Add((key * 2) + (point is null ? 0 : 1)))
        {
            string posed = _models.IsPosed(dispatch.Entity) ? " (posed)" : " (not posed)";

            // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
            _renderLog.LogDebug(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"particle dispatch {key:x} at tick {dispatch.Tick}: {name ?? "(unnamed " + dispatch.HitBox + ")"} " +
                    $"{(definition is null ? "NO DEFINITION" : "loaded")}, entity {dispatch.Entity} attach " +
                    $"{dispatch.DamageType} point {dispatch.Attachment}: " +
                    $"{(point is null ? "NOT PLACED" + posed : "placed")}"));
        }

        // **An owned effect whose owner is not posed is offered undrawn** rather than not at all: unoffered, it would fade,
        // be retired, and be replayed from its dispatch tick when the owner is posed again — tens of thousands of steps for
        // a long-lived effect. Its point is a placeholder that an undrawn effect never reads.
        // One that runs and is only without a point this frame keeps its own (`Unplaced`).
        bool runs = unplaced && !_frame.Seeked && _particles.BurstParticles(key) is not null;
        bool undrawn = definition is not null && point is null && owner is not null && !runs;

        bool skipped = dispatch.WhoeverWatches && _frame.FirstPerson && _frame.Followed is { } eyes && SkipsAView(definition, dispatch, eyes);

        if (undrawn || runs)
        {
            point ??= ParticleControlPoint.Unoriented(Vector3.Zero);
        }

        if (definition is not null && point is { } at)
        {
            ParticleBurst burst = new(key, definition, at, dispatch.Tick, DispatchedEnd(dispatch), stop)
            {
                DormantAt = owner?.DormantAt,
                Model = owner?.Model,
                Undrawn = undrawn || skipped || dispatch.Removed,
                RemovedWhenUnoffered = dispatch.Removed,
                Unplaced = unplaced,
                Standing = dispatch.Standing,
                Skip = dispatch.Skip,
                Points = dispatch.Points is null ? owner?.Colours ?? ColoursOf(dispatch) : PointsOf(dispatch),

                // Read by a rebuild alone, which a projectile's running on a frame no earlier than the last is not (`ParticleEffects.Bursts`).
                History = _forward && dispatch.Projectile is not null && _particles.BurstParticles(key) is not null ? null : PathOf(dispatch, at),
            };

            if (remember)
            {
                Offer(burst);
            }
            else
            {
                _burstsNow.Add(burst);
            }
        }
    }

    /// <summary>
    /// Where an effect's point was on an earlier tick: what a condition puts on a player trails where he went, as the pluses do, and a
    /// projectile's along its own path (B1025). A tick no frame drew is answered with where it is now, which only a replay from more than
    /// the seek's window ago asks, past what its particles live. Null for anything else, which replays where it is now.
    /// </summary>
    private Func<int, (ParticleControlPoint At, ParticleControlPoint? End)>? PathOf(SceneEffectDispatch dispatch, ParticleControlPoint now)
    {
        if (dispatch.Projectile is { } born)
        {
            return then => ((_drawn.ShotAt(then, dispatch.Entity, born) is { } was ? HeldBy(dispatch, was) : null) ?? now, null);
        }

        if (dispatch.Track is { } track)
        {
            return then => (ParticleControlPoint.Unoriented(track.At(then)), null);
        }

        return dispatch is { WhoeverWatches: true, DamageType: AttachAbsOriginFollow }
            ? then => (_drawn.PlayersAt(then).TryGetValue(dispatch.Entity, out ScenePlayer was)
                ? OnPlayer(new Vector3(was.X, was.Y, was.Z + dispatch.Raised), was.AbsAngles)
                : now, null)
            : null;
    }

    /// <remarks>
    /// ponytail: on a tick before the window, which poses nothing, an attachment's place is its projectile's origin. Of the trails on one,
    /// only the Air Strike's line has particles that live to show it; a flaming arrow's, on its `muzzle`, are gone by the landing.
    /// </remarks>
    private ParticleControlPoint? HeldBy(SceneEffectDispatch dispatch, DrawnShot shot)
    {
        if (dispatch.DamageType != AttachPointFollow)
        {
            return shot.Stands;
        }

        // Out of the PVS on that tick, it had no attachment: where it is now, which is where it last was.
        if (shot.Points is { Length: 0 })
        {
            return null;
        }

        // A building stands still, so on such a tick its attachment is better where it is now than at its feet: null.
        return shot.PointAt(dispatch.Attachment) ?? shot.Tail ??
            (_frame.Entities?.Get(dispatch.Entity) is { Projectile: ProjectileKind.None } still && still.Created == shot.Born
                ? (ParticleControlPoint?)null
                : shot.Stands);
    }

    /// <summary>
    /// A projectile's effect: on it while it is there, and where it was last drawn once it is gone, as `CNewParticleEffect` keeps its last
    /// points when its owner dies (B1025). An entity made since in its place is not it.
    /// </summary>
    /// <param name="dispatch">The effect.</param>
    /// <param name="born">When the client made its owner.</param>
    /// <param name="unplaced">Whether its owner gives it no point this frame (<see cref="ParticleBurst.Unplaced"/>).</param>
    private ParticleControlPoint? ShotPoint(SceneEffectDispatch dispatch, (float CurTime, float X, float Y, float Z) born, out bool unplaced)
    {
        unplaced = false;

        if (_frame.Entities?.Get(dispatch.Entity) is { Created: { } made } entity && made == born)
        {
            if (dispatch.DamageType != AttachPointFollow)
            {
                return _models.AbsOrigin(dispatch.Entity) ?? StandsAt(entity);
            }

            if (_models.AttachmentPoint(dispatch.Entity, dispatch.Attachment) is { } posed)
            {
                return posed;
            }

            // Not posed, as out of the PVS. This tick itself is kept only after this.
            unplaced = true;
            return LastPoint(dispatch, born);
        }

        if (ClientShells.IsShell(dispatch.Entity) &&
            (_frame.Entities?.ClientTempModels as ClientShells)?.Flying(dispatch.Entity, born) is { } flown)
        {
            return StandsAt(flown);
        }

        if (_frame.Entities?.Physics is ClientPhysics physics && physics.Effecting.TryGetValue(dispatch.Entity, out ClientEntity? piece) && piece.Created == born)
        {
            return dispatch.DamageType == AttachPointFollow ? _models.AttachmentPoint(dispatch.Entity, dispatch.Attachment) : _models.AbsOrigin(dispatch.Entity);
        }

        unplaced = true;
        return LastPoint(dispatch, born) ??
            (_drawn.LastShot(_frame.Tick, dispatch.Entity, born) is { } last ? HeldBy(dispatch, last) ?? last.Stands : null);
    }

    /// <summary>Where an attachment an effect follows was on the last tick that posed it, for one a landing replays; null for another effect.</summary>
    private ParticleControlPoint? LastPoint(SceneEffectDispatch dispatch, (float CurTime, float X, float Y, float Z) born) =>
        dispatch.DamageType == AttachPointFollow && _drawn.PointsBefore(_frame.Tick + 1, dispatch.Entity, born) is { } points
            ? DrawnShot.PointAt(points, dispatch.Attachment)
            : null;

    /// <summary>`m_nSkipRenderControlPoint` (particles_new.cpp:541-571): a view from the entity that point is on does not draw the effect.</summary>
    private static bool SkipsAView(ParticleSystem? definition, SceneEffectDispatch dispatch, int eyes)
    {
        if (definition is null || !definition.Parameters.TryGetValue(SkipRenderControlPoint, out DmxValue skip))
        {
            return false;
        }

        int point = (int)skip.Number;

        return point == 0 ? dispatch.Entity == eyes : dispatch.Points is { } points && points.Contains((point, eyes));
    }

    /// <summary>Where an entity with no model, so never posed, stands: its `GetAbsOrigin()` and the axes of its `GetAbsAngles()`.</summary>
    private ParticleControlPoint StandsAt(ClientEntity entity) =>
        Turned(default(SceneEffectDispatch) with { Origin = HeldPlace.OriginOf(_models, entity), Angles = entity.AbsAngles });

    /// <summary>The same of a piece in the client's physics.</summary>
    private static ParticleControlPoint StandsAt(SceneProp piece) => Turned(default(SceneEffectDispatch) with
    {
        Origin = (piece.Pose.X, piece.Pose.Y, piece.Pose.Z), Angles = (piece.Pose.Pitch, piece.Pose.Yaw, piece.Pose.Roll),
    });

    /// <summary>The same of a projectile the client flies itself.</summary>
    private static ParticleControlPoint StandsAt(ThrownShell shell) => Turned(default(SceneEffectDispatch) with
    {
        Origin = (shell.Origin.X, shell.Origin.Y, shell.Origin.Z),
        Angles = (shell.Angles.X, shell.Angles.Y, shell.Angles.Z),
    });

    /// <summary>
    /// `CUSTOM_COLOR_CP1` and `CUSTOM_COLOR_CP2` (`effect_dispatch_data.h:37-38`, `c_particle_system.cpp:246-251`), or a sentry's laser's end, which
    /// moves, and color (`c_obj_sentrygun.cpp:285`, `:445`); null for none.
    /// </summary>
    private static List<(int Point, ParticleControlPoint At)>? ColoursOf(SceneEffectDispatch dispatch)
    {
        if (dispatch.Laser is { } laser)
        {
            return [(1, ParticleControlPoint.Unoriented(Vector3.Zero)), (2, ParticleControlPoint.Unoriented(new Vector3(laser.X, laser.Y, laser.Z)))];
        }

        return dispatch.CustomColours ? ColorPoints((dispatch.ColourOne, dispatch.ColourTwo)) : null;
    }

    private static List<(int Point, ParticleControlPoint At)> ColorPoints(((float X, float Y, float Z) One, (float X, float Y, float Z) Two) colors) =>
    [
        (9, ParticleControlPoint.Unoriented(new Vector3(colors.One.X, colors.One.Y, colors.One.Z))),
        (10, ParticleControlPoint.Unoriented(new Vector3(colors.Two.X, colors.Two.Y, colors.Two.Z))),
    ];

    /// <summary>The further control points, each where its entity is now (`AddControlPoint`); one whose entity is gone is left out.</summary>
    private List<(int Point, ParticleControlPoint At)> PointsOf(SceneEffectDispatch dispatch)
    {
        List<(int Point, ParticleControlPoint At)> placed = ColoursOf(dispatch) ?? [];

        foreach ((int number, int entity) in dispatch.Points ?? [])
        {
            if ((_models.AbsOrigin(entity) ?? (_frame.Entities?.Get(entity) is { } unposed ? StandsAt(unposed) : null)) is { } stands)
            {
                placed.Add((number, stands with { At = stands.At + new Vector3(0f, 0f, dispatch.PointsRaised) }));
            }
        }

        return placed;
    }

    /// <summary>Control point 1 of a dispatched effect: `m_ControlPoint1` when sent, else `m_vStart` where the callback sets it.</summary>
    private static ParticleControlPoint? DispatchedEnd(SceneEffectDispatch dispatch)
    {
        if (dispatch.HasControlPoint1)
        {
            return ParticleControlPoint.Unoriented(
                new Vector3(dispatch.ControlPoint1.X, dispatch.ControlPoint1.Y, dispatch.ControlPoint1.Z));
        }

        return (dispatch.Flags & DispatchFromEntity) == 0 || dispatch.DamageType == AttachCustomOrigin
            ? ParticleControlPoint.Unoriented(new Vector3(dispatch.Start.X, dispatch.Start.Y, dispatch.Start.Z))
            : null;
    }

    /// <summary>A dispatch's own origin, turned by its angles.</summary>
    private static ParticleControlPoint Turned(SceneEffectDispatch dispatch)
    {
        (float fx, float fy, float fz) = AngleVectors.Forward(dispatch.Angles.X, dispatch.Angles.Y);
        (float rx, float ry, float rz) = AngleVectors.Right(dispatch.Angles.X, dispatch.Angles.Y, dispatch.Angles.Z);
        (float ux, float uy, float uz) = AngleVectors.Up(dispatch.Angles.X, dispatch.Angles.Y, dispatch.Angles.Z);

        return new ParticleControlPoint(
            new Vector3(dispatch.Origin.X, dispatch.Origin.Y, dispatch.Origin.Z),
            new Vector3(fx, fy, fz),
            new Vector3(rx, ry, rz),
            new Vector3(ux, uy, uz));
    }

    /// <summary>
    /// Whether an effect is over by now, its owner's sleep left out of its age: a landed frame would build it only to run it to
    /// its end, one for every step anyone ever took in snow.
    /// </summary>
    private bool IsOver(SceneEffectDispatch dispatch, NameTable names, int tick, IReadOnlyDictionary<string, ParticleSystem> systems)
    {
        string? name = dispatch.System is null ? names.Name(dispatch.HitBox) : CreatedSystem(dispatch);
        if (name is null || !systems.TryGetValue(name, out ParticleSystem? system) || _frame.Source is not { } source)
        {
            return false;
        }

        double age = _particles.Clock.ClientTickAt(tick) - _particles.Clock.ClientTickAt(dispatch.Tick) -
            (_frame.Dormancy?.DormantTicks(dispatch.Entity, dispatch.Tick, tick) ?? 0);
        return _particles.IsOver(system, systems, age * source.IntervalPerTick);
    }

    /// <summary>Control point 0 of a dispatched effect, or null when the callback would create nothing here.</summary>
    /// <param name="index">Its key.</param>
    /// <param name="dispatch">The effect.</param>
    /// <param name="unplaced">Whether its owner gives it no point this frame (<see cref="ParticleBurst.Unplaced"/>).</param>
    private ParticleControlPoint? DispatchedPoint(long index, SceneEffectDispatch dispatch, out bool unplaced)
    {
        unplaced = false;
        bool fromEntity = (dispatch.Flags & DispatchFromEntity) != 0;

        if (dispatch.OnViewModel is { } held)
        {
            return ViewModelPoint(held);
        }

        // **What a player's animation makes is seen from outside him alone**: the view in his eyes takes his render handle, and
        // `DoAnimationEvents` returns for one with none (`c_baseanimating.cpp:3567-3572`). The one made for his eyes is the
        // other way about. By where the view is now, as the shells are, since nothing says where it was before a seek. A projectile's is
        // every view's, but for the recorder's own syringe, made once for each (B1032).
        if (dispatch is { System: not null, WhoeverWatches: false } && (dispatch.Projectile is null || dispatch.Bearer is not null) &&
            (_frame.FirstPerson && _frame.Followed == (dispatch.Bearer ?? dispatch.Entity)) != dispatch.InEyesOf is not null)
        {
            return null;
        }

        if (dispatch.Projectile is { } born)
        {
            return ShotPoint(dispatch, born, out unplaced);
        }

        if (dispatch.Track is { } track)
        {
            return ParticleControlPoint.Unoriented(track.At(_frame.Tick));
        }

        // One made by the client that stays where it was made knows where: no pose is asked, so a seek past it agrees.
        if (dispatch is { System: not null, DamageType: AttachAbsOrigin or AttachCustomOrigin })
        {
            return Turned(dispatch);
        }

        switch (fromEntity ? dispatch.DamageType : AttachCustomOrigin)
        {
            case AttachPointFollow:
                ParticleControlPoint? attached = dispatch.AttachmentName is { } named
                    ? _models.AttachmentPoint(dispatch.Entity, named)
                    : _models.AttachmentPoint(dispatch.Entity, dispatch.Attachment);

                // One just killed is drawn no more and has his bones yet: a killing blow's `crit_text` is made on him then (B1374).
                attached ??= dispatch.WhoeverWatches ? _frame.UndrawnPoint?.Invoke(dispatch.Entity, dispatch.Attachment) : null;
                return attached is { } hand ? hand with { At = hand.At + (hand.Forward * dispatch.Ahead) } : null;

            // An event's `follow_rootbone` is this too: `GetAttachTypeFromString`'s list skips `PATTACH_WORLDORIGIN`, so the
            // name gives its number (`particle_parse.cpp:43-51`), whose point is the switch's `default` and is kept up.
            case AttachAbsOriginFollow or AttachWorldOrigin:
                ParticleControlPoint? follows = _models.AbsOrigin(dispatch.Entity) ??
                    (_frame.Entities?.Get(dispatch.Entity) is { } stands && (stands.ParticleSystem is not null || dispatch.WhoeverWatches) ? StandsAt(stands) : null);
                return follows is { } origin ? origin with { At = origin.At + new Vector3(0f, 0f, dispatch.Raised) } : null;
            case AttachRootBoneFollow:
                return _models.RootBone(dispatch.Entity);
            default:
                break;
        }

        if (_particleDispatchPoints.TryGetValue(index, out ParticleControlPoint fixedPoint))
        {
            return fixedPoint;
        }

        ParticleControlPoint? point;

        if (!fromEntity || dispatch.DamageType == AttachCustomOrigin)
        {
            if (fromEntity && !_models.IsPosed(dispatch.Entity))
            {
                return null;
            }

            point = Turned(dispatch);
        }
        else
        {
            // `PATTACH_ABSORIGIN`, and the switch's `default` (`particle_property.cpp:633-640`).
            point = dispatch.DamageType == AttachPoint
                ? _models.AttachmentPoint(dispatch.Entity, dispatch.Attachment)
                : _models.AbsOrigin(dispatch.Entity);
        }

        if (point is { } found)
        {
            _particleDispatchPoints[index] = found;
        }

        return point;
    }
}

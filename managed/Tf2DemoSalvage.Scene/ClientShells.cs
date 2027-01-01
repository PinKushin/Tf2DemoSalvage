using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the shells a gun throws are made of and land on.</summary>
/// <param name="Level">The map's geometry.</param>
/// <param name="Bodies">Where a viewmodel's bones are asked for.</param>
/// <param name="Weapons">The classes' hands and the weapons' models.</param>
/// <param name="Brass">Each weapon's shell.</param>
/// <param name="Fov">`demo_fov_override`, 0 for the player's own, and the viewmodel's field of view, degrees: `FormatViewModelAttachment`'s.</param>
public sealed record ShellWorld(
    MapLevel Level,
    HostBodies Bodies,
    WeaponModels Weapons,
    BrassModels Brass,
    (float World, float Viewmodel) Fov)
{
    /// <summary>What the installed game says a player looks like, for one who throws something himself.</summary>
    public IPlayerAppearance Appearance { get; init; } = DemoAppearance.None;

    /// <summary>A model's `break` pieces, or its `spawn` ones (`BuildPropList`).</summary>
    public Func<string, bool, IReadOnlyList<PhysicsBreakPiece>> Pieces { get; init; } = static (_, _) => [];
}

/// <summary>A `C_PhysPropClientside` thrown by an animation (B963), which the client's physics carries from where it starts.</summary>
/// <param name="Index">Its number among every one thrown.</param>
/// <param name="Model">Its model.</param>
/// <param name="Tick">The tick it was thrown.</param>
/// <param name="Born">Curtime then.</param>
/// <param name="FadeTime">`StartFadeOut`'s seconds; 0 for one that stays.</param>
/// <param name="Origin">Where it starts.</param>
/// <param name="Yaw">The way it faces, its angles' other two being 0 for every one thrown.</param>
/// <param name="Velocity">`AddVelocity`'s first argument.</param>
/// <param name="Spin">Its second, degrees a second.</param>
/// <param name="Skin">`m_nSkin`.</param>
public sealed record ThrownProp(
    int Index, string Model, int Tick, float Born, float FadeTime, Vector3 Origin, float Yaw, Vector3 Velocity, Vector3 Spin, int Skin);

/// <summary>A weapon's shell — `TF_EjectBrassCallback`'s choice (`tf_fx_ejectbrass.cpp:26-54`).</summary>
/// <param name="readFile">Opens a game file.</param>
/// <param name="items">The item schema, or null.</param>
/// <remarks>An item's `brass_eject_model` first, an empty one for no shell; else the weapon script's `BrassModel`.</remarks>
public sealed class BrassModels(Func<string, byte[]?> readFile, ItemSchema? items)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _scripts = new(StringComparer.Ordinal);

    /// <summary>The shell a weapon throws, or null for none.</summary>
    /// <param name="item">Its item, or null.</param>
    /// <param name="weaponClass">Its class.</param>
    /// <param name="playerClass">Who holds it, whose class can choose the script.</param>
    /// <returns>The model.</returns>
    public string? For(int? item, string? weaponClass, int? playerClass)
    {
        if (item is { } definition && items?.BrassModel(definition) is { } own)
        {
            return own.Length > 0 ? own : null;
        }

        foreach (string candidate in weaponClass is null ? [] : WeaponScriptName.Candidates(weaponClass, playerClass))
        {
            if (_scripts.GetOrAdd(candidate, name => WeaponScript.Read(readFile, name)?.Value("BrassModel")) is { Length: > 0 } shell)
            {
                return shell;
            }
        }

        return null;
    }
}

/// <summary>One shell: a `C_LocalTempEntity` (`c_te_legacytempents.cpp`).</summary>
public sealed class ThrownShell
{
    /// <summary>Its number among every shell thrown.</summary>
    public required int Index { get; init; }

    /// <summary>The player it was made for, whose views are as <see cref="Seen"/> says; null for one every view sees.</summary>
    public required int? Owner { get; init; }

    /// <summary>Which views see it: his view model's for a casing, and either of the two for a syringe of the recorder's (B1032).</summary>
    public SeenFrom Seen { get; init; }

    /// <summary>`m_nSkin`.</summary>
    public int Skin { get; init; }

    /// <summary>Its model.</summary>
    public required string Model { get; init; }

    /// <summary>The tick it was thrown.</summary>
    public required int Tick { get; init; }

    /// <summary>`die`, on curtime.</summary>
    public required float Die { get; set; }

    /// <summary>What a projectile has that a shell has not (B1032); null for a shell.</summary>
    public ProjectileFlight? Flight { get; init; }

    /// <summary>The entity index it is drawn and followed under.</summary>
    public int Entity => ClientShells.FirstShellEntityIndex + (Index % ClientShells.Slots);

    /// <summary>`GetLocalOrigin()`.</summary>
    public Vector3 Origin { get; set; }

    /// <summary>`m_vecTempEntVelocity`.</summary>
    public Vector3 Velocity { get; set; }

    /// <summary>`GetLocalAngles()`: pitch, yaw, roll.</summary>
    public Vector3 Angles { get; set; }

    /// <summary>`m_vecTempEntAngVelocity`.</summary>
    public Vector3 Spin { get; set; }

    /// <summary>`FTENT_ROTATE` and `FTENT_GRAVITY`, which it loses together as it comes to rest.</summary>
    public bool Resting { get; set; }

    /// <summary>`m_clrRender->a`: 255 until <see cref="Die"/>, then gone in two seconds.</summary>
    public byte Alpha { get; set; } = 255;
}

/// <summary>
/// The shells first-person guns throw (B963): a viewmodel's 6002, `CTFWeaponBase::OnFireEvent` (`tf_weaponbase.cpp:4948-4977`),
/// `TF_EjectBrassCallback` (`tf_fx_ejectbrass.cpp:22-107`), then `CTempEnts::Update` each frame. And what a taunt throws:
/// a spy's cigarette, a shell in all but its throw (`TF_ThrowCigaretteCallback`, `tf_fx_taunteffects.cpp:17-71`); a head
/// (`TF_ThrowHeadCallback`, `:97-155`), the Frontier Justice's guitar (`tf_weapon_shotgun.cpp:230-258`) and a Robot
/// Destruction robot's panels (`tf_robot_destruction_robot.cpp:305-341`), which are physics props (<see cref="Props"/>).
/// </summary>
/// <remarks>
/// **Every player's gun throws here and only the watched one's are drawn** (<see cref="KeepOnly"/>). The engine throws for
/// whoever's eyes the view is in, so his shells lie where the camera that watched him all along would have left them: what a
/// seek needs (D270), since nothing says who was watched before it.
///
/// **State, copied with the host**, as the decals are, and moved on by each host frame as `tempents->Update()` moves it, right
/// after `engine->FireEvents()` (`cdll_client_int.cpp:2215-2218`). **Silent**: `hitSound` is `TE_PISTOL_SHELL`, which
/// `CTempEnts::PlaySound` knows only in Counter-Strike (`c_te_legacytempents.cpp:2225-2245`).
///
/// *Not here:* the bob of the hands in the throw's place, a unit at most, which the drawn view alone steps; and
/// a shell's `FTENT_COLLIDEALL` against anything but the world, its props and its doors; and `burstScale`, which adds 1 unit a second
/// to a broken piece.
/// </remarks>
/// <param name="world">The loaded map's; null before a map, when nothing is thrown.</param>
public sealed partial class ClientShells(Func<ShellWorld?> world) : IClientFrameStep
{
    /// <summary>The viewmodel event that throws one.</summary>
    private const int EjectBrass = 6002;

    /// <summary>`flLifeTime`, and `fadeSpeed`, `Prepare`'s.</summary>
    private const float Life = 10f, FadeSpeed = 0.5f;

    /// <summary>Where the shells' entity indices start, free of every other.</summary>
    public const int FirstShellEntityIndex = 1 << 19;

    /// <summary>`MAX_TEMP_ENTITIES`, past which none is made (`c_te_legacytempents.h`), and how many can be told apart.</summary>
    private const int MostShells = 500;

    /// <summary>Where the physics props' start, past the shells'.</summary>
    public const int FirstPropEntityIndex = FirstShellEntityIndex + Slots;

    /// <summary>How many of either are told apart at once: every player's shells are here, each with a pool of his own.</summary>
    internal const int Slots = 1 << 14;

    /// <summary>`TF_TEAM_RED`.</summary>
    private const int Red = 2;

    private const string Cigarette = "models/weapons/shells/shell_cigarrette.mdl";

    private const string Guitar = "models/player/items/engineer/guitar.mdl";

    private const string RobotClass = "CTFRobotDestruction_Robot";

    /// <summary>`TF_CLASS_SOLDIER`.</summary>
    private const int Soldier = 3;

    /// <summary>`szDemoModelsStr`: the head a Soldier throws is a Demoman's (`tf_fx_taunteffects.cpp:87-90`, `:145-149`, 2026-12 SDK, B1372).</summary>
    private static readonly string[] DemomansHead = ["models/player/gibs/demogib006.mdl"];

    /// <summary>`szSoldierModelsStr` (`tf_fx_taunteffects.cpp:81-85`).</summary>
    private static readonly string[] Heads = ["models/player/gibs/soldiergib007.mdl", "models/player/gibs/soldiergib008.mdl"];

    private readonly List<ThrownShell> _shells = [];

    private readonly List<ThrownProp> _props = [];

    private int _propsThrown;

    /// <summary>Every physics prop thrown so far, oldest first, a faded one too.</summary>
    public IReadOnlyList<ThrownProp> Props => _props;

    /// <summary>A prop as the client's physics takes it at its throw (<see cref="ClientCorpses"/>).</summary>
    internal static SceneProp BodyOf(ThrownProp prop) => SceneProp(prop, fading: 1f);

    /// <summary>`random`, the client's own stream.</summary>
    private readonly UniformRandomStream _random = new();

    private int _thrown;

    /// <summary>The shells there now, oldest first.</summary>
    public IReadOnlyList<ThrownShell> Shells => _shells;

    /// <summary>What a host's client holds.</summary>
    /// <param name="host">The host, or null.</param>
    /// <returns>Its shells; null with no host.</returns>
    public static ClientShells? Of(DemoHost? host) => host?.Entities?.ClientTempModels as ClientShells;

    /// <summary>Whether an entity index is a shell's, a model with no instance as an arrow's is (<see cref="BoltImpacts.IsArrow"/>).</summary>
    /// <param name="entity">The index.</param>
    /// <returns>True for a shell's.</returns>
    public static bool IsShell(int entity) => entity is >= FirstShellEntityIndex and < FirstShellEntityIndex + Slots;

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        // The usual frame, with nothing thrown and nothing to throw, asks nothing and allocates nothing.
        if (host.Entities is { } list &&
            (list.FiredEvents.Count + list.BrokenGuitars.Count + _shells.Count > 0 || Launches(host, list)) && world() is { } at)
        {
            Step(host, list, at);
        }
    }

    private void Step(DemoHost host, ClientEntityList list, ShellWorld at)
    {
        ShotPoses? poses = null;
        FrameLines lines = new(DemoMoments.ShotsOf(host));
        Launch(host, list, at, ref lines, ref poses);

        foreach ((ClientEntity entity, StudioEvent fired) in list.FiredEvents)
        {
            switch (fired.Id)
            {
                case EjectBrass when entity.IsViewModel:
                    Throw(host, list, at, entity, fired.Options);
                    break;

                case AnimationEventList.ThrowCigarette or AnimationEventList.ThrowHead when entity.IsPlayer:
                    poses ??= ShotPoses.Of(host, at.Appearance);
                    ThrowByHand(host, at, poses, entity, fired);
                    break;

                case AnimationEventList.PopPanelsOff when string.Equals(entity.ClassName, RobotClass, StringComparison.Ordinal):
                    Break(
                        host,
                        entity,
                        at.Pieces(entity.ModelPath ?? string.Empty, true)
                            .Where(piece => piece.Model.Contains(fired.Options, StringComparison.OrdinalIgnoreCase)),
                        host.Table is { } table && table.TryGet(entity.Index, out EntityState? state) ? state.Skin() ?? 0 : 0);
                    break;

                default:
                    break;
            }
        }

        foreach (ClientEntity strummer in list.BrokenGuitars)
        {
            Break(host, strummer, at.Pieces(Guitar, false), skin: 0);
        }

        // "Don't simulate while paused" (`CTempEnts::Update`, `:2376-2385`).
        if (_shells.Count == 0 || host.FrameTime == 0f)
        {
            return;
        }

        // Composed for a shell alone, in a frame that has one.
        IReadOnlyList<SolidBrush>? doors = null;
        float gravity = -host.FrameTime * host.ConVars.Number("sv_gravity");
        FreeTheDead(host);
        int every = FastCollisionOf(list.ClientConVars);

        foreach (ThrownShell shell in _shells)
        {
            if (shell.Flight is not { } flight)
            {
                // `FTENT_COLLISIONGROUP`, `COLLISION_GROUP_DEBRIS` (`tf_fx_ejectbrass.cpp:104-106`).
                Move(shell, host.FrameTime, gravity, at.Level, doors ??= DemoMoments.DoorsOf(host, at.Level.BrushModels).MetByDebris);
            }
            else if (Looks(flight, every, list.FrameCount))
            {
                Look(host, list, shell, flight, every, ref lines);
            }
            else
            {
                Drift(shell, flight, host.FrameTime);
            }
        }
    }

    private void FreeTheDead(DemoHost host) => _shells.RemoveAll(shell => !Lives(shell, host));

    private static void Move(ThrownShell shell, float frameTime, float gravity, MapLevel level, IReadOnlyList<SolidBrush> doors) =>
        Move(shell, frameTime, gravity, (from, to) => level.Trace(from, to, 0f, doors));

    /// <summary>How often an event threw nothing, by reason: the control that a missing shell was refused.</summary>
    public Dictionary<string, int> Refusals { get; } = [];

    private void Refuse(string reason) => Refusals[reason] = Refusals.GetValueOrDefault(reason) + 1;

    private void Throw(DemoHost host, ClientEntityList list, ShellWorld at, ClientEntity viewModel, string options)
    {
        if (list.Get(viewModel.ViewModelWeapon ?? ClientEntity.NoParent) is not { } weapon ||
            list.Get(viewModel.ViewModelOwner ?? list.LocalPlayer) is not { } owner || host.PlayerOf(owner) is not { } player)
        {
            Refuse("no weapon or owner");
            return;
        }

        if (!list.EjectsBrass(weapon) || at.Brass.For(weapon.Item?.DefinitionIndex, weapon.ClassName, player.PlayerClass) is not { } model)
        {
            Refuse($"{weapon.ClassName} throws none");
            return;
        }

        if (Port(at, viewModel, weapon, player, list.LocalPlayer, options, host.CurTime) is not { } port)
        {
            Refuse($"{weapon.ClassName} has nowhere to throw it ");
            return;
        }

        Vector3 velocity = Speed(weapon.IsMinigun);
        Spawn(
            host, model, port.At, port.Up,
            (velocity.X * port.Forward) + (velocity.Y * port.Right) + (velocity.Z * port.Up),
            owner.Index, skin: 0);
    }

    /// <summary>A shell's speed forward, right and up (`tf_fx_ejectbrass.cpp:58-78`).</summary>
    /// <param name="minigun">Whether a minigun throws it: "More velocity for Jake", drawn over the first.</param>
    internal Vector3 Speed(bool minigun)
    {
        Vector3 speed = new(_random.RandomFloat(130f, 180f), _random.RandomFloat(-30f, 30f), _random.RandomFloat(-30f, 30f));
        return minigun
            ? new Vector3(_random.RandomFloat(130f, 250f), _random.RandomFloat(-100f, 100f), _random.RandomFloat(-30f, 80f))
            : speed;
    }

    /// <summary>`SpawnTempModel` as both callbacks have it: end up, `FTENT_FADEOUT | FTENT_GRAVITY | FTENT_COLLIDEALL | FTENT_ROTATE`.</summary>
    internal void Spawn(DemoHost host, string model, Vector3 at, Vector3 up, Vector3 velocity, int? owner, int skin)
    {
        if (IsFull(owner))
        {
            return;
        }

        // It draws a spin of its own, which the callback writes over (`c_te_legacytempents.cpp:1740-1742`).
        for (int axis = 0; axis < 3; axis++)
        {
            _ = _random.RandomFloat(-255f, 255f);
        }

        _shells.Add(new ThrownShell
        {
            Index = _thrown++,
            Owner = owner,
            Skin = skin,
            Model = model,
            Tick = host.PlaybackTick,
            Die = host.CurTime + Life,
            Origin = at,
            Velocity = velocity,
            Angles = Facing(-up),
            Spin = new Vector3(_random.RandomFloat(-512f, 511f), _random.RandomFloat(-255f, 255f), _random.RandomFloat(-255f, 255f)),
        });
    }

    /// <summary>
    /// Whether the pool has no room: it holds what one watcher sees, his own eyes' shells and what everyone does. The recorder's syringe as it is
    /// from outside him is the same one as his eyes', and is not counted again.
    /// </summary>
    private bool IsFull(int? owner)
    {
        if (_shells.Count(shell => shell.Seen != SeenFrom.OutsideHim && (shell.Owner is null || shell.Owner == owner)) < MostShells)
        {
            return false;
        }

        Refuse("the pool is full");
        return true;
    }

    /// <summary>
    /// `C_TFPlayer::FireEvent`'s two throws (`c_tf_player.cpp:9165-9177`): from the attachment named, the way he is drawn facing.
    /// </summary>
    private void ThrowByHand(DemoHost host, ShellWorld at, ShotPoses poses, ClientEntity player, StudioEvent fired)
    {
        if (at.Bodies.PlayerPoint(poses, player.Index, fired.Options) is not { } hand)
        {
            Refuse($"no {fired.Options} to throw from");
            return;
        }

        ScenePlayer thrower = poses.Players.First(one => one.EntityIndex == player.Index);
        (float pitch, float yaw, float roll) = thrower.HostPose?.RenderAngles ?? (0f, thrower.Yaw, 0f);
        (Vector3 forward, Vector3 right, Vector3 up) = Axes(pitch, yaw, roll);
        bool red = player.Team == Red;

        if (fired.Id == AnimationEventList.ThrowCigarette)
        {
            Vector3 velocity = (180f * forward) + (_random.RandomFloat(-20f, 20f) * right) + (_random.RandomFloat(0f, 20f) * up);
            Spawn(host, Cigarette, hand.At, up, velocity + new Vector3(0f, 0f, 100f), owner: null, skin: red ? 0 : 1);
            return;
        }

        // `tf_head_throw_*`, each `FCVAR_DEVELOPMENTONLY`; both halves go one way, each with a spin of its own.
        Vector3 thrown = (1800f * forward) + (_random.RandomFloat(-18f, 18f) * right) + (_random.RandomFloat(0f, 20f) * up) +
            new Vector3(0f, 0f, 800f);
        foreach (string head in thrower.PlayerClass == Soldier ? DemomansHead : Heads)
        {
            Vector3 spin = new(_random.RandomFloat(-512f, 512f), _random.RandomFloat(-256f, 256f), _random.RandomFloat(-256f, 256f));
            Add(host, head, fadeTime: 20f, hand.At - new Vector3(0f, 0f, 72f), yaw: 0f, thrown, spin, skin: red ? 1 : 0);
        }
    }

    /// <summary>
    /// `CreateGibsFromList` as the guitar and the robot call it: 70 ahead and 10 above, up at 200, or as the piece's own
    /// `velocity` says (`props_shared.cpp:1428-1497`; none of these models has a `placementOrigin`).
    /// </summary>
    internal void Break(DemoHost host, ClientEntity maker, IEnumerable<PhysicsBreakPiece> pieces, int skin)
    {
        (float pitch, float yaw, float roll) = maker.LocalAngles;
        (Vector3 forward, Vector3 right, Vector3 up) = Axes(pitch, yaw, roll);
        Vector3 origin = new Vector3(maker.LocalOrigin.X, maker.LocalOrigin.Y, maker.LocalOrigin.Z) + (70f * forward) + (10f * up);
        Vector3 spin = new(_random.RandomFloat(0f, 120f), _random.RandomFloat(0f, 120f), 0f);

        foreach (PhysicsBreakPiece piece in pieces)
        {
            Vector3 velocity = (piece.Velocity.X * forward) - (piece.Velocity.Y * right) + (piece.Velocity.Z * up);
            if (piece.Velocity == default)
            {
                velocity = 200f * Vector3.Normalize(
                    new Vector3(_random.RandomFloat(-1f, 1f), _random.RandomFloat(-1f, 1f), 1f + _random.RandomFloat(0f, 1f)));
            }

            // "randomize velocity by 5%" (`BreakModelCreateSingle`, `physpropclientside.cpp:791-793`).
            velocity *= 1f + _random.RandomFloat(-0.025f, 0.025f);
            Vector3 offset = (piece.Offset.X * forward) - (piece.Offset.Y * right) + (piece.Offset.Z * up);
            Add(host, PhysicsModel.GibPath(piece.Model), piece.FadeTime, origin + offset, yaw, velocity, spin, skin);
        }
    }

    internal void Add(DemoHost host, string model, float fadeTime, Vector3 origin, float yaw, Vector3 velocity, Vector3 spin, int skin) =>
        _props.Add(new ThrownProp(_propsThrown++, model, host.PlaybackTick, host.CurTime, fadeTime, origin, yaw, velocity, spin, skin));

    /// <summary>`AngleVectors`.</summary>
    internal static (Vector3 Forward, Vector3 Right, Vector3 Up) Axes(float pitch, float yaw, float roll)
    {
        (float fx, float fy, float fz) = AngleVectors.Forward(pitch, yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(pitch, yaw, roll);
        (float ux, float uy, float uz) = AngleVectors.Up(pitch, yaw, roll);
        return (new Vector3(fx, fy, fz), new Vector3(rx, ry, rz), new Vector3(ux, uy, uz));
    }

    /// <summary>
    /// The viewmodel's `eject_brass`, else the attachment the event numbers (`tf_weaponbase.cpp:4959-4973`), with the
    /// viewmodel at its owner's eyes as the event found it.
    /// </summary>
    private static ParticleControlPoint? Port(
        ShellWorld at, ClientEntity viewModel, ClientEntity weapon, ScenePlayer player, int local, string options, double seconds)
    {
        ViewmodelProjection view = ViewOf(player, local, at.Fov, (float)seconds);
        (float X, float Y, float Z) eye = view.Eye;
        (float pitch, float yaw) = (player.EyePitch ?? 0f, player.EyeYaw ?? 0f);

        // Not `HandsFor`: the two weapons read as the hands throw no shell.
        string? hands = player.PlayerClass is { } playerClass ? at.Weapons.Hands?.Invoke(playerClass) : null;

        SceneViewmodel shown = new(
            viewModel.ModelPath ?? string.Empty, viewModel.Sequence, viewModel.PlaybackRate, player.EntityIndex, viewModel.ViewModelSlot)
        {
            Cycle = viewModel.CurrentCycle,
            NewSequenceParity = viewModel.NewSequenceParity,
        };
        IReadOnlyList<SceneProp> props = new ViewmodelScene().Build(
            new OneViewmodel(shown),
            player.EntityIndex,
            new ViewmodelPlacement(eye.X, eye.Y, eye.Z, pitch, yaw, 0f),
            hands,
            at.Weapons.For(weapon.Item?.DefinitionIndex, weapon.ClassName, player.PlayerClass, player.Team ?? 0, weapon.Item?.Wire)).Props;

        _ = int.TryParse(options, System.Globalization.CultureInfo.InvariantCulture, out int number);

        return at.Bodies.HandsPoint(props, view, "eject_brass", number, seconds);
    }

    /// <summary>The view his viewmodel's places are brought out of, `view->GetPlayerViewSetup()`: his `GetFOV()`, which the watcher's setting may replace.</summary>
    /// <param name="player">Whose eyes.</param>
    /// <param name="local">The local player.</param>
    /// <param name="fov">`demo_fov_override`, 0 for none, and the viewmodel's field of view.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <returns>The view.</returns>
    internal static ViewmodelProjection ViewOf(ScenePlayer player, int local, (float World, float Viewmodel) fov, float curTime)
    {
        bool own = player.EntityIndex == local;

        // A spectated player's eyes are `VEC_VIEW` above him whatever his class; the recorder's are his own (`PlayerEye`).
        float height = own && player.ViewOffsetZ is { } offset ? offset : PlayerEye.Spectated(player.IsCrouched);
        (float pitch, float yaw) = (player.EyePitch ?? 0f, player.EyeYaw ?? 0f);

        return new ViewmodelProjection(
            (player.X, player.Y, player.Z + height), AngleVectors.Right(yaw), AngleVectors.Up(pitch, yaw), AngleVectors.Forward(pitch, yaw),
            PlayerFov.Get(player, static _ => null, own, fov.World, curTime), fov.Viewmodel);
    }

    /// <summary>`VectorAngles( forward )`, with no roll.</summary>
    internal static Vector3 Facing(Vector3 forward)
    {
        if (forward.X == 0f && forward.Y == 0f)
        {
            return new Vector3(forward.Z > 0f ? 270f : 90f, 0f, 0f);
        }

        float level = MathF.Sqrt((forward.X * forward.X) + (forward.Y * forward.Y));
        return new Vector3(Around(MathF.Atan2(-forward.Z, level)), Around(MathF.Atan2(forward.Y, forward.X)), 0f);
    }

    /// <summary>Degrees from 0 up, as `VectorAngles` leaves them: each bounce takes a tenth of them away.</summary>
    private static float Around(float radians) => float.RadiansToDegrees(radians) is < 0f and float below ? below + 360f : float.RadiansToDegrees(radians);

    /// <summary>
    /// `C_LocalTempEntity::IsActive` with `FTENT_FADEOUT` (`c_te_legacytempents.cpp:254-293`), which a projectile has not: it is gone at
    /// once, and `TempEntFree` stops its trail (`:2054-2080`).
    /// </summary>
    private static bool Lives(ThrownShell shell, DemoHost host)
    {
        float life = shell.Die - host.CurTime;
        if (life >= 0f)
        {
            return true;
        }

        if (shell.Flight is not null)
        {
            host.Effects.Dispatches.StopEmission(shell.Entity, host.PlaybackTick);
            return false;
        }

        int alpha = (int)(255 * (1 + (life * FadeSpeed)));
        shell.Alpha = (byte)Math.Max(alpha, 0);
        return alpha > 0;
    }

    /// <summary>
    /// `C_LocalTempEntity::Frame` (`c_te_legacytempents.cpp:295-625`) for `FTENT_GRAVITY | FTENT_ROTATE | FTENT_COLLIDEALL` and
    /// a `bounceFactor` of 1.
    /// </summary>
    /// <param name="shell">The shell.</param>
    /// <param name="frameTime">The frame's length.</param>
    /// <param name="gravity">`-frametime * GetCurrentGravity()`; the 0.4 `SetGravity` gave it is not read.</param>
    /// <param name="trace">The world's trace.</param>
    internal static void Move(
        ThrownShell shell, float frameTime, float gravity, Func<(float X, float Y, float Z), (float X, float Y, float Z), BspTrace> trace)
    {
        Vector3 from = shell.Origin;
        Vector3 to = from + (shell.Velocity * frameTime);
        shell.Origin = to;

        if (!shell.Resting)
        {
            shell.Angles += shell.Spin * frameTime;
        }

        // A shell at rest traces no distance, which nothing stops.
        BspTrace? traced = from == to ? null : trace((from.X, from.Y, from.Z), (to.X, to.Y, to.Z));

        if (traced is not { Fraction: < 1f } hit)
        {
            if (!shell.Resting)
            {
                shell.Velocity += new Vector3(0f, 0f, gravity);
            }

            return;
        }

        shell.Origin = from + ((to - from) * hit.Fraction);

        // `damp`, halved only while it falls.
        float damp = shell.Resting ? 1f : 0.5f;
        if (!shell.Resting && hit.Normal.Z > 0.9f && shell.Velocity.Z <= 0f && shell.Velocity.Z >= gravity * 3f)
        {
            damp = 0f;
            shell.Resting = true;
            shell.Angles = new Vector3(0f, shell.Angles.Y, 0f);
        }

        if (damp > 0f)
        {
            Vector3 normal = new(hit.Normal.X, hit.Normal.Y, hit.Normal.Z);
            shell.Velocity -= normal * (2f * Vector3.Dot(shell.Velocity, normal));
            shell.Angles = shell.Angles with { Y = -shell.Angles.Y };
        }

        if (damp < 1f)
        {
            shell.Velocity *= damp;
            shell.Angles *= 0.9f;
        }
    }

    /// <summary>Adds the shells and the thrown props to a frame's props.</summary>
    /// <param name="into">The props.</param>
    /// <param name="seconds">The frame's `gpGlobals->curtime`, which a thrown prop fades on.</param>
    public void Fill(ICollection<SceneProp> into, float seconds)
    {
        ArgumentNullException.ThrowIfNull(into);

        foreach (ThrownShell shell in _shells)
        {
            if (shell.Flight is { Drawn: false })
            {
                continue;
            }

            into.Add(new SceneProp(
                shell.Entity,
                shell.Model,
                SceneModelKind.Studio,
                new ScenePose
                {
                    X = shell.Origin.X,
                    Y = shell.Origin.Y,
                    Z = shell.Origin.Z,
                    Pitch = shell.Angles.X,
                    Yaw = shell.Angles.Y,
                    Roll = shell.Angles.Z,
                    Skin = shell.Skin,
                    RenderAlpha = shell.Alpha,
                    RenderMode = shell.Alpha < 255 ? TransTexture : 0,
                },
                OwnedBy: shell.Owner,
                FirstTick: shell.Tick,
                SerialNumber: shell.Index / Slots)
            {
                Seen = shell.Seen,
            });
        }

        // Each a gib to the client's physics, which flies it from the same start (<see cref="ClientCorpses"/>).
        foreach (ThrownProp thrown in _props)
        {
            float fading = thrown.FadeTime > 0f ? RagdollProps.Fading(thrown.FadeTime, seconds - thrown.Born) : 1f;
            if (fading > 0f)
            {
                into.Add(SceneProp(thrown, fading));
            }
        }
    }

    private static SceneProp SceneProp(ThrownProp prop, float fading) =>
        new(
            FirstPropEntityIndex + (prop.Index % Slots),
            prop.Model,
            SceneModelKind.Studio,
            new ScenePose
            {
                X = prop.Origin.X,
                Y = prop.Origin.Y,
                Z = prop.Origin.Z,
                Yaw = prop.Yaw,
                Skin = prop.Skin,
                RenderMode = fading < 1f ? TransTexture : 0,
                RenderAlpha = fading < 1f ? (byte)Math.Clamp(fading * 256f, 0f, 255f) : (byte)255,
            },
            ClassName: RagdollProps.GibClassName,
            FirstTick: prop.Tick,
            Force: (prop.Velocity.X, prop.Velocity.Y, prop.Velocity.Z),
            RagdollVelocity: (prop.Spin.X, prop.Spin.Y, prop.Spin.Z),
            SerialNumber: prop.Index / Slots);

    /// <summary>`kRenderTransTexture`, which a fading one is given (`c_te_legacytempents.cpp:265-268`).</summary>
    private const int TransTexture = 2;

    /// <summary>
    /// Leaves only the shells the view sees, owned by nobody from here on: the casings of the player whose eyes it is in, `UsingViewModel()` and
    /// `ShouldDrawViewModel()` as they are thrown (`tf_weaponbase.cpp:4952-4956`), and of each syringe of the recorder's the one made for
    /// this view (B1032).
    /// </summary>
    /// <param name="props">The frame's props.</param>
    /// <param name="inEyesOf">That player, or null for a view from outside everyone.</param>
    /// <param name="hands">Whether it draws his view model.</param>
    public static void KeepOnly(IList<SceneProp> props, int? inEyesOf, bool hands)
    {
        ArgumentNullException.ThrowIfNull(props);

        for (int at = props.Count - 1; at >= 0; at--)
        {
            if (props[at].OwnedBy is null || !IsShell(props[at].EntityIndex))
            {
                continue;
            }

            bool his = props[at].OwnedBy == inEyesOf;

            if (props[at].Seen switch { SeenFrom.HisEyes => his, SeenFrom.OutsideHim => !his, _ => his && hands })
            {
                props[at] = props[at] with { OwnedBy = null };
            }
            else
            {
                props.RemoveAt(at);
            }
        }
    }

    /// <summary>The viewmodel being asked about, whoever asks.</summary>
    private sealed class OneViewmodel(SceneViewmodel shown) : IViewmodelSource
    {
        public SceneViewmodel? MainHandAt(int player) => shown;

        public SceneViewmodel? OffHandAt(int player) => null;
    }
}

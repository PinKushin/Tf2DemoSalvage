using System;
using System.Collections.Generic;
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
/// <param name="Fov">The view's and the viewmodel's fields of view, degrees: `FormatViewModelAttachment`'s.</param>
public sealed record ShellWorld(
    MapLevel Level,
    HostBodies Bodies,
    WeaponModels Weapons,
    BrassModels Brass,
    (float World, float Viewmodel) Fov);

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

    /// <summary>The player whose gun threw it.</summary>
    public required int Owner { get; init; }

    /// <summary>Its model.</summary>
    public required string Model { get; init; }

    /// <summary>The tick it was thrown.</summary>
    public required int Tick { get; init; }

    /// <summary>`die`, on curtime.</summary>
    public required float Die { get; init; }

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
/// `TF_EjectBrassCallback` (`tf_fx_ejectbrass.cpp:22-107`), then `CTempEnts::Update` each frame.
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
/// `FTENT_COLLIDEALL` against anything but the world, its props and its doors.
/// </remarks>
/// <param name="world">The loaded map's; null before a map, when nothing is thrown.</param>
public sealed class ClientShells(Func<ShellWorld?> world) : IClientFrameStep
{
    /// <summary>The viewmodel event that throws one.</summary>
    private const int EjectBrass = 6002;

    /// <summary>`flLifeTime`, and `fadeSpeed`, `Prepare`'s.</summary>
    private const float Life = 10f, FadeSpeed = 0.5f;

    /// <summary>Where the shells' entity indices start, free of every other.</summary>
    public const int FirstShellEntityIndex = 1 << 19;

    /// <summary>`MAX_TEMP_ENTITIES`, past which none is made (`c_te_legacytempents.h`), and how many can be told apart.</summary>
    private const int MostShells = 500;

    private readonly List<ThrownShell> _shells = [];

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
    public static bool IsShell(int entity) => entity is >= FirstShellEntityIndex and < FirstShellEntityIndex + MostShells;

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.Entities is not { } list || world() is not { } at)
        {
            return;
        }

        foreach ((ClientEntity entity, StudioEvent fired) in list.FiredEvents)
        {
            if (fired.Id == EjectBrass && entity.IsViewModel && _shells.Count < MostShells)
            {
                Throw(host, list, at, entity, fired.Options);
            }
        }

        // "Don't simulate while paused" (`CTempEnts::Update`, `:2376-2385`).
        if (_shells.Count == 0 || host.FrameTime == 0f)
        {
            return;
        }

        IReadOnlyList<SolidBrush> doors = DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing;
        float gravity = -host.FrameTime * host.ConVars.Number("sv_gravity");
        _shells.RemoveAll(shell => !Lives(shell, host.CurTime));

        foreach (ThrownShell shell in _shells)
        {
            Move(shell, host.FrameTime, gravity, (from, to) => at.Level.Trace(from, to, 0f, doors));
        }
    }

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

        Vector3 velocity = (_random.RandomFloat(130f, 180f) * port.Forward) +
            (_random.RandomFloat(-30f, 30f) * port.Right) +
            (_random.RandomFloat(-30f, 30f) * port.Up);

        // `SpawnTempModel` draws a spin of its own, which the callback writes over (`c_te_legacytempents.cpp:1740-1742`).
        for (int axis = 0; axis < 3; axis++)
        {
            _ = _random.RandomFloat(-255f, 255f);
        }

        _shells.Add(new ThrownShell
        {
            Index = _thrown++,
            Owner = owner.Index,
            Model = model,
            Tick = host.PlaybackTick,
            Die = host.CurTime + Life,
            Origin = port.At,
            Velocity = velocity,
            Angles = Facing(-port.Up),
            Spin = new Vector3(_random.RandomFloat(-512f, 511f), _random.RandomFloat(-255f, 255f), _random.RandomFloat(-255f, 255f)),
        });
    }

    /// <summary>
    /// The viewmodel's `eject_brass`, else the attachment the event numbers (`tf_weaponbase.cpp:4959-4973`), with the
    /// viewmodel at its owner's eyes as the event found it.
    /// </summary>
    private static ParticleControlPoint? Port(
        ShellWorld at, ClientEntity viewModel, ClientEntity weapon, ScenePlayer player, int local, string options, double seconds)
    {
        // A spectated player's eyes are `VEC_VIEW` above him whatever his class; the recorder's are his own (`PlayerEye`).
        float height = player.EntityIndex == local && player.ViewOffsetZ is { } own ? own : PlayerEye.Spectated(player.IsCrouched);
        (float X, float Y, float Z) eye = (player.X, player.Y, player.Z + height);
        (float pitch, float yaw) = (player.EyePitch ?? 0f, player.EyeYaw ?? 0f);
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
            at.Weapons.For(weapon.Item?.DefinitionIndex, weapon.ClassName, player.PlayerClass)).Props;

        ViewmodelProjection view = new(
            eye, AngleVectors.Right(yaw), AngleVectors.Up(pitch, yaw), AngleVectors.Forward(pitch, yaw), at.Fov.World, at.Fov.Viewmodel);
        _ = int.TryParse(options, System.Globalization.CultureInfo.InvariantCulture, out int number);

        return at.Bodies.HandsPoint(props, view, "eject_brass", number, seconds);
    }

    /// <summary>`VectorAngles( forward )`, with no roll.</summary>
    private static Vector3 Facing(Vector3 forward)
    {
        if (forward.X == 0f && forward.Y == 0f)
        {
            return new Vector3(forward.Z > 0f ? 270f : 90f, 0f, 0f);
        }

        float level = MathF.Sqrt((forward.X * forward.X) + (forward.Y * forward.Y));
        return new Vector3(
            float.RadiansToDegrees(MathF.Atan2(-forward.Z, level)), float.RadiansToDegrees(MathF.Atan2(forward.Y, forward.X)), 0f);
    }

    /// <summary>`C_LocalTempEntity::IsActive` with `FTENT_FADEOUT` (`c_te_legacytempents.cpp:254-293`).</summary>
    private static bool Lives(ThrownShell shell, float curTime)
    {
        float life = shell.Die - curTime;
        if (life >= 0f)
        {
            return true;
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

    /// <summary>Adds the shells to a frame's props.</summary>
    /// <param name="into">The props.</param>
    public void Fill(ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        foreach (ThrownShell shell in _shells)
        {
            into.Add(new SceneProp(
                FirstShellEntityIndex + (shell.Index % MostShells),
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
                    RenderAlpha = shell.Alpha,
                    RenderMode = shell.Alpha < 255 ? TransTexture : 0,
                },
                OwnedBy: shell.Owner,
                FirstTick: shell.Tick,
                SerialNumber: shell.Index / MostShells));
        }
    }

    /// <summary>`kRenderTransTexture`, which a fading one is given (`c_te_legacytempents.cpp:265-268`).</summary>
    private const int TransTexture = 2;

    /// <summary>
    /// Leaves only the shells of the player whose eyes the view is in, owned by nobody from here on: `UsingViewModel()` and
    /// `ShouldDrawViewModel()` as they are thrown (`tf_weaponbase.cpp:4952-4956`).
    /// </summary>
    /// <param name="props">The frame's props.</param>
    /// <param name="inEyesOf">That player, or null for a view with no viewmodel.</param>
    public static void KeepOnly(IList<SceneProp> props, int? inEyesOf)
    {
        ArgumentNullException.ThrowIfNull(props);

        for (int at = props.Count - 1; at >= 0; at--)
        {
            if (!IsShell(props[at].EntityIndex))
            {
                continue;
            }

            if (props[at].OwnedBy == inEyesOf)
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

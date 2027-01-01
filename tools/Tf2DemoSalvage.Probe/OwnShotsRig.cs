using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Probe;

/// <summary>
/// A point-of-view demo on a host with the viewer's own prediction, shots and sounds, from the installed game and map (B945): what
/// the <c>ownshots</c> probe counts and the corpus test asserts, composed once so they cannot disagree.
/// </summary>
public sealed class OwnShotsRig
{
    private readonly byte[] _file;
    private readonly GameContent _game;
    private readonly IPlayerAppearance _appearance;
    private readonly OwnPrediction _prediction;
    private readonly MapLevel _level;

    private OwnShotsRig(byte[] file, GameContent game, byte[] map, string mapPath)
    {
        _file = file;
        _game = game;
        // Faces with nothing to say: with no feed at all `Ensure` answers `None`, and every player is a box with no model (B1035).
        _appearance = DemoAppearance.Ensure(
            DemoAppearance.None, new FaceFeed(static _ => [], static () => null, PlaybackClock.DefaultIntervalPerTick), game, NullLogger.Instance);
        LoadedMap level = LoadedMap.Read(map, game, DemoPreRead.Read(file).Precached, ItemLookAhead.Collect(file), 0, NullLoggerFactory.Instance, mapPath);
        _level = level.Level;
        AttributeHooks? hooks = game.Weapons.Items is { } schema ? new AttributeHooks(schema) : null;
        TfWeaponData scripts = new(one => game.HudArchives.Read(one));
        scripts.Precache();

        Scripts = SoundScriptCatalog.Load(game.Archives.Read);
        BrushModels = level.Level.BrushModels ?? [];
        ClientSoundWorld world = new(Scripts.Entries, level.Level, level.ImpactDecals, game.Surfaces)
        {
            WeaponSound = game.WeaponSound,
            Items = game.Weapons.Items,
        };
        Sounds = new ClientFrameSounds(() => world);
        Shots = new ClientShots(() => level.Shots, () => _appearance);
        ShellWorld? thrown = level.Shots is { Bodies: { } bodies } shots
            ? new ShellWorld(shots.Level, bodies, game.Weapons, game.Brass, (90f, 54f)) { Appearance = _appearance }
            : null;
        Bodies = thrown?.Bodies;
        Shells = new ClientShells(() => thrown);
        Collide = IvpMapWorld.CollideOf(map, game, NullLogger.Instance);
        PhysicsLevel = ClientPhysicsLevel.Of(map, Collide, game.Archives.Read, game.Surfaces, conVar: null, NullLogger.Instance) with
        {
            Corpses = level.Assets is { } assets ? CorpseBodies.Of(game, assets.Geometry, () => level.Shots) : null,
        };
        Physics = new ClientPhysics(() => PhysicsLevel);
        _prediction = new OwnPrediction(
            new RecorderPrediction(() => level.Level)
            {
                Hooks = () => hooks,
                GroundSurface = trace => level.ImpactDecals is { } decals ? game.Surfaces?.GetSurfaceData(decals.SurfacePropOfTrace(trace)) : null,
            },
            new TfWeaponPrediction(scripts, hooks, game.Weapons.Items));
    }

    /// <summary>A weapon as its class and its item's own name, which tells a Force-A-Nature from a scattergun.</summary>
    /// <param name="weapon">The weapon, or null.</param>
    /// <returns>The name.</returns>
    public string NameOf(ClientEntity? weapon) =>
        weapon?.Item?.DefinitionIndex is { } item ? $"{weapon.ClassName} {_game.Weapons.Items?.ItemDefinitionName(item)}" : weapon?.ClassName ?? "none";

    /// <summary>The install's sound scripts.</summary>
    public SoundScriptCatalog Scripts { get; }

    /// <summary>The map's brush models.</summary>
    public IReadOnlyList<Content.Bsp.BspModel> BrushModels { get; }

    /// <summary>The client's own sounds.</summary>
    public ClientFrameSounds Sounds { get; }

    /// <summary>The client's own tracers and impacts.</summary>
    public ClientShots Shots { get; }

    /// <summary>The client's own models: its shells, and the projectiles it flies itself.</summary>
    public ClientShells Shells { get; }

    /// <summary>The client's physics: its dead, and the props the map leaves to it.</summary>
    public ClientPhysics Physics { get; }

    /// <summary>What they are made of and lie on.</summary>
    public ClientPhysicsLevel PhysicsLevel { get; set; }

    /// <summary>The map's collide, which every environment of its shares.</summary>
    internal IvpMapWorld.Collide Collide { get; }

    /// <summary>The map's models as a trace poses them; null for a map with none.</summary>
    public HostBodies? Bodies { get; }

    /// <summary>What the installed game says a player looks like.</summary>
    public IPlayerAppearance Appearance => _appearance;

    /// <summary>The demo's rig, or null, said to <paramref name="output"/>, without the game or the map.</summary>
    /// <param name="file">The demo's bytes.</param>
    /// <param name="output">Where a missing install is said.</param>
    /// <returns>The rig, for one walk.</returns>
    public static OwnShotsRig? Open(byte[] file, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (ProbeInstall.Game(output) is { Archives.IsEmpty: false } game && ProbeInstall.Map(DemoHeader.Parse(file).MapName) is { } mapPath)
        {
            return new OwnShotsRig(file, game, File.ReadAllBytes(mapPath), mapPath);
        }

        output.WriteLine("The game or the map could not be found.");
        return null;
    }

    /// <summary>Plays the demo, a frame at a time.</summary>
    /// <param name="ticksPerFrame">How long each frame is; null for a tick.</param>
    /// <returns>The walk, as <see cref="HostTicks"/> plays it.</returns>
    public IEnumerable<(DemoHost Host, HostFrame Frame)> Frames(Func<int, float>? ticksPerFrame = null) => HostTicks.Frames(
        _file, ProbeInstall.LevelFacts(_file, _game), ProbeInstall.Interp(), Shots, sounds: Sounds,
        players: (_game, _appearance), thrown: Shells, prediction: _prediction, ticksPerFrame: ticksPerFrame, physics: Physics,
        view: DemoPreRead.Read(_file) is { } read ? new DemoPlayer(read, read.Interpolation(ProbeInstall.Interp())) : null,
        brushes: host => FlameTraces.ForCamera(_level, host));
}

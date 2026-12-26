using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Scene;

/// <summary>What `C_PhysPropClientside` reads of its model.</summary>
/// <param name="Mins">`GetModelBounds`' lower corner: the hull's, grown by the first solid's box (finding 107).</param>
/// <param name="Maxs">Its upper corner.</param>
/// <param name="KeyValues">`GetModelKeyValueText`; empty for none.</param>
/// <param name="Body">The first solid as a physics object; null for a model with none.</param>
/// <param name="Pieces">Its `break` blocks.</param>
public sealed record ClientPropModel(
    Vector3 Mins, Vector3 Maxs, ReadOnlyMemory<byte> KeyValues, RagdollBody? Body, IReadOnlyList<PhysicsBreakPiece> Pieces)
{
    /// <summary>`OBBSize()`.</summary>
    public Vector3 Size => Maxs - Mins;

    /// <summary>Where its `placementOrigin` attachment is in the model's space, which a piece is set down by; null for one with none.</summary>
    public Vector3? PlacementOrigin { get; init; }

    /// <summary>`numskinfamilies()`.</summary>
    public int SkinFamilies { get; init; } = 1;

    /// <summary>`GetMass()`.</summary>
    public float Mass => Body?.Elements[0].Mass ?? 0f;

    /// <summary>Reads one.</summary>
    /// <param name="path">The model.</param>
    /// <param name="open">Reads a game file, the map's own first; null for one absent.</param>
    /// <param name="log">Where a collide that will not read is reported.</param>
    /// <returns>It; null for a model that is not there.</returns>
    public static ClientPropModel? Read(string path, Func<string, byte[]?> open, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(log);

        if (open(path) is not { } model)
        {
            return null;
        }

        PhysicsModel? physics = null;
        string collide = Path.ChangeExtension(path, ".phy");

        try
        {
            physics = open(collide) is { Length: > 0 } file ? PhysicsModel.Read(file) : null;
        }
        catch (InvalidDataException failure)
        {
            log.LogWarning(failure, "reading the collision of {Path}", collide);
        }

        StudioBox box = StudioBounds.MovementHull(model);
        if (physics?.Surfaces is [{ } first, ..])
        {
            ((float X, float Y, float Z) min, (float X, float Y, float Z) max) = IvpDrag.CollideBox(first);
            box = box.Union(new StudioBox(min.X, min.Y, min.Z, max.X, max.Y, max.Z));
        }

        return new ClientPropModel(
            new Vector3(box.MinX, box.MinY, box.MinZ),
            new Vector3(box.MaxX, box.MaxY, box.MaxZ),
            StudioModel.KeyValueText(model),
            physics is null ? null : RagdollBody.BuildProp(physics),
            physics?.BreakPieces ?? [])
        {
            PlacementOrigin = PlacementOf(model),
            SkinFamilies = StudioSkins.Families(model),
        };
    }

    /// <summary>`Studio_FindAttachment( …, "placementOrigin" )` and `GetAttachmentLocalSpace`'s place (`props_shared.cpp:966-977`).</summary>
    private static Vector3? PlacementOf(byte[] model)
    {
        foreach (StudioAttachment attachment in StudioAttachment.Read(model))
        {
            if (string.Equals(attachment.Name, "placementOrigin", StringComparison.OrdinalIgnoreCase))
            {
                return new Vector3(attachment.Local[3], attachment.Local[7], attachment.Local[11]);
            }
        }

        return null;
    }
}

/// <summary>Why the client does not keep a map's `prop_physics_multiplayer`, in the order `Initialize` asks (`physpropclientside.cpp:233-306`).</summary>
public enum ClientPropRefusal
{
    /// <summary>It is kept.</summary>
    None,

    /// <summary>`InitializeAsClientEntity`: its model is not there.</summary>
    NoModel,

    /// <summary>`PhysModelParseSolid` or `VPhysicsInitNormal`: the model has no solid.</summary>
    NoSolid,

    /// <summary>`SF_PHYSPROP_FORCE_SERVER_SIDE`.</summary>
    ForcedServerSide,

    /// <summary>A mode that is not `PHYSICS_MULTIPLAYER_CLIENTSIDE`: the server's own, which the demo carries.</summary>
    ServersOwn,

    /// <summary>Not the engine's: no place in the world, a coordinate or an angle that is no number or past `MAX_COORD_FLOAT` (<see cref="MapClientProps"/>).</summary>
    Unplaceable,
}

/// <summary>A `prop_physics_multiplayer` of the map as the client reads it.</summary>
public sealed record ClientPropSpawn
{
    /// <summary>`GetModelName()`, as a path to open.</summary>
    public required string Model { get; init; }

    /// <summary>`GetModelName()` as the map writes it, which the server precached it under; null for <see cref="Model"/>.</summary>
    public string? ModelName { get; init; }

    /// <summary>
    /// `GetAutoMultiplayerPhysicsMode`'s answer hangs on `sv_pushaway_clientside_size`, which is the server's: nobody named a mode, and this is whose
    /// it is by the default. <see cref="MapClientProps.Stays"/> asks again once the demo has said.
    /// </summary>
    public bool SortedByItsBox { get; init; }

    /// <summary>`GetAbsOrigin()`.</summary>
    public Vector3 Origin { get; init; }

    /// <summary>`GetAbsAngles()`: pitch, yaw, roll.</summary>
    public Vector3 Angles { get; init; }

    /// <summary>`m_nSkin`.</summary>
    public int Skin { get; init; }

    /// <summary>`m_spawnflags`.</summary>
    public int SpawnFlags { get; init; }

    /// <summary>What its `prop_data` left it with.</summary>
    public PropSettings Settings { get; init; }

    /// <summary>
    /// `m_fadeMinDist`. A map that leaves the key out gives 0, no fade: nothing sets it before the keys, and an entity's memory starts at 0. −1, which
    /// Hammer writes, is the watcher's `r_propsmaxdist`.
    /// </summary>
    public float FadeMinDist { get; init; }

    /// <summary>`m_fadeMaxDist`.</summary>
    public float FadeMaxDist { get; init; }

    /// <summary>`m_flFadeScale`.</summary>
    public float FadeScale { get; init; }

    /// <summary>`m_clrRender`.</summary>
    public (byte R, byte G, byte B, byte A) Color { get; init; } = (255, 255, 255, 255);

    /// <summary>`EF_NOSHADOW`: the map's `disableshadows`.</summary>
    public bool CastsNoShadow { get; init; }

    /// <summary>`EF_NORECEIVESHADOW`: the map's `disablereceiveshadows`.</summary>
    public bool TakesNoShadow { get; init; }

    /// <summary>Why it is not kept.</summary>
    public ClientPropRefusal Refusal { get; init; }
}

/// <summary>
/// `C_PhysPropClientside::RecreateAll` (`physpropclientside.cpp:178-186`, `:603-705`): the props a map leaves to each client, which no server sends and
/// no demo carries (B1037).
/// </summary>
/// <remarks>
/// <code>
/// CHLClient::LevelInitPostEntity (cdll_client_int.cpp:1682-1687)   the physics environment, then RecreateAll
/// ParseAllEntities     every prop_physics_multiplayer, cl_phys_props_max or no ("always force"), and every func_proprrespawnzone
/// Initialize           the model; its bounds as the collision bounds; the physics object, asleep with SF_PHYSPROP_START_ASLEEP; its motion off with
///                      SF_PHYSPROP_MOTIONDISABLED; prop_data; a mode nobody gave, by box and mass; and then whether to stay
/// GetAutoMultiplayerPhysicsMode (props_shared.cpp:666-682)   the client's under sv_pushaway_clientside_size cubed
/// </code>
/// ponytail: a key met twice is read twice there, so its last stands, and <see cref="BspEntity"/> keeps its first; none is known to matter.
///
/// *Not read, for nothing in the client asks*: `physdamagescale`, which only `Break` hands on and no piece takes, and `inertiaScale`, which only the
/// server's prop applies (`server/props.cpp:2557`). *Nor `angle`*: the base answers it by calling `KeyValue` with the same key again
/// (`baseentity_shared.cpp:392-412`), which never ends, so no map TF2 can load has one on such a prop.
/// </remarks>
public static class MapClientProps
{
    /// <summary>`SF_PHYSPROP_START_ASLEEP`, `SF_PHYSPROP_MOTIONDISABLED`, `SF_PHYSPROP_FORCE_SERVER_SIDE` (`props_shared.h:19-33`).</summary>
    public const int StartAsleep = 0x1, MotionDisabled = 0x8, ForceServerSide = 0x2000;

    /// <summary>`PHYSICS_MULTIPLAYER_CLIENTSIDE`.</summary>
    public const int Clientside = 3;

    private const string PropClass = "prop_physics_multiplayer", ZoneClass = "func_proprrespawnzone";

    /// <summary>The props of a map, kept or not, in the order it lists them.</summary>
    /// <param name="entities">`GetMapEntitiesString()`, read.</param>
    /// <param name="model">A model by its path; null for one that is not there.</param>
    /// <param name="data">`scripts/propdata.txt`.</param>
    /// <param name="conVar">The client's own cvars; null for their defaults.</param>
    /// <returns>Them, one nobody named a mode for as the default of the server's cvar has it.</returns>
    public static ImmutableArray<ClientPropSpawn> Read(
        IReadOnlyList<BspEntity> entities, Func<string, ClientPropModel?> model, PropData data, Func<string, string?>? conVar = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(data);

        // "Must be set before loading a level."
        if ((int)Number("cl_phys_props_enable", conVar) == 0)
        {
            return [];
        }

        ImmutableArray<ClientPropSpawn>.Builder props = ImmutableArray.CreateBuilder<ClientPropSpawn>();

        foreach (BspEntity entity in entities)
        {
            // `!Q_strcmp`: by case.
            if (string.Equals(entity.ClassName, PropClass, StringComparison.Ordinal))
            {
                props.Add(Initialize(Keys(entity), model, data, conVar));
            }
        }

        return props.ToImmutable();
    }

    /// <summary>How many `func_proprrespawnzone` a map has, which would put its lost props back (`physpropclientside.cpp:846-1031`).</summary>
    /// <param name="entities">The map's entities.</param>
    /// <returns>The count.</returns>
    public static int Zones(IReadOnlyList<BspEntity> entities) =>
        entities.Count(static entity => string.Equals(entity.ClassName, ZoneClass, StringComparison.Ordinal));

    /// <summary>A cvar as the client has it, else as it is registered.</summary>
    internal static float Number(string name, Func<string, string?>? conVar) =>
        conVar?.Invoke(name) is { } set ? ConVarNumber.GetFloat(set) : EngineConVars.ByName(name).Number;

    /// <summary>`C_PhysPropClientside::KeyValue` and its base's (`physpropclientside.cpp:90-143`, `baseentity_shared.cpp:320-437`).</summary>
    private static ClientPropSpawn Keys(BspEntity entity)
    {
        ClientPropSpawn prop = new() { Model = string.Empty };

        foreach ((string key, string value) in entity.Values)
        {
            prop = key.ToUpperInvariant() switch
            {
                "HEALTH" => prop with { Settings = prop.Settings with { Health = CStdlib.Atoi(value) } },
                "SPAWNFLAGS" => prop with { SpawnFlags = CStdlib.Atoi(value) },
                "MODEL" => prop with { Model = value.Replace('\\', '/'), ModelName = value },
                "FADEMAXDIST" => prop with { FadeMaxDist = (float)CStdlib.Atof(value) },
                "FADEMINDIST" => prop with { FadeMinDist = (float)CStdlib.Atof(value) },
                "FADESCALE" => prop with { FadeScale = (float)CStdlib.Atof(value) },
                "SKIN" => prop with { Skin = CStdlib.Atoi(value) },
                "PHYSICSMODE" => prop with { Settings = prop.Settings with { PhysicsMode = CStdlib.Atoi(value) } },
                string other => BaseKey(prop, other, value),
            };
        }

        return prop;
    }

    /// <summary>The base's keys, which it alone meets with what follows a `#` cut off ("temp hack, until worldcraft is fixed").</summary>
    private static ClientPropSpawn BaseKey(ClientPropSpawn prop, string key, string value)
    {
        int again = key.IndexOf('#', StringComparison.Ordinal);
        return (again < 0 ? key : key[..again]) switch
        {
            "RENDERCOLOR" or "RENDERCOLOR32" => prop with { Color = Color(value, prop.Color.A) },
            "RENDERAMT" => prop with { Color = prop.Color with { A = unchecked((byte)CStdlib.Atoi(value)) } },
            "DISABLESHADOWS" => prop with { CastsNoShadow = prop.CastsNoShadow || CStdlib.Atoi(value) != 0 },
            "DISABLERECEIVESHADOWS" => prop with { TakesNoShadow = prop.TakesNoShadow || CStdlib.Atoi(value) != 0 },
            "ANGLES" => prop with { Angles = Vector(value) },
            "ORIGIN" => prop with { Origin = Vector(value) },
            _ => prop,
        };
    }

    /// <summary>
    /// Whether a prop has a place: each coordinate and angle a number within `MAX_COORD_FLOAT` (`worldsize.h:24`), which no world reaches past. *Not
    /// the engine's:* it would make the prop and hand vphysics what `atof` read, `nan` and `inf` among it; here one such would be in the one
    /// environment every corpse falls in.
    /// </summary>
    private static bool HasAPlace(ClientPropSpawn prop) => Within(prop.Origin) && Within(prop.Angles);

    private static bool Within(Vector3 at) => MathF.Abs(at.X) <= Farthest && MathF.Abs(at.Y) <= Farthest && MathF.Abs(at.Z) <= Farthest;

    private const float Farthest = 16384f;

    /// <summary>Whether one that was not refused outright stays, on the demo's own server.</summary>
    /// <param name="prop">It.</param>
    /// <param name="model">Its model.</param>
    /// <param name="server">The server's cvars, which had all come before the client made these.</param>
    /// <returns>True for one of the client's.</returns>
    internal static bool Stays(ClientPropSpawn prop, ClientPropModel model, ServerConVars server) =>
        prop.SortedByItsBox
            ? AutoMode(model.Size, model.Mass, server.Number(SmallestCVar)) == Clientside
            : prop.Refusal == ClientPropRefusal.None;

    private const string SmallestCVar = "sv_pushaway_clientside_size";

    /// <summary>`C_PhysPropClientside::Initialize` (`physpropclientside.cpp:233-332`), up to whether it stays.</summary>
    private static ClientPropSpawn Initialize(
        ClientPropSpawn prop, Func<string, ClientPropModel?> model, PropData data, Func<string, string?>? conVar)
    {
        if (model(prop.Model) is not { } loaded)
        {
            return prop with { Refusal = ClientPropRefusal.NoModel };
        }

        if (loaded.Body is null)
        {
            return prop with { Refusal = ClientPropRefusal.NoSolid };
        }

        if (!HasAPlace(prop))
        {
            return prop with { Refusal = ClientPropRefusal.Unplaceable };
        }

        // `Spawn`: "loads breakable & prop data".
        PropSettings settings = prop.Settings;
        _ = data.Parse(loaded.KeyValues.Span, ref settings, loaded.Size);

        bool forced = (prop.SpawnFlags & ForceServerSide) != 0, sorted = settings.PhysicsMode == 0;
        if (sorted)
        {
            settings = settings with { PhysicsMode = AutoMode(loaded.Size, loaded.Mass, EngineConVars.ByName(SmallestCVar).Number) };
        }

        ClientPropRefusal stays = settings.PhysicsMode == Clientside ? ClientPropRefusal.None : ClientPropRefusal.ServersOwn;
        prop = prop with { Settings = settings, SortedByItsBox = sorted && !forced, Refusal = forced ? ClientPropRefusal.ForcedServerSide : stays };

        // "start fading out at 75% of r_propsmaxdist".
        float farthest = Number("r_propsmaxdist", conVar);
        return prop.FadeMinDist < 0f ? prop with { FadeMaxDist = farthest, FadeMinDist = farthest * 0.75f } : prop;
    }

    /// <summary>`GetAutoMultiplayerPhysicsMode` (`props_shared.cpp:666-682`).</summary>
    /// <param name="size">`OBBSize()`.</param>
    /// <param name="mass">`GetMass()`.</param>
    /// <param name="smallest">`sv_pushaway_clientside_size`.</param>
    /// <returns>`PHYSICS_MULTIPLAYER_…`.</returns>
    internal static int AutoMode(Vector3 size, float mass, float smallest)
    {
        const int Solid = 1, NonSolid = 2;
        float volume = size.X * size.Y * size.Z;
        if (volume < smallest * smallest * smallest)
        {
            return Clientside;
        }

        return mass < 8f ? NonSolid : Solid;
    }

    /// <summary>`UTIL_StringToFloatArray` (`util_shared.cpp:919-949`): three numbers apart by white space, those missing 0.</summary>
    internal static Vector3 Vector(string text)
    {
        Vector3 vector = default;
        ReadOnlySpan<char> left = text;

        for (int axis = 0; axis < 3; axis++)
        {
            left = left.TrimStart();
            vector[axis] = (float)CStdlib.Atof(left);
            int space = left.IndexOfAnyInRange('\0', ' ');
            if (space < 0)
            {
                break;
            }

            left = left[(space + 1)..];
        }

        return vector;
    }

    private static (byte R, byte G, byte B, byte A) Color(string text, byte alpha)
    {
        Vector3 color = Vector(text);
        return (unchecked((byte)(int)color.X), unchecked((byte)(int)color.Y), unchecked((byte)(int)color.Z), alpha);
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What `DT_BaseObject` sends that a building's smoke is chosen by (B1043).</summary>
/// <param name="Health">`m_iHealth`.</param>
/// <param name="MaxHealth">`m_iMaxHealth`.</param>
/// <param name="UpgradeLevel">`m_iUpgradeLevel`.</param>
/// <param name="Building">`m_bBuilding`.</param>
/// <param name="CarryDeploy">`m_bCarryDeploy`: set down again and not yet what it was.</param>
public readonly record struct BuildingSent(int Health, int MaxHealth, int UpgradeLevel, bool Building, bool CarryDeploy)
{
    /// <summary>`m_bPlacing` of one that stands on the ground, and not on another thing (`OF_MUST_BE_BUILT_ON_ATTACHMENT`, 2): a blueprint (B1370).</summary>
    public bool Placing { get; init; }

    /// <summary>`m_vecBuildMins` and `m_vecBuildMaxs`.</summary>
    public (Vector3 Mins, Vector3 Maxs) Box { get; init; }

    /// <summary>`m_iDesiredBuildRotations`.</summary>
    public int Turns { get; init; }

    /// <summary>`m_bServerOverridePlacement`: false where the server knows of something the client does not.</summary>
    public bool Allowed { get; init; }

    /// <summary>`m_bMiniBuilding`.</summary>
    public bool Mini { get; init; }
}

/// <summary>`C_BaseObject`'s smoke and fire (`c_baseobject.cpp:153-247`, `:624-655`, B1043): one effect, by how much of its health is left.</summary>
/// <remarks>Each body is quoted by its lines in `ClientBuildingConformanceTests`. *Not here:* `cl_obj_test_building_damage`, a cheat's.</remarks>
public sealed class ClientBuilding
{
    /// <summary>`PATTACH_ABSORIGIN` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOrigin = 0, PointFollow = 4;

    private const string DispenserDamage = "dispenserdamage_", TeleporterDamage = "tpdamage_", SentryDamage = "sentrydamage_";

    private static readonly string[] Levels = ["1", "2", "3", "4"];

    /// <summary>Every system a building names, which a map loads whether or not the demo's table lists it.</summary>
    public static IReadOnlyList<string> Systems { get; } =
        [.. ((string[])[DispenserDamage, TeleporterDamage, SentryDamage]).SelectMany(static kind => Levels.Select(level => kind + level))];

    /// <summary>What its last packet sent.</summary>
    public BuildingSent Sent { get; set; }

    /// <summary>`m_iOldHealth`: what the packet before did.</summary>
    private int _oldHealth;

    /// <summary>`m_damageLevel`, 0 for `BUILDING_DAMAGE_LEVEL_NONE` to 4.</summary>
    private int _level;

    /// <summary>`m_bOldCarryDeploy`, which only `OnDataChanged` moves.</summary>
    private bool _oldCarryDeploy;

    /// <summary>`m_hDamageEffects`, by its place in the feed.</summary>
    private int? _effect;

    /// <summary>`PreDataUpdate`.</summary>
    internal void PreDataUpdate() => _oldHealth = Sent.Health;

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="building">The building.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity building)
    {
        if (!Sent.Building && Sent.Health != _oldHealth && DamageLevel() != _level)
        {
            _level = DamageLevel();
            UpdateDamageEffects(list, building, _level);
        }

        if (Sent.CarryDeploy != _oldCarryDeploy)
        {
            _oldCarryDeploy = Sent.CarryDeploy;

            // The level is not kept, so the next change of health asks again.
            if (!Sent.CarryDeploy)
            {
                UpdateDamageEffects(list, building, DamageLevel());
            }
        }
    }

    /// <summary>`m_flCurrentBuildRotation`.</summary>
    private float _turn;

    /// <summary>
    /// `C_BaseObject::Simulate` of a blueprint (`c_baseobject.cpp:390-418`, B1370): where its builder points it, turned as he is, the sequence of one
    /// that may stand there or not whatever the server sends, and no history, so it does not slide to where the server then puts it.
    /// </summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="building">The building.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <remarks>
    /// *Interpolated*: the recorder's own box is not among what stops it, nor is he ever near enough. *Not here*: a carried building
    /// whose server was faster (:421-437), whose sequence the next packet brings.
    /// </remarks>
    internal void Simulate(ClientEntityList list, ClientEntity building, float frameTime)
    {
        if (!Sent.Placing || building.Builder is not { } builder || list.Get(builder) is not { IsPlayer: true, Collision: { } his } player ||
            list.BlueprintWorld?.Invoke(list, player) is not { } trace)
        {
            return;
        }

        Vector3 low = Vector(his.Mins), high = Vector(his.Maxs), feet = player.AbsPlace;
        float yaw = list.EyeAnglesOf(player).Yaw;

        _turn = Blueprint.Turn(_turn, Sent.Turns, frameTime);

        (Vector3 origin, bool stands) = Blueprint.Place(feet + ((low + high) * 0.5f), (high - low) * 0.5f, yaw, Sent.Box.Mins, Sent.Box.Maxs, trace);
        SceneCollision own = building.Collision ?? default;
        bool valid = stands && Sent.Allowed && !NearAnother(list, building, origin) && Blueprint.Fits(
            origin, feet + new Vector3(0f, 0f, player.ShownEyeHeight ?? 0f), Vector(own.Mins), Vector(own.Maxs), Sent.Box.Maxs.Z, trace);

        (building.Origin[0], building.Origin[1], building.Origin[2]) = (origin.X, origin.Y, origin.Z);
        (building.Angles[0], building.Angles[1], building.Angles[2]) = (0f, yaw + _turn, 0f);
        building.WatcherOf(building.Origin)?.ClearHistory();
        building.WatcherOf(building.Angles)?.ClearHistory();

        // `OnPlacementStateChanged` (:375, `c_obj_sentrygun.cpp:678`): the ring of its reach under a sentry that may stand there.
        if (building.Model?.SelectWeightedSequence?.Invoke(valid ? "ACT_OBJ_PLACING" : "ACT_OBJ_IDLE", building.Sequence, 0UL) is { } sequence and >= 0)
        {
            building.Sequence = sequence;
        }

        if (building.ClassName == SceneBuilding.SentrygunClass)
        {
            building.EditBody("sentry1_range", valid && !Sent.Mini ? 1 : 0);
            building.EditBody("sentry1_range_mini", valid && Sent.Mini ? 1 : 0);
        }
    }

    /// <summary>`UTIL_EntitiesInBox` (`baseobject_shared.cpp:705-735`): no other building, but for a blueprint, within 24 units, or 32 under it.</summary>
    private static bool NearAnother(ClientEntityList list, ClientEntity building, Vector3 origin)
    {
        foreach (ClientEntity other in list.All)
        {
            if (other.IsDormant || other.Index == building.Index || other.Building is not { Sent.Placing: false } || other.Collision is not { } solid)
            {
                continue;
            }

            Vector3 low = other.AbsPlace + Vector(solid.Mins) - origin, high = other.AbsPlace + Vector(solid.Maxs) - origin;

            if (low.X <= 24f && high.X >= -24f && low.Y <= 24f && high.Y >= -24f && low.Z <= 24f && high.Z >= -32f)
            {
                return true;
            }
        }

        return false;
    }

    private static Vector3 Vector((float X, float Y, float Z) value) => new(value.X, value.Y, value.Z);

    /// <summary>`C_ObjectSentrygun::OnNewModel` after its base's, which has stopped what there was; no other building has one.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="building">The building.</param>
    internal void NewModel(ClientEntityList list, ClientEntity building)
    {
        if (building.ClassName == SceneBuilding.SentrygunClass)
        {
            UpdateDamageEffects(list, building, _level);
        }
    }

    /// <summary>`CalculateDamageLevel`: against doubles, as its literals are; none for one whose most is 0.</summary>
    private int DamageLevel()
    {
        float left = (float)Sent.Health / Sent.MaxHealth;

        if (left < 0.25)
        {
            return 4;
        }

        if (left < 0.45)
        {
            return 3;
        }

        if (left < 0.65)
        {
            return 2;
        }

        return left < 0.85 ? 1 : 0;
    }

    private void UpdateDamageEffects(ClientEntityList list, ClientEntity building, int level)
    {
        if (_effect is { } running)
        {
            list.Particles.StopCreated(building.Index, running, list.FrameTick);
            _effect = null;
        }

        if (level == 0)
        {
            return;
        }

        string named = Levels[level - 1];

        switch (building.ClassName)
        {
            case SceneBuilding.DispenserClass:
                _effect = list.CreateOn(building, DispenserDamage + named, AbsOrigin, null);
                break;

            case SceneBuilding.TeleporterClass:
                _effect = list.CreateOn(building, TeleporterDamage + named, AbsOrigin, null);
                break;

            default:
                string? point = Sent.UpgradeLevel switch { 1 or 2 => "build_point_0", 3 => "sentrydamage", _ => null };

                // By name, `Create` makes none where the model has no such attachment (`particle_property.cpp:102-107`).
                if (point is not null && building.Model?.LookupAttachment?.Invoke(point) is > 0 and int found)
                {
                    _effect = list.CreateOn(building, SentryDamage + named, PointFollow, found);
                }

                break;
        }
    }
}

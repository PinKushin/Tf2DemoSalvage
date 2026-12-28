using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What `DT_BaseObject` sends that a building's smoke is chosen by (B1043).</summary>
/// <param name="Health">`m_iHealth`.</param>
/// <param name="MaxHealth">`m_iMaxHealth`.</param>
/// <param name="UpgradeLevel">`m_iUpgradeLevel`.</param>
/// <param name="Building">`m_bBuilding`.</param>
/// <param name="CarryDeploy">`m_bCarryDeploy`: set down again and not yet what it was.</param>
public readonly record struct BuildingSent(int Health, int MaxHealth, int UpgradeLevel, bool Building, bool CarryDeploy);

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

using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `TranslateViewmodelHandActivity` and `s_viewmodelacttable` (`econ_entity.cpp:333-345`, `tf_weaponbase.cpp:4292-4542`),
/// row by row where a row is not the rule, and every row against the shared activity list (B862).
/// </summary>
public sealed class ViewModelActivitiesConformanceTests
{
    private const int Primary = 0, Secondary = 1, Melee = 2, Pda = 5, Item1 = 6, MeleeAllClass = 10, Secondary2 = 11, Primary2 = 12;

    /// <remarks>Each pair is a row of `s_viewmodelacttable`, quoted, or a base the role has no row for.</remarks>
    [TestCase("ACT_VM_RELOAD", Primary, "ACT_PRIMARY_VM_RELOAD")]
    [TestCase("ACT_RELOAD_START", Secondary, "ACT_SECONDARY_RELOAD_START")]
    [TestCase("ACT_MP_ATTACK_SWIM_POSTFIRE", Item1, "ACT_ITEM1_ATTACK_SWIM_POSTFIRE")]
    [TestCase("ACT_RELOAD_START", Primary2, "ACT_PRIMARY_RELOAD_START_3")]
    [TestCase("ACT_VM_DRAW", Primary2, "ACT_PRIMARY_VM_DRAW")]
    [TestCase("ACT_VM_HITCENTER", MeleeAllClass, "ACT_MELEE_ALLCLASS_VM_HITCENTER")]
    [TestCase("ACT_VM_IDLE_SPECIAL", Melee, "ACT_VM_IDLE_SPECIAL")]
    [TestCase("ACT_RELOAD_START", Melee, "ACT_RELOAD_START")]
    [TestCase("ACT_VM_SECONDARYATTACK", Secondary2, "ACT_VM_SECONDARYATTACK")]
    [TestCase("ACT_MP_ATTACK_STAND_PREFIRE", Pda, "ACT_MP_ATTACK_STAND_PREFIRE")]
    [TestCase("ACT_VM_RELOAD", 3, "ACT_VM_RELOAD")]
    public void ForRole_ATableRow_IsTheEnginesWeaponActivity(string activity, int role, string expected) =>
        ViewModelActivities.ForRole(activity, role).ShouldBe(expected);

    /// <remarks>
    /// The rule cannot invent a name the game lacks: every weapon activity in the table is an `Activity` enum member
    /// (`ai_activity.h`), so each mapped name must be in the shared list. A role or base misspelled reddens this.
    /// </remarks>
    [Test]
    public void ForRole_EveryRoleAndBase_NamesASharedActivity()
    {
        string[] bases =
        [
            "ACT_VM_DRAW", "ACT_VM_HOLSTER", "ACT_VM_IDLE", "ACT_VM_PULLBACK", "ACT_VM_PRIMARYATTACK", "ACT_VM_SECONDARYATTACK",
            "ACT_VM_RELOAD", "ACT_RELOAD_START", "ACT_RELOAD_FINISH", "ACT_VM_DRYFIRE", "ACT_VM_IDLE_TO_LOWERED",
            "ACT_VM_IDLE_LOWERED", "ACT_VM_LOWERED_TO_IDLE", "ACT_VM_HITCENTER", "ACT_VM_SWINGHARD",
            "ACT_MP_ATTACK_STAND_PREFIRE", "ACT_MP_ATTACK_SWIM_POSTFIRE",
        ];

        List<string> missing = [];
        foreach (int role in new[] { 0, 1, 2, 5, 6, 7, 10, 11, 12, 13, 14 })
        {
            foreach (string activity in bases)
            {
                string mapped = ViewModelActivities.ForRole(activity, role);
                if (!SharedActivities.IsShared(mapped))
                {
                    missing.Add($"{role}:{mapped}");
                }
            }
        }

        missing.ShouldBeEmpty();
    }

    /// <remarks>Not attached to the hands, the activity is unchanged (`econ_entity.cpp:336-344`).</remarks>
    [Test]
    public void Translate_AWeaponNotAttachedToTheHands_KeepsTheActivity() =>
        ViewModelActivities.Translate("ACT_VM_RELOAD", attachesToHands: false, _ => "ACT_X", Primary, -1).ShouldBe("ACT_VM_RELOAD");

    /// <remarks>The item's `animation_replacement` comes first, and only when it changes the activity (`:4518-4520`).</remarks>
    [Test]
    public void Translate_AnItemOverride_WinsOverTheTable()
    {
        ViewModelActivities.Translate("ACT_VM_RELOAD", true, _ => "ACT_ITEM2_VM_RELOAD", Primary, -1).ShouldBe("ACT_ITEM2_VM_RELOAD");
        ViewModelActivities.Translate("ACT_VM_RELOAD", true, activity => activity, Primary, -1).ShouldBe("ACT_PRIMARY_VM_RELOAD");
    }

    /// <remarks>An item's `anim_slot` of 0 or more replaces the script's role (`:4525-4532`); -1 and -2 leave it.</remarks>
    [Test]
    public void Translate_AnAnimSlot_ReplacesTheRole()
    {
        ViewModelActivities.Translate("ACT_VM_RELOAD", true, null, Primary, Secondary).ShouldBe("ACT_SECONDARY_VM_RELOAD");
        ViewModelActivities.Translate("ACT_VM_RELOAD", true, null, Primary, -2).ShouldBe("ACT_PRIMARY_VM_RELOAD");
    }
}

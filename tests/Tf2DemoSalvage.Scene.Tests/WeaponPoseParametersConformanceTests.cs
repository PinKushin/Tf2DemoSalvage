using System.Text;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// B876 session 5k: the active weapon's `GetPlayerPoseParamList`, which `CTFPlayerAnimState::Update` sets on the player
/// every update (`tf_playeranimstate.cpp:392-417`).
/// </summary>
public sealed class WeaponPoseParametersConformanceTests
{
    private const string Schema = """
        "items_game"
        {
            "items"
            {
                "1"
                {
                    "item_slot" "primary"
                    "used_by_classes" { "scout" "1" }
                    "visuals_blu" { "player_poseparam" { "r_hand_grip" "13.5" } }
                }
            }
        }
        """;

    private static readonly GameAppearance Appearance = new(null, null, ItemSchema.Read(Encoding.UTF8.GetBytes(Schema)));

    /// <remarks>`CTFWeaponBase::GetPlayerPoseParamList` (`tf_weaponbase.cpp:748-759`): the item's block for the owner's team.</remarks>
    [Test]
    public void WeaponPoseParameters_AnItemsWeapon_IsItsPlayerPoseparamForTheTeam()
    {
        PlayerProps.WeaponPoseParameters(Holder("CTFScatterGun", 1, team: 3), Appearance)
            .ShouldBe([("r_hand_grip", 13.5f)]);
    }

    /// <remarks>
    /// `CTFGrapplingHook::GetPlayerPoseParamList` (`tf_weapon_grapplinghook.cpp:171-198`): its own table by the owner's
    /// class, never the item's.
    /// </remarks>
    [TestCase(1, "R_hand_grip", 14f, TestName = "WeaponPoseParameters_AGrapplingHookInAScoutsHands_IsTheNormalTable")]
    [TestCase(9, "r_handposes_engineer", 1f, TestName = "WeaponPoseParameters_AGrapplingHookInAnEngineersHands_IsTheEngineersTable")]
    public void WeaponPoseParameters_AGrapplingHook_IsItsOwnTable(int playerClass, string first, float value)
    {
        System.Collections.Generic.IReadOnlyList<(string Name, float Value)> list =
            PlayerProps.WeaponPoseParameters(Holder("CTFGrapplingHook", 1, team: 3, playerClass), Appearance);

        list[0].ShouldBe((first, value));
    }

    /// <remarks>No active weapon: `m_PlayerPoseParams.RemoveAll()` and nothing set (`tf_playeranimstate.cpp:398-399`).</remarks>
    [Test]
    public void WeaponPoseParameters_NoActiveWeapon_IsEmpty()
    {
        PlayerProps.WeaponPoseParameters(Holder("CTFScatterGun", 1, team: 3) with { ActiveWeapon = null }, Appearance)
            .ShouldBeEmpty();
    }

    private static ScenePlayer Holder(string weaponClass, int item, int team, int playerClass = 1) =>
        new(EntityIndex: 3, X: 0f, Y: 0f, Z: 0f, Team: team, Health: 125, PlayerClass: playerClass)
        {
            ActiveWeapon = 40,
            WeaponClass = weaponClass,
            WeaponItem = item,
        };
}

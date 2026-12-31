using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CTFWeaponPDA::OnDataChanged` (tf_weapon_pda.cpp:157-196): the menus an Engineer's and a Spy's tools open, B1309.</summary>
public sealed partial class WeaponPacketsConformanceTests
{
    /// <summary>It opens as the local player's tool goes from carried to active and closes as it leaves his hand; one there from the start opens none.</summary>
    [TestCase("CTFWeaponPDA_Engineer_Build", BuilderMenus.Build)]
    [TestCase("CTFWeaponPDA_Engineer_Destroy", BuilderMenus.Destroy)]
    [TestCase("CTFWeaponPDA_Spy", BuilderMenus.Disguise)]
    [TestCase("CTFWrench", BuilderMenus.None)]
    public void DataChanged_HisToolTakenOut_OpensItsMenu(string className, BuilderMenus menu)
    {
        Held held = new(className);
        held.List.LocalPlayer = Player;
        held.List.BuilderMenus.ShouldBe(BuilderMenus.None);

        State(1);
        held.List.BuilderMenus.ShouldBe(BuilderMenus.None);
        State(2);
        held.List.BuilderMenus.ShouldBe(menu);
        held.Tell();
        held.List.BuilderMenus.ShouldBe(menu);
        State(1);
        held.List.BuilderMenus.ShouldBe(BuilderMenus.None);

        // Dropped and taken up at once into his hand is no way to open it (:171).
        State(0);
        State(2);
        held.List.BuilderMenus.ShouldBe(BuilderMenus.None);

        void State(int state) => held.Update(("DT_BaseCombatWeapon", "m_iState", state));
    }

    /// <summary>Another's opens none, but closes it as it is deleted (:186).</summary>
    [Test]
    public void Removed_AnothersTool_ClosesTheMenuToo()
    {
        Held held = new("CTFWeaponPDA_Engineer_Build");
        held.List.LocalPlayer = Player + 1;
        held.Update(("DT_BaseCombatWeapon", "m_iState", 1));
        held.Update(("DT_BaseCombatWeapon", "m_iState", 2));
        held.List.BuilderMenus.ShouldBe(BuilderMenus.None);

        held.List.BuilderMenus = BuilderMenus.Build | BuilderMenus.Destroy;
        held.List.Remove(Weapon);
        held.List.BuilderMenus.ShouldBe(BuilderMenus.Destroy);
    }
}

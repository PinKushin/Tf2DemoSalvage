namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What TF does to a viewmodel's position between the eye and the draw: the min-mode offset and the bob (B525).
/// </summary>
/// <remarks>
/// *Read from published source.* `CTFViewModel::CalcViewModelView` (`tf_viewmodel.cpp:130-227`) starts at the eye,
/// adds the weapon's `min_viewmodel_offset` along the eye's forward, right and up when `tf_use_min_viewmodels` is on
/// (`:196-221`), and calls the base (`baseviewmodel_shared.cpp:385-412`), which lets the weapon add its bob
/// (`CTFWeaponBase::AddViewmodelBob`, `tf_weaponbase.cpp:4845`), and the off hand's viewmodel its own after it
/// (`tf_viewmodel.cpp:72-83`). The state is the host's (`ViewModelBobConformanceTests`); `AddViewModelBobHelper` (`:4801-4822`):
///
/// <code>
/// // forward and right from the angles as they come in
/// origin += forward · vertical · 0.4;  origin.z += vertical · 0.1
/// roll += vertical · 0.5;  pitch −= vertical · 0.4;  yaw −= lateral · 0.3
/// origin += right · lateral · 0.2
/// </code>
/// </remarks>
public sealed class ViewmodelViewConformanceTests
{
    /// <summary>A viewmodel whose bob is 0.48 up and 1.6 aside.</summary>
    private static Core.Scene.SceneViewmodel Bobbing(int slot, bool armed) =>
        new("models/v.mdl", 0, 1f, null, slot, WeaponClassName: armed ? "CTFWeaponInvis" : null)
        {
            Bob = new Core.Scene.ViewModelBob(10f, 10f, 320f, 0.48f, 1.6f),
        };

    /// <remarks>Looking along +X: forward is +X and right is −Y, and both are taken before the angles move.</remarks>
    [Test]
    public void Bobbed_AnEyeLookingAlongX_MovesAndTurnsAsTheHelperDoes()
    {
        ViewmodelPlacement placed = new ViewmodelPlacement(100f, 200f, 300f, 0f, 0f, 0f)
            .Bobbed(Bobbing(Core.Scene.SceneViewmodel.MainHand, armed: true));

        placed.X.ShouldBe(100f + (0.48f * 0.4f), 0.001f);
        placed.Y.ShouldBe(200f - (1.6f * 0.2f), 0.001f);
        placed.Z.ShouldBe(300f + (0.48f * 0.1f), 0.001f);
        placed.Roll.ShouldBe(0.48f * 0.5f, 0.001f);
        placed.Pitch.ShouldBe(-0.48f * 0.4f, 0.001f);
        placed.Yaw.ShouldBe(-1.6f * 0.3f, 0.001f);
    }

    /// <remarks>The weapon adds the bob where there is one, and the off hand's viewmodel adds it whatever it holds: a spy's watch bobs twice.</remarks>
    [TestCase(0, true, 1)]
    [TestCase(0, false, 0)]
    [TestCase(1, true, 2)]
    [TestCase(1, false, 1)]
    public void Bobbed_ByHandAndWeapon_TakesTheBobThatManyTimes(int slot, bool armed, int times) =>
        new ViewmodelPlacement(100f, 200f, 300f, 0f, 0f, 0f).Bobbed(Bobbing(slot, armed)).Roll.ShouldBe(0.24f * times, 0.0001f);

    /// <summary>`ViewmodelScene.Build` gives each hand its own bob, then the shake.</summary>
    [Test]
    public void Build_TwoHandsWithTheirOwnBobs_PlacesEachByItsOwn()
    {
        Hands hands = new(Bobbing(0, armed: true), Bobbing(1, armed: true) with { Bob = new Core.Scene.ViewModelBob(0f, 0f, 0f, 2f, 0f) });

        ViewmodelSceneResult built = new ViewmodelScene().Build(
            hands, 1, new ViewmodelPlacement(0f, 0f, 0f, 0f, 0f, 0f), hands: null, heldWeapon: null, shake: (default, 10f));

        built.Props.Count.ShouldBe(2);
        built.Props[0].Pose.Roll.ShouldBe(0.24f + 1f, 0.0001f);
        built.Props[1].Pose.Roll.ShouldBe((2f * 0.5f * 2f) + 1f, 0.0001f);
    }

    private sealed class Hands(Core.Scene.SceneViewmodel main, Core.Scene.SceneViewmodel off) : IViewmodelSource
    {
        public Core.Scene.SceneViewmodel? MainHandAt(int player) => main;

        public Core.Scene.SceneViewmodel? OffHandAt(int player) => off;
    }

    /// <remarks>`vieweffects->ApplyShake( vmorigin, vmangles, 0.1 )` (`baseviewmodel_shared.cpp:413-414`, B1106): a tenth of the shake, its angle on the roll.</remarks>
    [Test]
    public void Shaken_ByAShake_MovesByATenthOfIt()
    {
        ViewmodelPlacement placed = new ViewmodelPlacement(100f, 200f, 300f, 1f, 2f, 3f).Shaken((new System.Numerics.Vector3(10f, -20f, 5f), 4f));

        placed.ShouldBe(new ViewmodelPlacement(101f, 198f, 300.5f, 1f, 2f, 3.4f));
    }

    /// <remarks>
    /// `UTIL_StringToVector` over the item's `min_viewmodel_offset` — the stock rocket launcher's is `"10 -3 -10"` —
    /// laid along the eye's forward, right and up. Looking along +X that is 10 forward, 3 to the LEFT (right is −Y)
    /// and 10 down.
    /// </remarks>
    [Test]
    public void Offset_WithMinViewmodelsOn_MovesTheEyeAlongItsOwnAxes()
    {
        ViewmodelPlacement placed = MinViewmodel.Offset(new ViewmodelPlacement(0f, 0f, 64f, 0f, 0f, 0f), on: true, "10 -3 -10");

        placed.ShouldBe(new ViewmodelPlacement(10f, 3f, 54f, 0f, 0f, 0f));
    }

    [Test]
    public void OffsetAttribute_AnOwnedWeapon_HasNone()
    {
        // `CALL_ATTRIB_HOOK_STRING` walks the item's attributes; with an ID and a networked list there are no strings
        // (econ_item_view.cpp:633, B760). The control, the same weapon with no ID, reads the definition's.
        Content.Assets.ItemSchema items = Content.Assets.ItemSchema.Read(System.Text.Encoding.UTF8.GetBytes("""
            "items_game" { "items" { "18" { "name" "Launcher" "item_slot" "primary"
              "static_attrs" { "min_viewmodel_offset" "10 -3 -10" } } } }
            """));

        Core.Scene.ScenePlayer Holding(bool owned) =>
            new(1, 0f, 0f, 0f, 2, 200, 3)
            {
                ActiveWeapon = 30,
                WeaponItem = 18,
                Items =
                [
                    new Core.Scene.SceneItem(
                        30, "CTFRocketLauncher", 18,
                        new Core.Scene.EconAttributeWire([], owned ? [new Core.Scene.EconAttributeValue(2, 0)] : [], HasValidItemId: owned),
                        IsWeapon: true),
                ],
            };

        (MinViewmodel.OffsetAttribute(Holding(owned: true), items), MinViewmodel.OffsetAttribute(Holding(owned: false), items))
            .ShouldBe(((string?)null, "10 -3 -10"));

        // A weapon whose item entity did not arrive: its `WeaponItem` read through the definition (interpolated).
        MinViewmodel.OffsetAttribute(new Core.Scene.ScenePlayer(1, 0f, 0f, 0f, 2, 200, 3) { ActiveWeapon = 30, WeaponItem = 18 }, items)
            .ShouldBe("10 -3 -10");
    }

    [TestCase(false, false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    public void IteratesDefinition_ByItemIdAndDemoList_IsTheDefinitionUnlessBoth(bool validId, bool listed, bool expected)
    {
        // `GetItemID() != INVALID_ITEM_ID && bHasNetworkedAttribsForDemos` (econ_item_view.cpp:633), else the definition (:641).
        Core.Scene.EconAttributeWire wire = new([], listed ? [new Core.Scene.EconAttributeValue(2, 0)] : [], validId);

        wire.IteratesDefinition.ShouldBe(expected);
    }

    [TestCase(false, "10 -3 -10")]
    [TestCase(true, null)]
    [TestCase(true, "")]
    public void Offset_SwitchedOffOrWithNoAttribute_LeavesTheEye(bool on, string? attribute)
    {
        ViewmodelPlacement eye = new(1f, 2f, 3f, 10f, 20f, 0f);

        MinViewmodel.Offset(eye, on, attribute).ShouldBe(eye);
    }

    /// <remarks>Turned to face +Y, the same offset goes 10 along +Y and 3 along −X.</remarks>
    [Test]
    public void Offset_WithTheEyeTurned_FollowsTheEye()
    {
        ViewmodelPlacement placed = MinViewmodel.Offset(new ViewmodelPlacement(0f, 0f, 0f, 0f, 90f, 0f), on: true, "10 -3 0");

        placed.X.ShouldBe(-3f, 0.001f);
        placed.Y.ShouldBe(10f, 0.001f);
        placed.Z.ShouldBe(0f, 0.001f);
    }
}

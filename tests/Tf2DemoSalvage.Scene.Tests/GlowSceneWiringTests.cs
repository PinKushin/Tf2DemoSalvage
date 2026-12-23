using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>That <c>MomentScene</c> supplies the <c>ModelGlowColor</c> bind and that it reaches the instance (B903).</summary>
/// <remarks>
/// The last hop, the same shape as `BurnSceneWiringTests`: `ModelGlowColorConformanceTests` proves the values against the
/// engine; this proves production binds a crit-boosted owner's weapon, and only a weapon — `IHasOwner` — since a player
/// or a wearable is never bound and keeps white.
/// </remarks>
public sealed class GlowSceneWiringTests
{
    private const int Owner = 3;

    [TestCase(11, 2, true)]
    [TestCase(11, null, false)]
    [TestCase(12, 2, false)]
    public void Build_APropOwnedByACritBoostedPlayer_ReachesTheInstanceTintedOnlyWhenAWeapon(
        int condition, int? weaponState, bool tinted)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        SceneProp gun = Gun() with { WeaponState = weaponState };

        scene.Build([Player(condition)], [], default);

        List<ModelInstance> instances = [];

        models.Add([gun], _ => Frames());
        models.Instances([gun], instances);

        instances.ShouldHaveSingleItem().Glow.ShouldBe(tinted ? GlowTint.CritBlue : null);
    }

    /// <remarks>
    /// A view model, or the weapon's attachment model in its hands, is `IHasOwner` too, and its owner is `pVM->GetOwner()`:
    /// whom the camera follows. Its props carry no `WeaponState` and no owner of their own.
    /// </remarks>
    [Test]
    public void Build_AFirstPersonPropOfACritBoostedFollowedPlayer_ReachesTheInstanceTinted()
    {
        SceneProp viewmodel = Gun() with { OwnedBy = null, FirstPerson = true };

        Glow(viewmodel, Player(11), Info(followed: Owner)).ShouldBe(GlowTint.CritBlue);
        Glow(viewmodel, Player(11), Info(followed: Owner + 1)).ShouldBeNull();
    }

    /// <remarks>
    /// An owner reached through the move parent, as `CloakOf` and `UrineTintOf` reach it. Asked of the bind itself: a move
    /// child is not instanced without its parent drawn.
    /// </remarks>
    [Test]
    public void Build_AWeaponAttachedToACritBoostedPlayer_BindsTheCritTint()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());

        scene.Build([Player(11)], [], default);

        models.GlowColor!(Gun() with { OwnedBy = null, AttachedTo = Owner, WeaponState = 2 }).ShouldBe(GlowTint.CritBlue);
        models.GlowColor!(Gun() with { OwnedBy = null, AttachedTo = Owner + 1, WeaponState = 2 }).ShouldBeNull();
    }

    /// <remarks>The disguise guard's `IsLocalPlayer()`: the recorder's own weapon keeps its crit tint through a disguise.</remarks>
    [Test]
    public void Build_ADisguisedCritBoostedRecordersWeapon_IsTintedOnlyForTheRecorder()
    {
        ScenePlayer spy = Player(11) with { Conditions = new PlayerConditions((1 << 11) | (1 << PlayerConditions.Disguised), 0, 0, 0, 0) };
        SceneProp weapon = Gun() with { WeaponState = 2 };

        Glow(weapon, spy, Info(recorder: Owner)).ShouldBe(GlowTint.CritBlue);
        Glow(weapon, spy, Info(recorder: Owner + 1)).ShouldBeNull();
    }

    /// <remarks>The local cool-down rides on the moment and reaches the recorder's weapon alone.</remarks>
    [Test]
    public void Build_TheLocalCoolDown_ReachesOnlyTheRecordersWeapon()
    {
        SceneProp weapon = Gun() with { WeaponState = 2 };
        ScenePlayer demoman = Player(12);

        Glow(weapon, demoman, Info(recorder: Owner) with { LocalChargeGlow = 0.5f }).ShouldBe(new GlowTint(2.5f, 10f, 40f));
        Glow(weapon, demoman, Info(recorder: Owner + 1) with { LocalChargeGlow = 0.5f }).ShouldBeNull();
    }

    /// <summary>
    /// An übercharged player's weapon and wearables reach the instance in his invulnerable material, over the item's own (B994); wearing
    /// off, the weapon's proxies read 0 and a wearable's, which is no `IHasOwner`, stay 1 (B991).
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Build_AnUberWearingOff_ReachesHisItems(bool wearable, bool flickers)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        SceneProp item = Gun() with { WeaponState = wearable ? null : 2, TfWearable = wearable };
        ScenePlayer medic = Player(5) with { Conditions = new PlayerConditions((1 << 5) | (1 << 8), 0, 0, 0, 0) };
        List<ModelInstance> instances = [];

        scene.Build([medic], [], default);
        models.ItemMaterial = _ => "its/own.vmt";
        models.Add([item], _ => Frames());
        models.Instances([item], instances);

        ModelInstance drawn = instances.ShouldHaveSingleItem();
        drawn.MaterialOverride.ShouldBe(Disguise.InvulnerableBlue);
        drawn.Conditions.ShouldBe(flickers ? ConditionProxies.WearingOff : null);
    }

    /// <summary>A resist's bubble carries its falloff to the instance (B991).</summary>
    [Test]
    public void Build_AResistsBubble_CarriesItsFalloff()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        SceneProp bubble = Gun() with { OwnedBy = null, ShieldFalloff = 7f };
        List<ModelInstance> instances = [];

        scene.Build([Player(12)], [], default);
        models.Add([bubble], _ => Frames());
        models.Instances([bubble], instances);

        instances.ShouldHaveSingleItem().Conditions.ShouldBe(new ConditionProxies(ShieldFalloff: 7f));
    }

    private static MomentInfo Info(int? followed = null, int? recorder = null) =>
        new(0d, 0, FirstPerson: false, followed, null, 0.015f, 54f, Recorder: recorder);

    private static GlowTint? Glow(SceneProp prop, ScenePlayer owner, MomentInfo info)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        List<ModelInstance> instances = [];

        scene.Build([owner], [], info);
        models.Add([prop], _ => Frames());
        models.Instances([prop], instances);

        return instances.ShouldHaveSingleItem().Glow;
    }

    private static ScenePlayer Player(int condition) =>
        new(Owner, 0f, 0f, 0f, Team: 3, Health: 300, PlayerClass: 6)
        {
            Conditions = new PlayerConditions(1 << condition, 0, 0, 0, 0),
        };

    /// <summary>A carried weapon with an origin of its own (`OwnedBy`, see `BurnSceneWiringTests.Hat`).</summary>
    private static SceneProp Gun() =>
        new(
            1,
            "models/weapons/w_models/w_minigun.mdl",
            SceneModelKind.Studio,
            new ScenePose { X = 100f, Y = 0f, Z = 0f, Scale = 1f },
            OwnedBy: Owner);

    private static PropModels.ModelFrames Frames() =>
        new(
            [[
                new PropVertex(0f, 0f, 0f, 0f, 0f, 0),
                new PropVertex(1f, 0f, 0f, 1f, 0f, 0),
                new PropVertex(1f, 1f, 0f, 1f, 1f, 0),
            ]],
            new Dictionary<int, (int, int, float)>(),
            [0, 1],
            [false, false]);
}

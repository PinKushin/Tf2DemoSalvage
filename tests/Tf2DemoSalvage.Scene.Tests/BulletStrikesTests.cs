using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The hitbox trace a bullet and the target ID ask, and a shot's place among a frame's sounds (B415, B505).</summary>
/// <remarks>A bullet a player stops is <see cref="ClientShotsPlayerConformanceTests"/>, on the host that fires it.</remarks>
public sealed class BulletStrikesTests
{
    private const int Player = 7;

    [Test]
    public void HitboxesOrUntested_AHitbox_IsItsFractionAskedWithTheBulletMask()
    {
        FakePosedEntities models = new() { Posed = { Player }, Fractions = { [Player] = 0.25f } };

        models.HitboxesOrUntested(Player, Vector3.Zero, Vector3.UnitX).ShouldBe(0.25f);
        models.LastMask.ShouldBe(0x0200400B | 0x40000000, "MASK_SOLID | CONTENTS_HITBOX, what FireBullet traces with");
    }

    [Test]
    public void HitboxesOrUntested_APosedPlayerTheRayMisses_IsAFullLengthTrace() =>
        new FakePosedEntities { Posed = { Player } }.HitboxesOrUntested(Player, Vector3.Zero, Vector3.UnitX).ShouldBe(1f);

    [Test]
    public void HitboxesOrUntested_APlayerNotPosed_IsUntested() =>
        new FakePosedEntities().HitboxesOrUntested(Player, Vector3.Zero, Vector3.UnitX).ShouldBeNull();

    [Test]
    public void ShotOrder_APlaceAndAPellet_IsTheTempEntityPhaseAtThatPlaceThenThePellet() =>
        BulletStrikes.ShotOrder(3, 5).ShouldBe(new ClientSoundOrder(ClientSoundPhase.TempEntities, 3, 5));

    /// <summary>The recorder's own shot has no temp entity's place and is fired as his command is predicted (B945).</summary>
    [Test]
    public void ShotOrder_WithNoPlace_IsThePredictionPhase() =>
        BulletStrikes.ShotOrder(0, 5).ShouldBe(new ClientSoundOrder(ClientSoundPhase.Prediction, 0, 5));
}

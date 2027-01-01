using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

using static Tf2DemoSalvage.Scene.Tests.TfGameMovementConformanceTests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The landing sound's volume, as prediction's <c>CheckFalling</c> picks it (B172).
/// </summary>
/// <remarks>
/// <c>CTFGameMovement::FullWalkMove</c> calls <c>CheckFalling</c> (<c>tf_gamemovement.cpp:2702</c>);
/// <c>CGameMovement::CheckFalling</c> (<c>gamemovement.cpp:3919-3985</c>) acts only on the ground with
/// <c>m_flFallVelocity</c> ≥ <c>PLAYER_FALL_PUNCH_THRESHOLD</c>, 350 outside HL2 (<c>shareddefs.h:419</c>): <c>fvol</c>
/// 0.5 in water, else 1.0 past <c>PLAYER_MAX_SAFE_FALL_SPEED</c> 580, 0.85 past half of it, and 0 below
/// <c>PLAYER_MIN_BOUNCE_SPEED</c> 200 (which 350 never is). <c>CTFGameMovement::PlayerRoughLandingEffects</c>
/// (<c>:2975-3005</c>) silences a grappling player and drops a scout's below 1 to 0; the base plays
/// <c>PlayStepSound</c> only for <c>fvol &gt; 0</c> (<c>gamemovement.cpp:3989</c>). <c>PlayerMove</c> sets
/// <c>m_flFallVelocity = -z</c> in the air before the move, so the fall speed here is the command's starting one.
/// </remarks>
public sealed class TfGameMovementLandingConformanceTests
{
    private const float Tick = 0.015f;

    [TestCase(400f, 0.85f)]
    [TestCase(580f, 0.85f)]
    [TestCase(600f, 1f)]
    public void ProcessMovement_LandingAtAFallSpeed_PlaysTheVolumeCheckFallingPicks(float fall, float volume)
    {
        Land(Falling(fall)).ShouldBe(volume);
    }

    [Test]
    public void ProcessMovement_LandingBelowThePunchThreshold_IsSilent()
    {
        Land(Falling(340f)).ShouldBeNull();
    }

    [Test]
    public void ProcessMovement_AScoutLandingSafely_IsSilent()
    {
        Land(Falling(400f) with { PlayerClass = 1 }).ShouldBeNull();
    }

    [Test]
    public void ProcessMovement_AScoutLandingHard_PlaysFullVolume()
    {
        Land(Falling(600f) with { PlayerClass = 1 }).ShouldBe(1f);
    }

    [Test]
    public void ProcessMovement_LandingWhileGrappling_IsSilent()
    {
        // TF_COND_GRAPPLINGHOOK, 98 (tf_shareddefs.h:788).
        Land(Falling(600f) with { Conditions = new PlayerConditions(0, 0, 0, 1 << (98 - 96), 0) }).ShouldBeNull();
    }

    [Test]
    public void ProcessMovement_LandingFeetInWater_IsHalfVolumeAtAnySpeed()
    {
        Land(Falling(600f) with { WaterLevel = 1 }).ShouldBe(0.5f);
    }

    [Test]
    public void ProcessMovement_StillInTheAir_PlaysNothing()
    {
        Land(Falling(600f) with { Origin = new Vector3(0f, 0f, 500f) }).ShouldBeNull();
    }

    /// <summary>
    /// `m_vecPunchAngle.Set( ROLL, m_flFallVelocity * 0.013 )` (`gamemovement.cpp:4001`) with every landing that sounds, and none
    /// with a silent one: a scout's safe landing here.
    /// </summary>
    [TestCase(3, 7.8f)]
    [TestCase(1, null)]
    public void ProcessMovement_ALanding_RollsThePunchByItsFall(int playerClass, float? roll)
    {
        PredictedPlayer player = Falling(playerClass == 1 ? 400f : 600f) with { PlayerClass = playerClass };
        TfGameMovement movement = new(Floor(), MovementConVars.Defaults, maxClients: 24);

        movement.ProcessMovement(ref player, Command(), Tick, first: true, commandNumber: 1).ShouldBeTrue();

        movement.LandingPunchRoll.ShouldBe(roll);
    }

    /// <summary>
    /// "Check if they slammed into a wall" (`gamemovement.cpp:2796-2810`): `PlayerRoughLandingEffects` at 0.85 for a horizontal speed of
    /// more than 580 lost in one move and at 1 for more than 1160, with the punch's roll by his fall speed, 100 here; a scout's below
    /// 1 is dropped (`tf_gamemovement.cpp:2994-3001`). The wall is square to his path and takes all of it.
    /// </summary>
    [TestCase(570f, 3, null)]
    [TestCase(600f, 3, 0.85f)]
    [TestCase(1150f, 3, 0.85f)]
    [TestCase(1200f, 3, 1f)]
    [TestCase(600f, 1, null)]
    [TestCase(1200f, 1, 1f)]
    public void ProcessMovement_SlammingIntoAWall_LandsByTheSpeedItTook(float speed, int playerClass, float? volume)
    {
        PredictedPlayer player = Falling(100f) with { Origin = new Vector3(74f, 0f, 500f), Velocity = new Vector3(speed, 0f, -100f), PlayerClass = playerClass };
        TfGameMovement movement = new(Wall(), MovementConVars.Defaults, maxClients: 24);

        movement.ProcessMovement(ref player, Command(), Tick, first: true, commandNumber: 1).ShouldBeTrue();

        player.Velocity.X.ShouldBe(-0.03125f, 0.01f, "the control: the wall took it");
        movement.LandingVolume.ShouldBe(volume);
        movement.LandingPunchRoll.ShouldBe(volume is null ? null : 1.3f);
    }

    /// <summary>
    /// `CheckJumpButton` plays the step sound of the ground he leaves at 1.0, a scout's too, and rolls nothing (`tf_gamemovement.cpp:1266`, B1203);
    /// in a kart, its jump as well (`:1269-1272`).
    /// </summary>
    [TestCase(3, false)]
    [TestCase(1, false)]
    [TestCase(3, true)]
    public void ProcessMovement_AJump_PlaysTheStepAtFullVolume(int playerClass, bool kart)
    {
        PredictedPlayer player = Standing() with { PlayerClass = playerClass, Conditions = kart ? Kart : default };
        TfGameMovement movement = new(Floor(), MovementConVars.Defaults, maxClients: 24);

        movement.ProcessMovement(ref player, Command() with { Buttons = 1 << 1 }, Tick, first: true, commandNumber: 1).ShouldBeTrue();

        player.OnGround.ShouldBeFalse("the control: he jumped");
        (movement.LandingVolume, movement.LandingPunchRoll).ShouldBe((1f, null));
        movement.KartSounds.ShouldBe(kart ? ["BumperCar.Jump"] : null);
    }

    /// <summary>`CTFGameMovement::SetGroundEntity` (`:2941-2944`): a kart's landing, and no other's.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void ProcessMovement_AKartThatLands_PlaysItsLanding(bool kart)
    {
        PredictedPlayer player = Falling(400f) with { Conditions = kart ? Kart : default };
        TfGameMovement movement = new(Floor(), MovementConVars.Defaults, maxClients: 24);

        movement.ProcessMovement(ref player, Command(), Tick, first: true, commandNumber: 1).ShouldBeTrue();
        movement.KartSounds.ShouldBe(kart ? ["BumperCar.JumpLand"] : null);

        movement.ProcessMovement(ref player, Command(), Tick, first: true, commandNumber: 2).ShouldBeTrue();
        movement.KartSounds.ShouldBeNull("he stands already");
    }

    /// <summary>
    /// `CheckKartWallBumping` (`:1981-2025`): more than 100 units a second lost against a wall bumps it, hard at a dash, with sparks his way.
    /// </summary>
    [TestCase(90f, false, null)]
    [TestCase(400f, false, "BumperCar.Bump")]
    [TestCase(400f, true, "BumperCar.BumpHard")]
    public void ProcessMovement_AKartAgainstAWall_Bumps(float speed, bool dashes, string? sound)
    {
        PredictedPlayer player = Falling(0f) with
        {
            Origin = new Vector3(74f, 0f, 500f),
            Velocity = new Vector3(speed, 0f, 0f),
            Conditions = dashes ? KartDash : Kart,
            CurrentTauntMoveSpeed = speed,
        };
        TfGameMovement movement = new(Wall(), MovementConVars.Defaults, maxClients: 24);

        movement.ProcessMovement(ref player, Command(), Tick, first: true, commandNumber: 1).ShouldBeTrue();

        movement.KartSounds.ShouldBe(sound is null ? null : [sound]);
        movement.KartImpact.ShouldBe(sound is null ? null : new Vector3(75f, 0f, 500f), "a unit from where he stood before the move");
    }

    /// <summary>`TF_COND_HALLOWEEN_KART`, 82, and with it `_DASH`, 83.</summary>
    private static readonly PlayerConditions Kart = new(0, 0, 1 << (82 - 64), 0, 0), KartDash = new(0, 0, (1 << (82 - 64)) | (1 << (83 - 64)), 0, 0);

    /// <remarks>
    /// **Four units up, past `CategorizePosition`'s two-unit probe.** At two, the engine's walk (`FUN_180169100`, its far half starting
    /// an epsilon early) reaches the floor at `(2 − ε)/2` and grounds the player before the fall speed is stored, so nothing lands (B681).
    /// </remarks>
    private static PredictedPlayer Falling(float speed) => Standing() with
    {
        Origin = new Vector3(0f, 0f, 4f),
        OnGround = false,
        Velocity = new Vector3(0f, 0f, -speed),
    };

    private static float? Land(PredictedPlayer player)
    {
        TfGameMovement movement = new(Floor(), MovementConVars.Defaults, maxClients: 24);

        movement.ProcessMovement(ref player, Command(), Tick, first: true, commandNumber: 1).ShouldBeTrue();

        return movement.LandingVolume;
    }
}

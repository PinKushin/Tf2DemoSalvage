using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What only the local player's own weapon makes (B1310): the Short Circuit's beam, the Loose Cannon's fuse and the Manmelter's pull.</summary>
public sealed partial class WeaponPacketsConformanceTests
{
    private const string Arm = "CTFMechanicalArm", FlareGun = "CTFFlareGun_Revenge", FuseCannon = "CTFCannon";
    private const string Shock = "dxhr_arm_muzzleflash2", ShockHit = "dxhr_arm_impact";

    /// <summary>
    /// `UpdateParticleBeam` (`tf_weapon_mechanical_arm.cpp:340-427`): a line of 256 from his eyes, past himself; a beam from the muzzle to its end and, while
    /// that is a player, a spark. The end is so far from his origin and goes with him. Both are gone at once as he lets go.
    /// </summary>
    [Test]
    public void Think_HisArmHeldDown_ReachesWhereItsLineEnds()
    {
        List<(int, Vector3, Vector3)> asked = [];
        (Vector3 End, bool Player) met = (new Vector3(110f, 20f, 90f), true);
        (Held held, ClientEntity him) = Shocking();

        ClientHeldEffects its = held.Gun.Held!;

        void Frame() => its.Think(held.List, held.Gun, (player, from, to) =>
        {
            asked.Add((player, from, to));
            return met;
        });

        held.Tell();
        held.Effects.ShouldBeEmpty("nothing before the line");
        Frame();

        asked.ShouldBe([(Player, new Vector3(10f, 20f, 90f), new Vector3(266f, 20f, 90f))]);
        held.Effects.ShouldBe([
            (Shock, "muzzle", null, false, false), (Shock, null, "muzzle", false, false), (ShockHit, null, null, false, false), (ShockHit, null, null, false, false),
        ]);
        held.List.Particles.Created.ShouldAllBe(static made => made.Laser != null);
        its.BeamEnd.ShouldBe(met.End);

        him.Origin[0] += 5f;
        Frame();
        asked.Count.ShouldBe(1, "no update asked for a line");
        its.BeamEnd.ShouldBe(new Vector3(115f, 20f, 90f));

        met.Player = false;
        held.Tell();
        Frame();
        held.Effects.Select(static made => (made.System, made.Removed)).ShouldBe([(Shock, false), (Shock, false), (ShockHit, true), (ShockHit, true)]);

        him.PlayerLocal = him.PlayerLocal with { Buttons = 0 };
        held.Tell();
        held.Effects.Count().ShouldBe(4);
        held.Effects.ShouldAllBe(static made => made.Removed);
        its.Zaps.ShouldBeFalse();
    }

    /// <summary>What keeps the beam off (`:374-388`): another's arm, an orb just shot, another weapon in hand, his eyes under water, or a weapon switch.</summary>
    [TestCase(null, 2)]
    [TestCase("another", 0)]
    [TestCase("orb", 0)]
    [TestCase("away", 0)]
    [TestCase("drowned", 0)]
    [TestCase("switching", 0)]
    public void Think_AnArmThatMayNotShock_HasNoBeam(string? why, int made)
    {
        (Held held, ClientEntity him) = Shocking();

        switch (why)
        {
            case "another":
                held.List.LocalPlayer = Player + 1;
                break;
            case "orb":
                held.Gun.Weapon = held.Gun.Weapon with { NextSecondaryAttack = 5f };
                break;
            case "away":
                him.ActiveWeapon = Weapon + 1;
                break;
            case "drowned":
                him.WaterLevel = 3;
                break;
            case "switching":
                him.PlayerNetworked = him.PlayerNetworked with { NextAttack = 5f };
                break;
            default:
                break;
        }

        held.Tell();
        held.Gun.Held!.Think(held.List, held.Gun, line: null);

        held.Effects.Count().ShouldBe(made);
    }

    /// <summary>With no map to stop it the line is 256 long (`:388`), and the frame's thinks trace it.</summary>
    [Test]
    public void PerformThinkFunctions_AnArmThatShocks_IsAsked()
    {
        (Held held, _) = Shocking();
        held.Tell();

        held.List.PerformThinkFunctions(2f);

        held.Gun.Held!.BeamEnd.ShouldBe(new Vector3(266f, 20f, 90f));
    }

    /// <summary>`StartChargeEffects` and `StopChargeEffects` (`tf_weapon_grenadelauncher.cpp:566-593`): each once until it is put out, whatever puts it out.</summary>
    [TestCase("fired")]
    [TestCase("holstered")]
    [TestCase("reset")]
    [TestCase("removed")]
    public void LightFuse_HeldLit_SparksAndSmokesUntilItIsOut(string why)
    {
        Held held = new(FuseCannon);
        ClientHeldEffects its = held.Gun.Held!;
        its.LightFuse(held.List, held.Gun, lit: true);
        its.LightFuse(held.List, held.Gun, lit: true);
        held.Effects.ShouldBe([
            ("loose_cannon_sparks", "cannon_fuse", null, false, false), ("loose_cannon_sparks", null, "cannon_fuse", false, false),
            ("loose_cannon_buildup_smoke3", "muzzle", null, false, false), ("loose_cannon_buildup_smoke3", null, "muzzle", false, false),
        ]);

        End(held, why, () => its.LightFuse(held.List, held.Gun, lit: false));

        held.Effects.ShouldAllBe(static made => made.Stopped && !made.Removed);
    }

    /// <summary>`StartCharge` and `StopCharge` (`tf_weapon_flaregun.cpp:332-385`): the vacuum at the muzzle in his two colors, and `WPN_DOUBLE` looping.</summary>
    [TestCase("fired")]
    [TestCase("holstered")]
    [TestCase("reset")]
    [TestCase("removed")]
    public void Pull_AManmelter_HumsAndDrawsInUntilItStops(string why)
    {
        Held held = new(FlareGun);
        held.Own(("DT_BaseEntity", "m_iTeamNum", SceneTeams.Red));
        ClientHeldEffects its = held.Gun.Held!;
        its.Pull(held.List, held.Gun, on: true);
        held.Effects.ShouldBe([("drg_manmelter_vacuum", "muzzle", null, false, false), ("drg_manmelter_vacuum", null, "muzzle", false, false)]);
        held.List.Particles.Created.Select(static made => (made.CustomColours, made.ColourOne)).Distinct().ShouldBe([(true, (0.72f, 0.22f, 0.23f))]);
        held.Playing.ShouldBe(["double_shot"]);

        End(held, why, () => its.Pull(held.List, held.Gun, on: false));

        held.Effects.ShouldAllBe(static made => made.Stopped);
        held.Playing.ShouldBeEmpty();
    }

    /// <summary>Another weapon has neither.</summary>
    [Test]
    public void LightFuseAndPull_OfAnotherWeapon_AreNothing()
    {
        Held held = new(Bow);

        held.Gun.Held!.LightFuse(held.List, held.Gun, lit: true);
        held.Gun.Held.Pull(held.List, held.Gun, on: true);

        held.Effects.ShouldBeEmpty();
        held.Playing.ShouldBeEmpty();
    }

    private static void End(Held held, string why, System.Action fired)
    {
        switch (why)
        {
            case "holstered":
                held.Gun.Held!.Holster(held.List, held.Gun);
                break;
            case "reset":
                held.Update((Weapons, Reset, 1));
                break;
            case "removed":
                held.List.Remove(Weapon);
                break;
            default:
                fired();
                break;
        }
    }

    /// <summary>The recorder at (10, 20, 30) with his eyes 60 up, looking along x, his Short Circuit in hand and its trigger held.</summary>
    private static (Held Held, ClientEntity Him) Shocking()
    {
        Held held = new(Arm);
        ClientEntity him = held.List.Get(Player)!;
        held.List.LocalPlayer = Player;
        (him.Origin[0], him.Origin[1], him.Origin[2], him.ViewOffsetZ, him.ActiveWeapon) = (10f, 20f, 30f, 60f, Weapon);
        him.PlayerLocal = him.PlayerLocal with { Buttons = 1 };

        return (held, him);
    }
}

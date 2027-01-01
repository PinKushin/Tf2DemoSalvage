using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>Which corpse the death view backs off from (B745).</summary>
public sealed class ObserverRagdollsTests
{
    private const int Player = 7;

    private static readonly Vector3 FirstRoot = new(1f, 2f, 3f);

    private static readonly Vector3 SecondRoot = new(4f, 5f, 6f);

    private static readonly Dictionary<int, Vector3> Roots = new()
    {
        [RagdollProps.FirstCorpseEntityIndex] = FirstRoot,
        [RagdollProps.FirstCorpseEntityIndex + 1] = SecondRoot,
    };

    [Test]
    public void Of_TwoCorpsesOfOnePlayerAlive_TakesTheLaterOnesSimulatedRoot()
    {
        ObserverRagdoll ragdoll = ObserverRagdolls.Of([Corpse(10), Corpse(200)], Roots, Player, tick: 300).ShouldNotBeNull();

        ragdoll.Root.ShouldBe(SecondRoot);
        ragdoll.DeathAnimation.ShouldBeFalse("an ordinary death plays no death animation");
    }

    [Test]
    public void Of_AGibbedCorpse_HasNoRoot()
    {
        ObserverRagdolls.Of([Corpse(10) with { Gib = true }], Roots, Player, tick: 300).ShouldNotBeNull().Root.ShouldBeNull();
    }

    [Test]
    public void Of_AnotherPlayersCorpse_IsNone()
    {
        ObserverRagdolls.Of([Corpse(10) with { PlayerIndex = 8 }], Roots, Player, tick: 300).ShouldBeNull();
    }

    [Test]
    public void Of_ACorpseGoneByTheTick_IsNone()
    {
        ObserverRagdolls.Of([Corpse(10)], Roots, Player, tick: 600).ShouldBeNull();
    }

    /// <remarks>
    /// **A gibbed player's observer origin is his first piece's mass centre** (B746): <c>m_hFirstGib</c>, the first piece
    /// <c>CreatePlayerGibs</c> made (<c>c_tf_player.cpp:7506</c>), read by <c>GetObserverCamOrigin</c> (<c>:6817-6838</c>).
    /// </remarks>
    [Test]
    public void Of_AGibbedCorpse_TakesItsFirstPiecesMassCentre()
    {
        SceneRagdoll gibbed = Corpse(10) with { Gib = true };
        Dictionary<int, Vector3> centres = new()
        {
            [RagdollProps.GibEntityIndex(0,0)] = FirstRoot,
            [RagdollProps.GibEntityIndex(0,1)] = SecondRoot,
        };

        ObserverRagdoll ragdoll = ObserverRagdolls.Of([gibbed], Roots, Player, 300, centres).ShouldNotBeNull();

        ragdoll.FirstGib.ShouldBe(FirstRoot);
        ragdoll.HeadGib.ShouldBeNull("a whole gib has no head view");
    }

    /// <remarks>
    /// **A handle to a faded piece is null**: once the first piece is gone the engine falls back to the death view, it does
    /// not move on to the next piece.
    /// </remarks>
    [Test]
    public void Of_AGibbedCorpseWhoseFirstPieceHasFaded_HasNoFirstGib()
    {
        SceneRagdoll gibbed = Corpse(10) with { Gib = true };
        Dictionary<int, Vector3> centres = new() { [RagdollProps.GibEntityIndex(0,1)] = SecondRoot };

        ObserverRagdolls.Of([gibbed], Roots, Player, 300, centres).ShouldNotBeNull().FirstGib.ShouldBeNull();
    }

    /// <remarks>
    /// **A decapitated player's first gib is his head, and the death cam views from it** (B746): <c>CreatePlayerGibs</c>
    /// with <c>bOnlyHead</c> sets <c>m_hFirstGib = m_hHeadGib</c> (<c>c_tf_player.cpp:7486-7490</c>). Its piece is wherever
    /// the head sits in the break list, the one piece of the corpse's block.
    /// </remarks>
    [Test]
    public void Of_ADecapitatedCorpse_ViewsFromItsHead()
    {
        SceneRagdoll decapitated = Corpse(10) with { DamageCustom = Decapitation };
        int head = RagdollProps.GibEntityIndex(0,6);
        Vector3 centre = new(7f, 8f, 9f);
        Vector3 origin = new(6f, 8f, 9f);
        Dictionary<int, Vector3> centres = new() { [head] = centre };
        Dictionary<int, (Vector3, (float, float, float))> placements = new() { [head] = (origin, (10f, 20f, 30f)) };

        ObserverRagdoll ragdoll = ObserverRagdolls.Of([decapitated], Roots, Player, 300, centres, placements).ShouldNotBeNull();

        ragdoll.FirstGib.ShouldBe(centre);
        ragdoll.HeadGib.ShouldBe(new ObserverHeadGib(centre, origin, (10f, 20f, 30f)));
        ragdoll.Root.ShouldBe(FirstRoot, "the headless body is still a ragdoll");
    }

    /// <remarks>
    /// **A headshot decapitation keeps the first gib and loses the head view**: <c>CreateTFHeadGib</c> clears
    /// <c>m_hHeadGib</c> for it (<c>c_tf_player.cpp:1077-1081</c>) after <c>m_hFirstGib</c> was set.
    /// </remarks>
    [Test]
    public void Of_AHeadshotDecapitation_HasAFirstGibButNoHeadView()
    {
        SceneRagdoll decapitated = Corpse(10) with { DamageCustom = HeadshotDecapitation };
        int head = RagdollProps.GibEntityIndex(0,6);
        Dictionary<int, Vector3> centres = new() { [head] = SecondRoot };
        Dictionary<int, (Vector3, (float, float, float))> placements = new() { [head] = (SecondRoot, (0f, 0f, 0f)) };

        ObserverRagdoll ragdoll = ObserverRagdolls.Of([decapitated], Roots, Player, 300, centres, placements).ShouldNotBeNull();

        ragdoll.FirstGib.ShouldBe(SecondRoot);
        ragdoll.HeadGib.ShouldBeNull();
    }

    /// <remarks>A whole gib by a decapitating weapon is a gib: <c>CreateTFHeadGib</c> runs only for a body (<c>:1240</c>).</remarks>
    [Test]
    public void Of_AGibbedDecapitation_HasNoHeadView()
    {
        SceneRagdoll gibbed = Corpse(10) with { Gib = true, DamageCustom = Decapitation };
        int first = RagdollProps.GibEntityIndex(0,0);
        Dictionary<int, Vector3> centres = new() { [first] = FirstRoot };
        Dictionary<int, (Vector3, (float, float, float))> placements = new() { [first] = (FirstRoot, (0f, 0f, 0f)) };

        ObserverRagdoll ragdoll = ObserverRagdolls.Of([gibbed], Roots, Player, 300, centres, placements).ShouldNotBeNull();

        ragdoll.FirstGib.ShouldBe(FirstRoot);
        ragdoll.HeadGib.ShouldBeNull();
    }

    /// <remarks>The control on the head view's placement: with none read, the first gib is still found and no head made.</remarks>
    [Test]
    public void Of_ADecapitationWithNoPlacements_HasAFirstGibButNoHeadView()
    {
        SceneRagdoll decapitated = Corpse(10) with { DamageCustom = Decapitation };
        Dictionary<int, Vector3> centres = new() { [RagdollProps.GibEntityIndex(0,6)] = SecondRoot };

        ObserverRagdoll ragdoll = ObserverRagdolls.Of([decapitated], Roots, Player, 300, centres).ShouldNotBeNull();

        ragdoll.FirstGib.ShouldBe(SecondRoot);
        ragdoll.HeadGib.ShouldBeNull();
    }

    /// <remarks>
    /// **Past the ragdoll entity's end its head is still the death cam's** (B746 review): the pieces are client entities of
    /// their own, so the first gib stays while the ragdoll, its root and the body to face are gone.
    /// </remarks>
    [Test]
    public void Of_ADecapitationPastItsRagdoll_KeepsTheHeadWithNoBody()
    {
        SceneRagdoll decapitated = Corpse(10) with { DamageCustom = Decapitation };
        int head = RagdollProps.GibEntityIndex(0,6);
        Dictionary<int, Vector3> centres = new() { [head] = SecondRoot };
        Dictionary<int, (Vector3, (float, float, float))> placements = new() { [head] = (SecondRoot, (0f, 0f, 0f)) };

        ObserverRagdoll ragdoll = ObserverRagdolls.Of([decapitated], Roots, Player, 600, centres, placements).ShouldNotBeNull();

        (ragdoll.FirstGib, ragdoll.HeadGib is null, ragdoll.Root, ragdoll.Body).ShouldBe((SecondRoot, false, null, null));
    }

    /// <remarks>
    /// **The body to face is the ragdoll's origin: its root once simulated, else where it was made** (<c>RagdollMoved</c>,
    /// <c>c_baseanimating.cpp:4608</c>).
    /// </remarks>
    [Test]
    public void Of_AnUnsimulatedCorpse_FacesWhereItWasMade()
    {
        SceneRagdoll unsimulated = Corpse(10) with { X = 7f, Y = 8f, Z = 9f };

        ObserverRagdolls.Of([unsimulated], new Dictionary<int, Vector3>(), Player, 300).ShouldNotBeNull().Body
            .ShouldBe(new Vector3(7f, 8f, 9f));
        ObserverRagdolls.Of([unsimulated with { Stood = (70f, 80f, 90f) }], new Dictionary<int, Vector3>(), Player, 300).ShouldNotBeNull().Body
            .ShouldBe(new Vector3(70f, 80f, 90f), "where he was drawn (B1094)");
        ObserverRagdolls.Of([unsimulated], Roots, Player, 300).ShouldNotBeNull().Body.ShouldBe(FirstRoot, "the control: simulated");
    }

    /// <remarks>
    /// **A death that threw nothing leaves the handle on a feign death's pieces** (B746 review): the spy's feign death
    /// gibbed, no respawn cleared <c>m_hFirstGib</c>, so his real death made none and the camera stays on the feign
    /// death's first piece.
    /// </remarks>
    [Test]
    public void Of_ADeathAfterAFeignDeathsGibs_KeepsTheFeignDeathsFirstPiece()
    {
        SceneRagdoll feigned = Corpse(10) with { Gib = true, FeignDeath = true };
        SceneRagdoll real = Corpse(200) with { EntityIndex = 101, Gib = true };
        Dictionary<int, Vector3> centres = new() { [RagdollProps.GibEntityIndex(0, 0)] = SecondRoot };

        ObserverRagdolls.Of([feigned, real], Roots, Player, 300, centres).ShouldNotBeNull().FirstGib.ShouldBe(SecondRoot);
        ObserverRagdolls.Of([feigned with { FeignDeath = false }, real], Roots, Player, 300, centres).ShouldNotBeNull()
            .FirstGib.ShouldBeNull("the control: a real death before it was cleared by a respawn");
    }

    /// <remarks>
    /// **The walk goes back through every feign death that threw nothing** (B746 re-review): a feign gibbing, a plain
    /// feign death, then the real death. The handle stays on the first one's piece. The control: a second feign death
    /// that gibbed holds the handle itself, and with its piece faded the camera has none.
    /// </remarks>
    [Test]
    public void Of_ADeathAfterAFeignGibbingAndAPlainFeign_KeepsTheFirstsPiece()
    {
        SceneRagdoll gibbed = Corpse(10) with { Gib = true, FeignDeath = true };
        SceneRagdoll plain = Corpse(100) with { EntityIndex = 101, FeignDeath = true };
        SceneRagdoll real = Corpse(200) with { EntityIndex = 102, Gib = true };
        Dictionary<int, Vector3> centres = new() { [RagdollProps.GibEntityIndex(0,0)] = SecondRoot };

        ObserverRagdolls.Of([gibbed, plain, real], Roots, Player, 300, centres).ShouldNotBeNull().FirstGib.ShouldBe(SecondRoot);
        ObserverRagdolls.Of([gibbed, plain with { Gib = true }, real], Roots, Player, 300, centres).ShouldNotBeNull()
            .FirstGib.ShouldBeNull("the control: the second feign death's faded piece holds it");
    }

    /// <remarks>
    /// **`m_hSpawnedGibs` is the last throw's pieces in the order made** (B752): `CreateGibsFromList` appends only what it
    /// makes (`c_tf_player.cpp:7506`), so a piece never made takes no place and the next moves up. Pieces 0 and 2 are
    /// places 0 and 1.
    /// </remarks>
    [Test]
    public void SpawnedGibs_AGibbedCorpse_AreItsPiecesInOrderAtTheirPlaces()
    {
        SceneRagdoll gibbed = Corpse(10) with { Gib = true };
        Dictionary<int, Vector3> centres = new()
        {
            [RagdollProps.GibEntityIndex(0,0)] = FirstRoot,
            [RagdollProps.GibEntityIndex(0,2)] = SecondRoot,
        };

        ObserverRagdolls.SpawnedGibs([gibbed], Player, 300, centres).ShouldBe([(0, FirstRoot), (1, SecondRoot)]);
    }

    /// <remarks>
    /// **The list does not need the first piece** (B752 review): `UpdateCallout` walks every handle it holds
    /// (`tf_hud_freezepanel.cpp:792-815`), so pieces left when the first is not are still the list.
    /// </remarks>
    [Test]
    public void SpawnedGibs_AGibbedCorpseWithoutItsFirstPiece_AreThePiecesLeft()
    {
        SceneRagdoll gibbed = Corpse(10) with { Gib = true };
        Dictionary<int, Vector3> centres = new() { [RagdollProps.GibEntityIndex(0,3)] = SecondRoot };

        ObserverRagdolls.SpawnedGibs([gibbed], Player, 300, centres).ShouldBe([(0, SecondRoot)]);
    }

    /// <remarks>
    /// **A decapitation's list is its head alone, at place 0** (`headGib.AddToHead`, then `CreateGibsFromList`, :7465-7488),
    /// whatever the head's place in the break list.
    /// </remarks>
    [Test]
    public void SpawnedGibs_ADecapitation_IsTheHeadAtPlaceZero()
    {
        SceneRagdoll decapitated = Corpse(10) with { DamageCustom = Decapitation };
        Dictionary<int, Vector3> centres = new() { [RagdollProps.GibEntityIndex(0,6)] = SecondRoot };

        ObserverRagdolls.SpawnedGibs([decapitated], Player, 300, centres).ShouldBe([(0, SecondRoot)]);
    }

    /// <remarks>The control: an ordinary death threw nothing, so the list is empty.</remarks>
    [Test]
    public void SpawnedGibs_AnOrdinaryCorpse_IsEmpty()
    {
        ObserverRagdolls.SpawnedGibs([Corpse(10)], Player, 300, new Dictionary<int, Vector3>()).ShouldBeEmpty();
    }

    /// <summary>
    /// The death cam aims at the building where it is drawn (`GetAbsOrigin()`, B860 review 13; D283 group B): with the
    /// landed host, its client entity. A sentry rebuilt at a reused index is a created entity, whose interpolation history
    /// starts at its first origin, so from the frame that reads it the host draws it at the new place on every tick.
    /// </summary>
    [Test]
    public void EntityOf_ASentryRebuiltAtAReusedIndexWithTheLandedHost_IsWhereTheHostDrawsIt()
    {
        byte[] demo = SyntheticPlayer.DemoWithBuilding((110, 928.5f));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false, null));
        List<float> aimed = [];

        while (!host.Stopped && host.PlaybackTick < 119)
        {
            host.RunFrame(host.IntervalPerTick);
            if (host.PlaybackTick >= 110 && ObserverRagdolls.EntityOf(host, 55) is { } building)
            {
                aimed.Add(building.Origin.X);
                building.Kind.ShouldBe(ObserverSubjectKind.Building);
            }
        }

        aimed.ShouldBe(Enumerable.Repeat(928.5f, 10), "every landed tick from 110 to 119");
        ObserverRagdolls.EntityOf(host, 1999).ShouldBeNull("no entity there");
    }

    /// <summary>A sentry's eyes by its level, which the client sets and no demo carries (`c_obj_sentrygun.cpp:97-116`, B1361): 32 at the first, 46 at the third.</summary>
    [TestCase(1, 32f)]
    [TestCase(3, 46f)]
    public void EntityOf_ASentry_HasItsLevelsEyes(int level, float height)
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoWithBuilding(wrangled: level == 1 ? (110, 160) : null);
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false, null));

        while (!host.Stopped && host.PlaybackTick < 105)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        ObserverRagdolls.EntityOf(host, 55).ShouldNotBeNull().EyeHeight.ShouldBe(height);
    }

    [TestCase("CObjectSentrygun", 2, 40f)]
    [TestCase("CObjectSentrygun", 0, 0f)]
    [TestCase("CHeadlessHatman", null, 100f)]
    [TestCase("CMerasmus", null, 100f)]
    [TestCase("CEyeballBoss", null, 0f)]
    [TestCase("CBossAlpha", null, 180f)]
    public void EyeHeight_OfWhatIsNoPlayer_IsTheClients(string className, int? level, float height) =>
        ObserverRagdolls.EyeHeight(className, level).ShouldBe(height);

    /// <summary>Any other entity as a target (B1096): its place, its angles and what it is, which `CalcChaseCamView` asks (`c_baseplayer.cpp:1498-1588`).</summary>
    [TestCase(SyntheticEffects.DoorClass, false, ObserverSubjectKind.Point)]
    [TestCase(SyntheticEffects.DoorClass, true, ObserverSubjectKind.Other)]
    [TestCase(SyntheticEffects.WeaponClass, false, ObserverSubjectKind.Animating)]
    public void EntityOf_WhatIsNoBuilding_IsWhereItStandsAndLooks(string className, bool model, ObserverSubjectKind kind)
    {
        const int Target = 60;
        Dictionary<string, PropertyValue> values = new(StringComparer.Ordinal)
        {
            ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(0),
        };
        if (className == SyntheticEffects.DoorClass)
        {
            values["m_vecOrigin"] = PropertyValue.FromVector(100f, 200f, 300f);
            values["m_angRotation"] = PropertyValue.FromVector(20f, 45f, 0f);
        }

        if (model)
        {
            values["m_nModelIndex"] = PropertyValue.FromInt(1);
        }

        using DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo([new SyntheticEffects.Placed(Target, className, values)], [], [], []));

        (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles, ObserverSubjectKind Kind, float Scale, float EyeHeight) entity =
            ObserverRagdolls.EntityOf(host, Target).ShouldNotBeNull();

        (entity.Kind, entity.EyeHeight).ShouldBe((kind, 0f));
        if (className == SyntheticEffects.DoorClass)
        {
            (entity.Origin, entity.Angles).ShouldBe((new Vector3(100f, 200f, 300f), (20f, 45f, 0f)));
        }
    }

    private const int Decapitation = DamageCustoms.Decapitation;

    private const int HeadshotDecapitation = DamageCustoms.HeadshotDecapitation;

    private static SceneRagdoll Corpse(int firstTick) =>
        new(100, 0, 3, SceneTeams.Red, 0f, 0f, 0f, false, false, false, false, firstTick, 500, PlayerIndex: Player);
}

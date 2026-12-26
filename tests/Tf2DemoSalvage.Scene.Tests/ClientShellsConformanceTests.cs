using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A gun's shell (B963): `C_LocalTempEntity::Frame` (`c_te_legacytempents.cpp:295-625`) with the flags
/// `TF_EjectBrassCallback` leaves on it (`tf_fx_ejectbrass.cpp:61-104`), and the model it chooses (`:26-54`).
/// </summary>
public sealed class ClientShellsConformanceTests
{
    private const float FrameTime = 0.015f;
    private const float Gravity = -FrameTime * 800f;

    private static ThrownShell Shell(Vector3 at, Vector3 velocity, int index = 0, int owner = 1) => new()
    {
        Index = index,
        Owner = owner,
        Model = "models/shell.mdl",
        Tick = 100,
        Die = 10f,
        Origin = at,
        Velocity = velocity,
        Angles = new Vector3(10f, 20f, 30f),
        Spin = new Vector3(100f, 200f, 300f),
    };

    /// <summary>A floor at a height of 0.</summary>
    private static BspTrace Floor((float X, float Y, float Z) from, (float X, float Y, float Z) to) =>
        to.Z < 0f && from.Z >= 0f ? new BspTrace(from.Z / (from.Z - to.Z), 0, (0f, 0f, 1f), false) : new BspTrace(1f, -1, default, false);

    [Test]
    public void Move_InTheAir_MovesThenFallsAndTurns()
    {
        ThrownShell shell = Shell(new Vector3(0f, 0f, 100f), new Vector3(100f, 0f, 200f));

        ClientShells.Move(shell, FrameTime, Gravity, Floor);

        shell.Origin.ShouldBe(new Vector3(1.5f, 0f, 103f), "the old velocity moves it");
        shell.Velocity.ShouldBe(new Vector3(100f, 0f, 188f), "gravity whole, not the 0.4 `SetGravity` gave it");
        shell.Angles.X.ShouldBe(11.5f, 0.001f);
        shell.Angles.Y.ShouldBe(23f, 0.001f);
        shell.Angles.Z.ShouldBe(34.5f, 0.001f);
    }

    [Test]
    public void Move_OntoAFloorFast_BouncesAtHalfItsSpeed()
    {
        ThrownShell shell = Shell(new Vector3(0f, 0f, 1.5f), new Vector3(40f, 0f, -200f));
        shell.Spin = Vector3.Zero;

        ClientShells.Move(shell, FrameTime, Gravity, Floor);

        shell.Origin.Z.ShouldBe(0f, 0.001f);
        shell.Velocity.ShouldBe(new Vector3(20f, 0f, 100f), "reflected, halved, and no gravity on the frame it hit");
        shell.Angles.ShouldBe(new Vector3(9f, -18f, 27f), "its yaw turned about and each a tenth less");
        shell.Resting.ShouldBeFalse();
    }

    [Test]
    public void Move_OntoAFloorSlowly_LiesDownAndStays()
    {
        ThrownShell shell = Shell(new Vector3(5f, 0f, 0.1f), new Vector3(3f, 0f, -36f));
        shell.Spin = Vector3.Zero;

        ClientShells.Move(shell, FrameTime, Gravity, Floor);
        Vector3 lies = shell.Origin;

        shell.Resting.ShouldBeTrue("`-frametime * gravity * 3`, 36, is slow enough");
        shell.Velocity.ShouldBe(Vector3.Zero);
        shell.Angles.ShouldBe(new Vector3(0f, 18f, 0f));

        for (int frame = 0; frame < 10; frame++)
        {
            ClientShells.Move(shell, FrameTime, Gravity, Floor);
        }

        shell.Origin.ShouldBe(lies);
    }

    /// <summary>`VectorAngles` (`mathlib_base.cpp`): both from 0 up, which each bounce's tenth is taken from.</summary>
    [TestCase(0f, 0f, 1f, 270f, 0f)]
    [TestCase(0f, 0f, -1f, 90f, 0f)]
    [TestCase(0f, -1f, 0f, 0f, 270f)]
    [TestCase(1f, 0f, 1f, 315f, 0f)]
    public void Facing_ADirection_IsItsAnglesFromZeroUp(float x, float y, float z, float pitch, float yaw)
    {
        Vector3 angles = ClientShells.Facing(new Vector3(x, y, z));

        angles.X.ShouldBe(pitch, 0.001f);
        angles.Y.ShouldBe(yaw, 0.001f);
    }

    [Test]
    public void KeepOnly_TheWatchedPlayersShells_StayAndAreNobodys()
    {
        SceneProp Prop(int entity, int? owner) => new(entity, "m.mdl", SceneModelKind.Studio, new ScenePose(), OwnedBy: owner);
        List<SceneProp> props = [Prop(9, 1), Prop(ClientShells.FirstShellEntityIndex, 1), Prop(ClientShells.FirstShellEntityIndex + 1, 2)];

        ClientShells.KeepOnly(props, inEyesOf: 1, hands: true);

        props.Select(prop => (prop.EntityIndex, prop.OwnedBy)).ShouldBe([(9, 1), (ClientShells.FirstShellEntityIndex, null)]);

        ClientShells.KeepOnly(props, inEyesOf: null, hands: false);
        props.Count.ShouldBe(2, "already nobody's: a frame filters its own fill once");
    }

    /// <summary>A casing is seen with the view model it came from; of the recorder's syringe, one is seen from his eyes, hands or none, and one from outside.</summary>
    [TestCase(1, true, new[] { SeenFrom.HisViewModel, SeenFrom.HisEyes })]
    [TestCase(1, false, new[] { SeenFrom.HisEyes })]
    [TestCase(2, true, new[] { SeenFrom.OutsideHim })]
    [TestCase(null, false, new[] { SeenFrom.OutsideHim })]
    public void KeepOnly_WhatWasMadeForOnePlayer_IsSeenFromItsOwnViews(int? eyes, bool hands, SeenFrom[] kept)
    {
        List<SceneProp> props = [.. Enum.GetValues<SeenFrom>().Select(static seen =>
            new SceneProp(ClientShells.FirstShellEntityIndex + (int)seen, "m.mdl", SceneModelKind.Studio, new ScenePose(), OwnedBy: 1) { Seen = seen })];

        ClientShells.KeepOnly(props, eyes, hands);

        props.Select(static prop => prop.Seen).ShouldBe(kept);
    }

    [TestCase(null, "CTFScatterGun", "models/script.mdl")]
    [TestCase(1, "CTFScatterGun", "models/own.mdl", TestName = "For_AnItemWithItsOwnShell_IsThatShell")]
    [TestCase(2, "CTFScatterGun", null, TestName = "For_AnItemWithAnEmptyShell_IsNone")]
    [TestCase(3, "CTFScatterGun", "models/script.mdl", TestName = "For_AnItemSayingNothing_IsItsScripts")]
    [TestCase(null, "CTFMedigun", null, TestName = "For_AWeaponWhoseScriptNamesNone_IsNone")]
    public void For_AWeapon_IsItsShell(int? item, string weaponClass, string? expected)
    {
        ItemSchema items = ItemSchema.Read(Encoding.UTF8.GetBytes(
            """
            "items_game" { "items" {
                "1" { "item_class" "tf_weapon_scattergun" "brass_eject_model" "models/own.mdl" }
                "2" { "item_class" "tf_weapon_scattergun" "brass_eject_model" "" }
                "3" { "item_class" "tf_weapon_scattergun" }
            } }
            """));
        BrassModels brass = new(
            path => path == "scripts/tf_weapon_scattergun.txt"
                ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"BrassModel\" \"models/script.mdl\"\n}\n")
                : null,
            items);

        brass.For(item, weaponClass, playerClass: 1).ShouldBe(expected);
    }
}

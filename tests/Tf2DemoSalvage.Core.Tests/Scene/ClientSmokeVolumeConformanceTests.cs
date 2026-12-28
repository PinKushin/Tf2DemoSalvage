using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_FuncSmokeVolume` (`c_func_smokevolume.cpp:270-638`), from the packet to its puffs a frame on (B990); the engine is quoted in <see cref="ClientSmokeVolume"/>.</summary>
public sealed class ClientSmokeVolumeConformanceTests
{
    private const int Volume = 42;
    private static readonly ClientFrameClock Clock = new(10f, 0.1f, 10f);

    /// <summary>A box of 34 by 24 by 10 in cells of 10 is 3 by 2 by 1 (`:297-299`, to the nearest), a puff in each but one in a solid (`:578-582`).</summary>
    [Test]
    public void DataChanged_ABox_IsAGridWithNoPuffInASolid()
    {
        ClientEntityList list = Made(solid: static (x, y, _) => x > 120f && y > 210f);
        ClientSmokeVolume volume = Smoke(list);

        list.ParticleRoom().ShouldBe(2048 - 5);
        volume.Cells.ShouldBe((3, 2, 1));
        volume.CellAt(5).ShouldBe(new Vector3(125f, 215f, 305f));
        volume.Puffs.Select(static puff => puff.Home).ShouldBe([0, 3, 1, 4, 2], "x, then y, then z; the last cell is solid");
        volume.Puffs.ShouldAllBe(static puff => puff.Home == puff.Other && puff.Rotation >= -5f && puff.Rotation <= 5f);
        volume.Box.ShouldBe((new Vector3(60f, 160f, 260f), new Vector3(174f, 264f, 350f)), "its radius of 20, twice");
    }

    /// <summary>
    /// Two alone: they start to trade at the first update, meet at the middle of a cosine, and have changed places in half to all of 10 / ( 9.9 +
    /// 0.1 ) seconds (`:373-374`, `:438-483`).
    /// </summary>
    [Test]
    public void Update_TwoPuffs_ChangePlacesAndStartAgain()
    {
        ClientEntityList list = Made(width: 20f, depth: 10f);
        ClientSmokeVolume volume = Smoke(list);
        List<float> shares = [];

        list.SimulateMapParticles(0.015625f);
        volume.Puffs.ShouldAllBe(static puff => puff.Share == 0f, "a trade begins at nothing");

        int frames = 0;

        while (volume.Puffs[1].Arrived < 0 && frames < 200)
        {
            list.SimulateMapParticles(0.015625f);
            shares.Add(volume.Puffs[0].Share);
            frames++;
        }

        (frames * 0.015625f).ShouldBeInRange(0.5f, 1.02f);
        shares.SkipLast(1).ShouldBe(shares.SkipLast(1).Order(), "always nearer");
        shares[^2].ShouldBeGreaterThan(0.95f);

        // A cosine: at half its time it is half way.
        shares[(frames / 2) - 1].ShouldBe(0.5f, 0.06f);

        // `:449-459` sets `m_Pos` alone, as cell 0 is looked at; cell 1 comes after it in the same frame and gives the puff in it its light and
        // fade (`:392-395`), and cell 0 does the frame after.
        volume.Puffs.Select(volume.PlaceOf).ShouldBe([volume.CellAt(1), volume.CellAt(0)]);
        (volume.Puffs[0].Home, volume.Puffs[0].Share, volume.Puffs[0].Arrived).ShouldBe((1, 0f, -1));
        (volume.Puffs[1].Home, volume.Puffs[1].Other, volume.Puffs[1].Share).ShouldBe((1, 0, shares[^2]), "its look is the way's last");

        // Cell 1 also asked cell 0 to trade again in that frame, so the next is already a step of the way back.
        list.SimulateMapParticles(0.015625f);
        (volume.Puffs[1].Home, volume.Puffs[1].Other, volume.Puffs[1].Arrived).ShouldBe((0, 1, -1));
        volume.Puffs[0].Other.ShouldBe(0, "and back");
        volume.Puffs[0].Share.ShouldBe(volume.Puffs[1].Share);
        volume.Puffs[0].Share.ShouldBeInRange(0.0001f, 0.01f);
    }

    /// <summary>A paused frame has no time (`gpGlobals->frametime` 0): it neither moves nor turns nor fades, however many there are.</summary>
    [Test]
    public void Update_APausedFrame_MovesNothing()
    {
        ClientEntityList list = Made();

        for (int frame = 0; frame < 40; frame++)
        {
            list.SimulateMapParticles(0.015625f);
        }

        List<(Vector3, float)> stood = Look();

        for (int frame = 0; frame < 5; frame++)
        {
            list.SimulateMapParticles(0f);
            Look().ShouldBe(stood);
        }

        list.SimulateMapParticles(0.015625f);
        Look().ShouldNotBe(stood, "the control");

        List<(Vector3, float)> Look() => [.. Smoke(list).Puffs.Select(puff => (Smoke(list).PlaceOf(puff), puff.Rotation))];
    }

    /// <summary>Each turns by its own factor of the speed, in degrees (`:554`), from its second frame on.</summary>
    [Test]
    public void Update_APuffAlone_TurnsAndStays()
    {
        ClientEntityList list = Made(width: 10f, depth: 10f);
        VolumePuff made = Smoke(list).Puffs.ShouldHaveSingleItem();

        list.SimulateMapParticles(0.0625f);
        Smoke(list).Puffs[0].ShouldBe(made, "the first frame");
        list.SimulateMapParticles(0.0625f);

        Smoke(list).Puffs[0].Rotation.ShouldBe(made.Rotation + (made.RotationFactor * 5f * 0.0625f * MathF.PI / 180f), 0.00001f);
        (Smoke(list).Puffs[0].Home, Smoke(list).Puffs[0].Share).ShouldBe((0, 0f));
    }

    /// <summary>The density goes to what a map's logic sets by the ramp a second (`:346-362`), and at nothing all stands still (`:364-367`, `:548`).</summary>
    [Test]
    public void Update_ItsDensitySetToNothing_FadesAndStops()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(null);
        Send(list, packets, table, Enter(10f, 10f));
        Smoke(list).Density.ShouldBe(0.5f, "whole from the start");

        Send(list, packets, table, new DecodedEntity(Volume, 1, 0, EntityUpdateType.Delta, [Float(6, "m_Density", 0f)]));
        list.SimulateMapParticles(0.0625f);
        list.SimulateMapParticles(0.0625f);
        Smoke(list).Density.ShouldBe(0.375f);

        for (int frame = 0; frame < 6; frame++)
        {
            list.SimulateMapParticles(0.0625f);
        }

        VolumePuff stood = Smoke(list).Puffs[0];
        list.SimulateMapParticles(0.0625f);
        (Smoke(list).Density, Smoke(list).Puffs[0]).ShouldBe((0f, stood));
    }

    /// <summary>Red highest in the sent color, by its proxy (`func_smokevolume.cpp:66-67`), unlike the dust's.</summary>
    [Test]
    public void Receive_ItsFields_AreItsColorsAndMaterial()
    {
        ClientSmokeVolume volume = Smoke(Made());

        volume.Colors.First.ShouldBe(new Vector3(1f, 0.2f, 0f));
        volume.Colors.Second.ShouldBe(Vector3.One);
        (volume.Material, volume.Radius, volume.Emissive).ShouldBe(("particle/particle_smokegrenade", 20f, false));
    }

    /// <summary>Cells no memory would hold are none; the engine asks for them.</summary>
    [TestCase(0.001f)]
    [TestCase(0f)]
    [TestCase(float.NaN)]
    public void DataChanged_CellsOfNoWidth_AreNone(float spacing) => Smoke(Made(spacing: spacing)).Puffs.ShouldBeEmpty();

    /// <summary>A checkpoint's copy goes on as the original does (D270).</summary>
    [Test]
    public void Copy_OfAListWithAVolume_GoesOnAsTheOriginal()
    {
        ClientEntityList list = Made();
        Run(list);

        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>());
        List<VolumePuff> then = [.. Smoke(list).Puffs];
        Run(list);

        Smoke(copy).Puffs.ShouldBe(then, "the original's frames are not the copy's");
        Run(copy);
        Smoke(copy).Puffs.ShouldBe(Smoke(list).Puffs);
        Smoke(copy).Puffs.ShouldNotBe(then, "the control: it moved");

        static void Run(ClientEntityList on)
        {
            for (int frame = 0; frame < 77; frame++)
            {
                on.SimulateMapParticles(0.015f);
            }
        }
    }

    private static ClientSmokeVolume Smoke(ClientEntityList list) => list.Get(Volume)!.SmokeVolume.ShouldNotBeNull();

    private static ClientEntityList Made(
        float width = 34f, float depth = 24f, float spacing = 10f, Func<float, float, float, bool>? solid = null)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(solid);

        Send(list, packets, table, Enter(width, depth, spacing));
        return list;
    }

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture(Func<float, float, float, bool>? solid)
    {
        ClientEntityList list = new(_ => true) { PointContents = _ => (x, y, z) => solid?.Invoke(x, y, z) == true ? 1 : 0 };
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSmokeVolume.ClassName);

        return (list, new ClientEntityPackets(list, _ => false), table);
    }

    private static void Send(ClientEntityList list, ClientEntityPackets packets, EntityStateTable table, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, Clock);
        list.ProcessOnDataChangedEvents(10f);
    }

    private static DecodedEntity Enter(float width, float depth, float spacing = 10f) => new(Volume, 1, 3, EntityUpdateType.Enter,
    [
        Of(0, "m_Color1", PropertyValue.FromInt(unchecked((int)0xFF3300FF)), SendPropType.Int),
        Of(1, "m_Color2", PropertyValue.FromInt(-1), SendPropType.Int),
        Of(2, "m_MaterialName", PropertyValue.FromString("particle/particle_smokegrenade"), SendPropType.String),
        Float(3, "m_ParticleDrawWidth", 40f),
        Float(4, "m_ParticleSpacingDistance", spacing),
        Float(5, "m_DensityRampSpeed", 1f),
        Float(6, "m_Density", 0.5f),
        Float(7, "m_RotationSpeed", 5f),
        Float(8, "m_MovementSpeed", 9.9f),
        Of(9, "m_vecMins", PropertyValue.FromVector(100f, 200f, 300f), SendPropType.Vector, "DT_CollisionProperty"),
        Of(10, "m_vecMaxs", PropertyValue.FromVector(100f + width, 200f + depth, 310f), SendPropType.Vector, "DT_CollisionProperty"),
    ]);

    private static DecodedProperty Float(int index, string name, float value) => Of(index, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientSmokeVolume.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}

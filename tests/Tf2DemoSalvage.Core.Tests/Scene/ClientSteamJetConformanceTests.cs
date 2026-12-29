using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_SteamJet` (`c_steamjet.cpp:138-523`), from the packet to its puffs a frame on (B990); the engine is quoted in <see cref="ClientSteamJet"/>.</summary>
public sealed class ClientSteamJetConformanceTests
{
    private const int Jet = 41;
    private const int Train = 12;
    private const string Entity = "DT_BaseEntity";
    private static readonly ClientFrameClock Clock = new(10f, 0.1f, 10f);

    /// <summary>On its first frame one puff, not yet moved: at the jet, along its forward, aside by `rand()` in the order right, up (`:304-325`).</summary>
    [Test]
    public void Update_TheFirstFrame_MakesOnePuffAtTheJet()
    {
        ClientEntityList list = Made(Whole);
        ClientEntityList stream = new(_ => true);

        list.SimulateMapParticles(0.0625f);

        SteamPuff puff = Steam(list).Puffs.ShouldHaveSingleItem();

        puff.Position.ShouldBe(new Vector3(100f, 200f, 300f));

        // Unturned: forward is +X, right −Y, up +Z.
        puff.Velocity.X.ShouldBe(64f);
        puff.Velocity.Y.ShouldBe(-stream.Rand(-8f, 8f), 0.0001f);
        puff.Velocity.Z.ShouldBe(stream.Rand(-8f, 8f), 0.0001f);
        (puff.Lifetime, puff.DieTime).ShouldBe((0f, 2f), "128 units at 64 a second");
        puff.Roll.ShouldBeInRange(0f, 360f);
        puff.RollDelta.ShouldBeInRange(-90f, 90f);
        list.RandState.ShouldBe(stream.RandState, "the rolls are the other stream's");
    }

    /// <summary>`forward = -right; right = forward` for an old `env_steamjet` (`:286-292`): turned to face +X's left, +Y.</summary>
    [Test]
    public void Update_AJetThatFacesLeft_BlowsToItsLeft()
    {
        ClientEntityList list = Made([.. Whole, Int(11, "m_bFaceLeft", 1)]);
        ClientEntityList stream = new(_ => true);

        list.SimulateMapParticles(0.0625f);

        SteamPuff puff = Steam(list).Puffs[0];

        puff.Velocity.Y.ShouldBe(64f, 0.0001f);
        puff.Velocity.X.ShouldBe(stream.Rand(-8f, 8f), 0.0001f, "its right is what was forward");
        Steam(list).Ramp.To.Y.ShouldBe(200f + 128f, 0.001f);
    }

    /// <summary>`m_uchStartSize` is a byte: 700 is 188 and 600 is 88, as `pd_watergate`'s tower has them.</summary>
    [Test]
    public void Update_AJetOfMoreThanAByte_MakesPuffsOfWhatIsLeft()
    {
        ClientEntityList list = Made([.. Whole.Where(static property => property.Index is not (2 or 3)), Float(2, "m_StartSize", 700f), Float(3, "m_EndSize", 600f)]);

        list.SimulateMapParticles(0.0625f);

        (Steam(list).Puffs[0].StartSize, Steam(list).Puffs[0].EndSize).ShouldBe(((byte)188, (byte)88));
        Steam(list).Size.ShouldBe((700f, 600f));
    }

    /// <summary>What a packet never says is as the constructor left it (`:138-155`): it steams, 26 a second, for two thirds of one.</summary>
    [Test]
    public void Receive_NothingSaid_IsWhatTheConstructorMade()
    {
        ClientEntityList list = Made([Of(0, "m_vecOrigin", PropertyValue.FromVector(0f, 0f, 0f), SendPropType.Vector, Entity)]);

        list.SimulateMapParticles(0.0625f);

        ClientSteamJet jet = Steam(list);
        SteamPuff puff = jet.Puffs[0];

        (jet.Emits, jet.HeatWave, jet.Material, jet.Size).ShouldBe((true, false, "particle/particle_smokegrenade", (10f, 25f)));
        (puff.Velocity.X, puff.StartSize, puff.EndSize, puff.RollDelta).ShouldBe((120f, (byte)10, (byte)25, 0f));
        puff.DieTime.ShouldBe(80f / 120f, 0.0001f);
        jet.Color.ShouldBe(((byte)255, (byte)255, (byte)255, (byte)255));
    }

    /// <summary>The material is chosen as it is made (`Start`, `:193-203`), and a rate that changes later changes nothing (`:205`).</summary>
    [Test]
    public void DataChanged_AnotherTypeAndRate_KeepsTheMaterialAndTheRateItWasMadeWith()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter([.. Whole.Where(static property => property.Index != 4), Float(4, "m_Rate", 1f), Int(9, "m_nType", 1)]));
        list.SimulateMapParticles(0.0625f);
        Steam(list).Material.ShouldBe("sprites/heatwave");

        Send(list, packets, table, Changed(Int(9, "m_nType", 0), Float(4, "m_Rate", 1000f)));
        list.SimulateMapParticles(0.0625f);

        (Steam(list).Material, Steam(list).HeatWave, Steam(list).Puffs.Count).ShouldBe(("sprites/heatwave", false, 1));
    }

    /// <summary>`pos += v·dt`, `roll += delta·dt` (`:456-457`), a puff made this frame too.</summary>
    [Test]
    public void Update_TheNextFrame_MovesAndRolls()
    {
        ClientEntityList list = Made(Whole);

        list.SimulateMapParticles(0.0625f);
        SteamPuff made = Steam(list).Puffs[0];
        list.SimulateMapParticles(0.0625f);

        Steam(list).Puffs[0].ShouldBe(made with
        {
            Lifetime = 0.0625f,
            Position = made.Position + (made.Velocity * 0.0625f),
            Roll = made.Roll + (made.RollDelta * 0.0625f),
        });
    }

    /// <summary>Turned off it makes no more, and what there is ends past its life, not at it (`:273`, `:450`).</summary>
    [Test]
    public void Update_TurnedOff_EmptiesPastALifetime()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter(Whole));
        list.SimulateMapParticles(0.0625f);

        Send(list, packets, table, Changed(Int(6, "m_bEmit", 0)));
        Run(list, 32);
        Steam(list).Puffs.ShouldHaveSingleItem().Lifetime.ShouldBe(2f, "exactly its life");
        Run(list, 1);
        Steam(list).Puffs.ShouldBeEmpty();
    }

    /// <summary>
    /// A jet the map turns on later starts with a puff at once, and makes them at its rate from there: `m_ParticleSpawn` is asked only while it
    /// steams (`:273-279`).
    /// </summary>
    [Test]
    public void Update_TurnedOnLater_StartsThen()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter([.. Whole.Where(static property => property.Index != 6), Int(6, "m_bEmit", 0)]));
        Run(list, 20);
        Steam(list).Puffs.ShouldBeEmpty();

        Send(list, packets, table, Changed(Int(6, "m_bEmit", 1)));
        Run(list, 1);

        Steam(list).Puffs.Count.ShouldBe(1);
    }

    /// <summary>
    /// Its light is sampled again only when it has moved or turned more than a tenth, and only as a puff is due (`:328`, `:467-474`); the color
    /// is the one it had then.
    /// </summary>
    [Test]
    public void Update_AJetOnATrain_SamplesItsLightAgainAsItMoves()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        table.SetClassName(2, "CFuncTrackTrain");
        Send(list, packets, table, new DecodedEntity(
            Train, ClassId: 2, SerialNumber: 5, EntityUpdateType.Enter, [Of(0, "m_vecOrigin", PropertyValue.FromVector(1000f, 0f, 0f), SendPropType.Vector, Entity)]));
        Send(list, packets, table, Enter([.. Whole, Of(12, "moveparent", PropertyValue.FromInt((5 << 11) | Train), SendPropType.Int, Entity), Int(13, "m_spawnflags", 1)]));

        Steam(list).Ramp.ShouldBe(new SteamRamp(
            new Vector3(1100f, 200f, 300f), new Vector3(1228f, 200f, 300f), new Vector3(1f, 0.6f, 0.2f), Emissive: true), "sampled as it was made");

        Move(1000.05f);
        list.SimulateMapParticles(0.0625f);
        Steam(list).Ramp.From.X.ShouldBe(1100f, "too little");

        Move(1050f);
        list.SimulateMapParticles(0f);
        Steam(list).Ramp.From.X.ShouldBe(1100f, "no puff was due");

        Run(list, 2);
        Steam(list).Ramp.From.X.ShouldBe(1150f);
        Steam(list).SortOrigin.X.ShouldBe(1050f, "the train's place (`baseparticleentity.cpp:96-101`)");

        void Move(float x)
        {
            ClientEntity train = list.Get(Train)!;

            train.Origin[0] = x;
        }
    }

    /// <summary>
    /// `SetBBox( origin, origin + forward · speed )` as a puff is due (`:296-300`), wider by the larger size (`:180`). It ends the box's own updates
    /// for good (`particlemgr.h:376`, `particlemgr.cpp:538-544`), so it stands once the jet is off too, wherever its puffs are.
    /// </summary>
    [Test]
    public void Box_SteamingAndTurnedOff_IsTheJetsUntilTheNextPuffIsDue()
    {
        (Vector3, Vector3) jets = (new Vector3(91f, 191f, 291f), new Vector3(173f, 209f, 309f));
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter([.. Whole.Where(static property => property.Index != 4), Float(4, "m_Rate", 1f)]));
        Run(list, 5);
        Steam(list).Box.ShouldBe(jets);

        // Its place moves at once, its box with the next puff.
        list.Get(Jet)!.Origin[0] = 150f;
        Run(list, 1);
        Steam(list).Box.ShouldBe(jets, "none was due");
        Run(list, 16);
        Steam(list).Box.ShouldBe((new Vector3(141f, 191f, 291f), new Vector3(223f, 209f, 309f)));

        Send(list, packets, table, Changed(Int(6, "m_bEmit", 0)));
        (Vector3, Vector3) stood = Steam(list).Box;
        Run(list, 20);
        Steam(list).Box.ShouldBe(stood);
        Steam(list).Puffs.Max(static puff => puff.Position.X).ShouldBeGreaterThan(223f, "the control: one is out of it");
    }

    /// <summary>One of no speed and no length: 0 / 0 is no life, not one that is not a number (above Valve).</summary>
    [Test]
    public void DataChanged_NoSpeedAndNoLength_EndsItsPuffsAtOnce()
    {
        ClientEntityList list = Made([Float(1, "m_Speed", 0f), Float(4, "m_Rate", 10f), Float(5, "m_JetLength", 0f)]);

        Run(list, 1);
        Steam(list).Puffs.Count.ShouldBe(1, "its first frame ages nothing");
        Run(list, 19);
        Steam(list).Puffs.ShouldBeEmpty();
    }

    /// <summary>`UpdateAllEffects` cuts a frame to a tenth of a second (`particlemgr.cpp:1938-2024`).</summary>
    [Test]
    public void Update_AFrameOfHalfASecond_IsATenth()
    {
        ClientEntityList list = Made([.. Whole.Where(static property => property.Index != 4), Float(4, "m_Rate", 1f)]);

        list.SimulateMapParticles(0.5f);
        list.SimulateMapParticles(0.5f);

        Steam(list).Puffs.ShouldHaveSingleItem().Lifetime.ShouldBe(0.1f);
    }

    /// <summary>A paused frame has no time: no puff is made or moved.</summary>
    [Test]
    public void Update_APausedFrame_MakesAndMovesNothing()
    {
        ClientEntityList list = Made(Whole);
        Run(list, 20);
        List<SteamPuff> stood = [.. Steam(list).Puffs];

        for (int frame = 0; frame < 5; frame++)
        {
            list.SimulateMapParticles(0f);
        }

        Steam(list).Puffs.ShouldBe(stood);
        Run(list, 1);
        Steam(list).Puffs.ShouldNotBe(stood, "the control");
    }

    /// <summary>A jet that leaves gives its puffs back to the 2,048 every effect of its kind shares, and past them it makes none.</summary>
    [Test]
    public void Update_AJetThatFillsTheRoomAndLeaves_LeavesItForAnother()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        table.SetClassName(2, "CFuncTrackTrain");
        Send(list, packets, table, new DecodedEntity(Train, ClassId: 2, SerialNumber: 5, EntityUpdateType.Enter, []));
        Send(list, packets, table, Enter([.. Whole.Where(static property => property.Index != 4), Float(4, "m_Rate", float.PositiveInfinity)]));
        list.SimulateMapParticles(0.0625f);

        (Steam(list).Puffs.Count, list.ParticleRoom()).ShouldBe((2048, 0));

        // Two draws a puff, and none for those there was no room for.
        ClientEntityList stream = new(_ => true);

        for (int draw = 0; draw < 2 * 2048; draw++)
        {
            _ = stream.Rand(-8f, 8f);
        }

        list.RandState.ShouldBe(stream.RandState);

        list.Remove(Train);
        list.ParticleRoom().ShouldBe(0, "counted again once anything left");
        list.Remove(Jet);
        list.ParticleRoom().ShouldBe(2048);
    }

    /// <summary>A checkpoint's copy goes on as the original does, its rolls too (D270).</summary>
    [Test]
    public void Copy_OfAListWithAJet_GoesOnAsTheOriginal()
    {
        ClientEntityList list = Made(Whole);
        Run(list, 20);

        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>());
        List<SteamPuff> then = [.. Steam(list).Puffs];
        Run(list, 20);

        Steam(copy).Puffs.ShouldBe(then, "the original's frames are not the copy's");
        Run(copy, 20);
        Steam(copy).Puffs.ShouldBe(Steam(list).Puffs);
        Steam(copy).Puffs.ShouldNotBe(then, "the control: it moved");
    }

    private static void Run(ClientEntityList list, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            list.SimulateMapParticles(0.0625f);
        }
    }

    private static ClientSteamJet Steam(ClientEntityList list) => list.Get(Jet)!.SteamJet.ShouldNotBeNull();

    private static ClientEntityList Made(IReadOnlyList<DecodedProperty> properties)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(list, packets, table, Enter(properties));
        return list;
    }

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture()
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSteamJet.ClassName);

        return (list, new ClientEntityPackets(list, _ => false, protocol: 24), table);
    }

    private static void Send(ClientEntityList list, ClientEntityPackets packets, EntityStateTable table, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, Clock);
        list.ProcessOnDataChangedEvents(10f);
    }

    /// <summary>At (100, 200, 300), unturned: 128 units at 64 a second, ten puffs a second.</summary>
    private static readonly DecodedProperty[] Whole =
    [
        Float(0, "m_SpreadSpeed", 8f),
        Float(1, "m_Speed", 64f),
        Float(2, "m_StartSize", 9f),
        Float(3, "m_EndSize", 4f),
        Float(4, "m_Rate", 10f),
        Float(5, "m_JetLength", 128f),
        Int(6, "m_bEmit", 1),
        Float(7, "m_flRollSpeed", 90f),
        Of(8, "m_clrRender", PropertyValue.FromInt(unchecked((int)0xFF3399FF)), SendPropType.Int, Entity),
        Of(10, "m_vecOrigin", PropertyValue.FromVector(100f, 200f, 300f), SendPropType.Vector, Entity),
    ];

    private static DecodedEntity Enter(IReadOnlyList<DecodedProperty> properties) => new(Jet, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter, properties);

    private static DecodedEntity Changed(params DecodedProperty[] properties) => new(Jet, 1, 0, EntityUpdateType.Delta, properties);

    private static DecodedProperty Int(int index, string name, int value) => Of(index, name, PropertyValue.FromInt(value), SendPropType.Int);

    private static DecodedProperty Float(int index, string name, float value) => Of(index, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientSteamJet.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}

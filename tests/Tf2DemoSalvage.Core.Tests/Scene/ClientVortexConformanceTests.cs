using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A Halloween boss's portal (`teleport_vortex.cpp`), B1399.</summary>
/// <remarks>Quoted with <see cref="ClientVortex"/>.</remarks>
public sealed class ClientVortexConformanceTests
{
    private const int Vortex = 50, Me = 1, Made = 100, Open = 3, AbsOrigin = 0;
    private const float Interval = 0.015f;

    /// <summary>By its state, once: what it glows, what is heard, and the book's pages where there is a book. Helltower's is the same by another table.</summary>
    [TestCase("CTeleportVortex", "DT_TeleportVortex", 1, "eyeboss_tp_vortex", "Halloween.TeleportVortex.EyeballMovedVortex", 0)]
    [TestCase("CTeleportVortex", "DT_TeleportVortex", 2, "eyeboss_aura_angry", "Halloween.TeleportVortex.EyeballDiedVortex", Open)]
    [TestCase("CHightower_TeleportVortex", "DT_Hightower_TeleportVortex", 1, "eyeboss_tp_vortex", "Halloween.TeleportVortex.EyeballMovedVortex", 0)]
    [TestCase("CTeleportVortex", "DT_TeleportVortex", 0, null, null, 0)]
    public void DataChanged_APortalsState_GlowsSoundsAndOpensTheBookOnce(string className, string table, int state, string? system, string? sound, int sequence)
    {
        Client client = new(className, table);
        client.Send(Made, state);
        client.Send(Made + 10, state);

        client.List.Particles.Created.Select(static made => (made.System, made.DamageType, made.Origin))
            .ShouldBe(system is null ? [] : [(system, AbsOrigin, (5f, 6f, 7f))]);
        client.List.OwnSounds.Where(static heard => heard.Weapon == Vortex).Select(static heard => heard.Script).ShouldBe(sound is null ? [] : [sound]);
        client.Entity.Sequence.ShouldBe(sequence);
    }

    /// <summary>The server sends a rate of 0 once; a later packet without it leaves the client's own 1, and the prop drawn moves with the book.</summary>
    [Test]
    public void Send_ALaterPacketWithoutARate_LeavesTheBookPlaying()
    {
        Client client = new("CTeleportVortex", "DT_TeleportVortex");
        client.Send(Made, 2, rate: 0f);
        PlacedAt before = client.Entity.Placement;
        client.Send(Made + 20, 2);

        client.Entity.PlaybackRate.ShouldBe(1f);
        client.Entity.Placement.ShouldNotBe(before, "its root has gone on");
    }

    /// <summary>The book comes up from 500 below in half a second and goes down in the last of its five, and bobs by the clock.</summary>
    [TestCase(0f, -500f)]
    [TestCase(0.25f, -250f)]
    [TestCase(0.5f, 0f)]
    [TestCase(2.5f, 0f)]
    [TestCase(4.75f, -250f)]
    [TestCase(6f, -500f)]
    public void Think_TheBook_RisesAndSinks(float seconds, float below)
    {
        Client client = new("CTeleportVortex", "DT_TeleportVortex");
        client.Send(Made, 2);
        float curtime = (Made * Interval) + seconds;

        client.List.PerformThinkFunctions(curtime, Interval, Made);

        Vector3 at = client.Entity.Placed(new ScenePose()).Root!.Value.At;
        (at.X, at.Y).ShouldBe((5f, 0f));
        at.Z.ShouldBe((5f * MathF.Sin(2f * curtime)) + below, 0.01f);
    }

    /// <summary>It looks at the local player while he lives, and by its own animation else.</summary>
    [TestCase(105f, 6f, 7f, 0, 1f, 0f, 0f)]
    [TestCase(5f, 106f, 7f, 0, 0f, 1f, 0f)]
    [TestCase(5f, 6f, 107f, 0, 0f, 0f, 1f)]
    [TestCase(105f, 6f, 7f, 1, null, null, null)]
    [TestCase(5f, 6f, 7f, 0, null, null, null)]
    public void Think_TheBook_FacesTheLivingLocalPlayer(float x, float y, float z, int lifeState, float? toX, float? toY, float? toZ)
    {
        Client client = new("CTeleportVortex", "DT_TeleportVortex");
        ClientEntity me = client.List.Create(Me);
        me.IsPlayer = true;
        me.LifeState = lifeState;
        (me.Origin[0], me.Origin[1], me.Origin[2]) = (x, y, z);

        client.Send(Made, 2);

        Quaternion? turn = client.Entity.Vortex!.Root!.Value.Turn;

        if (toX is null)
        {
            turn.ShouldBeNull();
            return;
        }

        Vector3.Distance(Vector3.Transform(Vector3.UnitX, turn!.Value), new Vector3(toX.Value, toY!.Value, toZ!.Value)).ShouldBeLessThan(0.0001f);
        Vector3.Transform(Vector3.UnitY, turn.Value).Z.ShouldBe(0f, 0.0001f, "no roll");
    }

    /// <summary>Its glow stops as it goes.</summary>
    [Test]
    public void Removed_APortal_StopsItsGlow()
    {
        Client client = new("CTeleportVortex", "DT_TeleportVortex");
        client.Send(Made, 1);
        client.List.FrameTick = Made + 9;

        client.Entity.Vortex!.Removed(client.List, client.Entity);

        client.List.Particles.CreatedStops.ShouldBe([Made + 9]);
    }

    private sealed class Client
    {
        private const int Serial = 6, ModelIndex = 9;

        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly string _declared;
        private bool _made;

        public Client(string className, string declared)
        {
            ModelFacts facts = new([false, false, false, false], StaticProp: false, SequenceLoops: null)
            {
                LookupSequence = static name => name == "flip_stimulated" ? Open : -1,
            };
            List = new ClientEntityList(static _ => true, _ => facts) { LocalPlayer = Me };
            ModelPrecache models = new();
            models.Replace([new StringTableEntry(ModelIndex, "models/props_halloween/bombonomicon.mdl", [])]);
            _packets = new ClientEntityPackets(List, static _ => false, animating: static _ => true, models: models, protocol: 24);
            _table.SetClassName(ModelIndex, className);
            _declared = declared;
        }

        public ClientEntityList List { get; }

        public ClientEntity Entity => List.Get(Vortex)!;

        /// <summary>A packet, its data's change, and the think of its frame.</summary>
        public void Send(int tick, int state, float? rate = null)
        {
            List<DecodedProperty> properties =
            [
                Of(0, "DT_BaseEntity", "m_nModelIndex", PropertyValue.FromInt(ModelIndex), SendPropType.Int),
                Of(1, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(5f, 6f, 7f), SendPropType.Vector),
                Of(2, _declared, "m_iState", PropertyValue.FromInt(state), SendPropType.Int),
            ];

            if (rate is { } value)
            {
                properties.Add(Of(3, "DT_BaseAnimating", "m_flPlaybackRate", PropertyValue.FromFloat(value), SendPropType.Float));
            }

            DecodedEntity sent = new(Vortex, ModelIndex, Serial, _made ? EntityUpdateType.Delta : EntityUpdateType.Enter, properties);
            _made = true;

            float curtime = tick * Interval;
            _table.Apply(sent);
            List.FrameTick = tick;
            _packets.Apply([sent], _table, new ClientFrameClock(curtime, 0.1f, curtime));
            List.ProcessOnDataChangedEvents(curtime);
            List.PerformThinkFunctions(curtime, Interval, tick);
        }

        private static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
            new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}

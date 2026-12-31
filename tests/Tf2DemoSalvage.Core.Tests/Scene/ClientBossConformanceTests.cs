using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What TF2's client gives Halloween's bosses by itself (`tf/halloween/c_headless_hatman.cpp`, `c_eyeball_boss.cpp`, `c_merasmus.cpp`, B1343).</summary>
/// <remarks>Quoted with <see cref="ClientBoss"/>.</remarks>
public sealed class ClientBossConformanceTests
{
    private const int Boss = 50, Red = 2, Blue = 3, Halloween = 5;
    private const int AbsOrigin = 0, AbsOriginFollow = 1, PointFollow = 4;
    private const int LeftEye = 3, RightEye = 4, Hand = 5, Head = 6;

    /// <summary>A second after he comes, and once.</summary>
    [Test]
    public void Think_TheHorsemann_GlowsASecondAfterHeComes()
    {
        Client client = new("CHeadlessHatman");
        client.Send(100, Halloween);
        client.Send(166, Halloween);
        client.Made.ShouldBeEmpty("0.99 of a second");

        client.Send(167, Halloween);
        client.Send(400, Halloween);

        client.Made.Select(static made => (made.System, made.DamageType, made.Attachment, made.Tick)).ShouldBe(
        [
            ("halloween_boss_eye_glow", PointFollow, LeftEye, 167), ("halloween_boss_eye_glow", PointFollow, RightEye, 167),
            ("ghost_pumpkin", AbsOriginFollow, -1, 167),
        ]);
        client.Made.ShouldAllBe(static made => made.WhoeverWatches);
    }

    /// <summary>His step is heard and seen where he stands; no other event does anything, nor any of Monoculus's.</summary>
    [TestCase("CHeadlessHatman", 7001, 1)]
    [TestCase("CHeadlessHatman", 7002, 0)]
    [TestCase("CEyeballBoss", 7001, 0)]
    public void AnimationEvent_ABossesStep_IsHeardAndSeen(string className, int fired, int steps)
    {
        Client client = new(className);
        client.Send(100, Red);
        int before = client.Made.Count;

        client.Entity.Boss!.FireEvent(client.List, client.Entity, fired);

        client.List.OwnSounds.Count(static heard => heard is { Weapon: Boss, Script: "Halloween.HeadlessBossFootfalls", FromWeapon: true }).ShouldBe(steps);
        client.Made.Skip(before).Select(static made => (made.System, made.DamageType, made.Origin))
            .ShouldBe(steps == 0 ? [] : [("halloween_boss_foot_impact", AbsOrigin, (5f, 6f, 7f))]);
        client.Entity.Boss.KeepsEvents.ShouldBeTrue();
    }

    [TestCase(Red, new[] { "eyeboss_team_red" })]
    [TestCase(Blue, new[] { "eyeboss_team_blue" })]
    [TestCase(Halloween, new[] { "ghost_pumpkin", "eyeboss_aura_calm" })]
    public void DataChanged_Monoculus_HasHisTeamsAura(int team, string[] systems)
    {
        Client client = new("CEyeballBoss");
        client.Send(100, team, ("m_attitude", 2));

        client.Made.Select(static made => made.System).ShouldBe(systems);
    }

    /// <summary>The map's own changes with his mood; a spell's, of a team, does not (`:125`).</summary>
    [TestCase(Halloween, new[] { "ghost_pumpkin", "eyeboss_aura_calm", "eyeboss_aura_angry", "eyeboss_aura_grumpy", "eyeboss_aura_calm" })]
    [TestCase(Red, new[] { "eyeboss_team_red" })]
    public void DataChanged_MonoculussMood_ChangesTheAuraOfTheMapsOwn(int team, string[] systems)
    {
        Client client = new("CEyeballBoss");
        client.Send(100, team);
        client.Send(110, team, ("m_attitude", 2));
        client.Send(120, team, ("m_attitude", 2));
        client.Send(130, team, ("m_attitude", 1));
        client.Send(140, team, ("m_attitude", 0));

        client.Made.Select(static made => made.System).ShouldBe(systems);

        if (team == Halloween)
        {
            client.Stops.ShouldBe([null, 110, 130, 140, null]);
        }
    }

    /// <summary>
    /// His own angles, not the server's: from ahead, by three times a frame's seconds of the way to what he looks at; the pupil by how far that is to his
    /// right and up of where he looked before.
    /// </summary>
    [Test]
    public void Think_Monoculus_TurnsHimselfTowardWhatHeLooksAt()
    {
        Client client = new("CEyeballBoss") { LookAt = (5f, 1006f, 7f) };
        client.Send(100, Halloween, 0.1f);

        // Ahead + 0.3 to his left: atan( 0.3 ).
        client.Entity.Angles[1].ShouldBe(16.699f, 0.001f);
        client.Entity.Angles[0].ShouldBe(0f, 0.001f);

        // -50 × -1, of -50 to 50; nothing up or down.
        client.Entity.PoseParameters[0].ShouldBe(1f, 0.001f);
        client.Entity.PoseParameters[1].ShouldBe(0.5f, 0.001f);

        for (int tick = 101; tick < 200; tick++)
        {
            client.Send(tick, Halloween, 0.1f);
        }

        client.Entity.Angles[1].ShouldBe(90f, 0.1f);
        client.Entity.PoseParameters[0].ShouldBe(0.5f, 0.02f);
        client.Placed.PoseParameters.Count.ShouldBe(2, "more than the server sent");
        client.Placed.Yaw.ShouldBe(client.Entity.Angles[1]);

        // A pause puts everything where it was last received, and he faces as he did.
        client.List.HoldPaused(3f);
        client.Entity.Angles[1].ShouldBe(90f, 0.1f);
        client.List.ReleasePaused().ShouldBeTrue();
    }

    /// <summary>What he looks at above him turns his pupil and then him; with his own middle to look at he stays.</summary>
    [TestCase(1006f, -16.699f, 0f)]
    [TestCase(7f, 0f, 0.5f)]
    public void Think_MonoculusLookingUp_PitchesHisWay(float height, float pitch, float pupil)
    {
        Client client = new("CEyeballBoss") { LookAt = (5f, 6f, height) };
        client.Send(100, Halloween, 0.1f);

        client.Entity.Angles[0].ShouldBe(pitch, 0.001f);
        client.Entity.PoseParameters[1].ShouldBe(pupil, 0.001f);
    }

    /// <summary>A skeleton's head is as large as its own table says (`c_zombie.cpp:13-15`, `:32-38`).</summary>
    [Test]
    public void BoneScales_ASkeletons_AreItsOwnTables()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(3, "CZombie");
        table.Apply(new DecodedEntity(Boss, 3, 6, EntityUpdateType.Enter, [Client.Of(0, "DT_Zombie", "m_flHeadScale", PropertyValue.FromFloat(2f), SendPropType.Float)]));

        table.TryGet(Boss, out EntityState? skeleton).ShouldBeTrue();
        skeleton.BoneScales().Head.ShouldBe(2f);
    }

    /// <summary>The destructors stop what runs.</summary>
    [Test]
    public void Removed_ABossWithEffects_StopsThem()
    {
        Client client = new("CMerasmus");
        client.Send(100, Halloween, ("m_bRevealed", 1), ("m_bStunned", 1));
        client.List.FrameTick = 120;

        client.List.Remove(Boss);

        client.Stops.ShouldBe([120, 120]);
    }

    [Test]
    public void DataChanged_Merasmus_HasWhatHeDoes()
    {
        Client client = new("CMerasmus");
        client.Send(100, Halloween);
        client.Made.ShouldBeEmpty("the control");
        client.Placed.Skin.ShouldBe(1);

        client.Send(110, Halloween, ("m_bRevealed", 1));
        client.Send(120, Halloween, ("m_bRevealed", 1), ("m_bIsDoingAOEAttack", 1));
        client.Placed.Skin.ShouldBe(0);
        client.Send(130, Halloween, ("m_bStunned", 1));
        client.Placed.Skin.ShouldBe(0);
        client.Send(140, Halloween);

        client.Made.Select(static made => (made.System, made.DamageType, made.Attachment, made.Ahead, made.Tick)).ShouldBe(
        [
            ("merasmus_ambient_body", AbsOriginFollow, -1, 0f, 110), ("merasmus_book_attack", PointFollow, Hand, 16f, 120),
            ("merasmus_dazed", PointFollow, Head, 0f, 130),
        ]);
        client.Stops.ShouldBe([130, 130, 140]);
        client.Placed.Skin.ShouldBe(1);
        client.Entity.Boss!.KeepsEvents.ShouldBeFalse();
    }

    private sealed class Client
    {
        private const int Serial = 6, ModelIndex = 9;

        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private bool _made;

        public Client(string className)
        {
            ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
            {
                LookupAttachment = static name => name switch { "lefteye" => LeftEye, "righteye" => RightEye, "effect_hand_R" => Hand, "head" => Head, _ => 0 },
                AttachmentCount = Head,
                PoseParameters = [new ModelPoseParameter("left_right", -50f, 50f, 0f), new ModelPoseParameter("up_down", -50f, 50f, 0f)],
            };
            List = new ClientEntityList(static _ => true, _ => facts);
            ModelPrecache models = new();
            models.Replace([new StringTableEntry(ModelIndex, "models/bots/boss.mdl", [])]);
            _packets = new ClientEntityPackets(List, static _ => false, animating: static _ => true, models: models, protocol: 24);
            _table.SetClassName(ModelIndex, className);
        }

        public ClientEntityList List { get; }

        public (float X, float Y, float Z) LookAt { get; init; }

        public ClientEntity Entity => List.Get(Boss)!;

        /// <summary>He as he is drawn.</summary>
        public ScenePose Placed => Entity.Placed(new ScenePose());

        public IReadOnlyList<SceneEffectDispatch> Made => List.Particles.Created;

        public IReadOnlyList<int?> Stops => List.Particles.CreatedStops;

        public void Send(int tick, int team, params (string Name, int Value)[] fields) => Send(tick, team, 0.015f, fields);

        /// <summary>A packet, its data's change, and the think of its frame.</summary>
        public void Send(int tick, int team, float frameTime, params (string Name, int Value)[] fields)
        {
            string[] named = ["m_attitude", "m_bRevealed", "m_bIsDoingAOEAttack", "m_bStunned"];
            List<DecodedProperty> properties =
            [
                Of(0, "DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(team), SendPropType.Int),
                Of(1, "DT_BaseEntity", "m_nModelIndex", PropertyValue.FromInt(ModelIndex), SendPropType.Int),
                Of(2, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(5f, 6f, 7f), SendPropType.Vector),
                Of(8, "DT_BaseEntity", "m_angRotation", PropertyValue.FromVector(11f, 200f, 0f), SendPropType.Vector),
                Of(3, "DT_EyeballBoss", "m_lookAtSpot", PropertyValue.FromVector(LookAt.X, LookAt.Y, LookAt.Z), SendPropType.Vector),
                .. named.Select((name, at) => Of(
                    4 + at, at == 0 ? "DT_EyeballBoss" : "DT_Merasmus", name,
                    PropertyValue.FromInt(fields.FirstOrDefault(field => field.Name == name).Value), SendPropType.Int)),
            ];
            DecodedEntity sent = new(Boss, ModelIndex, Serial, _made ? EntityUpdateType.Delta : EntityUpdateType.Enter, properties);
            _made = true;

            float curtime = tick * 0.015f;
            _table.Apply(sent);
            List.FrameTick = tick;
            _packets.Apply([sent], _table, new ClientFrameClock(curtime, 0.1f, curtime));
            List.ProcessOnDataChangedEvents(curtime);

            // Which leaves him at the server's angles before he thinks.
            List.InterpolateServerEntities(new ClientFrameClock(curtime, 0f, curtime), interpolate: true, extrapolate: false);
            List.PerformThinkFunctions(curtime, frameTime, tick);
        }

        public static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
            new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}

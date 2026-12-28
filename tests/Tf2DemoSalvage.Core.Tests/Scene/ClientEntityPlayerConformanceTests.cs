using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What a player's receive leaves for its anim state (D283 step 6, group A players, step 1): `C_TFPlayer`'s constructor adds
/// `m_angEyeAngles` with `m_iv_angEyeAngles` as a `LATCH_SIMULATION_VAR` (`c_tf_player.cpp:3864`, `:3874`), and the inputs
/// `CTFPlayerAnimState::Update` reads are the received fields: `m_fFlags`, `m_nWaterLevel`, `m_iClass`, `m_hActiveWeapon`
/// and the conditions.
/// </summary>
public sealed class ClientEntityPlayerConformanceTests
{
    private const int Player = 3;
    private const int Weapon = 70;
    private const int Serial = 5;
    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static DecodedProperty Property(int index, string table, string name, PropertyValue value, SendPropType type = SendPropType.Int) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);

    private static DecodedProperty EyeYaw(float yaw) =>
        Property(0, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(yaw), SendPropType.Float);

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture(bool player)
    {
        ClientEntityList list = new(_ => true);
        return (list, new ClientEntityPackets(list, _ => false, animating: _ => true, player: _ => player), new EntityStateTable(EntityBaselines.None));
    }

    private static void Send(ClientEntityPackets packets, EntityStateTable table, ClientFrameClock clock, params DecodedEntity[] entities)
    {
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, clock);
    }

    [Test]
    public void Apply_APlayersEyeAngles_LatchIntoTheirOwnHistory()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(player: true);
        Send(packets, table, Clock, new DecodedEntity(Player, 1, Serial, EntityUpdateType.Enter, [EyeYaw(10f)]));
        ClientEntity entity = list.Get(Player)!;

        // A simulation var latches only when the origin, the angles or the simulation time moved (`c_baseentity.cpp`
        // `PostDataUpdate`), so the eyes turn as the player steps.
        DecodedProperty moved = Property(1, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(1f, 0f, 0f), SendPropType.Vector);
        Send(packets, table, Clock with { CurTime = 2f }, new DecodedEntity(Player, 1, 0, EntityUpdateType.Delta, [EyeYaw(20f), moved]));

        InterpolatedVar watcher = entity.WatcherOf(entity.EyeAngles).ShouldNotBeNull();
        (watcher.Angles, watcher.Count, watcher.ValuesAt(0)[1], watcher.ValuesAt(1)[1]).ShouldBe((true, 4, 20f, 10f));
    }

    [Test]
    public void Apply_AnEntityThatIsNoPlayer_HasNoEyeAngleHistory()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(player: false);

        Send(packets, table, Clock, new DecodedEntity(Player, 1, Serial, EntityUpdateType.Enter, [EyeYaw(10f)]));

        ClientEntity entity = list.Get(Player)!;
        entity.WatcherOf(entity.EyeAngles).ShouldBeNull();
    }

    [Test]
    public void Apply_APlayer_TakesTheAnimStatesInputs()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(player: true);
        Send(packets, table, Clock, new DecodedEntity(Weapon, 1, Serial, EntityUpdateType.Enter, []));

        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Property(0, "DT_BasePlayer", "m_fFlags", PropertyValue.FromInt(3)),
                    Property(1, "DT_TFPlayer", "m_nWaterLevel", PropertyValue.FromInt(2)),
                    Property(2, "DT_TFPlayerClassShared", "m_iClass", PropertyValue.FromInt(6)),
                    Property(3, "DT_BaseCombatCharacter", "m_hActiveWeapon", PropertyValue.FromInt(Weapon | (Serial << 11))),
                    Property(4, "DT_TFPlayerShared", "m_nPlayerCond", PropertyValue.FromInt(1 << 7)),
                    Property(5, "DT_TFPlayerShared", "m_nPlayerCondEx3", PropertyValue.FromInt(1 << 18)),
                ]));

        ClientEntity entity = list.Get(Player)!;
        (entity.Flags, entity.WaterLevel, entity.PlayerClass, entity.ActiveWeapon, entity.Conditions)
            .ShouldBe((3, 2, 6, (int?)Weapon, new PlayerConditions(1 << 7, 0, 0, 1 << 18, 0)));
    }

    /// <summary>
    /// The unpack writes only the properties an update carries (`c_baseentity.cpp:2164-2167`), so the parity the client's own
    /// `ResetSequenceInfo` bumped (`c_baseanimating.cpp:5574`) survives an update without `m_nNewSequenceParity`, and one
    /// that carries it overwrites the bump.
    /// </summary>
    [TestCase(false, 5)]
    [TestCase(true, 6)]
    public void Apply_AClientBumpedParity_SurvivesUnlessTheUpdateCarriesOne(bool carried, int expected)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(player: true);
        Send(packets, table, Clock, new DecodedEntity(Player, 1, Serial, EntityUpdateType.Enter, [Parity(4)]));
        list.Get(Player)!.NewSequenceParity = 5;

        DecodedProperty team = Property(1, "DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(2));
        Send(packets, table, Clock, new DecodedEntity(Player, 1, 0, EntityUpdateType.Delta, carried ? [Parity(6), team] : [team]));

        list.Get(Player)!.NewSequenceParity.ShouldBe(expected);
    }

    /// <summary>
    /// The `C_TFPlayer` members `CPrediction` reads to run his movement (`tf_gamemovement.cpp`, `gamemovement.cpp`), received
    /// as the unpack writes them (D283 group G): each from its own send prop, the handles through their serial as `Get()`
    /// resolves them, and `DT_Local`'s fields together.
    /// </summary>
    [Test]
    public void Apply_APlayersMovementFields_ReachHisClientEntity()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(player: true);
        DecodedProperty Number(int index, string from, string name, float value) =>
            Property(index, from, name, PropertyValue.FromFloat(value), SendPropType.Float);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(Weapon, 2, Serial, EntityUpdateType.Enter, []),
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Number(1, "DT_BasePlayer", "m_flMaxspeed", 300f),
                    Number(2, "DT_BaseEntity", "m_flGravity", 0.5f),
                    Number(3, "DT_TFPlayerShared", "m_flHypeMeter", 25f),
                    Property(4, "DT_TFPlayerShared", "m_nPlayerState", PropertyValue.FromInt(1)),
                    Number(5, "DT_LocalPlayerExclusive", "m_vecViewOffset[2]", 68f),
                    Property(6, "DT_TFPlayerShared", "m_iMovementStunAmount", PropertyValue.FromInt(40)),
                    Number(7, "DT_TFPlayer", "m_flCurrentTauntMoveSpeed", 100f),
                    Number(8, "DT_TFPlayer", "m_flVehicleReverseTime", 3f),
                    Property(9, "DT_TFPlayer", "m_hItem", PropertyValue.FromInt(Weapon | (Serial << 11))),
                    Property(10, "DT_TFPlayer", "m_hGrapplingHookTarget", PropertyValue.FromInt(Weapon | ((Serial + 1) << 11))),
                    Number(11, "DT_Local", "m_flDucktime", 200f),
                    Property(12, "DT_Local", "m_bDucked", PropertyValue.FromInt(1)),
                    Number(13, "DT_TFPlayerShared", "m_flMovementStunTime", 2.5f),
                    Property(14, "DT_TFPlayerShared", "m_iMovementStunParity", PropertyValue.FromInt(3)),
                    Property(15, "DT_TFPlayerShared", "m_nDisguiseTeam", PropertyValue.FromInt(2)),
                ]));

        ClientEntity entity = list.Get(Player)!;
        (entity.MaxSpeed, entity.Gravity, entity.HypeMeter, entity.PlayerState, entity.ViewOffsetZ, entity.MovementStunAmount)
            .ShouldBe((300f, 0.5f, 25f, 1, 68f, 40));
        (entity.CurrentTauntMoveSpeed, entity.VehicleReverseTime, entity.HeldItem, entity.GrapplingHookTarget)
            .ShouldBe((100f, 3f, Weapon, null));
        (entity.Movement?.DuckTime, entity.Movement?.Ducked, entity.MovementStunTime, entity.MovementStunParity, entity.DisguiseTeam)
            .ShouldBe((200f, true, 2.5f, 3, 2));
    }

    private static DecodedProperty Parity(int parity) =>
        Property(0, "DT_BaseAnimating", "m_nNewSequenceParity", PropertyValue.FromInt(parity));

    private static DecodedProperty LocalVelocity(int index, float x) =>
        Property(index, "DT_LocalPlayerExclusive", $"m_vecVelocity[{index - 20}]", PropertyValue.FromFloat(x), SendPropType.Float);

    /// <summary>
    /// `C_BaseEntity::EstimateAbsVelocity` (`c_baseentity.cpp:5852-5864`): the local player's is `GetAbsVelocity()`, the
    /// networked `m_vecVelocity` (`c_baseplayer.cpp:242-244`); anyone else's is the origin history's smooth derivative,
    /// which for a player that never moved is zero whatever velocity the wire carried for him.
    /// </summary>
    [TestCase(Local, 3f, 4f)]
    [TestCase(Player, 0f, 0f)]
    public void EstimateAbsVelocity_TheLocalPlayerAndAnother_ReceivedOrDerived(int index, float x, float y)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(packets, table, Clock, new DecodedEntity(index, 1, Serial, EntityUpdateType.Enter, [LocalVelocity(20, 3f), LocalVelocity(21, 4f)]));

        list.EstimateAbsVelocity(list.Get(index)!, Clock).ShouldBe((x, y, 0f));
    }

    /// <summary>
    /// `C_TFPlayer::UpdateClientSideAnimation` (`c_tf_player.cpp:4275-4303`) runs the anim state before the base's latch and
    /// `FrameAdvance`, and for a player who is not the local one with his received `m_angEyeAngles`: `ComputePoseParam_AimPitch`
    /// sets `body_pitch` to minus the eye pitch (`multiplayer_animstate.cpp:1689-1697`), stored normalized over its range, so
    /// 45 degrees on −90..90 is 0.25. It runs with no sequence: the base's −1 check gates only the latch and the advance.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_APlayer_RunsTheAnimStateWithHisEyes()
    {
        ModelFacts facts = new([false, false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("move_x", -1f, 1f, 0f), new("body_pitch", -90f, 90f, 0f)],
        };
        ClientEntityList list = new(_ => true, path => path == "class8.mdl" ? facts : null) { LocalPlayer = Local, ClassModel = c => $"class{c}.mdl" };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(2, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[0]", PropertyValue.FromFloat(45f), SendPropType.Float),
                ]));

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        list.Get(Player)!.PoseParameters[1].ShouldBe(0.25f);
    }

    /// <summary>
    /// `ComputeMainSequence` (`multiplayer_animstate.cpp:1124-1203`): a player standing on the ground is `ACT_MP_STAND_IDLE`
    /// (`CalcMainActivity`), translated by `TranslateActivity`, and `ResetSequence` (`c_baseanimating.h:708-712`) takes the
    /// sequence and steps the parity (`c_baseanimating.cpp:5574`). The next frame finds the same activity and returns
    /// before resetting, so the parity steps once and the first pick is held though the second roll picks another sequence
    /// of the activity.
    /// </summary>
    [TestCase(false, 1)]
    [TestCase(true, 2)]
    public void UpdateClientSideAnimations_APlayerStanding_ResetsToTheTranslatedActivityOnce(bool translate, int expected)
    {
        int rolls = 0;
        ModelFacts facts = new([], StaticProp: false, SequenceLoops: null)
        {
            // Sequence 0, where `OnNewModel` leaves him (`c_baseanimating.cpp:1170-1178`), is another activity.
            SequenceCount = 5,
            SequenceActivity = sequence => sequence switch
            {
                0 => "ACT_MP_RUN_PRIMARY",
                1 or 3 => "ACT_MP_STAND_IDLE",
                2 or 4 => "ACT_MP_STAND_PRIMARY",
                _ => string.Empty,
            },
            SelectWeightedSequence = (activity, _, _) => activity switch
            {
                "ACT_MP_STAND_IDLE" => rolls++ == 0 ? 1 : 3,
                "ACT_MP_STAND_PRIMARY" => rolls++ == 0 ? 2 : 4,
                _ => -1,
            },
        };
        ClientEntityList list = new(_ => true, path => path == "class8.mdl" ? facts : null)
        {
            LocalPlayer = Local,
            ClassModel = c => $"class{c}.mdl",
            TranslateActivity = translate ? (_, activity, _) => activity == "ACT_MP_STAND_IDLE" ? "ACT_MP_STAND_PRIMARY" : "?" : null,
        };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(2, "DT_BasePlayer", "m_fFlags", PropertyValue.FromInt(PlayerActivityState.OnGround)),
                ]));
        ClientEntity entity = list.Get(Player)!;
        int parity = entity.NewSequenceParity;

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f, tick: 10, entities: table);
        list.UpdateClientSideAnimations(Clock with { CurTime = 1.015f }, frameTime: 0.015f, tick: 10, entities: table);

        (entity.Sequence, entity.NewSequenceParity, entity.AnimState!.CurrentMainSequenceActivity)
            .ShouldBe((expected, parity + 1, PlayerActivity.StandIdle));
        rolls.ShouldBe(2, "the control: the second update rolled too");
    }

    /// <summary>
    /// The active weapon's `m_PlayerPoseParams` are set on the player each update by name (`tf_playeranimstate.cpp:392-417`):
    /// `r_arm` 2 on 0..4 is stored as 0.5, and a name the model lacks (`LookupPoseParameter` −1) is ignored.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_AWeaponPoseList_SetsTheNamedParameters()
    {
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("r_arm", 0f, 4f, 0f)],
        };
        ClientEntityList list = new(_ => true, path => path == "class8.mdl" ? facts : null)
        {
            LocalPlayer = Local,
            ClassModel = c => $"class{c}.mdl",
            WeaponPoseParameters = _ => [("missing", 9f), ("R_ARM", 2f)],
        };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [Class(Spy), Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1))]));

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f, tick: 10, entities: table);

        list.Get(Player)!.PoseParameters[0].ShouldBe(0.5f);
    }

    /// <summary>
    /// `IsControlStunned` (`tf_player_shared.cpp:9952-9961`) needs `GetActiveStunInfo()`, which on the client is non-null only
    /// for `m_iStunIndex >= 0` (`:7474-7475`): stunned with `TF_STUN_CONTROLS` but index −1 is not immobilized, so the aim
    /// pitch is written (45 on −90..90 is 0.25); at index 0 he is, and the aim is left alone.
    /// </summary>
    [TestCase(-1, true)]
    [TestCase(0, false)]
    public void UpdateClientSideAnimations_AControlStun_ImmobilizesOnlyWithAStunIndex(int stunIndex, bool aims)
    {
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("body_pitch", -90f, 90f, 0f)],
        };
        ClientEntityList list = new(_ => true, path => path == "class8.mdl" ? facts : null) { LocalPlayer = Local, ClassModel = c => $"class{c}.mdl" };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(2, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[0]", PropertyValue.FromFloat(45f), SendPropType.Float),
                    Property(3, "DT_TFPlayerShared", "m_nPlayerCond", PropertyValue.FromInt(1 << PlayerConditions.Stunned)),
                    Property(4, "DT_TFPlayerShared", "m_iStunFlags", PropertyValue.FromInt(1 << 1)),
                    Property(5, "DT_TFPlayerShared", "m_iStunIndex", PropertyValue.FromInt(stunIndex)),
                ]));
        ClientEntity entity = list.Get(Player)!;
        float before = entity.PoseParameters[0];

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        (entity.StunIndex, entity.PoseParameters[0]).ShouldBe((stunIndex, aims ? 0.25f : before));
    }

    /// <summary>
    /// `CTFPlayerShared::OnDataChanged` (`tf_player_shared.cpp:1440-1450`), run from `C_TFPlayer::OnDataChanged` after its
    /// created and update branches close (`c_tf_player.cpp:4589`): a moved `m_iMovementStunParity` stamps the end at this
    /// curtime plus `m_flMovementStunTime`, 1.5 s later for a control stun with an active index, and mirrors the amount and
    /// flags (`:7458-7463`). The creating packet's parity is moved from the new entity's 0, and an update that keeps the
    /// parity leaves the mirror alone.
    /// </summary>
    [TestCase(1, 0, 8f)]
    [TestCase(3, 0, 9.5f)]
    [TestCase(3, -1, 8f)]
    public void ProcessOnDataChangedEvents_AMovedStunParity_StampsTheActiveStun(int flags, int stunIndex, float end)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(player: true);
        DecodedProperty Stun(int index, string name, PropertyValue value, SendPropType type = SendPropType.Int) =>
            Property(index, "DT_TFPlayerShared", name, value, type);
        DecodedProperty Parity(int parity) => Stun(0, "m_iMovementStunParity", PropertyValue.FromInt(parity));
        DecodedProperty Amount(int amount) => Stun(2, "m_iMovementStunAmount", PropertyValue.FromInt(amount));

        Send(packets, table, Clock, new DecodedEntity(Player, 1, Serial, EntityUpdateType.Enter, [Parity(1)]));
        list.ProcessOnDataChangedEvents(1f);
        ClientEntity entity = list.Get(Player)!;
        (float, int, int) created = entity.ActiveStun;

        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                0,
                EntityUpdateType.Delta,
                [
                    Parity(2),
                    Stun(1, "m_flMovementStunTime", PropertyValue.FromFloat(3f), SendPropType.Float),
                    Amount(128),
                    Stun(3, "m_iStunFlags", PropertyValue.FromInt(flags)),
                    Stun(4, "m_iStunIndex", PropertyValue.FromInt(stunIndex)),
                    Stun(5, "m_nPlayerCond", PropertyValue.FromInt(1 << PlayerConditions.Stunned)),
                ]));
        list.ProcessOnDataChangedEvents(5f);
        (float, int, int) stamped = entity.ActiveStun;
        Send(packets, table, Clock, new DecodedEntity(Player, 1, 0, EntityUpdateType.Delta, [Amount(200)]));
        list.ProcessOnDataChangedEvents(6f);

        (created, stamped, entity.ActiveStun).ShouldBe(((1f, 0, 0), (end, 128, flags), (end, 128, flags)));
    }

    /// <summary>
    /// `CTFPlayerAnimState::Update` (`tf_playeranimstate.cpp:425-486`): taunting forces the aim yaw and puts the eye yaw on
    /// `m_flTauntYaw`; a kart forces it but keeps the eyes. A forced aim yaw snaps the feet to the eye yaw
    /// (`multiplayer_animstate.cpp:1737-1741`), so the body is drawn at it; unforced and standing, a turn of the eyes inside
    /// 45 degrees leaves the feet where the first update planted them.
    /// </summary>
    [TestCase("m_nPlayerCond", 0, 90f)]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Taunting, 30f)]
    [TestCase("m_nPlayerCondEx2", 1 << (PlayerConditions.HalloweenKart - 64), 100f)]
    public void UpdateClientSideAnimations_ATauntOrAKart_ForcesTheAimYaw(string word, int bits, float renderYaw)
    {
        (ClientEntityList list, _, _) = AnimatedSpy(
            Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float),
            Property(4, "DT_TFPlayer", "m_flTauntYaw", PropertyValue.FromFloat(30f), SendPropType.Float),
            Property(5, "DT_TFPlayerShared", word, PropertyValue.FromInt(bits)));
        ClientEntity entity = list.Get(Player)!;
        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);
        entity.EyeAngles[1] = 100f;

        list.UpdateClientSideAnimations(Clock with { CurTime = 1.015f }, frameTime: 0.015f);

        entity.AnimState!.RenderYaw.ShouldBe(renderYaw);
    }

    /// <summary>
    /// What a recorder's taunt camera does to him as it comes back (B1055): `HandleTaunting` ends the scene's gesture
    /// (`ResetGestureSlot( GESTURE_SLOT_VCD )`, `c_tf_player.cpp:5729`), and `TurnOffTauntCam_Finish` sets `m_bForceAimYaw`
    /// (`:5657`), so the next aim turns the feet to eyes 10 degrees away in one step. While he still taunts, the control, the
    /// gesture plays on and the feet stay where the first update planted them.
    /// </summary>
    [TestCase(true, false, 100f)]
    [TestCase(false, true, 90f)]
    public void HandleTaunting_TheTauntOver_DropsTheSceneGestureAndTurnsTheFeetToTheEyes(bool over, bool plays, float renderYaw)
    {
        (ClientEntityList list, _, _) = AnimatedSpy(
            Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float));
        ClientEntity entity = list.Get(Player)!;
        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);
        TauntCameraInput taunting = new(
            Alive: true,
            new PlayerConditions(1 << PlayerConditions.Taunting, 0, 0, 0, 0),
            ControlStunned: false,
            Loser: false,
            ReadyToHighFive: false,
            ForceTauntCam: 0,
            Eye: default,
            ViewAngles: (0f, 0f),
            CurTime: 1f,
            FrameTime: 0.015f);
        TauntCamera camera = new();
        camera.Follow(entity, taunting);
        camera.CalcView(taunting);
        PlayerAnimState state = entity.AnimState!;
        state.Slots.AddVcd(GestureSlot.Vcd, sequence: 1, cycle: 0.5f, autoKill: false);
        entity.EyeAngles[1] = 100f;

        camera.CalcView(over ? taunting with { Conditions = default } : taunting);
        list.UpdateClientSideAnimations(Clock with { CurTime = 1.015f }, frameTime: 0.015f);

        (state.Slots.IsActive(GestureSlot.Vcd), state.RenderYaw).ShouldBe((plays, renderYaw));
    }

    /// <summary>
    /// The aim runs when not immobilized, taunting, or in a kart (`tf_playeranimstate.cpp:493-500`): a control-stunned
    /// player in a kart still aims his pitch, so 45 on −90..90 is 0.25.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_AControlStunInAKart_StillAims()
    {
        (ClientEntityList list, _, _) = AnimatedSpy(
            Property(3, "DT_TFPlayerShared", "m_nPlayerCond", PropertyValue.FromInt(1 << PlayerConditions.Stunned)),
            Property(4, "DT_TFPlayerShared", "m_nPlayerCondEx2", PropertyValue.FromInt(1 << (PlayerConditions.HalloweenKart - 64))),
            Property(5, "DT_TFPlayerShared", "m_iStunFlags", PropertyValue.FromInt(1 << 1)),
            Property(6, "DT_TFPlayerShared", "m_iStunIndex", PropertyValue.FromInt(0)));

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        list.Get(Player)!.PoseParameters[0].ShouldBe(0.25f);
    }

    /// <summary>
    /// What bone setup reads off the player after `UpdateClientSideAnimation` (`c_tf_player.cpp:4275-4303`): his model, his
    /// sequence and cycle, his pose parameters at the model's count (`body_pitch` 0.25 for 45 down), his seven overlays, and
    /// `m_angRender[YAW]` (90, planted under his eyes).
    /// </summary>
    [Test]
    public void PlayerPose_AfterTheUpdate_IsWhatTheAnimStateLeft()
    {
        (ClientEntityList list, _, _) = AnimatedSpy(
            Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float));
        ClientEntity entity = list.Get(Player)!;

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        HostPlayerPose pose = entity.PlayerPose().ShouldNotBeNull();
        (pose.ModelPath, pose.Sequence, pose.Cycle, string.Join(' ', pose.PoseParameters), pose.Layers.Count, pose.Yaw)
            .ShouldBe(("class8.mdl", entity.Sequence, entity.Cycle[0], "0.25", GestureSlots.Count, 90f));
    }

    /// <summary>
    /// What a player's bone setup keeps is on the entity, stepped with the frame: `MaintainSequenceTransitions` pushes the
    /// sequence his new parity left (`c_baseanimating.cpp:1818-1862`), and `m_flDuckJumpInterp` for a ducked man with no ground
    /// entity is `1 - 0.05 / 0.15` a twentieth of a second in (`c_tf_player.cpp:8764-8779`). A checkpoint holds both as they
    /// stood, whatever the walk does after.
    /// </summary>
    [Test]
    public void Simulate_APlayersBoneState_StepsWithTheFrameAndIsCopied()
    {
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
        {
            SequenceCount = 1,
            SequenceFade = _ => new SequenceFade(0.2f, 0.3f, Snap: false),
        };
        ClientEntityList list = new(_ => true, _ => facts) { LocalPlayer = Local, ClassModel = c => $"class{c}.mdl" };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        Send(
            packets,
            new EntityStateTable(EntityBaselines.None),
            Clock,
            new DecodedEntity(
                Player, 1, Serial, EntityUpdateType.Enter, [Class(Spy), Property(1, "DT_BasePlayer", "m_fFlags", PropertyValue.FromInt(1 << 1))]));
        ClientEntity entity = list.Get(Player)!;
        list.Simulate(Clock, frameTime: 0.05f);
        (entity.PlayerPose()!.Bones.Fading.Count, entity.PlayerPose()!.Bones.DuckJump).ShouldBe((0, 1f));

        entity.NewSequenceParity++;
        list.Simulate(Clock with { CurTime = 1.05f }, frameTime: 0.05f);

        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>(), null, out _);
        list.Simulate(Clock with { CurTime = 2f }, frameTime: 0.05f);

        PlayerBoneState kept = copy.Get(Player)!.PlayerPose()!.Bones;
        kept.Fading.ShouldHaveSingleItem().LeftAtSeconds.ShouldBe(1d);
        kept.DuckJump.ShouldBe(2f / 3f, 0.0001f);
        PlayerBoneState walked = entity.PlayerPose()!.Bones;
        (walked.Fading.Count, walked.DuckJump).ShouldBe((0, 0f));
    }

    /// <summary>
    /// `Taunt_ComputePoseParam_MoveX/MoveY` (`tf_playeranimstate.cpp:821-901`). `move_y` steps toward the sign of
    /// `m_flTauntYaw - m_flPrevTauntYaw` by `frametime / GetTauntTurnAccelerationTime()` (1 when that is 0), and back toward 0
    /// once the yaw holds; the prev is taken in `OnPreDataChanged` (`c_tf_player.cpp:4390`), so it holds between packets. The
    /// acceleration is the taunt item's `taunt turn acceleration time` (`tf_player_shared.cpp:13176-13181`), parsed by
    /// `UpdateTauntItem` when `m_iTauntItemDefIndex` changes (`c_tf_player.cpp:4455-4458`, `:4899-4926`). Drawn as
    /// `Sign * SimpleSpline(|v|)` on −1..1: 0.2 is 0.552, 0.4 is 0.676. `move_x` reads `m_nButtons`, which only prediction
    /// fills, so another player's stays 0 (0.5). A taunt that cannot move zeroes both.
    /// </summary>
    [TestCase(1, 0.5f, 0.552f, 0.676f, 0.552f)]
    [TestCase(1, 0f, 1f, 1f, 0.5f)]
    [TestCase(0, 0.5f, 0.5f, 0.5f, 0.5f)]
    public void UpdateClientSideAnimations_ATauntTurning_StepsMoveYByTheItemsTurnAcceleration(
        int allowMove, float acceleration, float first, float second, float held)
    {
        const int Taunt = 1196;
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("move_x", -1f, 1f, 0f), new("move_y", -1f, 1f, 0f)],
        };
        ClientEntityList list = new(_ => true, path => path == "class8.mdl" ? facts : null)
        {
            ClassModel = c => $"class{c}.mdl",
            ItemDefinitionAttribute = (definition, name) =>
                definition == Taunt && name == "taunt turn acceleration time" ? BitConverter.SingleToInt32Bits(acceleration) : null,
        };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedProperty Yaw(float yaw) => Property(4, "DT_TFPlayer", "m_flTauntYaw", PropertyValue.FromFloat(yaw), SendPropType.Float);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(3, "DT_TFPlayerShared", "m_nPlayerCond", PropertyValue.FromInt(1 << PlayerConditions.Taunting)),
                    Yaw(30f),
                    Property(5, "DT_TFPlayer", "m_bAllowMoveDuringTaunt", PropertyValue.FromInt(allowMove)),
                    Property(6, "DT_TFPlayer", "m_nActiveTauntSlot", PropertyValue.FromInt(-1)),
                    Property(7, "DT_TFPlayer", "m_iTauntItemDefIndex", PropertyValue.FromInt(65535)),
                ]));
        list.ProcessOnDataChangedEvents(1f);
        ClientEntity entity = list.Get(Player)!;
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(Player, 1, 0, EntityUpdateType.Delta, [Yaw(40f), Property(7, "DT_TFPlayer", "m_iTauntItemDefIndex", PropertyValue.FromInt(Taunt))]));
        list.ProcessOnDataChangedEvents(1f);
        entity.PoseParameters[0] = 0.9f;

        list.UpdateClientSideAnimations(Clock, frameTime: 0.1f);
        (float X, float Y) one = (entity.PoseParameters[0], entity.PoseParameters[1]);
        list.UpdateClientSideAnimations(Clock, frameTime: 0.1f);
        float two = entity.PoseParameters[1];
        Send(packets, table, Clock, new DecodedEntity(Player, 1, 0, EntityUpdateType.Delta, [Yaw(40f)]));
        list.ProcessOnDataChangedEvents(1f);
        list.UpdateClientSideAnimations(Clock, frameTime: 0.1f);

        one.X.ShouldBe(0.5f);
        new[] { one.Y, two, entity.PoseParameters[1] }.ShouldBe([first, second, held], tolerance: 0.00001f);
    }

    /// <summary>
    /// `CTFPlayerAnimState::Update` for a custom model without the class's animations (`tf_playeranimstate.cpp:340-366`):
    /// `m_angRender` is the set rotation whole, or the eye yaw alone when no rotation is set, or left as it stood (the
    /// class's feet at 90) when the model does not rotate. A changed `m_iClassModelParity` (`CustomModelHasChanged`,
    /// `tf_playerclass_shared.cpp:122-130`) runs `RestartMainSequence`: cycle 0 at `m_flAnimTime = curtime`
    /// (`multiplayer_animstate.cpp:787-795`).
    /// </summary>
    [TestCase(1, 1, 10f, 20f, 30f)]
    [TestCase(1, 0, 0f, -170f, 0f)]
    [TestCase(0, 1, 0f, 90f, 0f)]
    public void UpdateClientSideAnimations_ACustomModelWithoutClassAnimations_DrawsItsOwnRenderAngles(
        int rotates, int rotationSet, float pitch, float yaw, float roll)
    {
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null);
        ClientEntityList list = new(_ => true, _ => facts) { ClassModel = c => $"class{c}.mdl" };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float),
                ]));
        list.ProcessOnDataChangedEvents(1f);
        ClientEntity entity = list.Get(Player)!;
        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                0,
                EntityUpdateType.Delta,
                [
                    Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(190f), SendPropType.Float),
                    Property(15, "DT_TFPlayerClassShared", "m_iszCustomModel", PropertyValue.FromString("models/bots/skeleton.mdl"), SendPropType.String),
                    Property(16, "DT_TFPlayerClassShared", "m_bCustomModelRotates", PropertyValue.FromInt(rotates)),
                    Property(17, "DT_TFPlayerClassShared", "m_bCustomModelRotationSet", PropertyValue.FromInt(rotationSet)),
                    Property(18, "DT_TFPlayerClassShared", "m_angCustomModelRotation", PropertyValue.FromVector(10f, 20f, 30f), SendPropType.Vector),
                    Property(19, "DT_TFPlayerClassShared", "m_iClassModelParity", PropertyValue.FromInt(1)),
                ]));
        list.ProcessOnDataChangedEvents(1f);
        entity.Cycle[0] = 0.5f;

        list.UpdateClientSideAnimations(Clock with { CurTime = 1.5f }, frameTime: 0.015f);
        float restarted = entity.Cycle[0];
        entity.Cycle[0] = 0.5f;
        list.UpdateClientSideAnimations(Clock with { CurTime = 1.515f }, frameTime: 0.015f);

        (entity.AnimState!.RenderAngles, restarted, entity.Cycle[0] > 0f).ShouldBe(((pitch, yaw, roll), 0f, true));
    }

    /// <summary>
    /// `C_TFPlayer::OnNewModel` (`c_tf_player.cpp:5343-5361`): `InitializePoseParams` sets each pose parameter to 0.0
    /// (`:8947-8966`), so `body_pitch` on −90..90 is 0.5 until the next update; then the anim state's `OnNewModel`
    /// (`multiplayer_animstate.cpp:2146-2151`) runs `m_PoseParameterData.Init()`, whose `m_flLastAimTurnTime = 0` makes the
    /// next standing update plant the feet under the eyes (100) where planted feet would stay at 90 inside 45 degrees.
    /// </summary>
    [Test]
    public void Apply_ANewModel_ResetsThePoseAndTheAnimState()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = AnimatedSpy(
            Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float));
        ClientEntity entity = list.Get(Player)!;
        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        Send(packets, table, Clock, new DecodedEntity(Player, 1, 0, EntityUpdateType.Delta, [Class(Pyro)]));
        float pitch = entity.PoseParameters[0];
        entity.EyeAngles[1] = 100f;
        list.UpdateClientSideAnimations(Clock with { CurTime = 1.015f }, frameTime: 0.015f);

        (entity.LoadedModelPath, pitch, entity.AnimState!.RenderYaw).ShouldBe(("class7.mdl", 0.5f, 100f));
    }

    /// <summary>
    /// `C_TFPlayer::UpdateClientSideAnimation` (`c_tf_player.cpp:4279-4284`) runs the local player's anim state on
    /// `EyeAngles()`, which outside a kill cam is `pl.v_angle` (`:7280-7290`, `baseplayer_shared.cpp:303-311`) — what
    /// `InterpolateViewpoint` hands `SetLocalViewAngles` (finding 68) — not his received `m_angEyeAngles`: looking level
    /// (`body_pitch` 0.5) at yaw 30, where his received eyes are 45 down at 90. Anyone else keeps the received angles.
    /// </summary>
    [TestCase(Local, 0.5f, 30f)]
    [TestCase(Player, 0.25f, 90f)]
    public void UpdateClientSideAnimations_TheLocalPlayer_AnimatesOnHisLocalViewAngles(int index, float pitch, float yaw)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = AnimatedSpy(
            Property(3, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float));
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Local,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(2, "DT_TFLocalPlayerExclusive", "m_angEyeAngles[0]", PropertyValue.FromFloat(45f), SendPropType.Float),
                    Property(3, "DT_TFLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float),
                ]));
        list.LocalViewAngles = (0f, 30f, 0f);

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        ClientEntity entity = list.Get(index)!;
        (entity.PoseParameters[0], entity.AnimState!.RenderYaw).ShouldBe((pitch, yaw));
    }

    /// <summary>
    /// `CBasePlayer::EyeAngles` (`baseplayer_shared.cpp:303-321`) with a move parent: `pl.v_angle` is relative to the
    /// parent, so the eyes are `MatrixAngles( ConcatTransforms( parent->EntityToWorldTransform(), AngleMatrix( v_angle ) ) )`.
    /// The local player looks 30 to the left on a parent turned 90: his anim state turns to 120, and stays level.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_TheLocalPlayerOnATurnedParent_AnimatesOnHisEyesInTheWorld()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = AnimatedSpy();
        Send(packets, table, Clock, LocalSpy());
        ClientEntity local = list.Get(Local)!;
        local.MoveParent = Turned(pitch: 0f, yaw: 90f);
        list.LocalViewAngles = (0f, 30f, 0f);

        list.UpdateClientSideAnimations(Clock, frameTime: 0.015f);

        local.PoseParameters[0].ShouldBe(0.5f, 0.001f);
        local.AnimState!.RenderYaw.ShouldBe(120f, 0.001f);
    }

    /// <summary>
    /// The parent's whole rotation reaches the eyes, not its yaw alone: on a parent pitched 30 down, looking straight
    /// ahead is looking 30 down, which `body_pitch` reads as (90 − 30) / 180. A yaw-only port would leave him level.
    /// </summary>
    [Test]
    public void LocalEyeAngles_OnAPitchedParent_TakeTheParentsPitch()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity local = new(Local) { MoveParent = Turned(pitch: 30f, yaw: 0f) };
        list.LocalViewAngles = (0f, 0f, 0f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(30f, 0.001f);
        yaw.ShouldBe(0f, 0.001f);
    }

    /// <summary>
    /// `EyeAngles` concatenates the parent's `EntityToWorldTransform`, which `CalcAbsolutePosition`
    /// (`c_baseentity.cpp:4350-4427`) builds from the parent's own parent: a chain of two 45-degree turns turns the eyes 90.
    /// </summary>
    [Test]
    public void LocalEyeAngles_OnAParentOfAParent_TakeBothTurns()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity parent = Turned(pitch: 0f, yaw: 45f);
        parent.MoveParent = Turned(pitch: 0f, yaw: 45f);
        ClientEntity local = new(Local) { MoveParent = parent };
        list.LocalViewAngles = (0f, 10f, 0f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(0f, 0.001f);
        yaw.ShouldBe(100f, 0.001f);
    }

    /// <summary>
    /// A bone-merged parent's frame is `MoveToAimEnt` (`c_baseentity.cpp:4294-4301`): its own parent's abs angles, its own
    /// angles ignored. The merged parent claims a yaw of 170 it does not take; its aim entity's 60 is what turns the eyes.
    /// </summary>
    [Test]
    public void LocalEyeAngles_OnABoneMergedParent_TakeItsAimEntitysTurn()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity merged = Turned(pitch: 0f, yaw: 170f);
        merged.Effects = BoneMerge;
        merged.MoveParent = Turned(pitch: 0f, yaw: 60f);
        ClientEntity local = new(Local) { MoveParent = merged };
        list.LocalViewAngles = (0f, 10f, 0f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(0f, 0.001f);
        yaw.ShouldBe(70f, 0.001f);
    }

    /// <summary>Without a move parent `EyeAngles` returns `pl.v_angle` itself (`baseplayer_shared.cpp:308-311`).</summary>
    [Test]
    public void LocalEyeAngles_WithNoParent_AreTheViewAngles()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };

        (float pitch, float yaw) = list.LocalEyeAngles(new ClientEntity(Local));

        (pitch, yaw).ShouldBe((0f, 0f));
        list.LocalViewAngles = (12f, -170f, 5f);
        list.LocalEyeAngles(new ClientEntity(Local)).ShouldBe((12f, -170f));
    }

    /// <summary>
    /// `EyeAngles` reads the parent's `EntityToWorldTransform()`, not `GetParentToWorldTransform` (`baseplayer_shared.cpp:316`):
    /// the player's own parent attachment plays no part, so his eyes turn with the parent's 90 whatever it names.
    /// </summary>
    [Test]
    public void LocalEyeAngles_WithHisOwnParentAttachment_IgnoreIt()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity local = new(Local) { MoveParent = Turned(pitch: 0f, yaw: 90f), ParentAttachment = 2 };
        list.LocalViewAngles = (0f, 0f, 0f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(0f, 0.001f);
        yaw.ShouldBe(90f, 0.001f);
    }

    /// <summary>
    /// A parent hung on its own parent's attachment takes `GetParentToWorldTransform` (`c_baseentity.cpp:4320-4343`), which
    /// falls through to that parent's `EntityToWorldTransform()` when `GetAttachment` answers nothing. The host has no bones
    /// to answer it with, so it takes the fall-through: 60 from the grandparent, 15 of the parent's own and 10 of his.
    /// **This pins a known gap, not the engine's answer**: where the attachment exists the engine turns by it instead
    /// (B936, still open).
    /// </summary>
    [Test]
    public void LocalEyeAngles_OnAParentHungOnAnAttachment_TakeTheFallThroughToTheGrandparent()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity parent = Turned(pitch: 0f, yaw: 15f);
        parent.MoveParent = Turned(pitch: 0f, yaw: 60f);
        parent.ParentAttachment = 2;
        ClientEntity local = new(Local) { MoveParent = parent };
        list.LocalViewAngles = (0f, 10f, 0f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(0f, 0.001f);
        yaw.ShouldBe(85f, 0.001f);
    }

    /// <summary>
    /// The parent's roll reaches the eyes through `AngleMatrix` (`mathlib_base.cpp:1194-1238`): rolled 90, its up axis is
    /// world −y, so looking 30 down in its frame is looking 30 to the left and level. A port that dropped roll would
    /// leave him 30 down.
    /// </summary>
    [Test]
    public void LocalEyeAngles_OnARolledParent_TurnTheirPitchIntoYaw()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity parent = Turned(pitch: 0f, yaw: 0f);
        parent.Angles[2] = 90f;
        ClientEntity local = new(Local) { MoveParent = parent };
        list.LocalViewAngles = (30f, 0f, 0f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(0f, 0.001f);
        yaw.ShouldBe(30f, 0.001f);
    }

    /// <summary>
    /// `v_angle`'s roll reaches the eyes only in `MatrixAngles`' gimbal branch (`mathlib_base.cpp:208`): looking straight
    /// up, forward has no horizontal length, so the yaw is `atan2( -left[0], left[1] )`, and a roll of 45 turns the left
    /// axis to (−0.707, 0.707), yaw 45. A port that dropped the roll would answer 0.
    /// </summary>
    [Test]
    public void LocalEyeAngles_LookingStraightUpWithARoll_TakeTheYawFromTheRoll()
    {
        ClientEntityList list = new(_ => true, _ => null) { LocalPlayer = Local };
        ClientEntity local = new(Local) { MoveParent = Turned(pitch: 0f, yaw: 0f) };
        list.LocalViewAngles = (-90f, 0f, 45f);

        (float pitch, float yaw) = list.LocalEyeAngles(local);

        pitch.ShouldBe(-90f, 0.001f);
        yaw.ShouldBe(45f, 0.001f);
    }

    /// <summary>
    /// `EyeAngles()` is a whole `QAngle` (`baseplayer_shared.cpp:303-321`): unparented, `pl.v_angle` roll and all; on a
    /// parent turned 90, `MatrixAngles` gives the roll back with the yaw turned, 30 of roll still 30.
    /// </summary>
    [Test]
    public void EyeAngles_WithAndWithoutAParent_KeepTheRoll()
    {
        ClientEntity parented = new(Local) { MoveParent = Turned(pitch: 0f, yaw: 90f) };

        (float Pitch, float Yaw, float Roll) turned = ClientEntityList.EyeAngles(parented, (0f, 0f, 30f));

        ClientEntityList.EyeAngles(new ClientEntity(Local), (5f, -170f, 12f)).ShouldBe((5f, -170f, 12f));
        turned.Pitch.ShouldBe(0f, 0.001f);
        turned.Yaw.ShouldBe(90f, 0.001f);
        turned.Roll.ShouldBe(30f, 0.001f);
    }

    /// <summary>
    /// Unparented, `CalcAbsolutePosition` takes the local angles through `NormalizeAngles` (`cdll_util.cpp:181-197`): one
    /// step of 360 toward −180 to 180, so 270 is −90 and −200 is 160, while 180 and −180 stay.
    /// </summary>
    [TestCase(270f, -90f)]
    [TestCase(-200f, 160f)]
    [TestCase(180f, 180f)]
    [TestCase(-180f, -180f)]
    public void EntityToWorld_WithNoParent_NormalizesTheAngles(float yaw, float expected)
    {
        Span<float> frame = stackalloc float[12];

        Turned(pitch: 0f, yaw: yaw).EntityToWorld(frame).Yaw.ShouldBe(expected);
    }

    /// <summary>
    /// A child with zero angles and no attachment COPIES its parent's abs angles (`c_baseentity.cpp:4406-4410`), exact,
    /// where `MatrixAngles` would round-trip them through a matrix; with an attachment named it extracts them instead.
    /// </summary>
    [Test]
    public void EntityToWorld_AZeroAngledChild_CopiesItsParentsAnglesExactlyUnlessHungOnAnAttachment()
    {
        ClientEntity parent = Turned(pitch: 20f, yaw: -110f);
        parent.Angles[2] = 35f;
        ClientEntity copied = new(Local) { MoveParent = parent };
        ClientEntity extracted = new(Local) { MoveParent = parent, ParentAttachment = 1 };
        Span<float> frame = stackalloc float[12];

        (float Pitch, float Yaw, float Roll) copy = copied.EntityToWorld(frame);
        (float Pitch, float Yaw, float Roll) extraction = extracted.EntityToWorld(frame);

        copy.ShouldBe((20f, -110f, 35f));
        extraction.ShouldNotBe(copy);
        extraction.Yaw.ShouldBe(-110f, 0.001f);
    }

    /// <summary>
    /// A parent chain that loops ends as the engine's does, by the re-entered entity answering at once
    /// (`c_baseentity.cpp:4360-4374`): parented to himself at 30, his parent answers 30 unparented and his own 30 is added.
    /// </summary>
    [Test]
    public void EntityToWorld_AnEntityParentedToItself_EndsAtTheReentry()
    {
        ClientEntity looped = Turned(pitch: 0f, yaw: 30f);
        looped.MoveParent = looped;
        Span<float> frame = stackalloc float[12];

        looped.EntityToWorld(frame).Yaw.ShouldBe(60f, 0.001f);
        looped.EntityToWorld(frame).Yaw.ShouldBe(60f, 0.001f);
    }

    /// <summary>`EF_BONEMERGE` (`const.h`).</summary>
    private const int BoneMerge = 0x001;

    /// <summary>An unparented entity at the given angles, as `CalcAbsolutePosition` reads its `GetLocalAngles()`.</summary>
    private static ClientEntity Turned(float pitch, float yaw)
    {
        ClientEntity entity = new(Local + 10);
        entity.Angles[0] = pitch;
        entity.Angles[1] = yaw;
        return entity;
    }

    /// <summary>The local spy entering client-animated, his received eyes 45 down at 90.</summary>
    private static DecodedEntity LocalSpy() =>
        new(
            Local,
            1,
            Serial,
            EntityUpdateType.Enter,
            [
                Class(Spy),
                Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                Property(2, "DT_TFLocalPlayerExclusive", "m_angEyeAngles[0]", PropertyValue.FromFloat(45f), SendPropType.Float),
                Property(3, "DT_TFLocalPlayerExclusive", "m_angEyeAngles[1]", PropertyValue.FromFloat(90f), SendPropType.Float),
            ]);

    /// <summary>A spy with a `body_pitch` pose, client-animated, looking 45 down, entered with the given extra properties.</summary>
    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) AnimatedSpy(params DecodedProperty[] extra)
    {
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("body_pitch", -90f, 90f, 0f)],
        };
        ClientEntityList list = new(_ => true, path => path is "class8.mdl" or "class7.mdl" ? facts : null)
        {
            LocalPlayer = Local,
            ClassModel = c => $"class{c}.mdl",
        };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(
                Player,
                1,
                Serial,
                EntityUpdateType.Enter,
                [
                    Class(Spy),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                    Property(2, "DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[0]", PropertyValue.FromFloat(45f), SendPropType.Float),
                    .. extra,
                ]));
        return (list, packets, table);
    }

    private const int Local = 1;
    private const int Red = 2;
    private const int Blu = 3;
    private const int Spy = 8;
    private const int Pyro = 7;

    private static DecodedProperty Team(int team) => Property(10, "DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(team));

    private static DecodedProperty Class(int playerClass) =>
        Property(11, "DT_TFPlayerClassShared", "m_iClass", PropertyValue.FromInt(playerClass));

    /// <summary>
    /// `C_TFPlayer::ValidateModelIndex` (`c_tf_player.cpp:8988-9040`), from `PostDataUpdate` (`c_baseentity.cpp:2609`):
    /// `m_nModelIndex` is excluded from the player's table (`tf_player.cpp:775`), so the client names the model. A disguised
    /// spy is his disguise's class only to an enemy of the local player (`IsEnemyPlayer`, `:5384`), whose team is read
    /// after the whole packet's receive; a ghost is drawn by team; otherwise the class's `GetModelName()`, which is the custom
    /// model when one is set (`tf_playerclass_shared.cpp:136`).
    /// </summary>
    [TestCase(Red, 3, 0, null, "class7.mdl")]
    [TestCase(Blu, 3, 0, null, "class8.mdl")]
    [TestCase(Red, 0, 0, null, "class8.mdl")]
    [TestCase(Red, 0, 1 << 13, null, "models/props_halloween/ghost_no_hat.mdl")]
    [TestCase(Blu, 0, 0, "models/bots/spy.mdl", "models/bots/spy.mdl")]
    public void Apply_APlayer_TakesTheModelValidateModelIndexNames(int localTeam, int cond, int condEx2, string? custom, string expected)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClassModel = c => $"class{c}.mdl" };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        List<DecodedProperty> spy =
        [
            Team(Blu),
            Class(Spy),
            Property(12, "DT_TFPlayerShared", "m_nPlayerCond", PropertyValue.FromInt(cond == 0 ? 0 : 1 << cond)),
            Property(13, "DT_TFPlayerShared", "m_nPlayerCondEx2", PropertyValue.FromInt(condEx2)),
            Property(14, "DT_TFPlayerShared", "m_nDisguiseClass", PropertyValue.FromInt(Pyro)),
        ];
        if (custom is not null)
        {
            spy.Add(Property(15, "DT_TFPlayerClassShared", "m_iszCustomModel", PropertyValue.FromString(custom), SendPropType.String));
        }

        // The spy is read before the local player, so only a team read after the whole receive can decide it.
        Send(
            packets,
            table,
            Clock,
            new DecodedEntity(Player, 1, Serial, EntityUpdateType.Enter, spy),
            new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Team(localTeam), Class(Pyro)]));

        list.Get(Player)!.ModelPath.ShouldBe(expected);
    }
}

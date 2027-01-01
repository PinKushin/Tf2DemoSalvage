using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The minigun's barrel is spun by the CLIENT, not by its animation (B347), and on the host (D283 group G):
///
/// <code>
///   SendWeaponAnim( iActivity ):  STAND_PRIMARYFIRE, STAND_PREFIRE -> target 20; STAND_POSTFIRE -> target 0   (:945-957)
///   UpdateBarrelMovement():  if ( current != target ) current = Approach( target, current, CanHolsterWhileSpinning() ? 0.5 : 0.1 );
///                            angle += current * gpGlobals->frametime;                                          (:1096-1119)
///   WeaponSoundUpdate(), AC_STATE_IDLE:  if ( HasSpinSounds() &amp;&amp; current > 0 &amp;&amp; target > 0 ) target = 0;       (:1383-1402)
///   OnNewModel(), WeaponReset():  angle, current, target = 0                                                   (:1045, :144-147)
/// </code>
///
/// (`tf_weapon_minigun.cpp`). `CTFPlayerAnimState::DoAnimationEvent` sends the held weapon each fire event's gesture
/// activity (`tf_playeranimstate.cpp:985-1015`, `:1067-1135`, `:1248-1257`).
/// </summary>
public sealed class MinigunBarrelConformanceTests
{
    private const int Player = 3;
    private const int Weapon = 70;
    private const int Tomislav = 424;
    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    [Test]
    public void Approach_WhenFurtherThanOneStep_MovesByExactlyTheStep()
    {
        MinigunBarrel.Approach(target: 20f, value: 0f, speed: 0.1f).ShouldBe(0.1f);
        MinigunBarrel.Approach(target: 0f, value: 20f, speed: 0.1f).ShouldBe(19.9f);
    }

    /// <summary>The snap is the half a lerp gets wrong: without it the barrel never stops.</summary>
    [Test]
    public void Approach_WhenWithinOneStep_SnapsToTheTarget()
    {
        MinigunBarrel.Approach(target: 20f, value: 19.95f, speed: 0.1f).ShouldBe(20f);
        MinigunBarrel.Approach(target: 0f, value: 0.05f, speed: 0.1f).ShouldBe(0f);
        MinigunBarrel.Approach(target: 20f, value: 20f, speed: 0.1f).ShouldBe(20f);
    }

    /// <summary>With roll and pitch zero `AngleQuaternion`'s terms collapse to (0, 0, sin(a/2), cos(a/2)).</summary>
    [Test]
    public void Rotation_ForAnAngle_IsAPureZRotation()
    {
        (float X, float Y, float Z, float W) quarter = MinigunBarrel.Rotation(MathF.PI / 2f);

        quarter.X.ShouldBe(0f, 1e-6f);
        quarter.Y.ShouldBe(0f, 1e-6f);
        quarter.Z.ShouldBe(MathF.Sin(MathF.PI / 4f), 1e-6f);
        quarter.W.ShouldBe(MathF.Cos(MathF.PI / 4f), 1e-6f);
        MinigunBarrel.Rotation(0f).ShouldBe((0f, 0f, 0f, 1f));
    }

    /// <summary>The angle takes the velocity the same call just reached, and does not wrap.</summary>
    [TestCase(false, 0.1f, 10.05f)]
    [TestCase(true, 0.5f, 10.25f)]
    public void Step_FromRest_TurnsByTheVelocityItJustReached(bool canHolster, float velocity, float angle)
    {
        BarrelSpin after = MinigunBarrel.Step(new BarrelSpin(20f, 0f, 10f), canHolster, 0.5f);

        after.Velocity.ShouldBe(velocity, 1e-6f);
        after.Angle.ShouldBe(angle, 1e-5f);
    }

    /// <summary>A heavy holding a drawn minigun, as the packets leave them.</summary>
    private sealed class Held
    {
        private static DecodedProperty Property(int index, string table, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));

        public ClientEntity Man => List.Get(Player)!;

        public Held(int localPlayer = 0, int flags = 0, int item = 15, Dictionary<string, float>? multiplies = null)
        {
            Table.SetClassName(1, "CTFPlayer");
            Table.SetClassName(2, "CTFMinigun");
            RecordingWeaponFacts facts = new(null, new Dictionary<string, ModelFacts>()) { Silent = new HashSet<int> { Tomislav }, HolstersSpinning = new HashSet<int> { Tomislav }, Multiplies = multiplies ?? [] };
            List = new ClientEntityList(_ => false) { LocalPlayer = localPlayer, IntervalPerTick = 0.015f, Install = () => facts };
            Packets = new ClientEntityPackets(
                List, _ => false, animating: _ => true, player: state => state.EntityIndex == Player, tfWeapon: state => state.EntityIndex == Weapon);
            Apply(
                new DecodedEntity(Player, 1, 5, EntityUpdateType.Enter, [
                    Property(0, "DT_BasePlayer", "m_fFlags", flags),
                    Property(1, "DT_BaseCombatCharacter", "m_hActiveWeapon", Weapon | (5 << 11)),
                ]),
                new DecodedEntity(Weapon, 2, 5, EntityUpdateType.Enter, [
                    Property(0, "DT_BaseCombatWeapon", "m_hOwner", Player | (5 << 11)),
                    Property(1, "DT_ScriptCreatedItem", "m_iItemDefinitionIndex", item),
                ]));
            Gun.IsMinigun.ShouldBeTrue("the class name says it is one");
            Gun.HasRenderHandle = true;
        }

        public ClientEntityList List { get; }

        private ClientEntityPackets Packets { get; }

        private EntityStateTable Table { get; } = new(EntityBaselines.None);

        public ClientEntity Gun => List.Get(Weapon)!;

        private void Apply(params DecodedEntity[] entities)
        {
            foreach (DecodedEntity entity in entities)
            {
                Table.Apply(entity);
            }

            Packets.Apply(entities, Table, Clock);
            List.ProcessOnDataChangedEvents(1f);
        }

        /// <summary>A packet's `m_iWeaponState`, `m_bResetParity` with it, and its frame's `OnDataChanged`.</summary>
        public void State(int state, int resetParity = 0) =>
            Apply(new DecodedEntity(Weapon, 2, 5, EntityUpdateType.Delta, [
                Property(2, "DT_WeaponMinigun", "m_iWeaponState", state), Property(3, "DT_TFWeaponBase", "m_bResetParity", resetParity),
            ]));

        /// <param name="which">The event.</param>
        /// <param name="asSent">As today's server sends it: the player by his handle, and no field that is zero.</param>
        public void Fire(PlayerAnimEvent which, bool asSent = false) => List.PlayerAnimEvent(
            new DecodedTempEntity(1, 0f, asSent
                ? [
                    Property(0, "DT_TEPlayerAnimEvent", PlayerGestureFeed.PlayerHandleProperty, Player | (5 << 11)),
                    .. which == 0 ? [] : new[] { Property(1, "DT_TEPlayerAnimEvent", PlayerGestureFeed.EventProperty, (int)which) },
                ]
                : [
                    Property(0, "DT_TEPlayerAnimEvent", PlayerGestureFeed.PlayerIndexProperty, Player),
                    Property(1, "DT_TEPlayerAnimEvent", PlayerGestureFeed.EventProperty, (int)which),
                    Property(2, "DT_TEPlayerAnimEvent", PlayerGestureFeed.DataProperty, 0),
                ]),
            Table,
            curTime: 1f,
            alwaysLoser: false);
    }

    /// <summary>
    /// A reload's start, loop and end are played at one over the time the weapon's three attributes leave of it, 12 at most
    /// (`multiplayer_animstate.cpp:174-289`, B1378). The control, a shot, leaves the rate alone: 0 here, as he has no model to start a gesture of.
    /// </summary>
    [TestCase(PlayerAnimEvent.Reload, 0.8f, 1f, 1f, 1.25f)]
    [TestCase(PlayerAnimEvent.ReloadLoop, 0.5f, 0.5f, 1f, 4f)]
    [TestCase(PlayerAnimEvent.ReloadEnd, 2f, 1f, 0.5f, 1f)]
    [TestCase(PlayerAnimEvent.Reload, 0.01f, 1f, 1f, 12f)]
    [TestCase(PlayerAnimEvent.AttackPrimary, 0.8f, 1f, 1f, 0f)]
    public void PlayerAnimEvent_AReload_IsAsFastAsItsWeapon(PlayerAnimEvent which, float time, float hidden, float fast, float rate)
    {
        Held held = new(multiplies: new() { ["mult_reload_time"] = time, ["mult_reload_time_hidden"] = hidden, ["fast_reload"] = fast });

        held.Fire(which, asSent: true);

        held.Man.AnimState.ShouldNotBeNull().Slots.Layers[(int)GestureSlot.AttackAndReload].PlaybackRate.ShouldBe(rate, 1e-5f);
    }

    /// <summary>
    /// A temp entity is sent against zero, so a shot, event 0, comes with its player alone, and today's server names him by handle (`tf_player.cpp:341`):
    /// what he holds and whether he ducks is read either way (B1377).
    /// </summary>
    [TestCase(PlayerAnimEvent.AttackPrimary, 0, 20f)]
    [TestCase(PlayerAnimEvent.AttackPre, 0, 20f)]
    [TestCase(PlayerAnimEvent.AttackPre, PlayerActivityState.Ducking, 7f)]
    [TestCase(PlayerAnimEvent.AttackPost, 0, 0f)]
    public void PlayerAnimEvent_AsTodaysServerSendsIt_ReachesWhatHeHolds(PlayerAnimEvent which, int flags, float target)
    {
        Held held = new(flags: flags);
        held.Gun.Barrel = new BarrelSpin(7f, 0f, 0f);

        held.Fire(which, asSent: true);

        held.Gun.Barrel.Target.ShouldBe(target);
    }

    /// <summary>
    /// `SendWeaponAnim` names only the STAND activities: a crouched heavy's events send the CROUCH ones, which move nothing.
    /// A reload's activity moves nothing either.
    /// </summary>
    [TestCase(PlayerAnimEvent.AttackPre, 0, 20f)]
    [TestCase(PlayerAnimEvent.AttackPrimary, 0, 20f)]
    [TestCase(PlayerAnimEvent.AttackPost, 0, 0f)]
    [TestCase(PlayerAnimEvent.AttackPre, PlayerActivityState.Ducking, 7f)]
    [TestCase(PlayerAnimEvent.AttackPrimary, PlayerActivityState.Ducking, 7f)]
    [TestCase(PlayerAnimEvent.AttackPost, PlayerActivityState.Ducking, 7f)]
    [TestCase(PlayerAnimEvent.Reload, 0, 7f)]
    public void PlayerAnimEvent_WithAMinigunInHand_SetsItsBarrelsTargetOnlyStanding(PlayerAnimEvent which, int flags, float target)
    {
        Held held = new(flags: flags);
        held.Gun.Barrel = new BarrelSpin(7f, 0f, 0f);

        held.Fire(which);

        held.Gun.Barrel.Target.ShouldBe(target);
    }

    /// <summary>
    /// An idle state stops a turning barrel, unless the gun has no spin sounds (`minigun_no_spin_sounds`, the Tomislav), whose
    /// barrel waits for the event; a barrel not yet turning is left alone, and so is one in any other state.
    /// </summary>
    [TestCase(0, 3f, 15, 0f)]
    [TestCase(0, 0f, 15, 20f)]
    [TestCase(3, 3f, 15, 20f)]
    [TestCase(0, 3f, Tomislav, 20f)]
    public void OnDataChanged_AnIdleMinigunStillTurning_StopsUnlessItHasNoSpinSounds(int state, float velocity, int item, float target)
    {
        Held held = new(item: item);
        held.Gun.Barrel = new BarrelSpin(20f, velocity, 1f);

        held.State(state);

        held.Gun.Barrel.ShouldBe(new BarrelSpin(target, velocity, 1f));
    }

    /// <summary>
    /// The recorder is sent none of his own events: his `WindUp` and `WindDown` are prediction's (`:757-795`, `:855-894`),
    /// which send the STAND activities whatever his posture. The control: another heavy's state alone winds nothing.
    /// </summary>
    [TestCase(Player, 20f, 0f)]
    [TestCase(9, 0f, 0f)]
    public void OnDataChanged_TheRecordersOwnMinigun_WindsWithItsState(int localPlayer, float wound, float down)
    {
        Held held = new(localPlayer, flags: PlayerActivityState.Ducking);

        held.State(1);
        float up = held.Gun.Barrel.Target;
        held.State(3);
        float kept = held.Gun.Barrel.Target;
        held.State(0);

        (up, kept, held.Gun.Barrel.Target).ShouldBe((wound, wound, down));
    }

    /// <summary>`if ( m_bResetParity != m_bOldResetParity ) WeaponReset()` (`tf_weaponbase.cpp:3520-3523`).</summary>
    [TestCase(1, false)]
    [TestCase(0, true)]
    public void OnDataChanged_AResetParityMoved_ZeroesTheBarrel(int parity, bool kept)
    {
        Held held = new();
        held.Gun.Barrel = new BarrelSpin(20f, 3f, 1f);

        held.State(3, parity);

        held.Gun.Barrel.ShouldBe(kept ? new BarrelSpin(20f, 3f, 1f) : default);
    }

    /// <summary>
    /// `CTFWeaponBaseMelee::WeaponReset`'s `m_flSmackTime = -1` (`tf_weaponbase_melee.cpp:73-81`) by the same parity, which the server
    /// moves as it gives a respawned player his weapons: a swing he died in never lands. The rest of what the client keeps stays.
    /// </summary>
    [TestCase(1, -1f)]
    [TestCase(0, 9f)]
    public void OnDataChanged_AResetParityMoved_ForgetsTheSwingInTheAir(int parity, float smackTime)
    {
        Held held = new();
        held.Gun.WeaponUnpredicted = held.Gun.WeaponUnpredicted with { SmackTime = 9f, LastDenySoundTime = 3f };

        held.State(3, parity);

        (held.Gun.WeaponUnpredicted.SmackTime, held.Gun.WeaponUnpredicted.LastDenySoundTime).ShouldBe((smackTime, 3f));
    }

    /// <summary>
    /// One `StandardBlendingRules` a frame for a drawn minigun: 0.1, or 0.5 for a gun that can be holstered spinning. One
    /// nobody draws keeps its barrel (`SetupBones` is not reached), and so does the predicting recorder's, whose own
    /// commands turn it.
    /// </summary>
    [TestCase(15, true, false, 0.1f, 0.05f)]
    [TestCase(Tomislav, true, false, 0.5f, 0.25f)]
    [TestCase(15, false, false, 0f, 0f)]
    [TestCase(15, true, true, 0f, 0f)]
    public void StandardBlendingRules_ADrawnFrame_StepsOnlyWhatAnotherPlayerCarriesInSight(int item, bool drawn, bool predicted, float velocity, float angle)
    {
        Held held = new(predicted ? Player : 0, item: item);
        held.Gun.Predictable = predicted;
        held.Gun.HasRenderHandle = drawn;
        held.Gun.Barrel = new BarrelSpin(20f, 0f, 0f);

        held.List.StandardBlendingRules(0.5f);

        held.Gun.Barrel.Velocity.ShouldBe(velocity, 1e-6f);
        held.Gun.Barrel.Angle.ShouldBe(angle, 1e-6f);
    }

    /// <summary>
    /// `CTFMinigun::ItemPreFrame` (`:1196-1200`) turns the recorder's own once a command, the first time it is predicted
    /// (`:1098-1101`), at the tick's frametime, and not before `m_flNextAttack` (`baseplayer_shared.cpp:183`): three
    /// commands from rest make 0.1, 0.2, 0.3 and an angle of 0.015 × 0.6. A repeat after a full packet turns nothing.
    /// </summary>
    [TestCase(0f, 0.3f, 0.009f)]
    [TestCase(100f, 0f, 0f)]
    public void RunPrediction_HoldingAMinigun_TurnsItsBarrelOncePerNewCommand(float nextAttack, float velocity, float angle)
    {
        Held held = new(Player);
        held.List.ClientPredicts = true;
        held.List.Get(Player)!.Predictable = true;
        held.List.Get(Player)!.PlayerNetworked.NextAttack = nextAttack;
        held.List.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        held.Gun.Barrel = new BarrelSpin(20f, 0f, 0f);
        PredictedFrame frame = new([.. Enumerable.Range(10, 3).Select(static sequence => new PredictedCommand(sequence, (0f, 0f, 0f), sequence))]);

        held.List.RunPrediction(() => frame);
        held.List.OnReceivedUncompressedPacket();
        held.List.RunPrediction(() => frame);

        held.Gun.Barrel.Velocity.ShouldBe(velocity, 1e-6f);
        held.Gun.Barrel.Angle.ShouldBe(angle, 1e-6f);
    }

    /// <summary>The bone gets the angle through the entity's own pose; the control, an entity that is no minigun, hands none.</summary>
    [Test]
    public void Placed_AMinigun_CarriesItsBarrelsAngle()
    {
        Held held = new();
        held.Gun.Barrel = new BarrelSpin(20f, 3f, 1.5f);

        held.Gun.Placed(new ScenePose()).BarrelAngle.ShouldBe(1.5f);
        held.List.Get(Player)!.Placed(new ScenePose()).BarrelAngle.ShouldBeNull();
    }

    /// <summary>A checkpoint's copy holds the barrel as playing left it (D270), and what is played on after it does not move the copy's.</summary>
    [Test]
    public void Checkpoint_OfATurningMinigun_HoldsItsBarrel()
    {
        Held held = new();
        held.Gun.Barrel = new BarrelSpin(20f, 3f, 1.5f);

        ClientEntityList copy = StateCopy.Of(held.List, new HashSet<object>(), null, out _);
        held.List.StandardBlendingRules(0.5f);

        copy.Get(Weapon).ShouldNotBeNull().Barrel.ShouldBe(new BarrelSpin(20f, 3f, 1.5f));
        held.Gun.Barrel.Velocity.ShouldBe(3.1f, 1e-6f, "the control: the one played on turned");
    }

    /// <summary>`CTFMinigun::OnNewModel` zeroes all three (`:1052-1060`).</summary>
    [Test]
    public void OnNewModel_AMinigun_ZeroesItsBarrel()
    {
        Held held = new();
        held.Gun.Barrel = new BarrelSpin(20f, 3f, 1.5f);

        held.Gun.LoadedModelPath = "models/weapons/c_models/c_tomislav/c_tomislav.mdl";
        held.State(3);

        held.Gun.Barrel.ShouldBe(default);
    }
}

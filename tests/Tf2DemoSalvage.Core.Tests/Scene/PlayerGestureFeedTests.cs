using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What a player's anim state keeps between its frames, driven by <c>CTEPlayerAnimEvent</c>: the jump, the air walk, the
/// landing it owes and the main sequence's restarts.
/// </summary>
/// <remarks>The gestures the same events play are `GestureSlots`' (`GestureSlotsConformanceTests`).</remarks>
public sealed class PlayerGestureFeedTests
{
    /// <remarks>
    /// **Two spellings of one field.** The published SDK declares <c>m_hPlayer</c> as an <c>EHANDLE</c>
    /// (<c>tf_player.cpp:335</c>) while modern TF2 sends <c>m_iPlayerIndex</c>; a handle is masked to its entity index.
    /// </remarks>
    [TestCase(PlayerGestureFeed.PlayerIndexProperty, 4, null)]
    [TestCase(PlayerGestureFeed.PlayerHandleProperty, 4 | (3 << 11), 3)]
    public void Fields_EitherSpellingOfThePlayer_ReadsHisEntityIndex(string property, int value, int? serial) =>
        PlayerGestureFeed.Fields(Event(value, (int)PlayerAnimEvent.Reload, data: 7, property))
            .ShouldBe((4, (int)PlayerAnimEvent.Reload, 7, serial));

    /// <remarks>**The control for the class match**: every other temp entity of a demo goes through this same call.</remarks>
    [Test]
    public void Record_AnUnrelatedTempEntity_IsIgnored()
    {
        PlayerGestureFeed feed = new();

        feed.Record("CTEFireBullets", Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), seconds: 13.6d, default)
            .ShouldBeFalse("only the animation event's class carries one");

        feed.Jumping(4, 13.7d, onGround: false, waistDeep: false).ShouldBeNull();
    }

    /// <remarks>
    /// **An ordinary jump lands with the landing gesture** (B437): `m_bJumping = false; RestartMainSequence();
    /// if ( bNewJump ) RestartGesture( GESTURE_SLOT_JUMP, ACT_MP_JUMP_LAND )` (`tf_playeranimstate.cpp:1501-1508`).
    /// The anim state takes the landing and restarts the slot.
    /// </remarks>
    [Test]
    public void Jumping_AnOrdinaryJumpBackOnTheGround_OwesOneLanding()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.Jumping(4, 10.1d, onGround: true, waistDeep: false);
        feed.TakeLanding(4).ShouldBeFalse("too soon to believe the ground");

        feed.Jumping(4, 10.5d, onGround: true, waistDeep: false).ShouldBeNull();
        feed.TakeLanding(9).ShouldBeFalse("another player's");
        feed.TakeLanding(4).ShouldBeTrue();

        feed.Jumping(4, 11d, onGround: true, waistDeep: false);
        feed.TakeLanding(4).ShouldBeFalse("made once, at the clear");
    }

    [Test]
    public void Jumping_AfterAJumpEvent_RunsUntilTheGroundIsBelievedOrTheWaterIsWaistDeep()
    {
        // HandleJumping (tf_playeranimstate.cpp:1491): `m_bJumping` clears on the ground only 0.2 s after the jump, or
        // at once in waist-deep water.
        PlayerGestureFeed feed = new();
        feed.Jumping(4, 10d, onGround: false, waistDeep: false).ShouldBeNull("no jump yet");

        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.Jumping(4, 10.1d, onGround: true, waistDeep: false).ShouldNotBeNull("the ground is not believed yet").ShouldBe(0.1d, 1e-9);
        feed.Jumping(4, 10.5d, onGround: false, waistDeep: false).ShouldNotBeNull().ShouldBe(0.5d, 1e-9);
        feed.Jumping(4, 10.6d, onGround: true, waistDeep: false).ShouldBeNull();
        feed.Jumping(4, 10.7d, onGround: false, waistDeep: false).ShouldBeNull("the clear is kept");

        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 20d, default);
        feed.Jumping(4, 20.05d, onGround: false, waistDeep: true).ShouldBeNull();
    }

    /// <remarks>The water clears the jump with no landing (`:1491-1495`).</remarks>
    [Test]
    public void Jumping_ClearedByWaistDeepWater_MakesNoLanding()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.Jumping(4, 10.5d, onGround: true, waistDeep: true).ShouldBeNull();
        feed.TakeLanding(4).ShouldBeFalse();
    }

    [Test]
    public void Jumping_AfterADoubleJump_OwesTheLanding()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.DoubleJump), 10d, default);

        feed.Jumping(4, 10.6d, onGround: true, waistDeep: false);
        feed.TakeLanding(4).ShouldBeTrue();
    }

    /// <remarks>
    /// **The air-walk's own landing has no `bNewJump` gate** (`tf_playeranimstate.cpp:1449-1453`). The water's clear
    /// makes none (`:1455-1458`).
    /// </remarks>
    [Test]
    public void HandleJumping_TheLatchEndingOnTheGround_OwesTheLanding()
    {
        PlayerGestureFeed feed = new();

        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 3d);
        feed.TakeLanding(4).ShouldBeFalse();

        Latch(feed, 4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 4d).ShouldBeFalse();
        feed.TakeLanding(4).ShouldBeTrue();

        Latch(feed, 9, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 3d);
        Latch(feed, 9, 0f, InAir, waistDeep: true, grappling: false, firingHeavy: false, seconds: 4d).ShouldBeFalse();
        feed.TakeLanding(9).ShouldBeFalse("the water clears with no landing");
    }

    /// <remarks>
    /// **The jump's bookkeeping runs only when the air-walk block does not** — it is the `else` of `:1446` — so a
    /// latched player's jump is neither timed out nor landed until the latch is gone; and a firing heavy returns
    /// before both (`:1439-1440`), so neither moves and HandleJumping answers nothing.
    /// </remarks>
    [Test]
    public void HandleJumping_WhileTheAirWalkBlockRuns_LeavesTheJumpUncleared()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.HandleJumping(4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.3d, default)
            .ShouldBe(PlayerActivity.Airwalk);
        feed.InAirWalk(4).ShouldBeTrue();

        // The latch ends on the ground; the jump is not looked at this step, so HandleJumping returns true having set
        // nothing — ACT_MP_STAND_IDLE for that one step (B437).
        feed.HandleJumping(4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.6d, default)
            .ShouldBe(PlayerActivity.StandIdle);
        feed.TakeLanding(4).ShouldBeTrue();

        // The next step reaches the jump, which clears with its own landing.
        feed.HandleJumping(4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.7d, default).ShouldBeNull();
        feed.TakeLanding(4).ShouldBeTrue();
    }

    [Test]
    public void HandleJumping_AFiringHeavy_MovesNothingAndAnswersNothing()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.HandleJumping(4, 700f, OnGround, waistDeep: false, grappling: false, firingHeavy: true, seconds: 10.6d, default).ShouldBeNull();
        feed.InAirWalk(4).ShouldBeFalse();
        feed.TakeLanding(4).ShouldBeFalse("the ground did not clear the jump");
        feed.Jumping(4, 10.65d, onGround: false, waistDeep: false).ShouldNotBeNull("still jumping");
    }

    /// <remarks>
    /// **The jump phases, and the class script's two flags** (B437), read by `CTFPlayerAnimState::HandleJumping` from
    /// `TFPlayerClassData_t` (`tf_classdata.cpp:187-188`, `GetInt( …, 0 )`): `bValidAirWalkClass` gates the whole
    /// air-walk block (`tf_playeranimstate.cpp:1444-1446`) and `bNewJump` both the landing gesture (`:1505`) and the
    /// jump's activity — `ACT_MP_JUMP_START`/`_FLOAT` split at half a second, or the single `ACT_MP_JUMP` (`:1513-1527`).
    /// </remarks>
    [Test]
    public void HandleJumping_TheNewJump_SplitsAtHalfASecondAndLands()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.HandleJumping(4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.5d, default)
            .ShouldBe(PlayerActivity.JumpStart, "the engine's test is strictly greater than half a second");
        feed.HandleJumping(4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.51d, default)
            .ShouldBe(PlayerActivity.Jump);
        feed.HandleJumping(4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.6d, default)
            .ShouldBeNull();
        feed.TakeLanding(4).ShouldBeTrue();
    }

    [Test]
    public void HandleJumping_DontDoNewJump_PlaysTheOldJumpAndLandsWithNoGesture()
    {
        ClassAnimationScript soldier = new(DontDoAirwalk: false, DontDoNewJump: true);
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.HandleJumping(4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.1d, soldier)
            .ShouldBe(PlayerActivity.LegacyJump);
        feed.HandleJumping(4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.9d, soldier)
            .ShouldBe(PlayerActivity.LegacyJump);
        feed.HandleJumping(4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 11d, soldier)
            .ShouldBeNull();
        feed.TakeLanding(4).ShouldBeFalse("bNewJump gates the jump's landing");

        // The air-walk's landing has no such gate: a soldier lands a rocket jump with the gesture.
        feed.HandleJumping(4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 12d, soldier)
            .ShouldBe(PlayerActivity.Airwalk);
        feed.HandleJumping(4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 13d, soldier)
            .ShouldBeNull();
        feed.TakeLanding(4).ShouldBeTrue();
    }

    [Test]
    public void HandleJumping_DontDoAirwalk_NeverLatchesAndKeepsTheJumpGoing()
    {
        // The medic: a rise past 300 u/s never reaches the block, so the jump is timed and landed as usual.
        ClassAnimationScript medic = new(DontDoAirwalk: true, DontDoNewJump: true);
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);

        feed.HandleJumping(4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.3d, medic)
            .ShouldBe(PlayerActivity.LegacyJump);
        feed.InAirWalk(4).ShouldBeFalse();
        feed.HandleJumping(4, 700f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.6d, medic)
            .ShouldBeNull("the rise does not suspend a class that never air-walks");

        feed.HandleJumping(9, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 1d, medic)
            .ShouldBeNull("no jump and no latch: fall through to the duck or the run");
    }

    [Test]
    public void HandleJumping_LatchedAndDucking_StandsUnlessAJumpIsInForce()
    {
        PlayerGestureFeed feed = new();
        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 1d).ShouldBeTrue();

        // The duck keeps the block out, the else-branch finds no jump, and `return m_bJumping || m_bInAirWalk` (:1534)
        // leaves ACT_MP_STAND_IDLE — in the air, on the ground and in water.
        feed.HandleJumping(4, 0f, Ducking, waistDeep: false, grappling: false, firingHeavy: false, seconds: 2d, default)
            .ShouldBe(PlayerActivity.StandIdle);
        feed.HandleJumping(4, 0f, OnGround | Ducking, waistDeep: false, grappling: false, firingHeavy: false, seconds: 3d, default)
            .ShouldBe(PlayerActivity.StandIdle);
        feed.HandleJumping(4, 0f, Ducking, waistDeep: true, grappling: false, firingHeavy: false, seconds: 4d, default)
            .ShouldBe(PlayerActivity.StandIdle);

        // With a jump in force the else-branch sets the jump's phase.
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 5d, default);
        feed.HandleJumping(4, 0f, Ducking, waistDeep: false, grappling: false, firingHeavy: false, seconds: 5.1d, default)
            .ShouldBe(PlayerActivity.JumpStart);
    }

    /// <summary>One step of HandleJumping for its air-walk latch, as the engine's class default sees it.</summary>
    /// <remarks>
    /// **The anim state's own `RestartMainSequence` calls, counted** (B876 part 2, the respawn edge): the scene restarts a
    /// player's cycle when the count moves. A jump calls it three times — the event (`multiplayer_animstate.cpp:288-295`),
    /// its first frame (`tf_playeranimstate.cpp:1484-1488`) and the landing (`:1500-1503`) — and nothing in between.
    /// </remarks>
    [Test]
    public void MainRestarts_AJumpAndItsLanding_CountsTheEventTheFirstFrameAndTheLanding()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);
        feed.MainRestarts(4).ShouldBe(1, "the event");

        Latch(feed, 4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.05d);
        feed.MainRestarts(4).ShouldBe(2, "the first jump frame");

        Latch(feed, 4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.3d);
        feed.MainRestarts(4).ShouldBe(2, "in the air");

        Latch(feed, 4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.6d);
        feed.MainRestarts(4).ShouldBe(3, "the landing");
    }

    /// <remarks>
    /// **A death in the air ends the jump without a restart**: `ClearAnimationState` sets `m_bJumping = false` and calls
    /// no `RestartMainSequence` (`multiplayer_animstate.cpp:136-146`, `tf_playeranimstate.cpp:112-117`), on every frame
    /// the dead player is not animated (`:1337-1342`) and at the respawn event (`:310-313`); the first frame back finds
    /// no jump to land.
    /// </remarks>
    [Test]
    public void MainRestarts_ADeathInTheAirAndARespawnStanding_CountsNothingAfterTheJump()
    {
        PlayerGestureFeed feed = new();
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 10d, default);
        Latch(feed, 4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 10.05d);
        feed.MainRestarts(4).ShouldBe(2, "the instrument: the jump's two");

        feed.ClearAnimationState(4);
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Spawn), 15d, default);
        Latch(feed, 4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 15.05d);
        Latch(feed, 4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 16d);

        feed.MainRestarts(4).ShouldBe(2);
    }

    /// <remarks>
    /// **An air walk starts with no restart** (`tf_playeranimstate.cpp:1461-1472`) and ends with one, on the ground
    /// (`:1449-1453`) or waist deep (`:1455-1460`).
    /// </remarks>
    [Test]
    public void MainRestarts_AnAirWalk_CountsOnlyItsEnd()
    {
        PlayerGestureFeed feed = new();
        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 3d).ShouldBeTrue("the instrument");
        Latch(feed, 4, 0f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 3.5d);
        feed.MainRestarts(4).ShouldBe(0, "airborne");
        Latch(feed, 4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 4d);
        feed.MainRestarts(4).ShouldBe(1, "landed");

        Latch(feed, 9, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 3d);
        Latch(feed, 9, 0f, InAir, waistDeep: true, grappling: false, firingHeavy: false, seconds: 3.5d);
        feed.MainRestarts(9).ShouldBe(1, "in the water");
    }

    /// <remarks>
    /// **`m_bFirstSwimFrame`, true from construction** (`multiplayer_animstate.cpp:74`): the first frame `HandleSwimming`
    /// finds the player waist deep restarts (`:871-878`), staying in does not, and a frame out of the water re-arms it
    /// (`:884-892`).
    /// </remarks>
    [Test]
    public void HandleSwimming_EnteringStayingLeavingAndReentering_CountsEachEntry()
    {
        PlayerGestureFeed feed = new();

        feed.HandleSwimming(4, waistDeep: true);
        feed.MainRestarts(4).ShouldBe(1, "in");
        feed.HandleSwimming(4, waistDeep: true);
        feed.MainRestarts(4).ShouldBe(1, "still in");
        feed.HandleSwimming(4, waistDeep: false);
        feed.MainRestarts(4).ShouldBe(1, "out");
        feed.HandleSwimming(4, waistDeep: true);
        feed.MainRestarts(4).ShouldBe(2, "in again");
    }

    private static bool Latch(
        PlayerGestureFeed feed, int player, float? rising, int flags, bool waistDeep, bool grappling, bool firingHeavy, double seconds)
    {
        feed.HandleJumping(player, rising, flags, waistDeep, grappling, firingHeavy, seconds, default);

        return feed.InAirWalk(player);
    }

    /// <remarks>
    /// **In the air with no jump, the latch sets; on the ground it clears** (B112). A rocket jump raises no
    /// `PLAYERANIMEVENT_JUMP`, and `m_bInAirWalk` does not need one: it is set by the rise alone
    /// (`tf_playeranimstate.cpp:1446`, `:1472`) and held while the rise slows, until the ground returns
    /// (`:1449-1451`). The jump clock is untouched throughout, which is the separation the engine keeps.
    /// </remarks>
    [Test]
    public void AirWalk_ARocketJumpWithNoJumpEvent_LatchesInTheAirAndClearsOnTheGround()
    {
        PlayerGestureFeed feed = new();

        feed.InAirWalk(4).ShouldBeFalse("nothing has happened yet");

        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d).ShouldBeTrue();
        Latch(feed, 4, 120f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d).ShouldBeTrue("held as the rise slows");
        Latch(feed, 4, -500f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d).ShouldBeTrue("and on the way down");
        feed.Jumping(4, 1d, onGround: false, waistDeep: false).ShouldBeNull("no jump event, so no jump");

        Latch(feed, 4, 0f, OnGround, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d).ShouldBeFalse();
        feed.InAirWalk(4).ShouldBeFalse();
    }

    /// <remarks>
    /// **The latch is per player.** With one player in a fixture, a feed holding one latch for everybody would
    /// pass every test above.
    /// </remarks>
    [Test]
    public void AirWalk_OnePlayersRise_LeavesTheOthersAlone()
    {
        PlayerGestureFeed feed = new();

        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d);

        feed.InAirWalk(4).ShouldBeTrue();
        feed.InAirWalk(9).ShouldBeFalse();
    }

    /// <remarks>
    /// **"Force the air walk off."** (`tf_playeranimstate.cpp:1192-1193`) — a scout's air dash clears the latch
    /// when it fires, even though the scout is still in the air.
    /// </remarks>
    [Test]
    public void Record_ADoubleJump_ForcesTheAirWalkOff()
    {
        PlayerGestureFeed feed = new();

        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d);
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.DoubleJump), 13.6d, default);

        feed.InAirWalk(4).ShouldBeFalse();
    }

    /// <remarks>
    /// **A double jump is a jump when none is in force** (`:1184-1190`): `if ( !m_bJumping )` it sets the jump
    /// and its start time, so a scout who walks off a ledge and air-dashes plays the jump phases from the dash.
    /// And it leaves a jump already in force alone, which is the other half of the same `if`.
    /// </remarks>
    [Test]
    public void Record_ADoubleJump_StartsTheJumpOnlyWhenNoneIsInForce()
    {
        PlayerGestureFeed feed = new();

        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.DoubleJump), 10d, default);
        feed.Jumping(4, 10.3d, onGround: false, waistDeep: false).ShouldNotBeNull().ShouldBe(0.3d, 1e-9);

        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 9, anEvent: (int)PlayerAnimEvent.Jump), 20d, default);
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 9, anEvent: (int)PlayerAnimEvent.DoubleJump), 20.4d, default);
        feed.Jumping(9, 20.5d, onGround: false, waistDeep: false).ShouldNotBeNull().ShouldBe(
            0.5d, 1e-9, "timed from the jump, not restarted by the dash");
    }

    /// <remarks>
    /// **A respawn clears the animation state** (`multiplayer_animstate.cpp:310-313`), and
    /// `ClearAnimationState` is the TF override's `m_bInAirWalk = false` (`tf_playeranimstate.cpp:114`) over the
    /// base's `m_bJumping = false` and `ResetGestureSlots()` (`multiplayer_animstate.cpp:139`, `:145`).
    /// </remarks>
    [Test]
    public void Record_ASpawn_ClearsTheLatchAndTheJump()
    {
        PlayerGestureFeed feed = new();

        Latch(feed, 4, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d);
        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Jump), 13.5d, default);

        feed.Record(PlayerGestureFeed.EventClassName, Event(player: 4, anEvent: (int)PlayerAnimEvent.Spawn), 13.7d, default);

        feed.InAirWalk(4).ShouldBeFalse();
        feed.Jumping(4, 13.8d, onGround: false, waistDeep: false).ShouldBeNull();
        feed.TakeLanding(4).ShouldBeFalse();
    }

    /// <remarks>
    /// **Everything `ClearAnimationState` resets, for the player it names and nobody else** — the same call
    /// the demo makes on every tick a player is not being animated: dead, `EF_NODRAW` or dormant
    /// (`multiplayer_animstate.cpp:1381-1395`).
    /// </remarks>
    [Test]
    public void ClearAnimationState_OnePlayer_LeavesTheOthersAlone()
    {
        PlayerGestureFeed feed = new();

        foreach (int player in new[] { 4, 9 })
        {
            Latch(feed, player, 700f, InAir, waistDeep: false, grappling: false, firingHeavy: false, seconds: 0d);
            feed.Record(PlayerGestureFeed.EventClassName, Event(player, anEvent: (int)PlayerAnimEvent.Jump), 13.5d, default);
        }

        feed.ClearAnimationState(4);

        feed.InAirWalk(4).ShouldBeFalse();
        feed.Jumping(4, 13.8d, onGround: false, waistDeep: false).ShouldBeNull();
        feed.TakeLanding(4).ShouldBeFalse();

        feed.InAirWalk(9).ShouldBeTrue();
        feed.Jumping(9, 13.8d, onGround: false, waistDeep: false).ShouldNotBeNull();
    }

    /// <summary>`m_fFlags` of a player in the air, standing.</summary>
    private const int InAir = 0;

    /// <summary>`FL_ONGROUND`.</summary>
    private const int OnGround = PlayerActivityState.OnGround;

    /// <summary>`FL_DUCKING`.</summary>
    private const int Ducking = PlayerActivityState.Ducking;

    /// <summary>A decoded <c>CTEPlayerAnimEvent</c> naming a player and an event.</summary>
    private static DecodedTempEntity Event(
        int player,
        int anEvent,
        int data = 0,
        string playerProperty = PlayerGestureFeed.PlayerIndexProperty) =>
        new(
            ClassId: 164,
            DelaySeconds: 0f,
            Properties:
            [
                Property(playerProperty, player),
                Property(PlayerGestureFeed.EventProperty, anEvent),
                Property(PlayerGestureFeed.DataProperty, data),
            ]);

    /// <summary>One decoded integer property under the gesture event's own table.</summary>
    private static DecodedProperty Property(string name, int value) =>
        new(
            Index: 0,
            Definition: new FlatProperty(
                new SendProperty(
                    SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0),
                OwnerTable: "DT_TEPlayerAnimEvent",
                ArrayElement: null),
            Value: PropertyValue.FromInt(value));
}

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>What the HUD reads of the local player: <see cref="HudStates.From"/>.</summary>
/// <remarks>`GetMaxBuffedHealth` (tf_player_shared.cpp:2235): the buffing base × 1.5, floored to a multiple of 5.</remarks>
public sealed class HudStatesTests
{
    [TestCase(175, 260)] // 262.5 → 260
    [TestCase(125, 185)] // 187.5 → 185
    [TestCase(300, 450)]
    public void From_TheBuffingBase_IsBoostedAndFlooredToAFive(int buffing, int expected) =>
        HudStates.From(Player() with { MaxHealthForBuffing = buffing }, 0).MaxBuffedHealth.ShouldBe(expected);

    [Test]
    public void Interval_NoServerInterval_IsTf2sTickInterval() =>
        HudStates.Interval(0f).ShouldBe((float)SceneMath.Tf2TickInterval);

    [Test]
    public void Interval_ANegativeServerInterval_IsTf2sTickInterval() =>
        HudStates.Interval(-0.015f).ShouldBe((float)SceneMath.Tf2TickInterval);

    [Test]
    public void Interval_AServerInterval_PassesThrough() => HudStates.Interval(0.03f).ShouldBe(0.03f);

    [Test]
    public void From_TheHealth_IsTheEntitysNotTheResources()
    {
        HudState state = HudStates.From(Player() with { EntityHealth = 88, MaxHealth = 175, HideHud = 8 }, 66);

        (state.Health, state.MaxHealth, state.HideHud, state.Alive).ShouldBe((88, 175, 8, true));
        state.CurTime.ShouldBe((float)(66 * SceneMath.Tf2TickInterval));
    }

    /// <remarks>
    /// `UTIL_ReplaceKeyBindings` (cdll_util.cpp:917) hands `Key_LookupBinding` the command with its `+` stripped — `jump`
    /// for `[%jump%]` — and TF2 still prints the key bound to `+jump`. So the lookup answers a bare name with the key of the
    /// `+` command. **Interpolated:** `Key_LookupBinding` is in the closed engine; what is read is the caller, and the
    /// shipped strings (`TF_Spectator_SwitchCamModeKey` "[%jump%]") that would print nothing otherwise (B733).
    /// </remarks>
    [Test]
    public void For_ABareCommandName_LooksUpTheKeyOfItsPlusCommand()
    {
        KeyBindings bindings = new();
        string jump = bindings.KeyFor(KeyBindings.ActionOf("+jump")!.Value);
        HudState state = HudStates.For(Hosted.At(Demo(), 0), bindings: bindings);

        jump.ShouldNotBeNullOrEmpty("the control: the viewer binds +jump by default");
        state.KeyLookupBinding!("jump").ShouldBe(jump);
        state.KeyLookupBinding("+jump").ShouldBe(jump);
        state.KeyLookupBinding("nosuchcommand").ShouldBeNull();
    }

    // `Q_FileBase( engine->GetLevelName() )`, where `GetLevelName` is `maps/<ServerInfo map>.bsp`: a workshop map's folder
    // goes with the `maps/`, and only `.bsp` is cut, so `.ugc12345` stays (tf_spectatorgui.cpp:692).
    [TestCase("cp_process_f12", "cp_process_f12")]
    [TestCase("workshop/cp_example.ugc12345", "cp_example.ugc12345")]
    public void For_ADemosServerInfoMap_IsTheLevelsFileBase(string map, string expected)
    {
        HudState state = HudStates.For(Hosted.At(Demo(map), 0));

        state.LevelBaseName.ShouldBe(expected);
        (state.LevelName, state.ServerName).ShouldBe((map, "synthetic"), "the scoreboard's, as written (B1235)");
    }

    /// <summary>The scoreboard's strip has the recorder's `m_ScoreData` as the host has it (B1235).</summary>
    [Test]
    public void For_ARecordersScore_IsTheHosts() =>
        HudStates.For(Hosted.At(SyntheticPlayer.DemoOfAWave(1234, spentMessage: 66), 105)).Score.ShouldBe(default(SceneLocalScore) with { Captures = 3, KillAssists = 11 });

    [Test]
    public void For_NoHost_IsTheDefaultState() => HudStates.For(null).ShouldBe(default(HudState));

    /// <summary>A demo over an empty schema whose ServerInfo names this map.</summary>
    private static byte[] Demo(string map = "cp_process_f12") =>
        SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, new Core.Net.ServerInfoMessage(
                NetworkProtocol: SyntheticDemo.DefaultProtocol,
                ServerCount: 1,
                IsSourceTv: true,
                IsDedicated: true,
                MapCrc: 0,
                MaxClasses: 0,
                MapHash: new byte[16],
                PlayerSlot: 0,
                MaxPlayers: 24,
                IntervalPerTick: 0.015f,
                Platform: 'l',
                GameDirectory: "tf",
                Map: map,
                Skybox: "sky",
                ServerName: "synthetic",
                IsReplay: false)));

    /// <remarks>
    /// `engine->IsPaused()` for the crosshair (B949): the host's pause as its frames left it. When each packet is read is
    /// the host's (`DemoHostConformanceTests`); this is that the HUD reads it. The control: the same demo without the pause.
    /// </remarks>
    /// <param name="recordedPause">Whether the demo carries `svc_SetPause`.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void For_ARecordedPause_IsTheEnginesPause(bool recordedPause)
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoWithMessagesAt((10, recordedPause ? [new Core.Net.SetPauseMessage(true)] : [])), 10);

        HudStates.For(host).EnginePaused.ShouldBe(recordedPause);
    }

    /// <summary>On SourceTV `GetObserverMode` is the camera's stored number, with a view or without (`c_baseplayer.cpp:645`, B1108).</summary>
    [TestCase(ObserverModes.Fixed)]
    [TestCase(ObserverModes.InEye)]
    [TestCase(9)]
    [TestCase(ObserverModes.Roaming)]
    public void At_ASourceTvCamera_HasItsNumber(int number)
    {
        DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo([], [], [], []));
        host.IsHltv.ShouldBeTrue("the control");

        HudStates.At(
                new HudView(null, 0, null, null, null, null, 1f, 90f, number, Followed: null, Host: host), null, new float[16])
            .ObserverMode.ShouldBe(number);
    }

    /// <remarks>
    /// `CProxySniperRifleCharge` reads `m_flChargedDamage` off the client's own weapon (tf_weapon_sniperrifle.cpp:1329-1346), so
    /// the HUD reads the held entity's and not the packet's, since prediction charges a recorder's between packets: the local
    /// player's, or on SourceTV that of whom the camera looks through the eyes of (B998). The other cameras pin the engine's
    /// fallback to the local player; a real SourceTV client holds no weapon.
    /// </remarks>
    [TestCase(false, ObserverModes.InEye, 75f)]
    [TestCase(true, ObserverModes.InEye, 40f)]
    [TestCase(true, ObserverModes.Chase, 75f)]
    [TestCase(true, ObserverModes.Roaming, 75f)]
    public void At_AHeldRifle_IsTheViewedPlayersChargeAsTheClientHoldsIt(bool sourceTv, int mode, float expected)
    {
        System.Collections.Generic.Dictionary<string, Core.Schema.PropertyValue> none = [];
        SyntheticEffects.Placed[] placed =
        [
            new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2)),
            new(2, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2)),
            new(30, SyntheticEffects.RifleClass, none),
            new(31, SyntheticEffects.RifleClass, none),
        ];
        DemoHost host = SyntheticEffects.Played(
            sourceTv ? SyntheticEffects.Demo(placed, [], [], []) : SyntheticEffects.PointOfViewDemo(placed, []));
        ClientEntity Held(int index) => host.Entities!.Get(index)!;
        float Charge() =>
            HudStates.At(new HudView(null, 0, null, null, null, null, 1f, 90f, mode, Followed: 2, Host: host), null, new float[16]).ChargedDamage;

        host.IsHltv.ShouldBe(sourceTv, "the control");
        Charge().ShouldBe(0f);

        Held(30).Weapon = Held(30).Weapon with { ChargedDamage = 75f };
        Held(31).Weapon = Held(31).Weapon with { ChargedDamage = 40f };
        Held(1).ActiveWeapon = 30;
        Held(2).ActiveWeapon = 31;

        // Slot 1 is SourceTV's own client here, the local player, whose weapon is asked for out of anyone's eyes.
        Charge().ShouldBe(expected);

        // A recorder who watches from death: in eye the watched player's, in the chase camera their own.
        HudState watching = HudStates.From(Player() with { LifeState = 2, ObserverMode = ObserverModes.InEye, ObserverTarget = 2 }, 0) with { LocalIndex = 1 };
        HudStates.WithViewedCharge(watching, host).ChargedDamage.ShouldBe(40f);
        HudStates.WithViewedCharge(watching with { ObserverMode = ObserverModes.Chase }, host).ChargedDamage.ShouldBe(75f);
    }

    /// <remarks>
    /// **The HUD reads the server's ConVars as the host's packets left them** (B843, D283): the last `net_SetConVar` read,
    /// not the first. When each is read is the host's; the default with none read is the control that the lookup is the
    /// host's.
    /// </remarks>
    /// <param name="sets">Whether the demo sends `mp_timelimit` 30 and then 20.</param>
    /// <param name="expected">`mp_timelimit` once both are read.</param>
    [TestCase(true, "20")]
    [TestCase(false, "0")]
    public void For_AHostThatReadTwoSets_ReadsTheLatest(bool sets, string expected)
    {
        byte[] demo = SyntheticPlayer.DemoWithMessagesAt(
            (10, sets ? [SetConVar("mp_timelimit", "30")] : []),
            (20, sets ? [SetConVar("mp_timelimit", "20")] : []));

        HudStates.For(Hosted.At(demo, 20)).ConVars.GetString("mp_timelimit").ShouldBe(expected);
    }

    /// <summary>
    /// **A cap pulse is stamped on the clock the icons compare it with.** `SetCappingTeam` stamps `gpGlobals->curtime`
    /// (`c_team_objectiveresource.cpp:324-343`), which during a packet's entity read is the packet's `net_Tick`
    /// (`CClientState::ProcessTick`, `0x1801fb8c0`), and `CControlPointIcon` compares it with curtime
    /// (`hud_controlpointicons.cpp:845-865`), which <see cref="HudState.CurTime"/> carries. The demo's tick, 100, is a
    /// thousand ticks off the server's, so a stamp on the demo's clock lands 1000 ticks in the past.
    /// </summary>
    [Test]
    public void For_ACapStartedInAPacket_StampsThePulseOnTheServersClock()
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoWithCapping(100, 1100), 100);
        float interval = host.IntervalPerTick;
        HudState state = HudStates.For(host);

        float start = state.Objectives!.Points[0].Pulse.Start;

        start.ShouldBe(1100 * interval);
        ((state.CurTime - start) / interval).ShouldBeInRange(0f, 1f);
    }

    private static Core.Net.SetConVarMessage SetConVar(string name, string value) =>
        new([new System.Collections.Generic.KeyValuePair<string, string>(name, value)]);

    [Test]
    public void From_ADeadLifeState_IsNotAlive() =>
        HudStates.From(Player() with { LifeState = 2 }, 0).Alive.ShouldBeFalse();

    [Test]
    public void From_TheDesiredClass_IsThePlayersSharedDesiredClass() =>
        HudStates.From(Player() with { DesiredPlayerClass = 7 }, 0).DesiredPlayerClass.ShouldBe(
            7, "`m_Shared.GetDesiredPlayerClassIndex()`, which the spectator bar's tip asks (tf_spectatorgui.cpp:466)");

    [Test]
    public void From_ACoachingPlayer_CarriesTheFlagAndTheStudent()
    {
        // `pLocalPlayer->m_bIsCoaching` and `m_hStudent`, which the spectator GUI reads (tf_spectatorgui.cpp:314-319).
        HudState state = HudStates.From(Player() with { IsCoaching = true, Student = 6 }, 0);

        state.Coaching.ShouldBeTrue();
        state.Student.ShouldBe(6);
    }

    [Test]
    public void From_TheFlags_AreThePlayersMFFlags() =>
        HudStates.From(Player() with { Flags = (1 << 6) | 1 }, 0).Flags.ShouldBe(65, "FL_FROZEN | FL_ONGROUND (const.h:148, :158)");

    /// <remarks>
    /// A HUD element that places itself on a player asks his `GetAbsOrigin()` — `CFloatingHealthIcon::CalculatePosition`
    /// (tf_hud_target_id.cpp:1520) — which is where the frame drew him, an interpolation delay behind the newest
    /// recorded frame. His health is not interpolated, so only the position is taken from the drawn sample (B531).
    /// </remarks>
    [Test]
    public void WithDrawnPositions_APlayerTheFrameDrew_TakesHisDrawnPositionAndKeepsHisNewestState()
    {
        HudState state = default(HudState) with
        {
            Players = [Player() with { X = 100f, Health = 50 }, Player() with { EntityIndex = 2, X = 7f }],
        };

        HudState placed = HudStates.WithDrawnPositions(state, [Player() with { X = 60f, Y = 5f, Z = 9f, Health = 80 }]);

        placed.Players.ShouldBe(
            [Player() with { X = 60f, Y = 5f, Z = 9f, Health = 50 }, Player() with { EntityIndex = 2, X = 7f }]);
    }

    [Test]
    public void WithDrawnPositions_NoDrawnSample_ChangesNothing()
    {
        HudState state = default(HudState) with { Players = [Player() with { X = 100f }] };

        HudStates.WithDrawnPositions(state, null).Players.ShouldBeSameAs(state.Players);
    }

    /// <summary>A sapper's `GetAbsOrigin()` is its building's build point's, not the zeros it is sent at; one standing is where it is sent (B1228).</summary>
    [Test]
    public void WithHungBuildings_ASapperAndASentry_MovesTheSapperAlone()
    {
        SceneBuilding sentry = new(55) { Position = (10f, 20f, 30f) };
        SceneBuilding sapper = new(56) { Position = (0f, 0f, 0f), Hangs = true };
        SceneBuilding lost = new(57) { Position = (0f, 0f, 0f), Hangs = true };

        FakePosedEntities posed = new();
        posed.Origins[56] = Content.Assets.ParticleControlPoint.Unoriented(new System.Numerics.Vector3(11f, 20f, 64f));

        HudState placed = HudStates.WithHungBuildings(default(HudState) with { Buildings = [sentry, sapper, lost] }, posed, null);

        placed.Buildings.ShouldBe([sentry, sapper with { Position = (11f, 20f, 64f) }, lost with { Position = null }]);
    }

    /// <summary>`GetNumActivePipebombs` is a Demoman's, by his launcher (tf_player_shared.cpp:13065), and `IsShieldEquipped` as the server says (B1309).</summary>
    [TestCase(5, 4, true, 5)]
    [TestCase(5, 3, false, 0)]
    public void For_ARecordersSticky_IsCounted(int pipebombs, int playerClass, bool shield, int counted)
    {
        HudState state = HudStates.For(Hosted.At(SyntheticPlayer.DemoOfASticky(pipebombs, playerClass, shield), 100));

        (state.Pipebombs, state.ShieldEquipped, state.ArenaClassChanges).ShouldBe((counted, shield, 3));
    }

    /// <summary>The charge meters ask the weapon in the recorder's hand as the client holds it, and none where there is no host (B1309).</summary>
    [Test]
    public void For_AWeaponThatCharges_HasSinceWhen()
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoWithPlayerClassHud(0f, 0f, 30, (0f, 0f, 0f), 0u, 0), 100);
        ClientEntity held = host.Entities.ShouldNotBeNull().Get(30).ShouldNotBeNull();
        held.Weapon = held.Weapon with { ChargeBeginTime = 3.5f, DetonateTime = 4.5f };

        HudState state = HudStates.For(host);
        (state.ChargeBeginTime, state.DetonateTime).ShouldBe((3.5f, 4.5f));
        HudStates.For(null).ChargeBeginTime.ShouldBe(0f);
    }

    /// <summary>The open menus of his tools and whose classes the Spy's shows are the host's, and none is open with no weapon in his hand (tf_hud_base_build_menu.h:41-48, B1309).</summary>
    [TestCase(59, BuilderMenus.Build)]
    [TestCase(null, BuilderMenus.None)]
    public void For_HisToolsMenus_AreTheHosts(int? weapon, BuilderMenus menus)
    {
        DemoHost host = Hosted.At(
            SyntheticPlayer.DemoOfGestures(
                0.015f, team: 2, playerClass: 9, rules: null, alwaysLoser: false,
                new SyntheticPlayer.GestureSnapshot(100, 0f, 0) { RecorderSlot = 0, WeaponItem = weapon },
                new SyntheticPlayer.GestureSnapshot(101, 0f, 0) { RecorderSlot = 0, WeaponItem = weapon }),
            101);
        ClientEntityList entities = host.Entities.ShouldNotBeNull();
        (entities.BuilderMenus, entities.DisguiseMenuTeam, entities.MedicCallers) = (BuilderMenus.Build, SceneTeams.Blu, [new MedicCaller(3, 5f)]);

        (HudStates.For(host).BuilderMenus, HudStates.For(host).DisguiseMenuTeam).ShouldBe((menus, SceneTeams.Blu));
        HudStates.For(host).MedicCallers.ShouldBe([new MedicCaller(3, 5f)]);
        HudStates.For(null).MedicCallers.ShouldBeEmpty();
    }

    /// <summary>
    /// An Engineer's `m_aObjects` is `player_object_array`, sent to him alone (tf_player.cpp:723), less what the client has dormant or no more
    /// (c_tf_player.cpp:7678-7686); where it was never sent there is none, which is not the same as an empty one (B1309).
    /// </summary>
    [Test]
    public void For_AnEngineersObjects_AreHisListsInItsOrder()
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoWithBuilding(own: [1999, 55]), 100);
        HudStates.For(host).OwnObjects.ShouldBe([55]);
        host.Entities.ShouldNotBeNull().Get(55).ShouldNotBeNull().IsDormant = true;
        HudStates.For(host).OwnObjects.ShouldNotBeNull().ShouldBeEmpty();

        HudStates.For(Hosted.At(SyntheticPlayer.DemoWithBuilding(own: []), 100)).OwnObjects.ShouldNotBeNull().ShouldBeEmpty();
        Hosted.At(SyntheticPlayer.DemoWithBuilding(), 100).LocalObjects().ShouldBeNull();
        HudStates.For(Hosted.At(SyntheticPlayer.DemoOfASticky(1, playerClass: 4, shield: false), 100)).OwnObjects.ShouldBeNull("a Demoman has none");
    }

    /// <summary>What a HUD material asks of the local player is the host's (proxyplayer.cpp:189, :230, B1326), and nothing of nobody.</summary>
    [Test]
    public void MaterialWorld_OfTheLocalPlayer_IsWhereHeIsAndHowFastHeGoes()
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoOfASticky(1, playerClass: 4, shield: false), 100);
        host.Entities.ShouldNotBeNull().Get(1).ShouldNotBeNull().AbsVelocity = new System.Numerics.Vector3(300f, 400f, 5f);

        HudState state = HudStates.For(host);

        state.MaterialWorld.Velocity.ShouldBe(new System.Numerics.Vector3(300f, 400f, 5f));
        state.MaterialWorld.Center.ShouldBe(state.PlaceOf.ShouldNotBeNull()(1).ShouldNotBeNull().Center);
        (state.MaterialWorld.CurTime, state.MaterialWorld.CurTime > 0f).ShouldBe((state.CurTime, true));
        (state with { LocalIndex = 0, PlaceOf = _ => state.PlaceOf(1) }).MaterialWorld.Center.ShouldBeNull("the world's is nobody's");
    }

    /// <summary>A damage number asks of an entity its `GetAbsOrigin()` and `WorldSpaceCenter()` (tf_hud_account.cpp:624-630, B1309); there is none of no entity.</summary>
    [Test]
    public void PlaceOf_AnEntity_IsWhereTheClientHasIt()
    {
        HudState state = HudStates.For(Hosted.At(SyntheticPlayer.DemoWithBuilding(), 100));
        HudEntityPlace place = state.PlaceOf.ShouldNotBeNull()(55).ShouldNotBeNull();

        (place.Origin, place.Scale, place.FeignDeathReady).ShouldBe((new System.Numerics.Vector3(128.5f, -64.25f, 32.75f), 1f, false));
        place.Player.ShouldBeNull("a building");
        state.PlaceOf(1999).ShouldBeNull();

        DemoHost host = Hosted.At(SyntheticPlayer.DemoOfASticky(1, playerClass: 4, shield: false), 100);
        ClientEntity spy = host.Entities.ShouldNotBeNull().Get(1).ShouldNotBeNull();
        (spy.PlayerClass, spy.Team, spy.DisguiseTeam) = (8, 3, 2);
        spy.Conditions = new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0);
        HudStates.For(host).PlaceOf.ShouldNotBeNull()(1).ShouldNotBeNull().Player.ShouldBe(new HudHeldPlayer(8, 3, 2, true));
    }

    /// <summary>`UTIL_PlayerByIndex` and a handle find a player out of sight, whom the client keeps dormant (B1383); nobody where it holds none, or another thing.</summary>
    [Test]
    public void HeldPlayer_OneOutOfSight_IsHimAsLastReceived()
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoOfASticky(1, playerClass: 4, shield: false), 100);
        host.Entities.ShouldNotBeNull().Get(1).ShouldNotBeNull().IsDormant = true;

        HudState state = HudStates.For(host);

        state.Player(1).ShouldBeNull("out of sight");
        state.HeldPlayer(1).ShouldNotBeNull().EntityIndex.ShouldBe(1);
        state.HeldPlayer(1999).ShouldBeNull();
        HudStates.For(Hosted.At(SyntheticPlayer.DemoWithBuilding(), 100)).HeldPlayer(55).ShouldBeNull("a building");
    }

    /// <summary>One the frame does not hold, as where its model would not load, stands where the client has it: the engine asks no draw for `GetAbsOrigin()`.</summary>
    [Test]
    public void WithHungBuildings_OneTheFrameDoesNotHold_IsWhereTheClientHasIt()
    {
        DemoHost host = Hosted.At(SyntheticPlayer.DemoWithBuilding(), 100);
        SceneBuilding hung = new(55) { Position = (0f, 0f, 0f), Hangs = true };

        HudStates.WithHungBuildings(default(HudState) with { Buildings = [hung] }, new FakePosedEntities(), host).Buildings
            .ShouldBe([hung with { Position = (128.5f, -64.25f, 32.75f) }]);
    }

    private static DemoHost SourceTv => Hosted.At(SyntheticPlayer.DemoWithMessagesAt((100, [])), 100);

    private static DemoHost Pov => Hosted.At(SyntheticPlayer.DemoWithRecordedViews(
        (0, (0f, 0f, 64f)), (200, (0f, 0f, 64f))), 100);

    private static HudView View(DemoHost host, int mode = ObserverModes.Roaming, int? followed = null) =>
        new(null, 100, null, null, null, static name => name == "cl_hud" ? "1" : null, 12.5f, 106f, mode, followed, Host: host);

    /// <remarks>
    /// What the window adds to a tick's HUD state: its own clock (`gpGlobals->realtime`), the local player's `GetFOV()`,
    /// `engine->WorldToScreenMatrix()` and the client's convars — as it left the view (D214).
    /// </remarks>
    [Test]
    public void At_ATick_CarriesTheWindowsClockFovProjectionAndClientConVars()
    {
        float[] projection = [1f, 2f, 3f];
        HudState state = HudStates.At(View(SourceTv), null, projection);

        state.InGame.ShouldBeTrue("the control: a demo is open");
        state.RealTime.ShouldBe(12.5f);
        state.Fov.ShouldBe(106f);
        state.WorldToScreen.ShouldBeSameAs(projection);
        state.ConVars.Client.ShouldNotBeNull()("cl_hud").ShouldBe("1");
    }

    /// <remarks>
    /// **The window's per-tick ConVars reach the HUD's state** (B839 review 1, Sonnet): a tick of the frame read before a
    /// later run's set hears its own value through `HudConVars.At`. The control: a tick the window has no record for reads
    /// the window's ConVars as they are now.
    /// </remarks>
    [Test]
    public void At_ATickWithTheWindowsPerTickConVars_CarriesThemToTheHud()
    {
        HudState state = HudStates.At(
            View(SourceTv) with { ClientConVarsAt = static tick => tick == 10 ? static _ => "0" : null }, null, []);

        state.ConVars.At(10).Client.ShouldNotBeNull()("cl_hud").ShouldBe("0");
        state.ConVars.At(11).Client.ShouldNotBeNull()("cl_hud").ShouldBe("1", "the control: no record, the ConVars now");
    }

    /// <summary>`GetClientVoiceMgr()->IsPlayerSpeaking`: the window's speakers reach the HUD (B549 item 2).</summary>
    [Test]
    public void At_ATickWithSpeakers_CarriesThemToTheHud()
    {
        System.Collections.Generic.HashSet<int> speaking = [3, 5];

        HudStates.At(View(SourceTv) with { Speaking = speaking }, null, []).Speaking.ShouldBeSameAs(speaking);
        HudStates.At(View(SourceTv), null, []).Speaking.ShouldNotBeNull().ShouldBeEmpty("the control: the host heard no voice, so nobody");
    }

    /// <remarks>
    /// On SourceTV the local player's observer mode and target are the HLTV camera's (`C_BasePlayer::GetObserverMode`,
    /// c_baseplayer.cpp:645): this viewer's camera — first person is in-eye, the shoulder camera chase, free roaming. `GetPrimaryTarget` asks
    /// no mode (hltvcamera.cpp:275-292), so a free camera keeps whom it last watched; *seen* in TF2 by his item panel, which stays up (B1228).
    /// </remarks>
    [TestCase(ObserverModes.InEye)]
    [TestCase(ObserverModes.Chase)]
    [TestCase(ObserverModes.Roaming)]
    public void At_ADemoWithNoRecordedView_TakesItsObserverModeAndTargetFromTheCamera(int mode)
    {
        HudState state = HudStates.At(View(SourceTv, mode, followed: 7), null, []);

        state.ObserverMode.ShouldBe(mode);
        state.ObserverTarget.ShouldBe(7);
    }

    [Test]
    public void At_ACameraFollowingNobodyYet_HasNoObserverTarget() =>
        HudStates.At(View(SourceTv, ObserverModes.InEye, followed: null), null, []).ObserverTarget.ShouldBe(0);

    [Test]
    public void At_APointOfViewDemo_LeavesTheObserverModeTheDemoGave()
    {
        Pov.IsHltv.ShouldBeFalse("the control");

        HudState state = HudStates.At(View(Pov, ObserverModes.Chase, followed: 7), null, []);

        state.ObserverMode.ShouldBe(HudStates.For(Pov).ObserverMode);
        state.ObserverTarget.ShouldBe(HudStates.For(Pov).ObserverTarget);
    }

    [Test]
    public void At_PlayersTheFrameDrew_ArePlacedWhereItDrewThem()
    {
        DemoHost host = Hosted.At(SyntheticEffects.Demo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(100f, 0f, 0f, 2))],
            [],
            [],
            [],
            new SyntheticEffects.Effect(300, "CTETFBlood", new System.Collections.Generic.Dictionary<string, Core.Schema.PropertyValue>(System.StringComparer.Ordinal))), 100);
        System.Collections.Generic.List<ScenePlayer> players = [];
        host.PlayersInto(players);
        ScenePlayer recorded = players.ShouldHaveSingleItem();

        HudState state = HudStates.At(View(host), [recorded with { X = 60f }], []);

        (recorded.X, state.Players.ShouldNotBeNull().ShouldHaveSingleItem().X).ShouldBe((100f, 60f));
    }

    private static ScenePlayer Player() => new(1, 0f, 0f, 0f, 2, Health: 99, PlayerClass: 3);
}

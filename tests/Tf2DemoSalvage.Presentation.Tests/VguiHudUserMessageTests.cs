using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`USER_MESSAGE( PlayerPickupWeapon )` (clientmode_tf.cpp:2469-2475) reaching `CTFHudPlayerClass` as `localplayer_pickup_weapon`.</summary>
public sealed class VguiHudUserMessageTests
{
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Frame_APlayerPickupWeaponMessage_RefreshesTheClassModelPanel(bool sent, bool imageStillShown)
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1,
            Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3)],
            ConVars: new HudConVars(null, name => name == "cl_hud_playerclass_use_playermodel" ? "1" : null));

        host.BeginFrame(640, 480);
        hud.Frame(state);
        hud.PlayerStatus.PlayerClass.ClassImage.Visible = true;

        host.BeginFrame(640, 480);
        hud.Frame(state, userMessages: sent
            ? [new SceneUserMessage(10, 75, System.Array.Empty<byte>()) { Name = SceneUserMessage.PlayerPickupWeapon }]
            : null);

        // `UpdateModelPanel` with the player model in use hides the 2D image (tf_hud_playerstatus.cpp:436-442).
        hud.PlayerStatus.PlayerClass.ClassImage.Visible.ShouldBe(imageStillShown);
    }

    /// <summary>A voice menu's line is kept by its name, as Mann vs. Machine's messages are, and is the chat's (B1307).</summary>
    [Test]
    public void Frame_AVoiceSubtitle_ReachesTheChat()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1,
            Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3)], Names: new Dictionary<int, string> { [1] = "Caller" });

        host.BeginFrame(640, 480);
        hud.Frame(state, userMessages: [new SceneUserMessage(10, 25, new byte[] { 1, 0, 0 }) { Name = SceneUserMessage.VoiceSubtitle }]);

        hud.Chat.History.Text.ShouldContain("Caller");
    }

    /// <summary>`RDTeamPointsChanged` becomes `rd_team_points_changed` on the client (clientmode_tf.cpp:2373, B1332): the team's bar blinks, and for a steal the other's reserve.</summary>
    [TestCase(3, 0, 7f, 0f, 0f, 0f)]
    [TestCase(3, 3, 7f, 0f, 0f, 7f)]
    [TestCase(2, 3, 0f, 7f, 7f, 0f)]
    public void Frame_RobotDestructionsPointsChange_BlinksTheBars(int team, int method, float blue, float red, float blueEscrow, float redEscrow)
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 7f, 2, LocalIndex: 1)
        {
            ServerTime = 7f, RobotDestruction = new SceneRobotDestruction(false, 300, 7, 4, 0, 0, 0f, 0f, 45f, string.Empty, 0f, []),
            Rules = SceneGameRules.Unsent with { Present = true, PlayingRobotDestruction = true },
        };
        host.BeginFrame(640, 480);
        hud.Frame(state);

        host.BeginFrame(640, 480);
        hud.Frame(state, userMessages: [new SceneUserMessage(10, 51, new byte[] { 5, 0, (byte)team, (byte)method }) { Name = SceneUserMessage.RobotPointsChanged }]);

        TfHudRobotDestruction panel = hud.ObjectiveStatus.RobotDestruction.ShouldNotBeNull();
        (panel.BlueProgressBar.LastScoreTime, panel.RedProgressBar.LastScoreTime, panel.BlueProgressBarEscrow.LastScoreTime, panel.RedProgressBarEscrow.LastScoreTime)
            .ShouldBe((blue, red, blueEscrow, redEscrow));

        // A jump back to before it: the bar does not stand bright until the clock comes by again.
        host.BeginFrame(640, 480);
        hud.Frame(state with { CurTime = 3f, ServerTime = 3f }, reset: true);
        new[] { panel.BlueProgressBar, panel.RedProgressBar, panel.BlueProgressBarEscrow, panel.RedProgressBarEscrow }.ShouldAllBe(static bar => bar.LastScoreTime == 0f);
    }

    /// <summary>The points are a signed short, the lower byte first, and then the team and the method (clientmode_tf.cpp:2375-2377).</summary>
    [Test]
    public void RobotPointsChanged_OfPointsLost_AreNegative()
    {
        SceneGameEvent changed = VguiHud.RobotPointsChanged(10, [0xFE, 0xFF, 2, 3]);

        (changed.Tick, changed.Name, changed.GetInt("points"), changed.GetInt("team"), changed.GetInt("method")).ShouldBe((10, "rd_team_points_changed", -2, 2, 3));
    }

    /// <summary>
    /// The seconds before a match are the client's own event (teamplayroundbased_gamerules.cpp:3530, B1309): the announcer calls each once, and a skip into the
    /// middle calls the one it lands in, which the presenter silences, and hides a competitive match's crosshair.
    /// </summary>
    [Test]
    public void Frame_TheSecondsBeforeAMatch_AreCalledOnce()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3)])
        {
            Rules = SceneGameRules.Unsent with { Present = true, RestartRoundTime = 10f },
        };
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;

        foreach (float now in (float[])[5.5f, 5.9f, 6.1f, 7.5f, 9.5f, 10.5f])
        {
            Frame(now, false);
        }

        said.ShouldBe(["Announcer.RoundBegins5Seconds", "Announcer.RoundBegins4Seconds", "Announcer.RoundBegins3Seconds", "Announcer.RoundBegins1Seconds"]);
        hud.MatchStatus.DialogVariable("countdown").ShouldBe("0", "the match's own count hears it too");

        state = state with { Rules = state.Rules with { MatchGroup = 2 } };
        Frame(6.5f, true);
        hud.Crosshair.TimeToHideUntil.ShouldBe(6.5f + 4f);

        // A recording that begins in the countdown: its second is called as it goes on, not in the reset, which is silent.
        state = state with { Rules = state.Rules with { MatchGroup = -1 } };
        said.Clear();
        hud.AtDemosStart = true;
        Frame(5.5f, true);
        hud.AtDemosStart = false;
        Frame(5.53f, false);
        said.ShouldBeEmpty("the landing's own frames, whose sounds are thrown away");
        Frame(5.56f, false);
        said.ShouldBe(["Announcer.RoundBegins5Seconds"]);

        void Frame(float now, bool reset)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state with { CurTime = now }, reset: reset);
        }
    }

    /// <summary>`teamplay_broadcast_audio` (B1314) reaches the chat, which has the client mode's events, and is heard.</summary>
    [Test]
    public void Frame_ABroadcast_IsHeard()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3)]);
        SceneGameEvent won = new(
            10, "teamplay_broadcast_audio", new Dictionary<string, object?> { ["team"] = 2, ["sound"] = "Game.YourTeamWon" },
            new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 1 };
        List<string> said = [];
        hud.Chat.SoundEmitter = said.Add;

        host.BeginFrame(640, 480);
        hud.Frame(state with { Team = 2 }, [new HudGameEvent(won, 1f, [], 1, state.Rules, string.Empty, 0)]);

        said.ShouldBe(["Game.YourTeamWon"]);
    }

    /// <summary>
    /// `HOOK_HUD_MESSAGE( CHudDamageIndicator, Damage )` (tf_hud_damageindicator.cpp:106), `player_hurt` and `player_healonhit` (tf_hud_account.cpp:499, :309)
    /// reach their elements, and a seek forgets what they had (D270), B1309.
    /// </summary>
    [Test]
    public void Frame_WhatHurtsAndHeals_ReachesItsElements()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        ScenePlayer[] players = [new(1, 0f, 0f, 0f, 2, 100, 3, LifeState: 0), new(2, 50f, 0f, 0f, 3, 100, 3, LifeState: 0)];
        HudState state = new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: players)
        {
            PlaceOf = static _ => new HudEntityPlace(new(50f, 0f, 0f), new(50f, 0f, 40f), 1f, false),
        };
        Dictionary<int, Core.Net.PlayerInfo> roster = new() { [1] = new("a", 11, "A", 1, false, false), [2] = new("b", 12, "B", 2, false, false) };

        HudGameEvent Told(string name, Dictionary<string, object?> fields) =>
            new(new SceneGameEvent(10, name, fields, roster) { Read = 1 }, 1f, players, 1, state.Rules, string.Empty, 0);

        host.BeginFrame(640, 480);
        hud.Frame(
            state,
            [
                Told("player_hurt", new() { ["userid"] = 12, ["attacker"] = 11, ["damageamount"] = 40, ["health"] = 60 }),
                Told("player_healonhit", new() { ["entindex"] = 1, ["amount"] = 15 }),
            ],
            userMessages: [new SceneUserMessage(10, 21, default) { Name = SceneUserMessage.DamageName, Damage = new SceneDamage(50, new(9f, 0f, 0f), 1f) }]);

        (hud.DamageAccount.ShouldDraw(state), hud.HealthAccount.ShouldDraw(state), hud.DamageIndicator.ShouldDraw(state)).ShouldBe((true, true, true));

        host.BeginFrame(640, 480);
        hud.Frame(state, reset: true);
        (hud.DamageAccount.ShouldDraw(state), hud.HealthAccount.ShouldDraw(state), hud.DamageIndicator.ShouldDraw(state)).ShouldBe((false, false, false));

        // Its other four events (:500-503).
        foreach (HudGameEvent other in (HudGameEvent[])
        [
            Told("npc_hurt", new() { ["entindex"] = 90, ["attacker_player"] = 11, ["damageamount"] = 40, ["health"] = 60 }),
            Told("player_healed", new() { ["patient"] = 12, ["healer"] = 11, ["amount"] = 40 }),
            Told("player_bonuspoints", new() { ["points"] = 20, ["player_entindex"] = 1, ["source_entindex"] = 2 }),
            Told("building_healed", new() { ["building"] = 90, ["healer"] = 1, ["amount"] = 40 }),
        ])
        {
            host.BeginFrame(640, 480);
            hud.Frame(state, [other], reset: true);
            hud.DamageAccount.Items.Count.ShouldBe(1, other.Event.Name);
        }

        // No demo carries the bonus points as an event: the client makes it of this message (clientmode_tf.cpp:2335, B1335).
        host.BeginFrame(640, 480);
        hud.Frame(state, userMessages: [new SceneUserMessage(10, 52, new byte[] { 20, 1, 2 }) { Name = SceneUserMessage.PlayerBonusPoints }], reset: true);
        hud.DamageAccount.Items.Count.ShouldBe(1, "bonus points by message");
        host.BeginFrame(640, 480);
        hud.Frame(state, userMessages: [new SceneUserMessage(10, 52, new byte[] { 20, 2, 1 }) { Name = SceneUserMessage.PlayerBonusPoints }], reset: true);
        hud.DamageAccount.Items.Count.ShouldBe(0, "the control: another player's");

        // What the host's events are sifted by on their way here (`HudEventFeed.ResolveFrame`).
        VguiHud.ListensFor.IsSupersetOf(["player_hurt", "npc_hurt", "player_healed", "player_bonuspoints", "building_healed", "player_healonhit"]).ShouldBeTrue();
    }

    /// <summary>
    /// A seek to where a shield's charge is full does not sound as if it filled just now, and has the charge at once (D270), B1309; while it plays it sounds
    /// (tf_hud_demomanpipes.cpp:192).
    /// </summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Frame_AShieldsChargeFullWhereItLands_IsSilent(bool seeks, int sounds)
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;

        HudState Charge(float charge, float now) => new(true, true, 0, 175, true, 175, 260, now, 2, LocalIndex: 1, PlayerClass: 4,
            Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 175, 4, LifeState: 0) { ChargeMeter = charge }]) { ShieldEquipped = true, RealTime = now };

        for (int frame = 0; frame < 4; frame++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(Charge(50f, 1f + frame));
        }

        said.ShouldBeEmpty();

        for (int frame = 0; frame < 4; frame++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(Charge(100f, 9f + frame), reset: seeks && frame == 0);
        }

        said.Count.ShouldBe(sounds);
    }

    /// <summary>`USER_MESSAGE( MVMVictory )` and `mvm_mission_update` (tf_hud_mann_vs_machine_status.cpp:91, :1684) reach Mann vs. Machine's status, B1235.</summary>
    [Test]
    public void Frame_AMissionsMessageAndEvent_ReachItsStatus()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3)])
        {
            Rules = new SceneGameRules(true, 0, false),
        };
        SceneGameEvent spies = new(
            10, "mvm_mission_update", new Dictionary<string, object?> { ["class"] = 8, ["count"] = 2 }, new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 1 };
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;

        host.BeginFrame(640, 480);
        hud.Frame(
            state,
            [new HudGameEvent(spies, 1f, [], 1, state.Rules, string.Empty, 0)],
            userMessages: [new SceneUserMessage(10, 60, new byte[] { 1, 30 }) { Name = SceneUserMessage.MvmVictory }]);

        hud.MannVsMachineStatus.Heard.ServerEnds.ShouldBe(31f);
        said.ShouldBe([TfMannVsMachineHeard.SpyAlert]);

        // A seek takes what the host heard to there, none here, and the credits he has there without a sound (D270).
        for (int frame = 0; frame < 3; frame++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state with { PlayerClass = 3, Currency = 400, RealTime = 1f + (frame * 0.1f) }, reset: frame == 0);
        }

        (hud.MannVsMachineStatus.Heard, hud.CurrencyStatus.DialogVariable("currency")).ShouldBe((default, "$400"));
        said.Count.ShouldBe(1);
    }
}

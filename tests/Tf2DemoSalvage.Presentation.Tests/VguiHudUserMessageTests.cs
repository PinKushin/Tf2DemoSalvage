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

using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`player_account_changed`, which the client fires itself as the recorder's metal changes (c_tf_player.cpp:4800), in the HUD the viewer runs (B1309).</summary>
public sealed class VguiHudMetalTests
{
    /// <summary>Metal spent is told once, and a seek to where it is spent already tells of nothing but has the count (D270).</summary>
    [TestCase(false, "200 -130")]
    [TestCase(true, "")]
    public void Frame_AnEngineersMetalChanges_IsToldOnce(bool seeks, string told)
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());

        for (int frame = 0; frame < 6; frame++)
        {
            float now = 1f + (frame * 0.1f);
            HudState state = new(true, true, 0, 125, true, 125, 185, now, SceneTeams.Red, LocalIndex: 1, PlayerClass: 9,
                Players: [new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, 9, LifeState: 0) { Ammo = [0, 0, 0, frame < 3 ? 200 : 70, 0, 0, 0] }]) { RealTime = now };
            host.BeginFrame(640, 480);
            hud.Frame(state, reset: seeks && frame == 3);
        }

        (hud.Account.Visible, hud.Account.DialogVariable("metal"), string.Join(' ', hud.Account.Items.Select(static item => item.Amount))).ShouldBe((true, "70", told));
    }
}

using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`CHudBuildingStatusContainer_Engineer` and `_Spy` in the HUD the viewer runs (B1309).</summary>
public sealed class VguiHudBuildingTests
{
    /// <summary>His hurt sentry is drawn and heard, and a seek to where it was hurt already is silent (D270).</summary>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void Frame_AnEngineersHurtSentry_IsShownAndHeard(bool seeks, int sounds)
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;

        for (int frame = 0; frame < 6; frame++)
        {
            float now = 1f + (frame * 0.1f);
            SceneBuilding sentry = new(55) { ObjectType = SceneBuilding.Sentrygun, BuilderEntityIndex = 1, Health = frame < 3 ? 150 : 50, MaxHealth = 150, SentryAmmoShells = 150, UpgradeLevel = 1 };
            HudState state = new(true, true, 0, 125, true, 125, 185, now, SceneTeams.Red, LocalIndex: 1, PlayerClass: 9,
                Players: [new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, 9, LifeState: 0)]) { RealTime = now, Buildings = [sentry] };
            host.BeginFrame(640, 480);
            hud.Frame(state, reset: seeks && frame == 3);
        }

        (hud.EngineerBuildings.Visible, hud.SpyBuildings.Visible).ShouldBe((true, false));
        said.Count.ShouldBe(sounds);
        said.ShouldAllBe(static name => name == "Hud.Warning");
    }
}

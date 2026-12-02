using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The local `C_TFPlayer`'s part in `g_ItemEffectMeterManager`: `OnPlayerClassChange` sets the player (c_tf_player.cpp:5257),
/// a new `m_iSpawnCounter` fires `localplayer_respawn` (:4543, :7951), and a new entity after a seek starts again.
/// </summary>
public sealed class VguiHudItemEffectMeterTests
{
    [Test]
    public void Frame_TheLocalPlayersClass_MakesItsMeters()
    {
        (VguiSurfaceHost host, VguiHud hud) = Hud();

        Frame(host, hud, Spy(spawnCounter: 0));

        hud.ItemEffectMeters.Meters.Count.ShouldBe(9, "a spy's four, then every class's five");
        hud.ItemEffectMeters.Listening.ShouldBeTrue();
    }

    [Test]
    public void Frame_AnUnchangedLocalPlayer_KeepsItsMeters()
    {
        (VguiSurfaceHost host, VguiHud hud) = Hud();
        Frame(host, hud, Spy(spawnCounter: 0));
        TfHudItemEffectMeter first = hud.ItemEffectMeters.Meters[0];

        Frame(host, hud, Spy(spawnCounter: 0));

        hud.ItemEffectMeters.Meters[0].ShouldBeSameAs(first);
    }

    [Test]
    public void Frame_ANewSpawnCounter_RebuildsTheMeters()
    {
        (VguiSurfaceHost host, VguiHud hud) = Hud();
        Frame(host, hud, Spy(spawnCounter: 0));
        TfHudItemEffectMeter first = hud.ItemEffectMeters.Meters[0];

        Frame(host, hud, Spy(spawnCounter: 1));

        hud.ItemEffectMeters.Meters[0].ShouldNotBeSameAs(first, "localplayer_respawn runs SetPlayer (:163-181)");
    }

    [Test]
    public void Frame_ASeek_ClearsAndRemakesTheMeters()
    {
        (VguiSurfaceHost host, VguiHud hud) = Hud();
        Frame(host, hud, Spy(spawnCounter: 0));
        TfHudItemEffectMeter first = hud.ItemEffectMeters.Meters[0];

        Frame(host, hud, Spy(spawnCounter: 0), reset: true);

        first.Parent.ShouldBeNull("the old local player's destructor cleared it (:4072)");
        hud.ItemEffectMeters.Meters.Count.ShouldBe(9);
    }

    [Test]
    public void Frame_TheHudThink_RunsBeforeTheFramesPackets()
    {
        // engine.dll's host frame (0x1801a4570): `_Host_RunFrame_Input` (0x1801a5b90) reaches `HudProcessInput` and so
        // `CHud::Think` before `_Host_RunFrame_Client` (0x1801a5860) reads this frame's packets; `FRAME_RENDER_START`
        // comes after both, from `SCR_UpdateScreen` (0x1800e8b40, an earlier build's; 0x1800e9d40 in PE 0x6AC41507) in `_Host_RunFrame_Render` (0x1801a5d30).
        (VguiSurfaceHost host, VguiHud hud) = Hud();
        ScenePlayer alive = Spy(spawnCounter: 0);
        ScenePlayer dead = alive with { LifeState = 2 };

        Frame(host, hud, alive);
        TfHudItemEffectMeter cloak = hud.ItemEffectMeters.Meters.Single(meter => meter.GetType() == typeof(TfHudItemEffectMeter));
        cloak.Visible.ShouldBeFalse("made by this frame's packets, after the HUD thought");

        Frame(host, hud, dead);
        cloak.Visible.ShouldBeTrue("this frame's think saw the last frame's living spy");

        Frame(host, hud, dead);
        cloak.Visible.ShouldBeFalse();
    }

    /// <summary>
    /// **A seek lands on the playthrough's item effect meters** (D270, above Valve; B876 fix 15, item 2 (d)): the meters are not
    /// reset by a seek but made again from the reset frame's local player (`LocalPlayerLifecycle`: a new entity, its class set
    /// and its spawn counter heard as a respawn). The playthrough respawned at tick 100 and died at 950; the seek's reset frame
    /// at 867, the window unpainted, the landing at 1000 — each meter's kind and visibility as the playthrough's. Shown equal:
    /// no change was needed (sabotaged: a reset frame that takes the local player's class and spawn counter as already heard
    /// makes no meters, where the playthrough has nine).
    /// </summary>
    [Test]
    public void Frame_ASeeksLanding_ShowsThePlaythroughsMeters()
    {
        static ScenePlayer At(int tick) => Spy(spawnCounter: tick >= 100 ? 1 : 0) with { LifeState = tick >= 950 ? 2 : 0 };
        static (string, bool)[] Shown(VguiHud hud) => [.. hud.ItemEffectMeters.Meters.Select(meter => (meter.GetType().Name, meter.Visible))];

        (VguiSurfaceHost played, VguiHud playthrough) = Hud();

        for (int tick = 0; tick <= 1000; tick++)
        {
            Frame(played, playthrough, At(tick));
        }

        (VguiSurfaceHost host, VguiHud sought) = Hud();

        // The moment drawn before: a scout's.
        Frame(host, sought, new ScenePlayer(1, 0f, 0f, 0f, 2, 125, 1) { SpawnCounter = 4 });
        Frame(host, sought, At(867), reset: true, paint: false);

        for (int tick = 868; tick <= 1000; tick++)
        {
            Frame(host, sought, At(tick), paint: tick == 1000);
        }

        Shown(playthrough).Length.ShouldBe(9, "the control: a spy's meters");
        Shown(sought).ShouldBe(Shown(playthrough));
    }

    private static (VguiSurfaceHost Host, VguiHud Hud) Hud()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();

        return (host, new VguiHud(host, new EntityModelSet()));
    }

    private static void Frame(VguiSurfaceHost host, VguiHud hud, ScenePlayer spy, bool reset = false, bool paint = true)
    {
        host.BeginFrame(640, 480);
        hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: [spy]), reset: reset, paint: paint);
    }

    private static ScenePlayer Spy(int spawnCounter) => new(1, 0f, 0f, 0f, 2, 100, 8) { SpawnCounter = spawnCounter };
}

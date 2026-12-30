using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A real recorder's hit reaches the damage numbers through the production chain: the host, the feed and the state (B1309).</summary>
/// <remarks>**The output-level assertion** (<c>docs/memory/output-level-assertion-or-it-is-not-done.md</c>). lcor; skips without it.</remarks>
public sealed class CorpusDamageNumberTests
{
    private const string PovDemo = "tf2-2026-pub-pov-clean";

    [Test]
    public void HandleGameEvent_ARealRecordersFirstHit_HasANumberAndASound()
    {
        using IEnumerator<(DemoHost Host, HostFrame Frame)> walk = Probe.HostTicks.Walk(Corpus.Demo(PovDemo));
        HudEventFeed feed = new();
        HudViewport viewport = Viewport();
        TfDamageAccountPanel panel = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        List<TfHitSound> sounds = [];
        panel.HitSound = sounds.Add;

        while (sounds.Count == 0 && walk.MoveNext())
        {
            DemoHost host = walk.Current.Host;
            (_, IReadOnlyList<SceneGameEvent> heard, _) = feed.Advance(0f, host, host.PlaybackTick);

            foreach (HudGameEvent hit in HudEventFeed.ResolveFrame([.. heard.Where(static fired => fired.Name == "player_hurt")], string.Empty))
            {
                HudState state = HudStates.For(host);
                state = state with { ConVars = new HudConVars(state.ConVars.Find, static name => name is "hud_combattext" or "tf_dingalingaling" ? "1" : null) };
                panel.ShouldDraw(state).ShouldBeFalse("nobody was hit by him yet");
                panel.HandleGameEvent(hit, state);

                if (sounds.Count > 0)
                {
                    panel.ShouldDraw(state).ShouldBeTrue($"the number at tick {hit.Event.Tick}");
                    hit.Event.PlayerForUserId(hit.Event.GetInt("attacker")).ShouldBe(state.LocalIndex);
                    break;
                }
            }
        }

        sounds.ShouldHaveSingleItem().Script.ShouldBe("Player.HitSoundDefaultDing");
    }

    private static HudViewport Viewport()
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english"),
        };
    }
}

using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **A seek's spectator tip is the playthrough's** (D270, above Valve; B876 fix 10 (d)): `g_TFTips` walks one class-tip index
/// and one random stream at every change since the HUD was made, so a seek draws every change to its reset frame again from a
/// fresh walk (<see cref="TfSpectatorGui.RestoreTips"/>).
/// </summary>
public sealed class TfSpectatorGuiTipReplayTests
{
    private const double Interval = 0.015d;

    /// <summary>The ticks a seek's window plays after its reset frame: `SceneCheckpoints.SpacingTicks`.</summary>
    private const int Window = 133;

    /// <summary>
    /// A point-of-view recorder wants the Soldier to tick 1500, nothing (a random tip of any class) to 3000, then the Scout; the
    /// GUI updates every tick it is up — hidden 2160 to 2210, over the ten-second change due at 2167, which the playthrough
    /// makes at 2211 instead — a tip every ten seconds of curtime and at each class change. A seek to each target — a reset
    /// frame at the window's first tick after another moment entirely, the window played after — lands on the playthrough's
    /// tip. Red at 2850 with the replay stepping where the GUI was hidden (its next change due at 2834, the playthrough's at
    /// 2878).
    /// </summary>
    /// <param name="target">The tick sought.</param>
    /// <param name="predicted">
    /// The playthrough's tip, or null where it is a random draw: soldier one at 0, two at 667 (10.005 s), the walk wrapped to one
    /// at 1334; random from 1500; and at 3000 the Scout's SECOND tip, the index one class-tip call on (`m_iCurrentClassTip` is
    /// shared by every class and the random tips leave it, tf_tips.cpp:143-171). Red with no replay at 1400 (soldier two: the
    /// moment before had moved the index), and at 1400 and 3100 with the replay's tips not fresh.
    /// </param>
    [TestCase(1400, "Tip: soldier one")]
    [TestCase(2600, null)]
    [TestCase(2850, null)]
    [TestCase(3100, "Tip: scout two")]
    public void RestoreTips_ASeeksResetFrame_LandsOnThePlaythroughsTip(int target, string? predicted)
    {
        (TfSpectatorGui played, HudState state, Dictionary<string, string> strings) = TfSpectatorGuiConformanceTests.BuiltPlainWithStrings();
        HudState pov = Pov(state, strings);

        for (int tick = 0; tick <= target; tick++)
        {
            played.Update(At(pov, tick));
        }

        string playthrough = Tip(played);

        (TfSpectatorGui sought, _, Dictionary<string, string> soughtStrings) = TfSpectatorGuiConformanceTests.BuiltPlainWithStrings();
        HudState soughtPov = Pov(state, soughtStrings);
        int first = target - Window;
        List<HudStep> changes = [];
        TfTipClock clock = default;

        // As the host's carry keeps them, the reset frame's own tick heard too.
        for (int tick = 0; tick <= first; tick++)
        {
            if (HudStep.Of(At(soughtPov, tick)) is { Updates: true } step && clock.Changes(step))
            {
                changes.Add(step);
            }
        }

        // Whatever the viewer drew before: another moment entirely.
        sought.Update(At(soughtPov, 5000));
        sought.RestoreTips(changes, At(soughtPov, first));

        for (int tick = first; tick <= target; tick++)
        {
            sought.Update(At(soughtPov, tick));
        }

        if (predicted is not null)
        {
            playthrough.ShouldBe(predicted, "the control: the playthrough's tip");
        }

        Tip(sought).ShouldBe(playthrough);
    }

    /// <summary>The state at a tick: the clock, and the class the recorder wants then.</summary>
    private static HudState At(HudState pov, int tick) => pov with
    {
        CurTime = (float)(tick * Interval),
        DesiredPlayerClass = ClassAt(tick),
        SpectatorGuiShown = tick is < 2160 or > 2210,
    };

    private static int ClassAt(int tick)
    {
        if (tick < 1500)
        {
            return 3;
        }

        return tick < 3000 ? 0 : 1;
    }

    private static string Tip(TfSpectatorGui gui) => ((VguiLabel)gui.FindChildByName("TipLabel")!).Text;

    /// <summary>A POV recorder on RED with the panel up; two tips each for the Scout and the Soldier, and the abuse tip.</summary>
    private static HudState Pov(HudState state, Dictionary<string, string> strings)
    {
        strings["Tip_Fmt"] = "Tip: %s1";
        strings["Tip_1_Count"] = "2";
        strings["Tip_1_1"] = "scout one";
        strings["Tip_1_2"] = "scout two";
        strings["Tip_3_Count"] = "2";
        strings["Tip_3_1"] = "soldier one";
        strings["Tip_3_2"] = "soldier two";
        strings["Tip_Abuse_Report"] = "report abuse";

        return state with
        {
            IsHltv = false,
            SpectatorGuiShown = true,
            HasLocalPlayer = true,
            Team = SceneTeams.Red,
        };
    }
}

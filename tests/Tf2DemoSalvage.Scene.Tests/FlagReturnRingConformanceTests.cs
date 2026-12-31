using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CCaptureFlagReturnIcon::DrawReturnProgressBar` (`entity_capture_flag.cpp:2912-3040`, B1351): the ring over a dropped flag.</summary>
public sealed class FlagReturnRingConformanceTests
{
    private static readonly Vector3 At = new(100f, 200f, 300f), Right = Vector3.UnitX, Up = Vector3.UnitZ;

    /// <summary>A whole ring, 20 each way about its origin, in its team's color.</summary>
    [TestCase(2, 1f, 0f, 0f)]
    [TestCase(3, 0f, 0f, 1f)]
    [TestCase(0, 200f / 255f, 200f / 255f, 200f / 255f)]
    public void Build_ADroppedFlag_IsARingInItsTeamsColor(int team, float red, float green, float blue)
    {
        DetailSpriteVertex[] ring = [.. Built(Flag(team: team), curTime: 40f)["vgui/flagtime_empty"]];

        (Place(ring[0]), Place(ring[2])).ShouldBe((new Vector3(80f, 200f, 320f), new Vector3(120f, 200f, 280f)));
        (ring[0].U, ring[0].V, ring[2].U, ring[2].V).ShouldBe((0f, 0f, 1f, 1f));
        ring.Select(static corner => (corner.Red, corner.Green, corner.Blue, corner.Alpha)).Distinct().ShouldBe([(red, green, blue, 1f)]);
    }

    /// <summary>
    /// What is left of its 60 seconds, of which none, then the first eighth's half, then three quarters are gone: the eighths not begun whole, and the one
    /// begun from as far along the square's side.
    /// </summary>
    [TestCase(40f, 8, 0.5f, 0f)]
    [TestCase(43.75f, 8, 0.75f, 0f)]
    [TestCase(85f, 2, 0f, 0.5f)]
    [TestCase(100f, 0, 0f, 0f)]
    public void Build_AsTimeGoes_LeavesTheEighthsNotGone(float curTime, int eighths, float u, float v)
    {
        List<DetailSpriteVertex> left = Built(Flag(), curTime)["vgui/flagtime_full"];

        left.Count.ShouldBe(eighths * 3);

        if (eighths > 0)
        {
            (left[0].U, left[0].V).ShouldBe((0.5f, 0.5f));
            (left[1].U, left[1].V).ShouldBe((u, v));
            Place(left[1]).ShouldBe(At + new Vector3((u - 0.5f) * 40f, 0f, (0.5f - v) * 40f));
        }
    }

    /// <summary>The later of its two times, as a flag that turns neutral first has both (`GetReturnProgress`, `:2583`).</summary>
    [Test]
    public void Build_AFlagThatTurnsNeutral_CountsToTheLaterTime() =>
        Built(Flag() with { ResetTime = 0f, NeutralTime = 100f }, curTime: 85f)["vgui/flagtime_full"].Count.ShouldBe(2 * 3);

    /// <summary>None for a flag that stays, between rounds, or from a view lying on its side.</summary>
    [TestCase(60f, 4, 0f, true)]
    [TestCase(60f, null, 0f, true)]
    [TestCase(0f, 4, 0f, false)]
    [TestCase(60f, 5, 0f, false)]
    [TestCase(60f, 3, 0f, false)]
    [TestCase(60f, 4, 0.96f, false)]
    [TestCase(60f, 4, -0.96f, false)]
    public void Draws_AFlagsRing_OnlyWhileItMayBeCaptured(float maxReset, int? roundState, float tilt, bool draws) =>
        FlagReturnRing.Draws(Flag() with { MaxResetTime = maxReset }, roundState, new Vector3(0f, 0f, tilt)).ShouldBe(draws);

    /// <summary>The view's right is laid level; its up is not.</summary>
    [Test]
    public void Build_AViewOnItsSide_LaysTheRightLevel()
    {
        Dictionary<string, List<DetailSpriteVertex>> made = [];
        SceneFlag flag = Flag();

        FlagReturnRing.Build(flag, At, new Vector3(0.6f, 0f, 0.8f), Vector3.UnitZ, 40f, 20f, Into(made));

        Place(made["vgui/flagtime_empty"][0]).ShouldBe(new Vector3(80f, 200f, 320f));
    }

    private static SceneFlag Flag(int team = 2) =>
        new(1, team, 2, false, false, 0, string.Empty, default, 0, 0f) { ResetTime = 100f, MaxResetTime = 60f };

    private static Dictionary<string, List<DetailSpriteVertex>> Built(SceneFlag flag, float curTime)
    {
        Dictionary<string, List<DetailSpriteVertex>> made = [];

        FlagReturnRing.Build(flag, At, Right, Up, curTime, FlagReturnRing.SizeOf(null), Into(made));
        return made;
    }

    private static System.Func<string, List<DetailSpriteVertex>> Into(Dictionary<string, List<DetailSpriteVertex>> made) => name => made[name] = [];

    private static Vector3 Place(DetailSpriteVertex corner) => new(corner.X, corner.Y, corner.Z);
}

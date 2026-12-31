using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>Pass Time's marks in the world (`tf_hud_passtime_reticle.cpp`, `tf_weapon_passtime_gun.cpp:915-984`, B1349), quoted with <see cref="PasstimeReticles"/>.</summary>
public sealed class PasstimeReticlesConformanceTests
{
    private const int Me = 1, Mate = 2, Foe = 3, Ball = 50, Goal = 60, Red = 2, Blu = 3;
    private const string Ring = "passtime/hud/passtime_ball_reticle_piece_1", Arrows = "passtime/hud/passtime_ball_reticle_piece_2";
    private const string Lock = "passtime/hud/passtime_ball_reticle_passlock", Ask = "passtime/hud/passtime_pass_to_me_prompt";
    private const string RedShield = "passtime/hud/passtime_teamicon_red", BlueShield = "passtime/hud/passtime_teamicon_blue";

    /// <summary>A loose ball a thousand ahead: 64 across times 1 + 2 × ( 1000 − 768 ) / 3328, at 180 of 255.</summary>
    [Test]
    public void Step_ALooseBall_HasItsRing()
    {
        IReadOnlyList<ImpactQuad> quads = Seen(Frame());

        quads.Select(static quad => quad.Material).ShouldBe([Ring, Arrows]);
        quads.ShouldAllBe(static quad => quad.Origin == new Vector3(1000f, 0f, 0f) && quad.Normal == -Vector3.UnitX);
        quads[0].Scale.Start.ShouldBe(64f * (1f + (2f * 232f / 3328f)), 0.001f);
        quads[0].Alpha.Start.ShouldBe(180f / 255f, 0.0001f);
        quads[0].Color.X.ShouldBe(0xF5 / 255f, 0.0001f);
    }

    /// <summary>`GetBallReticleTarget`: another team's, a hidden one, or whom an observer watches has none; a mate who carries it does.</summary>
    [TestCase(Blu, false, 0, null, 0)]
    [TestCase(Red, false, 0, null, 2)]
    [TestCase(0, true, 0, null, 0)]
    [TestCase(0, false, Mate, null, 2)]
    [TestCase(0, false, Foe, null, 0)]
    [TestCase(0, false, 0, Ball, 0)]
    public void Step_WhoseTheBallIs_DecidesItsRing(int team, bool hidden, int carrier, int? watched, int marks) =>
        Seen(Frame() with { BallTeam = team, BallHidden = hidden, Carrier = carrier, Observing = watched })
            .Count(static quad => quad.Material is Ring or Arrows).ShouldBe(marks);

    /// <summary>`(int)( fmodf( 0.5, 1 ) * 255 )` at a sixth of a second, and twice as wide.</summary>
    [Test]
    public void Step_ABallThatHomes_BlinksAtTwiceTheWidth()
    {
        ImpactQuad ring = Seen(Frame() with { Homing = true, CurTime = 1f / 6f })[0];

        ring.Alpha.Start.ShouldBe(127f / 255f, 0.005f);
        ring.Scale.Start.ShouldBe(128f * (1f + (2f * 232f / 3328f)), 0.001f);
    }

    /// <summary>A mark turns by its own speed while it is drawn (`fx_quad.cpp:79`), from 180.</summary>
    [Test]
    public void Step_AMarkThatIsSeen_TurnsAndOneThatIsNotStands()
    {
        PasstimeReticles marks = new();

        marks.Step(Frame() with { FrameTime = 0.25f });
        marks.Effect.Quads[0].Yaw.ShouldBe(270f, 0.01f);
        marks.Step(Frame() with { FrameTime = 0.25f, BallHidden = true });
        marks.Effect.Quads.ShouldBeEmpty();
        marks.Step(Frame() with { FrameTime = 0.25f });
        marks.Effect.Quads[0].Yaw.ShouldBe(0f, 0.01f);
    }

    /// <summary>His own team's goals while he carries it, by how straight he looks at them; the arrow a quarter of a second in is 48 up.</summary>
    [TestCase(Red, false, 2)]
    [TestCase(Blu, false, 0)]
    [TestCase(Red, true, 0)]
    public void Step_AGoalWhileHeCarriesTheBall_IsMarked(int team, bool disabled, int marks)
    {
        IReadOnlyList<ImpactQuad> quads = Seen(
            Alone() with { CurTime = 0.625f, Goals = [(Goal, team, disabled, new Vector3(2000f, 0f, 0f))] });

        quads.Count.ShouldBe(marks);

        if (marks > 0)
        {
            // cos( 6.25 ) is 0.99945, and 0.3 of 120 for one straight ahead.
            quads[0].Alpha.Start.ShouldBe(35f / 255f, 0.0001f);
            quads[1].Origin.Z.ShouldBe(24f, 0.001f);
            quads[1].Alpha.Start.ShouldBe(28f / 255f, 0.0001f);
        }
    }

    [Test]
    public void Step_AGoalFarAside_IsNotMarked() =>
        Seen(Alone() with { Goals = [(Goal, Red, false, new Vector3(100f, 200f, 0f))] }).ShouldBeEmpty();

    /// <summary>His target: three marks twice as wide, whole ring; with none, the mate nearest the middle he could pass to, faint.</summary>
    [TestCase(Mate, 128f, 1f)]
    [TestCase(0, 64f, 80f / 255f)]
    public void Step_AMateHeCouldPassTo_IsMarked(int target, float width, float ring)
    {
        IReadOnlyList<ImpactQuad> quads = Seen(Frame() with { Carrier = Me, PassTarget = target, CurTime = 0.1f });

        quads.Select(static quad => quad.Material).ShouldBe([Lock, Ring, Arrows]);
        quads[1].Scale.Start.ShouldBe(width, 0.001f);
        quads[1].Alpha.Start.ShouldBe(ring, 0.0001f);
        quads[1].Origin.ShouldBe(new Vector3(500f, 50f, 41f));
    }

    /// <summary>`BValidPassTarget` and the pickup's conditions: a stealthed or invulnerable mate, or one a wall hides, is none.</summary>
    [TestCase(PlayerConditions.Invulnerable, 1f, 0)]
    [TestCase(PlayerConditions.Disguised, 1f, 0)]
    [TestCase(PlayerConditions.Aiming, 1f, 3)]
    [TestCase(PlayerConditions.Aiming, 0.5f, 0)]
    public void Step_AMateWhoCannotTakeIt_IsNoHint(int condition, float sight, int marks)
    {
        PasstimeFrame frame = Frame() with { Carrier = Me, Trace = Tracing(sight) };

        Seen(frame with { Players = [frame.Players[0], frame.Players[1] with { Conditions = Having(condition) }] })
            .Count(static quad => quad.Material is Lock or Ring or Arrows).ShouldBe(marks);
    }

    /// <summary>A shield on whom a wall hides: mates always, foes while he carries it, by the server's two settings.</summary>
    [TestCase(false, 0.5f, 2f, 1f, new[] { RedShield })]
    [TestCase(true, 0.5f, 2f, 1f, new[] { RedShield, BlueShield })]
    [TestCase(true, 1f, 2f, 1f, new string[0])]
    [TestCase(true, 0.5f, 0f, 0f, new string[0])]
    [TestCase(false, 0.5f, 1f, 2f, new[] { BlueShield })]
    public void Step_OneBehindAWall_HasHisTeamsShield(bool carries, float sight, float friends, float enemies, string[] shields)
    {
        PasstimeFrame frame = Frame() with
        {
            Carrier = carries ? Me : 0,
            Trace = Tracing(sight),
            Setting = name => name.EndsWith("friends", System.StringComparison.Ordinal) ? friends : enemies,
        };

        Seen(frame).Where(static quad => quad.Material is RedShield or BlueShield).Select(static quad => quad.Material).ShouldBe(shields);
    }

    /// <summary>Over one who asks for it, on every other tenth of a second; a foe's only to whoever carries it or watches.</summary>
    [TestCase(Mate, 0.15f, 0, null, 1)]
    [TestCase(Mate, 0.05f, 0, null, 0)]
    [TestCase(Foe, 0.15f, 0, null, 0)]
    [TestCase(Foe, 0.15f, Me, null, 1)]
    [TestCase(Foe, 0.15f, 0, 0, 1)]
    [TestCase(Mate, 9.15f, 0, null, 0)]
    public void Step_OneWhoAsksForTheBall_HasAPromptOverHim(int asks, float curTime, int carrier, int? watched, int prompts)
    {
        PasstimeFrame frame = Frame() with { CurTime = curTime, Carrier = carrier, Observing = watched };

        Seen(frame with { Players = [.. frame.Players.Select(player => player with { AskForBallTime = player.Index == asks ? 5f : 0f })] })
            .Count(static quad => quad.Material == Ask).ShouldBe(prompts);
    }

    /// <summary>
    /// Where a throw lands while he winds up: on what the trace meets, flat on it, with a ring that faces him. It stays while the ball
    /// leaves his hands, and goes with the gun.
    /// </summary>
    [Test]
    public void Step_AThrowWoundUp_IsMarkedWhereItLands()
    {
        PasstimeReticles marks = new();
        List<float> widths = [];
        PasstimeFrame frame = Frame() with
        {
            Carrier = Me,
            Players = Alone().Players,
            Throw = new PasstimeThrow(1, 1, Vector3.UnitX, Vector3.Zero),
            Setting = static name => name switch
            {
                "tf_passtime_throwspeed_scout" => 700f,
                "tf_passtime_throwarc_scout" => 0.1f,
                "tf_passtime_ball_sphere_radius" => 7.2f,
                "tf_passtime_ball_damping_scale" => 0.01f,
                _ => 0f,
            },
            Trace = (from, to, half) =>
            {
                widths.Add(half);

                return to.Z > -100f ? Hit(1f) : Hit((from.Z + 100f) / (from.Z - to.Z)) with { Normal = (0f, 0f, 1f) };
            },
        };

        marks.Step(frame);

        ImpactQuad[] bounce = [.. marks.Effect.Quads];
        bounce.Select(static quad => (quad.Material, quad.Scale.Start)).ShouldBe([(Lock, 160f), (Ring, 80f)]);
        bounce[0].Normal.ShouldBe(Vector3.UnitZ);
        bounce[1].Normal.ShouldBe(-Vector3.UnitX);
        bounce[0].Origin.Z.ShouldBe(-100f, 0.01f);

        // 700 along ( 0.9, 0, 0.1 ) made a unit long: 695.7 and 77.3, so 164 down from his eyes after 0.74 of a second.
        bounce[0].Origin.X.ShouldBe(515f, 8f);
        widths.ShouldAllBe(static half => half > 2.39f && half < 2.41f);

        marks.Step(frame with { Throw = new PasstimeThrow(3, 1, Vector3.UnitX, Vector3.Zero), Carrier = 0, BallHidden = true });
        marks.Effect.Quads.Count.ShouldBe(2, "thrown: it stays");
        marks.Step(frame with { Throw = null, Carrier = 0, BallHidden = true });
        marks.Effect.Quads.ShouldBeEmpty();
    }

    [Test]
    public void EffectMaterials_OfEveryMap_HoldTheMarks() =>
        ((string[])[Ring, Arrows, Lock, Ask, RedShield, BlueShield]).ShouldBeSubsetOf(LoadedMap.EffectMaterials);

    /// <summary>He has the ball and is alone.</summary>
    private static PasstimeFrame Alone() => Frame() with { Carrier = Me, Players = [Player(Me, Red, Vector3.Zero)] };

    private static IReadOnlyList<ImpactQuad> Seen(PasstimeFrame frame)
    {
        PasstimeReticles marks = new();
        marks.Step(frame);

        return [.. marks.Effect.Quads];
    }

    /// <summary>RED's player at the start of the world who looks along it, a mate at 500, a foe at 700 and a loose ball at 1000, with nothing between.</summary>
    private static PasstimeFrame Frame() => new(
        CurTime: 0f,
        FrameTime: 0f,
        Eye: Vector3.Zero,
        Forward: Vector3.UnitX,
        OnScreen: static at => new Vector2(at.Y, at.Z).Length() / at.X,
        Local: Me,
        Observing: null,
        Players: [Player(Me, Red, Vector3.Zero), Player(Mate, Red, new Vector3(500f, 50f, 0f)), Player(Foe, Blu, new Vector3(700f, -50f, 0f))],
        Ball: Ball,
        BallTeam: 0,
        BallHidden: false,
        BallCenter: new Vector3(1000f, 0f, 0f),
        Carrier: 0,
        Homing: false,
        PassTarget: 0,
        MaxPassRange: 2000f,
        Goals: [],
        Throw: null,
        Setting: static name => name.EndsWith("friends", System.StringComparison.Ordinal) ? 2f : 1f,
        Trace: Tracing(1f));

    private static PasstimePlayer Player(int index, int team, Vector3 feet) => new(
        index, team, true, default, 0, feet == Vector3.Zero ? new Vector3(0f, 0f, 64f) : feet + new Vector3(0f, 0f, 65f), feet + new Vector3(0f, 0f, 41f), -1f, false);

    private static PlayerConditions Having(int condition) => new(1 << condition, 0, 0, 0, 0);

    private static System.Func<Vector3, Vector3, float, BspTrace> Tracing(float fraction) => (_, _, _) => Hit(fraction);

    private static BspTrace Hit(float fraction) => new(fraction, -1, (0f, 0f, 0f), false);
}

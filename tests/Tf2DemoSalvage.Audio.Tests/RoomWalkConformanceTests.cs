using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The room TF2 measures round the listener, and the preset it makes of it (B1020).</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23. The rooms here are boxes, so every ray's length is known.
///
/// <code>
/// 0x1800229e0  a frame: nothing within 0.25 s of host_time of the last change; three rays; a finished walk is judged when all rooms were asked
/// 0x1800241e0  a walk begins unless the floor is more than 72 below; its center is set from the floor when that was struck and is no sky
/// 0x180023fb0  the center: floor + 129 under more than 128 units, + 113 under more than 112, else 1 under the ceiling
/// 0x180024500  a ray: world only; under 8 again with props where it met nothing or sky. Sky, or nothing past 2,400 up, is open
/// 0x180023b90  a hit: its length, but for 8 to 18 the height of its higher end over the floor there
/// 0x1800220a0  the reduction: the pair of spans with the larger area, or the longest span where the areas are within a quarter
/// 0x180023160  forty rooms remembered: near (their reach, 480 at most) and in sight; the largest one's preset, 0x1800238a0
/// 0x180032840  its kind; 0x180032b40 its classes; 0x180032f30 the blend, class / 5 of the way, squared for sizes; cutoff back by class / 4
/// </code>
/// </remarks>
[TestFixture]
public sealed class RoomWalkConformanceTests
{
    /// <summary>TF2's own numbers where the tests ask for them, every other preset empty.</summary>
    private static readonly Dictionary<int, string> Templates = new()
    {
        [102] = "0.3 0.8 0 0 80 0.5 { RVA 80 30 2 0.78 1.1 6000 1 0 0 0 0 0 0 0 0 0 }",
        [103] = "0.32 0.8 0 0 80 0.5 { DFR 1.0 3 0.15 } { RVA 240 50 10 0.97 2.4 1800 1 0 0 0 0 0 0 0 0 0 }",
        [106] = "6 0 0 0 0 0 {0}",
        [110] = "0.3 0.8 0 0 80 0.5 { RVA 0 0 3 0 2 6000 1 0 0 7 20 10 0.85 -0.9 0.3 0 }",
        [111] = "0.3 0.8 0 0 80 0.5 { RVA 0 0 6 0 1.8 4000 1 0 0 9 192 64 0.85 -0.3 0.3 0 }",
        [114] = "14 0 0 0 0 0 {0}",
        [118] = "18 0 0 0 0 0 { RVA 0 0 1 0 2.7 4000 1 0 0 50 -1 120 0 0 0 0 }",
        [119] = "19 0 0 0 0 0 { RVA 0 0 1 0 2.7 1000 1 0 0 100 -1 120 0 0 0 0 }",
        [122] = "22 0 0 0 0 0 {0}",
        [126] = "26 0.8 0 0 95 0.1 { DLY LOWPASS -1 0.5 1.2 LP 4000 0 LO -1 -1 -1 }",
        [127] = "26 0.8 0 0 95 0.1 { DLY LOWPASS -1 0.4 1.2 LP 900 0 LO -1 -1 -1 }",
        [130] = "30 0 0 0 0 0 {0}",
    };

    /// <summary>
    /// The seventh frame ends the twentieth ray. 300 by 500 by 200 and 0.7 all round: width class 3, length class 2, so size 2, which
    /// starts from the second template; 0.16 and 0.4 of the way; reflect class 2, half way back from 1,800 to 6,000.
    /// </summary>
    [Test]
    public void Step_InABox_FindsItsRoomInSevenFrames()
    {
        DspPresets presets = Presets();
        RoomWalk walk = new(presets);
        Box box = new(new Vector3(-150, -250, 0), new Vector3(150, 250, 200));

        for (int frame = 0; frame < 6; frame++)
        {
            walk.Step(new Vector3(0, 0, 64), 1.0, box.Trace);
        }

        walk.Preset.ShouldBe(0);
        walk.Step(new Vector3(0, 0, 64), 1.0, box.Trace);

        walk.Preset.ShouldBe(60);
        DspPreset room = presets[60];
        room.MixMin.ShouldBe(0.32f);
        room.Stages.Select(static stage => stage.Kind).ShouldBe([DspStageKind.Diffusor, DspStageKind.Reverb]);
        room.Stages[0].Parameters[..3].ShouldBe([1f, 3f, 0.15f]);
        Near(room.Stages[1].Parameters[..7], 105.6f, 33.2f, 5.2f, 0.856f, 1.62f, 3900f, 1f);
    }

    /// <summary>A quarter of a second of the host's clock passes after a change, and none while it stands still.</summary>
    [Test]
    public void Step_AfterAChange_WaitsAQuarterSecond()
    {
        RoomWalk walk = new(Presets());
        Box small = new(new Vector3(-150, -250, 0), new Vector3(150, 250, 200));
        Box large = new(new Vector3(4000, 4000, 0), new Vector3(6000, 6000, 300));
        Vector3 there = new(5000, 5000, 64);
        Walk(walk, new Vector3(0, 0, 64), 1.0, small);

        Walk(walk, there, 1.2, large, frames: 50);
        walk.Preset.ShouldBe(60);

        Walk(walk, there, 1.25, large);
        walk.Preset.ShouldBe(61);
    }

    /// <summary>A room met before is known by its place while it is near and in sight, and the largest of those seen is the room.</summary>
    [Test]
    public void Step_BackInARoom_TakesItsPresetAgain()
    {
        RoomWalk walk = new(Presets());
        Box small = new(new Vector3(-150, -250, 0), new Vector3(150, 250, 200));
        Box large = new(new Vector3(4000, 4000, 0), new Vector3(6000, 6000, 300));
        Walk(walk, new Vector3(0, 0, 64), 1.0, small);
        Walk(walk, new Vector3(5000, 5000, 64), 2.0, large);

        Walk(walk, new Vector3(100, 200, 64), 3.0, small);

        walk.Preset.ShouldBe(60);
    }

    /// <summary>
    /// The reach of a room indoors is its length at most, and here out of sight behind a wall: not found again, so the last room is asked
    /// whether this is still it.
    /// </summary>
    [TestCase(1300f, 60)]
    [TestCase(400f, 61)]
    public void Step_PastWhatItRemembers_KeepsTheLastRoomWhereItIsMuchTheSame(float width, int preset)
    {
        RoomWalk walk = new(Presets());
        Walk(walk, new Vector3(500, 500, 64), 1.0, new Box(Vector3.Zero, new Vector3(1000, 1000, 200)));

        Walk(walk, new Vector3(3000 + (width / 2), 3500, 64), 2.0, new Box(new Vector3(3000, 3000, 0), new Vector3(3000 + width, 4000, 200)));

        walk.Preset.ShouldBe(preset);
    }

    /// <summary>Within 48 units of where the last room was found it is that room, whatever it now measures.</summary>
    [Test]
    public void Step_WhereTheLastRoomWas_KeepsIt()
    {
        RoomWalk walk = new(Presets());
        Walk(walk, new Vector3(0, 0, 64), 1.0, new Box(new Vector3(-150, -250, 0), new Vector3(150, 250, 200)));

        // Two floors up, so the room below is not in reach.
        Walk(walk, new Vector3(40, 0, 1064), 2.0, new Box(new Vector3(-900, -900, 1000), new Vector3(900, 900, 1400)));

        walk.Preset.ShouldBe(60);
    }

    /// <summary>In the air nothing is measured: 73 units to the floor is too far, 72 is not.</summary>
    [TestCase(73f, 0)]
    [TestCase(72f, 60)]
    public void Step_OverTheFloor_BeginsOnlyNearIt(float height, int preset)
    {
        RoomWalk walk = new(Presets());

        Walk(walk, new Vector3(0, 0, height), 1.0, new Box(new Vector3(-150, -250, 0), new Vector3(150, 250, 200)));

        walk.Preset.ShouldBe(preset);
    }

    /// <summary>
    /// Where the eight horizontal rays start. **Under the open sky too it is 129 over the floor**, the engine asking the floor's trace where
    /// it means the ceiling's.
    /// </summary>
    [TestCase(200f, false, 129f)]
    [TestCase(200f, true, 129f)]
    [TestCase(120f, false, 113f)]
    [TestCase(100f, false, 99f)]
    public void Step_TheHorizontalRays_StartOverTheFloor(float ceiling, bool sky, float height)
    {
        List<Vector3> starts = [];
        Box box = new(new Vector3(-150, -250, 0), new Vector3(150, 250, ceiling)) { CeilingIsSky = sky };

        new RoomWalk(Presets()).Step(new Vector3(0, 0, 64), 1.0, (from, to, props) =>
        {
            starts.Add(from);
            return box.Trace(from, to, props);
        });

        // Down, up, then the first three rays.
        starts[2].Z.ShouldBe(height, 0.01f);
        starts[0].Z.ShouldBe(64f);
    }

    /// <summary>A roof straight above and the sky past it is no room to judge.</summary>
    [Test]
    public void Step_UnderTheEdgeOfARoof_FindsNothing()
    {
        RoomWalk walk = new(Presets());
        Box box = new(new Vector3(-150, -250, 0), new Vector3(150, 250, 200)) { CeilingIsSky = true };

        for (int frame = 0; frame < 20; frame++)
        {
            walk.Step(new Vector3(0, 0, 64), 1.0, (from, to, props) =>
                box.Trace(from, to, props) is { Sky: true } met && new Vector2(to.X - from.X, to.Y - from.Y).Length() < 1f
                    ? met with { Sky = false }
                    : box.Trace(from, to, props));
        }

        walk.Preset.ShouldBe(0);
    }

    /// <summary>
    /// The kind of each room, by the first number its template was given here. Indoors by its proportions, and a shaft lying down; out of
    /// doors by how many of its walls are open, then its proportions. A street 145 wide is of width class 2, so the second of its pair, 19.
    /// </summary>
    [TestCase(false, 48, 200, 100, 0, 6f)]
    [TestCase(false, 96, 300, 100, 0, 0.3f)]
    [TestCase(false, 97, 400, 100, 0, 14f)]
    [TestCase(false, 97, 388, 100, 0, 0.3f)]
    [TestCase(false, 48, 60, 1000, 0, 6f)]
    [TestCase(true, 200, 500, 100, 0, 26f)]
    [TestCase(true, 144, 500, 100, 0, 22f)]
    [TestCase(true, 145, 500, 100, 0, 19f)]
    [TestCase(true, 48, 500, 100, 1, 26f)]
    [TestCase(true, 48, 500, 100, 2, 18f)]
    [TestCase(true, 48, 500, 100, 3, 30f)]
    [TestCase(true, 48, 500, 100, 4, 30f)]
    public void Build_ARoomsProportions_ChooseItsTemplate(bool outside, int width, int length, int height, int open, float first)
    {
        RoomShape room = new(outside, width, length, height, 0.5f, (open > 0 ? 0f : 1f, open > 1 ? 0f : 1f, open > 2 ? 0f : 1f, open > 3 ? 0f : 1f));

        RoomPreset.Build(Presets(), room).MixMin.ShouldBe(first);
    }

    /// <summary>A hall 60 by 200 by 120: width class 0, length 1, height 1. Sizes go by the square, 0.04 of the way.</summary>
    [Test]
    public void Build_AHall_BlendsEachSideByItsOwnClass()
    {
        float[] p = RoomPreset.Build(Presets(), new RoomShape(false, 60, 200, 120, 0.03f, (1, 1, 1, 1))).Stages.ShouldHaveSingleItem().Parameters;

        // Size class (0 + 1) / 2 is 0. Reflect class 0 leaves the cutoff at the second template's.
        Near(p[..6], 0f, 0f, 3f, 0f, 2f, 4000f);
        Near(p[9..15], 7f, 26.88f, 12.16f, 0.85f, -0.78f, 0.3f);
    }

    /// <summary>A side of -1 is the room's own, in feet between 6 and 500; and a delay there and back, at least 14 ms.</summary>
    [TestCase(1200, 100f, 200f)]
    [TestCase(50, 6f, 14f)]
    [TestCase(9000, 500f, 500f)]
    public void Build_ASideOfMinusOne_IsTheRoomsOwn(int length, float feet, float delay)
    {
        RoomPreset.Build(Presets(), new RoomShape(true, 48, length, 100, 0.5f, (0, 0, 1, 1))).Stages[0].Parameters[10].ShouldBe(feet);

        RoomPreset.Build(Presets(), new RoomShape(true, 48, length, 100, 0.5f, (0, 1, 1, 1))).Stages[0].Parameters[1].ShouldBe(delay);
    }

    /// <summary>A file without the pair a room asks for gives it nothing, and one without the slots to keep rooms in is not written past.</summary>
    [Test]
    public void Step_WithAShortFile_MakesNoRoomAndDoesNotThrow()
    {
        DspPresets presets = DspPresets.Read("{ 0 1 0 0 0 0 0 0 {0} }"u8)!;
        RoomWalk walk = new(presets);

        Walk(walk, new Vector3(0, 0, 64), 1.0, new Box(new Vector3(-150, -250, 0), new Vector3(150, 250, 200)));

        walk.Preset.ShouldBe(60);
        presets.Count.ShouldBe(1);
    }

    /// <summary>A jump's landing is in its room at once, whatever the clock says.</summary>
    [Test]
    public void Settle_InABox_FindsItsRoomAtOnce()
    {
        RoomWalk walk = new(Presets());

        walk.Settle(new Vector3(0, 0, 64), 0.0, new Box(new Vector3(-150, -250, 0), new Vector3(150, 250, 200)).Trace);

        walk.Preset.ShouldBe(60);
    }

    /// <summary>
    /// A jump that lands while a walk's rooms are still being asked, one having been seen: neither that nor how many were asked counts at the
    /// landing. Here the room left was seen, and is 7,000 units away.
    /// </summary>
    [Test]
    public void Settle_InTheMiddleOfAsking_JudgesByTheLandingAlone()
    {
        RoomWalk walk = new(Presets());
        Vector3 here = new(0, 0, 64);
        Walk(walk, here, 1.0, Small);

        // The seventh frame sees the room it is in and stops there.
        Walk(walk, here, 2.0, Small, frames: 7);
        walk.Settle(new Vector3(5000, 5000, 64), 3.0, Large.Trace);

        walk.Preset.ShouldBe(61);
    }

    /// <summary>
    /// A clear forgets the preset and not the room it was: one much like it is it still, and has its preset again. TF2 leaves
    /// `dsp_automatic` at 0 there (<c>I:0x180022f0f</c> writes nothing), dry until a room unlike it (docs/ABOVE-VALVE.md).
    /// </summary>
    [Test]
    public void Settle_AfterAClearInARoomLikeTheLast_HasItsPresetAgain()
    {
        RoomWalk walk = new(Presets());
        Walk(walk, new Vector3(0, 0, 64), 1.0, Small);
        walk.Preset = 0;

        walk.Settle(new Vector3(3000, 0, 64), 2.0, new Box(new Vector3(2850, -250, 0), new Vector3(3150, 250, 200)).Trace);

        walk.Preset.ShouldBe(60);
    }

    /// <summary>A walk still in the last room writes no preset over the one there is, as the engine's does not (<c>0x180022f0f</c>): only a cleared one is given back.</summary>
    [Test]
    public void Settle_InARoomLikeTheLast_LeavesThePresetThereIs()
    {
        RoomWalk walk = new(Presets());
        Walk(walk, new Vector3(0, 0, 64), 1.0, Small);
        walk.Preset = 77;

        walk.Settle(new Vector3(3000, 0, 64), 2.0, new Box(new Vector3(2850, -250, 0), new Vector3(3150, 250, 200)).Trace);

        walk.Preset.ShouldBe(77);
    }

    /// <summary>A frame ends at a room it sees, so the walk that found one is judged a frame later than the walk that found none.</summary>
    [Test]
    public void Step_ARoomInSight_EndsTheFrame()
    {
        RoomWalk walk = new(Presets());
        Vector3 here = new(0, 0, 64);
        Walk(walk, here, 1.0, Small);
        walk.Preset = 0;

        Walk(walk, here, 2.0, Small, frames: 7);
        walk.Preset.ShouldBe(0);
        Walk(walk, here, 2.0, Small, frames: 1);

        walk.Preset.ShouldBe(60);
    }

    /// <summary>Two rooms in sight, 200 units apart: the one with the larger floor, whichever was met first.</summary>
    [TestCase(false, 61)]
    [TestCase(true, 60)]
    public void Step_TwoRoomsInSight_TakesTheLarger(bool largerFirst, int preset)
    {
        RoomWalk walk = new(Presets());
        Box little = Small;
        Box large = new(new Vector3(-900, -900, 0), new Vector3(900, 900, 200));
        walk.Settle(new Vector3(0, 0, 64), 1.0, Unseen(largerFirst ? large : little));
        walk.Settle(new Vector3(100, 0, 64), 2.0, Unseen(largerFirst ? little : large));
        walk.Preset.ShouldBe(61);

        walk.Settle(new Vector3(50, 0, 64), 3.0, little.Trace);

        walk.Preset.ShouldBe(preset);
    }

    /// <summary>Forty are kept, and the next is written over the first.</summary>
    [Test]
    public void Settle_PastFortyRooms_WritesOverTheFirst()
    {
        RoomWalk walk = new(Presets());

        for (int room = 0; room < 42; room++)
        {
            float side = room % 2 == 0 ? 150f : 900f;
            Vector3 middle = new(room * 10000f, 0f, 0f);

            walk.Settle(middle + new Vector3(0, 0, 64), room, new Box(middle + new Vector3(-side, -side, 0), middle + new Vector3(side, side, 200)).Trace);

            walk.Preset.ShouldBe(60 + (room % 40));
        }
    }

    /// <summary>A side the world leaves open and a prop closes: a horizontal ray that met nothing asks again, with the props.</summary>
    [Test]
    public void Step_AWallThatIsAProp_CountsForTheHorizontalRays() =>
        Measured((from, to, props) => !props && to.X > from.X + 1f && IsLevel(from, to) ? Nothing : Small.Trace(from, to, props))
            .ShouldBe((103, 25f, 500f / 12f, 200f / 12f, 2));

    /// <summary>A ray that meets nothing is open where it went more than 2,400 up, and so out of doors, and is only long where it did not.</summary>
    [TestCase(false, 103)]
    [TestCase(true, 127)]
    public void Step_NothingOverhead_IsOutOfDoors(bool open, int template) =>
        Measured((from, to, props) => open && IsUp(from, to) ? Nothing : Small.Trace(from, to, props)).Template.ShouldBe(template);

    /// <summary>
    /// A side open to the sky is 1 away and reflects nothing: 1 and 150 wide, and one opening makes it an open courtyard.
    /// </summary>
    [Test]
    public void Step_ASideOpenToTheSky_IsAsNearAsCanBe()
    {
        (int template, float width, float length, float _, int _) = Measured((from, to, props) =>
        {
            RoomHit met = Small.Trace(from, to, props);

            return met with { Sky = IsUp(from, to) || (IsLevel(from, to) && Vector3.Lerp(from, to, met.Fraction).X > 149f) };
        });

        (template, width, length).ShouldBe((127, 151f / 12f, 500f / 12f));
    }

    /// <summary>
    /// How high a ray that looks up came is taken over the floor under its end: 700 for one that meets the ceiling at 200 over a moat 500 deep,
    /// and it is no matter how long the ray was.
    /// </summary>
    [Test]
    public void Step_AMoatByTheWalls_MakesTheRoomHigher() =>
        Measured((from, to, props) => to.Z < from.Z && Math.Abs(from.X) > 100f ? new RoomHit((from.Z + 500f) / (from.Z - to.Z), false, false, 0.7f) : Small.Trace(from, to, props))
            .Height.ShouldBe(700f / 12f, 0.1f);

    /// <summary>
    /// One ray up that meets what reflects nothing makes the whole ceiling's 0: five sixths of 0.59 are 0.49, a class lower.
    /// </summary>
    [TestCase(false, 2)]
    [TestCase(true, 1)]
    public void Step_AHoleInTheCeiling_ReflectsNothing(bool hole, int reflects) =>
        Measured((from, to, props) => Small.Trace(from, to, props) with { Reflectivity = hole && to.Y < from.Y - 1f && !IsLevel(from, to) ? 0f : 0.59f })
            .Reflect.ShouldBe(reflects);

    /// <summary>
    /// The two pairs of spans: 400 by 400 straight, and 450 long turned. Turned by 300 its area is 0.84 of the other's, near enough for the longest
    /// span to choose; by 200 it is 0.56, and the larger area does.
    /// </summary>
    [TestCase(300f, 300f, 450f)]
    [TestCase(200f, 400f, 400f)]
    public void Step_TwoPairsOfSpans_AreChosenByAreaOrLength(float turned, float width, float length)
    {
        (int _, float wide, float far, float _, int _) = Measured((from, to, props) =>
        {
            Vector3 along = to - from;

            if (!IsLevel(from, to))
            {
                return Small.Trace(from, to, props);
            }

            // Along x times along y: none for a ray along one of them, and below 0 for the first pair of the turned.
            float span = (along.X * along.Y) switch
            {
                < -1f => turned,
                > 1f => 450f,
                _ => 400f,
            };

            return new RoomHit(((span / 2f) + 0.5f) / along.Length(), false, false, 0.7f);
        });

        (wide, far).ShouldBe((width / 12f, length / 12f));
    }

    /// <summary>Under a ceiling of 100 where the room is higher, 0.8 of it is still the room and less is a ledge: nothing is found.</summary>
    [TestCase(120f, 60)]
    [TestCase(130f, 0)]
    public void Step_UnderALowCeiling_FindsOnlyARoomNearlyAsLow(float height, int preset)
    {
        RoomWalk walk = new(Presets());
        Box room = new(new Vector3(-150, -250, 0), new Vector3(150, 250, height));
        Box ledge = room with { High = room.High with { Z = 100f } };

        walk.Settle(new Vector3(0, 0, 64), 1.0, (from, to, props) => (IsUp(from, to) ? ledge : room).Trace(from, to, props));

        walk.Preset.ShouldBe(preset);
    }

    private static readonly RoomHit Nothing = new(1f, Solid: false, Sky: false, 0f);

    private static Box Small => new(new Vector3(-150, -250, 0), new Vector3(150, 250, 200));

    private static Box Large => new(new Vector3(4000, 4000, 0), new Vector3(6000, 6000, 300));

    private static bool IsUp(Vector3 from, Vector3 to) => to.Z > from.Z + 1f && new Vector2(to.X - from.X, to.Y - from.Y).Length() < 1f;

    private static bool IsLevel(Vector3 from, Vector3 to) => Math.Abs(to.Z - from.Z) < 1f;

    /// <summary>A box from which no room remembered is in sight: only those lines are so short.</summary>
    private static RoomTrace Unseen(Box box) => (from, to, props) => Vector3.Distance(from, to) < 500f ? new RoomHit(0.5f, false, false, 0.7f) : box.Trace(from, to, props);

    /// <summary>
    /// What a walk from the middle of the small box makes of the lines it is given: the template its room was made from, its sides in feet, and the class
    /// of its reflectivity. Every template here says its own number, asks for the room's own sides, and has a cutoff the class is read from.
    /// </summary>
    private static (int Template, float Width, float Length, float Height, int Reflect) Measured(RoomTrace trace)
    {
        StringBuilder script = new();

        for (int number = 0; number < 136; number++)
        {
            script.Append("{ ").Append(number).Append(" LINEAR ").Append(number).Append(" 0 0 0 0 0 { RVA 0 0 1 0 1 ").Append(number % 2 == 0 ? 1400 : 1000)
                .Append(" 1 0 0 -1 -1 -1 0 0 0 0 } }");
        }

        DspPresets presets = DspPresets.Read(Encoding.UTF8.GetBytes(script.ToString()))!;
        new RoomWalk(presets).Settle(new Vector3(0, 0, 64), 1.0, trace);
        float[] p = presets[60].Stages.ShouldHaveSingleItem().Parameters;

        return ((int)presets[60].MixMin, p[9], p[10], p[11], (int)MathF.Round((p[5] - 1000f) / 100f));
    }

    /// <summary>A box seen from inside, or not at all: a line outside it goes on for ever, so one room is out of another's sight.</summary>
    private sealed record Box(Vector3 Low, Vector3 High)
    {
        public bool CeilingIsSky { get; init; }

        public RoomTrace Trace => (from, to, _) => Meet(from, to);

        private RoomHit Meet(Vector3 from, Vector3 to)
        {
            float nearest = 1f;
            bool sky = false;

            for (int axis = 0; axis < 3; axis++)
            {
                float along = to[axis] - from[axis];
                float wall = along > 0f ? High[axis] : Low[axis];

                if (along != 0f && (wall - from[axis]) / along is float at && at < nearest)
                {
                    nearest = Math.Max(0f, at);
                    sky = CeilingIsSky && axis == 2 && along > 0f;
                }
            }

            return new RoomHit(nearest, Solid: false, sky, 0.7f);
        }
    }

    private static void Walk(RoomWalk walk, Vector3 listener, double hostTime, Box box, int frames = 8)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            walk.Step(listener, hostTime, box.Trace);
        }
    }

    private static void Near(float[] actual, params float[] expected)
    {
        actual.Length.ShouldBe(expected.Length);

        for (int at = 0; at < expected.Length; at++)
        {
            actual[at].ShouldBe(expected[at], Math.Abs(expected[at]) * 0.00001f, $"number {at}");
        }
    }

    private static DspPresets Presets()
    {
        StringBuilder script = new();

        for (int number = 0; number < 136; number++)
        {
            script.Append("{ ").Append(number).Append(" LINEAR ").Append(Templates.GetValueOrDefault(number, "0 0 0 0 0 0 {0}")).AppendLine(" }");
        }

        return DspPresets.Read(Encoding.UTF8.GetBytes(script.ToString()))!;
    }
}

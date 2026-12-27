using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>`dsp_enhance_stereo`: each ear hears the room later the farther the wall on its side is (B1020).</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23:
///
/// <code>
/// 0x180028fa0  before the room's walk, a ray a frame, three an ear: to the side 1,200 units, then (side + half of ahead) / 2 and (side + half of
///              behind) / 2; a miss is 1,200. At the next round's first ray each ear's mean is taken; the right's change by a tenth turns both
///              delays, by 1 - min(mean, 600) / 600. A quarter of a second of host_time between rounds
/// 0x18003c800  a turned delay's length: D + trunc(-(v + 1) / 2 * D), so D * mean / 1200, slid to
/// 0x180038ec0  the slot: each ear its own preset, hearing itself; 0x180047bfc after the room's, while the room has one
/// </code>
///
/// **And measured**: TF2's film of a shot in a closed room (SourceTV, `docs/measurements/2026-12-26-room-echo-beside-tf2.md`) has the room's copy
/// 63 ms behind in the right ear and 86 in the left.
/// </remarks>
[TestFixture]
public sealed class RoomSidesConformanceTests
{
    /// <summary>Preset 40 as TF2 ships it, and a room that delays by 13 ms, 573 samples.</summary>
    private const string Script =
        """
        { 0 LINEAR 0.2 0.7 0 0 80 0.5 { 0 } } { 1 LINEAR 0.2 0.7 0 0 80 0.5 { 0 } }
        { 2 LINEAR 0.2 0.7 0 0 80 0.5 { DFR 1.0 1 0.0 } }
        { 3 LINEAR 0.2 0.7 0 0 80 0.5 { MDY LINEAR 100.0 0.0 1.0 0 0 0 0 0 0.0 50 1.0 } }
        """;

    /// <summary>
    /// Looking along x at walls 60 to the left and 300 to the right: the slanted rays meet them at twice 1.118 as far along as they are
    /// out, so the means are 60 x (1 + 2 x 1.118) / 3 and five times that, each ray's length cut to a whole.
    /// </summary>
    [Test]
    public void Step_BetweenTwoWalls_TurnsBothEarsWhenTheRoundIsWhole()
    {
        RoomSides sides = new();
        List<(int Ear, float By)> turned = [];
        int frame = 0;

        while (turned.Count == 0 && frame < 20)
        {
            Step(sides, turned, 60f, 300f);
            frame++;
        }

        // It starts past the left's first ray, and ends with the next round's.
        frame.ShouldBe(6);
        turned.Select(static turn => turn.Ear).ShouldBe([0, 1]);
        turned[0].By.ShouldBe(1f - ((60 + 67 + 67) / 3f / 600f), 0.00001f);
        turned[1].By.ShouldBe(1f - ((300 + 335 + 335) / 3f / 600f), 0.00001f);
    }

    /// <summary>The left's own change turns nothing, nor does one of less than a tenth on the right; one of a tenth turns both.</summary>
    [TestCase(600f, 300f, 0)]
    [TestCase(60f, 330f, 0)]
    [TestCase(60f, 336f, 2)]
    public void Step_AfterAChange_TurnsOnlyForATenthOnTheRight(float left, float right, int turns)
    {
        RoomSides sides = new();
        List<(int Ear, float By)> turned = [];
        Round(sides, turned, 60f, 300f, 1.0);
        turned.Clear();

        Round(sides, turned, left, right, 2.0);

        turned.Count.ShouldBe(turns);
    }

    /// <summary>A quarter of a second passes between two rounds.</summary>
    [Test]
    public void Step_WithinAQuarterSecond_CastsNothing()
    {
        RoomSides sides = new();
        List<(int Ear, float By)> turned = [];
        Round(sides, turned, 60f, 300f, 1.0);
        turned.Clear();

        Round(sides, turned, 60f, 600f, 1.24, frames: 30);
        turned.ShouldBeEmpty();
        Round(sides, turned, 60f, 600f, 1.25);
        turned.Count.ShouldBe(2);
    }

    /// <summary>
    /// A wall past reach on one side: its first ray counts 1,200 and so do the others, so the ear is as far as can be, half the 100 ms.
    /// 2,205 samples of 4,410, each ear hearing itself alone.
    /// </summary>
    [Test]
    public void Process_ASlotTurned_DelaysEachEarByItsWall()
    {
        DspSlot slot = Slot();
        new RoomSides().Settle(default, new Vector3(0f, -1f, 0f), Walls(60f, 9000f), slot.Turn);

        // The 50 ms of the slide first.
        slot.Process(new int[6000]);
        int[] block = new int[6000];
        (block[0], block[1]) = (4096, 8192);
        slot.Process(block);

        Heard(block, 0).ShouldBe([(238, 4096)]);
        Heard(block, 1).ShouldBe([(2205, 8192)]);
    }

    /// <summary>Before the first round it is the preset's own 100 ms.</summary>
    [Test]
    public void Process_ASlotNotTurned_DelaysByItsWhole()
    {
        DspSlot slot = Slot();
        int[] block = new int[10000];
        block[0] = 4096;

        slot.Process(block);

        Heard(block, 0).ShouldBe([(4410, 4096)]);
        Heard(block, 1).ShouldBeEmpty();
    }

    /// <summary>
    /// The room's 573 samples, and then each ear's own 238 and 1,189 where the ConVar is on and there is a room: after a landing, so
    /// at once. `dsp_spatial` 0, as a point-of-view recording leaves it, is none.
    /// </summary>
    [TestCase(true, 2, null, 573 + 238, 573 + 1189)]
    [TestCase(false, 2, null, 573, 573)]
    [TestCase(true, 2, 0, 573, 573)]
    [TestCase(true, 0, null, 0, 0)]
    public void Process_ARoomWithEnhancedStereo_IsLaterInTheFarEar(bool enhanced, int room, int? spatial, int left, int right)
    {
        RoomEffect effect = new(Presets(41)) { Level = Walls(60f, 300f), Right = (0f, -1f, 0f) };
        effect.Obey(new RoomSettings(false, false, enhanced, 1f), new RecordedRoomConVars { Spatial = spatial }, new SoundscapeRoom(room, null, 1f, 1));
        effect.Land(default);
        effect.Process(new int[6000]);
        int[] block = new int[8000];
        block[0] = block[1] = 4096;

        effect.Process(block);

        (Heard(block, 0).ShouldHaveSingleItem().At, Heard(block, 1).ShouldHaveSingleItem().At).ShouldBe((left, right));
    }

    /// <summary>A skip ahead clears nothing, and the ears still have the walls it lands between: 300 and 60 where they were 60 and 300.</summary>
    [Test]
    public void Land_AfterASkipAhead_TurnsTheEarsToTheWallsThere()
    {
        RoomTrace walls = Walls(60f, 300f);
        RoomEffect effect = new(Presets(41)) { Level = (from, to, props) => walls(from, to, props), Right = (0f, -1f, 0f) };
        effect.Obey(new RoomSettings(false, false, true, 1f), default, new SoundscapeRoom(2, null, 1f, 1));
        effect.Land(default);
        effect.Process(new int[6000]);
        walls = Walls(300f, 60f);

        effect.Landing = true;
        effect.Land(default);
        effect.Process(new int[6000]);
        int[] block = new int[8000];
        block[0] = block[1] = 4096;
        effect.Process(block);

        (Heard(block, 0).ShouldHaveSingleItem().At, Heard(block, 1).ShouldHaveSingleItem().At).ShouldBe((573 + 1189, 573 + 238));
    }

    private static DspSlot Slot()
    {
        DspSlot slot = new(Presets(4), 0f, new UniformRandomStream(), ears: 2);
        slot.Start(3);

        return slot;
    }

    /// <summary>The script, its last preset at the number after the padding.</summary>
    private static DspPresets Presets(int count)
    {
        StringBuilder script = new(count == 4 ? Script : Script.Replace("{ 3 LINEAR", "{ 40 LINEAR", StringComparison.Ordinal));

        for (int number = 4; number < count; number++)
        {
            script.Append("{ ").Append(number - 1).Append(" LINEAR 0 0 0 0 0 0 { 0 } }");
        }

        return DspPresets.Read(Encoding.UTF8.GetBytes(script.ToString()))!;
    }

    private static List<(int At, int Value)> Heard(int[] block, int ear) =>
        [.. Enumerable.Range(0, block.Length / 2).Select(at => (At: at, Value: block[(at * 2) + ear])).Where(static at => at.Value != 0)];

    private static void Round(RoomSides sides, List<(int Ear, float By)> turned, float left, float right, double hostTime, int frames = 6)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            Step(sides, turned, left, right, hostTime);
        }
    }

    private static void Step(RoomSides sides, List<(int Ear, float By)> turned, float left, float right, double hostTime = 1.0) =>
        sides.Step(default, new Vector3(0f, -1f, 0f), hostTime, Walls(left, right), (ear, by) => turned.Add((ear, by)));

    /// <summary>Two walls along x, the listener looking that way: y = left and y = -right.</summary>
    private static RoomTrace Walls(float left, float right) => (from, to, _) =>
    {
        float wall = to.Y > from.Y ? left : -right;
        float at = (wall - from.Y) / (to.Y - from.Y);

        return new RoomHit(at is >= 0f and < 1f ? at : 1f, Solid: false, Sky: false, 0.5f);
    };
}

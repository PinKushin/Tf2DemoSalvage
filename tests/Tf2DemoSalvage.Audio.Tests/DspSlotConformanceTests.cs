using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The presets' file and the slot that plays one (B1020).</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23:
///
/// <code>
/// 0x180037440  the parser: one table of words for every place; a digit, '-' or '.' starts a number; at most 5 stages of 16
/// 0x18003c940  each number to its stage's limits, but 0 is left alone
/// 0x180039160  a change: a number that names no preset, or the one playing, is refused. The old one plays on, faded out over
///              the slot's time or the old preset's own; below 0, by the square
/// 0x180040620  one block: mono in, both ears the same out; the old one is freed at the start of the block after
/// </code>
/// </remarks>
[TestFixture]
public sealed class DspSlotConformanceTests
{
    /// <summary>
    /// 3: the spawn room as the engine builds it between its templates 102 and 103, size class 3, reflect class 1: longest 80 + 160 x 0.36,
    /// shortest 30 + 20 x 0.36, 2 + 8 x 0.6 lines, and so on.
    /// </summary>
    private const string Script =
        """
        // { 9 in a comment }
        { 0 LINEAR 0.2 0.7 0.0 0.0 80 0.5 { 0 0 0 } }
        { 1 LINEAR 0.3 0.8 0.0 -0.001 75 0.3	{0} }
            #   type  mix min dur fade	// a heading that is no comment
        { 2 LINEAR 0.22 0.6 0.0 0.0 95 0.1 { DLY LINEAR 300.0 0.2 1.0 LP 3000 0 LO} {FLT hp .5 -1 +2 12abc Nonsense -inf nan VHI } }
        { 3 LINEAR 0.32 0.8 0 0 80 0.5
            { DFR 1.0 3 0.15 }
            { RVA 137.6 37.2 6.8 0.894 1.88 2850 1 0 0 0 0 0 0 0 0 0 }
        }
        { 4 LINEAR 0 0 0 0 0 0 { DFR 1.0 9 0.0 } }
        { 5 LINEAR 0 0 0 0 0 0 { FLT LP 0 0 LO 1.0 } }
        """;

    [Test]
    public void Read_APreset_HasItsHeaderAndStages()
    {
        DspPresets presets = Presets();
        DspPreset preset = presets[2];

        presets.Count.ShouldBe(6);
        (preset.MixMin, preset.MixMax, preset.Fade, preset.DecibelsMin, preset.MixDrop).ShouldBe((0.22f, 0.6f, 0f, 95f, 0.1f));
        preset.Stages.Select(static stage => stage.Kind).ShouldBe([DspStageKind.Delay, DspStageKind.Filter]);
        presets[1].Fade.ShouldBe(-0.001f);
    }

    /// <summary>
    /// `LINEAR` is 1 in a delay too: an all-pass line, whatever the file's own comment says. A word in no list is 0, and `.5` is one: a
    /// number starts with a digit or a sign, and is as long as `atof` can read.
    /// </summary>
    [Test]
    public void Read_AWord_IsOneNumberWhereverItStands()
    {
        DspPreset preset = Presets()[2];

        preset.Stages[0].Parameters.ShouldBe([1, 300, 0.2f, 1, 0, 3000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        preset.Stages[1].Parameters[..9].ShouldBe([1, 0, -1, 2, 12, 0, 0, 0, 3]);
    }

    [Test]
    public void Load_AFileThatIsAbsent_IsReported()
    {
        CapturingLogger log = new();

        DspPresets.Load(static path => path == "scripts/dsp_presets.txt" ? "{ 0 1 0 0 0 0 0 0 {0} }"u8.ToArray() : null, log).ShouldNotBeNull();
        log.Lines.ShouldBeEmpty();
        DspPresets.Load(static _ => null, log).ShouldBeNull();
        log.Lines.ShouldHaveSingleItem().ShouldContain("dsp_presets.txt");
    }

    /// <summary>
    /// The five stages no soundscape of TF2's asks for reach the chain by the file's own words, each with its numbers and their limits: what goes in
    /// is 1,000 for 3,000 samples, and what comes out is not. A pitch slice of 5 ms is raised to 20.
    /// </summary>
    [TestCase("LFO SAW 86.1328125 0 1.0", 0, 31)]
    [TestCase("CRS SIN 0 0.01 1.0", 43, 0)]
    [TestCase("PTC 1.0 5 1", 881, 0)]
    [TestCase("ENV LIN 1.0 1.0 1.0 1000 0 0 0 0", 3000, 67)]
    [TestCase("EFO -20 0 0 0", 3000, 0)]
    public void Next_AStageByItsWord_Plays(string stage, int at, int expected)
    {
        DspPresets presets = DspPresets.Read(Encoding.UTF8.GetBytes("{ 0 1 0 0 0 0 0 0 { " + stage + " } }"))!;
        DspChain chain = new(presets[0], new UniformRandomStream());

        int[] heard = [.. Enumerable.Range(0, 3001).Select(_ => chain.Next(1000))];

        heard[at].ShouldBe(expected);
    }

    [TestCase("")]
    [TestCase("{ 0 LINEAR 0 0 0 0 0 0 { DLY 1")]
    [TestCase("{ 0 LINEAR 0 0 0 0 0 0 { DLY 1 }")]
    public void Read_AFileCutShort_IsNone(string script) => DspPresets.Read(Encoding.UTF8.GetBytes(script)).ShouldBeNull();

    /// <summary>A preset numbered past how many there are is dropped, and cannot be asked for.</summary>
    [Test]
    public void Read_ANumberPastTheLast_IsDropped()
    {
        DspPresets? presets = DspPresets.Read("{ 0 1 0.1 0 0 0 0 0 } { 900 1 0.2 0 0 0 0 0 } { -5 1 0.3 0 0 0 0 0 }"u8);

        presets.ShouldNotBeNull();
        (presets.Count, presets[0].MixMin, presets[1], presets[2]).ShouldBe((3, 0.1f, DspPreset.Empty, DspPreset.Empty));
    }

    /// <summary>A preset's number is `atoi`'s (<c>I:0x1800370b6</c>), whole digits alone: 1e1 is 1, where every other number is `atof`'s.</summary>
    [Test]
    public void Read_APresetsNumber_IsItsWholeDigits() =>
        DspPresets.Read("{ 0 1 0.1 0 0 0 0 0 } { 1e1 1 2e-1 0 0 0 0 0 }"u8)![1].MixMin.ShouldBe(0.2f);

    /// <summary>What is dropped for its number is said, with how many there are: the engine writes it past the end of its table.</summary>
    [Test]
    public void Load_ANumberPastTheLast_IsReported()
    {
        CapturingLogger log = new();

        DspPresets.Load(static _ => "{ 0 1 0 0 0 0 0 0 } { 900 1 0 0 0 0 0 0 }"u8.ToArray(), log).ShouldNotBeNull();

        log.Lines.ShouldHaveSingleItem().ShouldContain("900");
    }

    /// <summary>A file of over a megabyte, 22 of TF2's, is no presets' file, and is not read.</summary>
    [Test]
    public void Load_AHugeFile_IsRefused()
    {
        CapturingLogger log = new();
        byte[] script = new byte[(1 << 20) + 1];
        Array.Fill(script, (byte)' ');
        "{ 0 1 0 0 0 0 0 0 {0} }"u8.CopyTo(script);

        DspPresets.Load(_ => script[..^1], log).ShouldNotBeNull();
        DspPresets.Load(_ => script, log).ShouldBeNull();
        log.Lines.ShouldHaveSingleItem().ShouldContain("dsp_presets.txt");
    }

    /// <summary>Nine lines asked, four allowed: 573 + 837 + 1146 + 926 samples.</summary>
    [Test]
    public void Next_ANumberPastItsLimit_IsTheLimit()
    {
        DspChain chain = new(Presets()[4], new UniformRandomStream());

        int[] heard = [.. Enumerable.Range(0, 4000).Select(at => chain.Next(at == 0 ? 4096 : 0))];

        (heard[3482], heard.Count(static value => value != 0)).ShouldBe((4096, 1));
    }

    /// <summary>A cutoff of 0 stays 0, though the least is 10: such a filter passes nothing.</summary>
    [Test]
    public void Next_ANumberOfNothing_IsNotRaisedToItsLeast() =>
        new DspChain(Presets()[5], new UniformRandomStream()).Next(4096).ShouldBe(0);

    /// <summary>
    /// **The whole effect against the measured spawn room**: TF2's film had each loop at 0.763 of ours and one echo of 0.330, 58 ms
    /// behind. A wet share of 0.24 (61 of 256) of 20,000 goes through the room. The four ints are those of a second program, written
    /// apart from this port over the same reading and not kept (0.7564, and 0.3263 at sample 2,556, 58.0 ms). They are one part in a hundred
    /// under the film's, which is how well the film tells a loop from its echo: played through the viewer the same room is within 0.2 dB of it
    /// in every band (<c>docs/measurements/2026-12-26-room-echo-beside-tf2.md</c>).
    /// </summary>
    [Test]
    public void Process_TheSpawnRoomsImpulse_IsTheMeasuredEcho()
    {
        DspSlot slot = new(Presets(), 0f, new UniformRandomStream());
        slot.SetPreset(3).ShouldBeTrue();

        // The first block ends the fade of no samples.
        slot.Process(new int[2]);
        int[] room = new int[9000 * 2];
        room[0] = room[1] = (20000 * 61) >> 8;
        slot.Process(room);
        room[0] += (20000 * 194) >> 8;
        int[] heard = [.. Enumerable.Range(0, 9000).Select(at => room[at * 2])];

        (heard[0], heard[2556], heard.Sum(), heard.Sum(Math.Abs)).ShouldBe((15127, 6526, 26639, 45193));
        heard.Skip(1).Max(Math.Abs).ShouldBe(6526);
    }

    /// <summary>
    /// From nothing, each ear as it is, to an empty preset, which is mono: 44 samples of 93.09 a step. The ramp rests one step short, at
    /// 4002, to the block's end, so 20,000 is still 458, and is gone in the next block.
    /// </summary>
    [Test]
    public void Process_AChangeFromNothing_FadesEachEarIntoTheRoom()
    {
        DspSlot slot = new(Presets(), 0.001f, new UniformRandomStream());
        slot.SetPreset(1).ShouldBeTrue();
        int[] block = Ears(20000, -20000, 100);

        slot.Fading.ShouldBeTrue();
        slot.Process(block);

        (block[0], block[1], block[198]).ShouldBe((19545, -19546, 458));
        slot.Fading.ShouldBeFalse();

        block = Ears(20000, -20000, 1);
        slot.Process(block);
        (block[0], block[1]).ShouldBe((0, 0));
    }

    /// <summary>The old preset's own time, 1 ms where the slot's is 1 s, and below 0, so by the square: 454, then 454 x 93 >> 12.</summary>
    [Test]
    public void Process_LeavingAPresetWithAFadeBelowNothing_FadesByTheSquareInItsTime()
    {
        DspSlot slot = new(Presets(), 1f, new UniformRandomStream());
        slot.SetPreset(1);
        slot.Process(Ears(0, 0, 44101));
        slot.SetPreset(0).ShouldBeTrue();
        int[] block = Ears(20000, -20000, 50);

        slot.Process(block);

        (block[0], slot.Fading).ShouldBe((10, false));
        block = Ears(20000, -20000, 1);
        slot.Process(block);
        (block[0], block[1]).ShouldBe((20000, -20000));
    }

    /// <summary>The old room's tail rings on under the fade: what went into it before the change comes out after.</summary>
    [Test]
    public void Process_AChangeOfRoom_LetsTheOldTailRing()
    {
        DspSlot slot = new(Presets(), 0.2f, new UniformRandomStream());
        slot.SetPreset(4);
        slot.Process(Ears(0, 0, 9000));
        int[] impulse = Ears(0, 0, 100);
        impulse[0] = impulse[1] = 20000;
        slot.Process(impulse);
        slot.SetPreset(1);
        int[] block = Ears(0, 0, 4000);

        slot.Process(block);

        // 3482 - 100 on, 3383 steps of 4096 / 8820 into the fade: 1571 of it gone.
        block[3382 * 2].ShouldBe(20000 + ((-20000 * 1571) >> 12));
    }

    [TestCase(6)]
    [TestCase(-1)]
    [TestCase(1)]
    public void SetPreset_ANumberThatNamesNoneOrTheSame_ChangesNothing(int number)
    {
        DspSlot slot = new(Presets(), 0f, new UniformRandomStream());
        slot.SetPreset(1);
        slot.Process(new int[2]);

        (slot.SetPreset(number), slot.Number, slot.Fading).ShouldBe((false, 1, false));
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    private static DspPresets Presets() => DspPresets.Read(Encoding.UTF8.GetBytes(Script))!;

    private static int[] Ears(int left, int right, int frames) =>
        [.. Enumerable.Range(0, frames * 2).Select(at => (at & 1) == 0 ? left : right)];
}

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>What the mixer and the room's effect cost, in milliseconds for each second of sound (D304). It reports and asserts nothing.</summary>
/// <remarks>Run it in Release and alone. The room is TF2's own second template for a small one: a diffusor of three and a reverb of ten lines.</remarks>
[TestFixture]
[Explicit("a measurement")]
public sealed class MixerCostDiagnostic
{
    private const int Second = 44100;

    private const string Script =
        """
        { 0 LINEAR 0.2 0.7 0 0 80 0.5 { 0 } } { 1 LINEAR 0.2 0.7 0 0 80 0.5 { 0 } }
        { 2 LINEAR 0.32 0.8 0 0 80 0.5 { DFR 1.0 3 0.15 } { RVA 240 50 10 0.97 2.4 1800 1 0 0 0 0 0 0 0 0 0 } }
        """;

    [Test]
    public void Render_ByVoicesAndRoom_Costs()
    {
        StringBuilder report = new();

        // Twice round first, so no case pays for the compiler's work.
        _ = Cost(32, 2) + Cost(32, 0) + Cost(32, 2);

        foreach (int voices in (int[])[0, 1, 32, 128])
        {
            foreach (int room in (int[])[0, 2])
            {
                report.AppendLine(CultureInfo.InvariantCulture, $"{voices,3} voices, room {room}: {Cost(voices, room):0.00} ms for a second of sound");
            }
        }

        Assert.Pass(report.ToString());
    }

    private static double Cost(int voices, int room)
    {
        RoomEffect effect = new(DspPresets.Read(Encoding.UTF8.GetBytes(Script))!) { Asked = room };
        using AudioOutput output = AudioOutput.InMemory(NullLogger.Instance);
        output.HearIn(effect, default, viewEntity: null);

        for (int voice = 0; voice < voices; voice++)
        {
            // Every third is at each of the three rates.
            int rate = Second >> (voice % 3);
            short[] samples = [.. Enumerable.Range(0, rate).Select(at => (short)(8000 * Math.Sin(at * 0.05)))];
            output.Play(
                new SoundSample(rate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = samples, Key = $"{voice}.wav", Loops = true },
                0.5f, 0.5f, entity: voice + 2, channel: 1,
                place: new SoundPlace((500f, 0f, 0f), default, false) { Mix = new MixSource("a.wav", null, 90) });
        }

        double best = double.MaxValue;

        for (int run = 0; run < 12; run++)
        {
            long from = Stopwatch.GetTimestamp();
            _ = output.Render(Second);
            best = Math.Min(best, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        }

        return best;
    }
}

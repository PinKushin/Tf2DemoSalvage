using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Audio;

/// <summary>A room as twenty rays left it (<see cref="RoomWalk"/>).</summary>
/// <param name="Outside">Whether any of the rays that look up saw the sky.</param>
/// <param name="Width">The smaller of its two spans, in units.</param>
/// <param name="Length">The larger.</param>
/// <param name="Height">The highest found over the floor.</param>
/// <param name="Reflectivity">The mean of its six surfaces'.</param>
/// <param name="Walls">The four walls', an opening being 0.</param>
internal readonly record struct RoomShape(
    bool Outside, int Width, int Length, int Height, float Reflectivity, (float A, float B, float C, float D) Walls)
{
    /// <summary>How many of the walls reflect nothing, as the sky does.</summary>
    public int Openings =>
        (Walls.A == 0f ? 1 : 0) + (Walls.B == 0f ? 1 : 0) + (Walls.C == 0f ? 1 : 0) + (Walls.D == 0f ? 1 : 0);
}

/// <summary>A room's preset, blended between the two its kind has in the user's file (B1020; <c>RoomPresetConformanceTests</c>).</summary>
/// <remarks>
/// The first of each pair is <c>adsp_room_min</c> and its like; the second is the next. The pairs for a cluttered room are never
/// taken, as the engine sets the clutter it counts to 0 before it asks (<c>I:0x1800229e0</c>).
/// </remarks>
internal static class RoomPreset
{
    /// <summary>What a class is blended by: a fifth of the way for each.</summary>
    private const float Steps = 5f;

    /// <summary>A class of reflectivity's.</summary>
    private const float ReflectSteps = 4f;

    /// <summary>The five classes of each measure, 0 for up to the first limit and 4 past the last (<c>I:0x180032b40</c>).</summary>
    private readonly record struct Classes(int Size, int Width, int Length, int Height, int Reflect);

    /// <summary>Builds a room's preset (<c>I:0x1800363f0</c>).</summary>
    /// <param name="presets">The user's.</param>
    /// <param name="room">The room.</param>
    /// <returns>The preset; empty where the file has not its pair.</returns>
    public static DspPreset Build(DspPresets presets, RoomShape room)
    {
        // A shaft is measured lying down; what is set by feet below still stands.
        RoomShape lying = !room.Outside && room.Height > room.Length * 3.0 ? room with { Height = room.Length, Length = room.Height } : room;
        (int first, SizeBy by) = Kind(lying);

        if (first + 1 >= presets.Count)
        {
            return DspPreset.Empty;
        }

        Classes classes = ClassesOf(lying, by);
        DspPreset small = presets[first];
        DspPreset large = presets[first + 1];
        DspPreset basis = classes.Size < 2 ? small : large;
        Dictionary<DspStageKind, int> seen = [];
        List<DspStage> stages = [];

        foreach (DspStage stage in basis.Stages)
        {
            int nth = seen.GetValueOrDefault(stage.Kind);
            seen[stage.Kind] = nth + 1;

            // The first two of a kind, where both of the pair have it; any other is as its own preset has it.
            stages.Add(nth < 2 && Nth(small, stage.Kind, nth) is { } low && Nth(large, stage.Kind, nth) is { } high
                ? stage with { Parameters = Blend(stage, low.Parameters, high.Parameters, classes, room) }
                : stage);
        }

        return basis with { Stages = stages };
    }

    private enum SizeBy
    {
        /// <summary>The mean of its width's and its length's class.</summary>
        Both,

        Width,

        Length,
    }

    private static DspStage? Nth(DspPreset preset, DspStageKind kind, int nth) =>
        preset.Stages.Where(stage => stage.Kind == kind).Skip(nth).FirstOrDefault();

    /// <summary>The first of the room's pair, and what its size goes by (<c>I:0x180032840</c>).</summary>
    private static (int First, SizeBy By) Kind(RoomShape room)
    {
        double width = room.Width;
        double length = room.Length;

        if (room.Outside)
        {
            return room.Openings switch
            {
                1 => (126, SizeBy.Length),
                2 => (118, SizeBy.Both),
                > 2 => (130, SizeBy.Both),
                _ when length <= width * 2.5 => (126, SizeBy.Length),
                _ => (width <= 144.0 ? 122 : 118, SizeBy.Width),
            };
        }

        if (length > width * 4.0 && width <= 48.0)
        {
            return (106, SizeBy.Both);
        }

        if (length > width * 2.5 && width > 48.0 && width <= 96.0)
        {
            return (110, SizeBy.Both);
        }

        return (length > width * 4.0 && width > 96.0 ? 114 : 102, SizeBy.Both);
    }

    private static Classes ClassesOf(RoomShape room, SizeBy by)
    {
        int width = Class(room.Width, 72, 144, 288, 576);
        int length = Class(room.Length, 144, 288, 576, 1152);
        int size = by switch
        {
            SizeBy.Width => width,
            SizeBy.Length => Class(room.Length, 120, 240, 480, 1200),
            _ => (width + length) / 2,
        };

        return new Classes(size, width, length, Class(room.Height, 48, 128, 216, 384), Class(room.Reflectivity, 0.04f, 0.5f, 0.8f, float.PositiveInfinity));
    }

    private static int Class(float value, float first, float second, float third, float fourth)
    {
        int over = 0;

        foreach (float limit in (ReadOnlySpan<float>)[first, second, third, fourth])
        {
            over += value > limit ? 1 : 0;
        }

        return over;
    }

    /// <summary>Which numbers of a stage are blended, and by what (<c>I:0x180032f30</c>); one not named is the stage's own.</summary>
    private static float[] Blend(DspStage stage, float[] low, float[] high, Classes classes, RoomShape room)
    {
        float[] p = (float[])stage.Parameters.Clone();
        float size = classes.Size / Steps;
        float length = classes.Length / Steps;

        switch (stage.Kind)
        {
            case DspStageKind.Reverb:
                // Longest and shortest by the square; then lines, feedback, gain, and how they move.
                Between(0, 1, size, squared: true);
                Between(2, 4, size);
                Between(7, 8, size);

                // The room's width, depth and height, or its own in feet; and a feedback for each.
                Sized(9, classes.Width / Steps, Feet(room.Width, 6f));
                Sized(10, length, Feet(room.Length, 6f));
                Sized(11, classes.Height / Steps, Feet(room.Height, 6f));
                Between(12, 12, classes.Width / Steps);
                Between(13, 13, length);
                Between(14, 14, classes.Height / Steps);
                Back(5, classes.Reflect / ReflectSteps);
                break;
            case DspStageKind.Delay:
                // There and back.
                Sized(1, length, Feet(room.Length * 2f, 14f));
                Between(2, 3, length);
                Sized(8, length, Feet(room.Width * 2f, 14f));
                Sized(9, length, Feet(room.Length * 2f, 14f));
                Sized(10, length, Feet(room.Length * 2f, 14f));
                Back(5, length);
                Back(6, length);
                break;
            case DspStageKind.ModulatedDelay:
                Between(0, 12, length);
                break;
            case DspStageKind.Diffusor:
                Between(0, 3, size);
                break;
            case DspStageKind.Amplifier:
                Between(0, 7, size);
                break;
            case DspStageKind.Filter:
                Between(0, 4, size);
                break;
            default:
                break;
        }

        return p;

        void Between(int first, int last, float along, bool squared = false)
        {
            for (int index = first; index <= last; index++)
            {
                p[index] = Along(low[index], high[index], along, squared);
            }
        }

        void Back(int index, float along) => p[index] = Along(high[index], low[index], along, squared: false);

        void Sized(int index, float along, float measured) =>
            p[index] = low[index] < 0f || high[index] < 0f ? measured : Along(low[index], high[index], along, squared: true);
    }

    private static float Along(float from, float to, float along, bool squared)
    {
        float way = (to - from) * along;

        return from + (squared ? way * along : way);
    }

    private static float Feet(float units, float least) => Math.Clamp(units / 12f, least, 500f);
}

using System;
using System.Text;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The room effect's ConVars as the recorder's client had them (B1020): each is `FCVAR_DEMO`, so a point-of-view recording begins by
/// setting them, and TF2 plays it by them. Null where it says nothing, as a SourceTV recording does.
/// </summary>
/// <remarks>
/// `CDemoPlayer::ReadPacket` hands a `dem_consolecmd` to the command buffer and runs it, whatever it is (engine.dll build 1007,
/// `0x1800741e0`). Only these are obeyed here; the rest is B901. `dsp_room` and `dsp_automatic` are left out: they are written as 0, and
/// the first soundscape and the first room measured set them.
/// ponytail: a record's text is one command, as the engine writes them; two joined by `;` would be read as the first.
/// </remarks>
public readonly record struct RecordedRoomConVars
{
    /// <summary>`dsp_mix_min`.</summary>
    public float? MixMin { get; init; }

    /// <summary>`dsp_mix_max`.</summary>
    public float? MixMax { get; init; }

    /// <summary>`dsp_db_min`.</summary>
    public float? DecibelsMin { get; init; }

    /// <summary>`dsp_db_mixdrop`.</summary>
    public float? MixDrop { get; init; }

    /// <summary>`dsp_water`.</summary>
    public int? Water { get; init; }

    /// <summary>`dsp_spatial`.</summary>
    public int? Spatial { get; init; }

    /// <summary>`dsp_player`.</summary>
    public int? Player { get; init; }

    /// <summary>`dsp_slow_cpu`.</summary>
    public bool? SlowCpu { get; init; }

    /// <summary>`dsp_volume`.</summary>
    public float? Volume { get; init; }

    /// <summary>Whether one of the four limits is among them, which a room sets too.</summary>
    public bool HasLimit => (MixMin ?? MixMax ?? DecibelsMin ?? MixDrop) is not null;

    /// <summary>These after one recorded command.</summary>
    /// <param name="command">Its text, such as <c>dsp_mix_min "0.3"</c>.</param>
    /// <returns>These with that one set, or as they were for any other command.</returns>
    public RecordedRoomConVars After(ReadOnlySpan<byte> command)
    {
        string[] words = Encoding.UTF8.GetString(command).Trim('\0', ' ', '\n').Split(' ', 2);

        if (words.Length < 2)
        {
            return this;
        }

        float value = ConVarNumber.GetFloat(words[1].Trim(' ', '"'));

        // A demo is anyone's file: `nan` is a number to `atof`, and one in a volume silences all there is.
        if (!float.IsFinite(value))
        {
            return this;
        }

        return words[0].ToUpperInvariant() switch
        {
            "DSP_MIX_MIN" => this with { MixMin = value },
            "DSP_MIX_MAX" => this with { MixMax = value },
            "DSP_DB_MIN" => this with { DecibelsMin = value },
            "DSP_DB_MIXDROP" => this with { MixDrop = value },
            "DSP_WATER" => this with { Water = (int)value },
            "DSP_SPATIAL" => this with { Spatial = (int)value },
            "DSP_PLAYER" => this with { Player = (int)value },
            "DSP_SLOW_CPU" => this with { SlowCpu = (int)value != 0 },
            "DSP_VOLUME" => this with { Volume = value },
            _ => this,
        };
    }
}

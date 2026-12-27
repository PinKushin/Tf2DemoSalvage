using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>The stages of a preset, by the number <c>dsp_presets.txt</c> gives them.</summary>
/// <remarks>4 to 8 are in no preset that TF2's soundscapes or a measured room ask for; a map's own soundscape and a config can.</remarks>
internal enum DspStageKind
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>`DLY`.</summary>
    Delay = 1,

    /// <summary>`RVA`.</summary>
    Reverb = 2,

    /// <summary>`FLT`.</summary>
    Filter = 3,

    /// <summary>`CRS`.</summary>
    Chorus = 4,

    /// <summary>`PTC`.</summary>
    Pitch = 5,

    /// <summary>`ENV`.</summary>
    Envelope = 6,

    /// <summary>`LFO`.</summary>
    Wave = 7,

    /// <summary>`EFO`.</summary>
    Follower = 8,

    /// <summary>`MDY`.</summary>
    ModulatedDelay = 9,

    /// <summary>`DFR`.</summary>
    Diffusor = 10,

    /// <summary>`AMP`.</summary>
    Amplifier = 11,
}

/// <summary>One stage as written.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Parameters">Its sixteen numbers, 0 where the file stops short.</param>
internal sealed record DspStage(DspStageKind Kind, float[] Parameters);

/// <summary>One preset: a room (B1020).</summary>
internal sealed record DspPreset
{
    /// <summary>One that does nothing.</summary>
    public static readonly DspPreset Empty = new() { Stages = [] };

    /// <summary>`mixrng`: the share of a near sound that goes through the room.</summary>
    public float MixMin { get; init; }

    /// <summary>`mixrng`: that of a far one.</summary>
    public float MixMax { get; init; }

    /// <summary>`duration`: the seconds it plays before the slot goes back to what it had, 0 for as long as it is asked for.</summary>
    public float Duration { get; init; }

    /// <summary>`fadetime`: the seconds it takes to leave, 0 for the slot's own; below 0 fades by the square.</summary>
    public float Fade { get; init; }

    /// <summary>`dbmin`: a sound quieter than this has less of the room.</summary>
    public float DecibelsMin { get; init; }

    /// <summary>`mixdrop`: what is left of a quiet sound's share.</summary>
    public float MixDrop { get; init; }

    /// <summary>At most five, one into the next.</summary>
    public required IReadOnlyList<DspStage> Stages { get; init; }
}

/// <summary>The user's <c>scripts/dsp_presets.txt</c> (B1020).</summary>
/// <remarks>
/// The parser is <c>I:0x180037440</c>, engine.dll of 2026-12-23. **A word means one number wherever it stands**: `LINEAR` is in the
/// table once, as the way stages are chained, so the open rooms' `DLY LINEAR` is an all-pass line (1) and not the delay alone that
/// the file's own comment says, which is spelled `DLINEAR`. Every preset TF2 ships chains its stages one into the next, so how they
/// are chained is read over.
/// </remarks>
internal sealed class DspPresets
{
    private const string ScriptPath = "scripts/dsp_presets.txt";

    /// <summary>TF2's is 46,419 bytes; the engine takes any length, and a file here can be anyone's.</summary>
    private const int MostBytes = 1 << 20;

    private const int MostStages = 5;

    private const int StageParameters = 16;

    /// <summary>Number, chaining, two of the mix, duration, fade, quiet level and drop.</summary>
    private const int HeaderNumbers = 8;

    /// <summary>The engine's one table of words, compared in any case (<c>I:0x180461830</c>); the file's comment calls its `MOD1` `MOD`.</summary>
    private static readonly Dictionary<string, float> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NULL"] = 0, ["DLY"] = 1, ["RVA"] = 2, ["FLT"] = 3, ["CRS"] = 4, ["PTC"] = 5, ["ENV"] = 6, ["LFO"] = 7, ["EFO"] = 8,
        ["MDY"] = 9, ["DFR"] = 10, ["AMP"] = 11,
        ["LP"] = 0, ["HP"] = 1, ["BP"] = 2,
        ["LO"] = 0, ["MED"] = 1, ["HI"] = 2, ["VHI"] = 3,
        ["PLAIN"] = 0, ["ALLPASS"] = 1, ["LOWPASS"] = 2, ["DLINEAR"] = 3, ["FLINEAR"] = 4, ["LOWPASS_4TAP"] = 5, ["PLAIN_4TAP"] = 6,
        ["SIN"] = 0, ["TRI"] = 1, ["SQR"] = 2, ["SAW"] = 3, ["RND"] = 4, ["LOG_IN"] = 5, ["LOG_OUT"] = 6, ["LIN_IN"] = 7, ["LIN_OUT"] = 8,
        ["LIN"] = 0, ["EXP"] = 1,
        ["SIMPLE"] = 0, ["LINEAR"] = 1, ["PARALLEL2"] = 5, ["PARALLEL4"] = 6, ["PARALLEL5"] = 7,
        ["FEEDBACK"] = 8, ["FEEDBACK3"] = 9, ["FEEDBACK4"] = 10, ["MOD1"] = 11, ["MOD2"] = 12, ["MOD3"] = 13,
    };

    private readonly DspPreset[] _presets;

    private DspPresets(DspPreset[] presets) => _presets = presets;

    /// <summary>How many there are; a number at or past it names none.</summary>
    public int Count => _presets.Length;

    /// <summary>A preset by its number; the slots kept for measured rooms are written as rooms are found.</summary>
    /// <param name="number">The number.</param>
    public DspPreset this[int number]
    {
        get => _presets[number];
        set => _presets[number] = value;
    }

    /// <summary>Loads the script, or answers null, which leaves every room dry, and says so.</summary>
    /// <param name="read">Opens a content path, or answers null when absent.</param>
    /// <param name="log">Where a missing or broken script is reported.</param>
    /// <returns>The presets, or null.</returns>
    public static DspPresets? Load(Func<string, byte[]?> read, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(read);

        DspPresets? presets = read(ScriptPath) is { Length: <= MostBytes } script ? Read(script, log) : null;

        if (presets is null)
        {
            log.LogWarning("{Message}", $"{ScriptPath} is missing, broken or over {MostBytes:N0} bytes; rooms have no echo");
        }

        return presets;
    }

    /// <summary>Reads the script; null for one that ends inside a preset, or holds none.</summary>
    /// <param name="script">The file.</param>
    /// <param name="log">Where a preset left out for its number is reported.</param>
    /// <returns>The presets, or null.</returns>
    internal static DspPresets? Read(ReadOnlySpan<byte> script, ILogger? log = null)
    {
        KeyValuesTokens tokens = new(KeyValuesTokens.Decode(script));
        List<(int Number, DspPreset Preset)> read = [];

        // Between presets anything may stand: the shipped file has a heading there that is not commented out.
        while (tokens.Next() is { } token)
        {
            if (!token.Opens)
            {
                continue;
            }

            if (ReadPreset(tokens) is not { } preset)
            {
                return null;
            }

            read.Add(preset);
        }

        if (read.Count == 0)
        {
            return null;
        }

        DspPreset[] presets = new DspPreset[read.Count];
        Array.Fill(presets, DspPreset.Empty);

        List<int> without = [];

        foreach ((int number, DspPreset preset) in read)
        {
            if (number >= 0 && number < presets.Length)
            {
                presets[number] = preset;
            }
            else
            {
                without.Add(number);
            }
        }

        if (without.Count > 0)
        {
            // The table is as long as the file has presets (I:0x180036ff6), so a number left out makes the highest one too high.
            log?.LogWarning(
                "{Message}",
                $"{ScriptPath}: {without.Count} of its {presets.Length} presets are left out, {without[0]} the first, for they are numbered from 0 without a gap");
        }

        return new DspPresets(presets);
    }

    private static (int Number, DspPreset Preset)? ReadPreset(KeyValuesTokens tokens)
    {
        int number = 0;
        float[] header = new float[HeaderNumbers];
        List<DspStage> stages = [];
        int at = 0;

        while (tokens.Next() is { } token)
        {
            if (token.Closes)
            {
                return (number, new DspPreset
                {
                    MixMin = header[2],
                    MixMax = header[3],
                    Duration = header[4],
                    Fade = header[5],
                    DecibelsMin = header[6],
                    MixDrop = header[7],
                    Stages = stages,
                });
            }

            if (!token.Opens)
            {
                // The number is `atoi`'s, the rest `atof`'s (I:0x1800370b6).
                number = at == 0 ? CStdlib.Atoi(token.Text) : number;

                if (at < header.Length)
                {
                    // The second is how the stages are chained, a word, which is read over; the engine asks its table for that one alone.
                    header[at++] = Atof(token.Text);
                }

                continue;
            }

            if (ReadStage(tokens) is not { } stage)
            {
                return null;
            }

            if (stages.Count < MostStages)
            {
                stages.Add(stage);
            }
        }

        return null;
    }

    private static DspStage? ReadStage(KeyValuesTokens tokens)
    {
        float[] parameters = new float[StageParameters];
        int kind = 0;
        int at = -1;

        while (tokens.Next() is { } token)
        {
            if (token.Closes)
            {
                return new DspStage((DspStageKind)kind, parameters);
            }

            float number = Number(token.Text);

            if (at < 0)
            {
                kind = DspMath.Trunc(number);
            }
            else if (at < parameters.Length)
            {
                parameters[at] = number;
            }

            at++;
        }

        return null;
    }

    /// <summary>
    /// A stage's token: a number where it starts with a digit or a sign, and a word otherwise, <c>.5</c> among them, which no list
    /// has (the mask at <c>I:0x18003704c</c>, called for each token).
    /// </summary>
    private static float Number(string text) =>
        text.Length > 0 && (char.IsAsciiDigit(text[0]) || text[0] is '-' or '+') ? Atof(text) : Words.GetValueOrDefault(text);

    /// <summary>`atof`, its longest numeric start; ours is 0 for what is no finite number (<c>-inf</c>), which nothing here could play.</summary>
    private static float Atof(string text)
    {
        float number = ConVarNumber.GetFloat(text);

        return float.IsFinite(number) ? number : 0f;
    }
}

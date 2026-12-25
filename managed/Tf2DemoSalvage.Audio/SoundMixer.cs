using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>What a channel's mix groups are decided by, at its start (<see cref="SoundMixer.GroupsOf"/>).</summary>
/// <param name="Name">The sound's name as sent, sound characters included; null for a start that is not mixed.</param>
/// <param name="ClassName">The source entity's client class name, or null for none.</param>
/// <param name="SoundLevel">Its <c>SNDLVL</c> as sent.</param>
public readonly record struct MixSource(string? Name, string? ClassName, int SoundLevel);

/// <summary>
/// TF2's sound mixer: <c>scripts/soundmixers.txt</c>'s groups, the mix `snd_soundmixer` names, and the ducking between
/// groups (B1019).
/// </summary>
/// <remarks>
/// The engine's rules with their addresses are in <c>SoundMixerConformanceTests</c> and finding 31. **One mixer for every
/// output**, as the engine has one: a movie's output and the speakers are handed the same one, so a duck under way goes on.
/// </remarks>
public sealed class SoundMixer
{
    /// <summary>The script, opened through the game's search path at sound init (<c>0x1800260a0</c>).</summary>
    private const string ScriptPath = "scripts/soundmixers.txt";

    /// <summary>`snd_soundmixer`'s default, which `ConVar::Revert` returns to.</summary>
    public static readonly string DefaultName = EngineConVars.ByName("snd_soundmixer").Default;

    /// <summary>The freeze cam's mixer (`c_baseplayer.cpp:914`).</summary>
    public const string FreezeCamName = "FreezeCam_Only";

    private const int MaxRows = 80;
    private const int MaxMixers = 32;
    private const int MaxName = 31;
    private const int MaxMatches = 8;

    /// <summary>The time each step of the ducking is worth, whatever the clock moved.</summary>
    private const float DuckInterval = 0.1f;

    /// <summary>A mixer's value for a group it does not name.</summary>
    private const float Unset = -1f;

    /// <summary>One row of `GROUPRULES`, with its group's ducking.</summary>
    private sealed class Row
    {
        public required string Group { get; init; }

        public required string Directory { get; init; }

        public required string ClassName { get; init; }

        /// <summary>-1 for any.</summary>
        public required int Channel { get; init; }

        /// <summary>Below 0 for no minimum.</summary>
        public required int MinLevel { get; init; }

        /// <summary>Below 0 for no maximum.</summary>
        public required int MaxLevel { get; init; }

        public required int Priority { get; init; }

        public required bool IsDucked { get; init; }

        public required bool CausesDucking { get; init; }

        public required float DuckTo { get; init; }

        public required float Threshold { get; init; }

        /// <summary>The group's id, or -1 for a later row of a name already numbered (<c>0x180025280</c>).</summary>
        public int Id { get; set; } = -1;

        public float Total { get; set; }

        public float Target { get; set; } = 1f;

        public float Duck { get; set; } = 1f;
    }

    private readonly List<Row> _rows;

    /// <summary>Each group's first row, by id.</summary>
    private readonly List<Row> _groups;

    private readonly List<(string Name, float[] Values)> _mixers;

    private int _chosen = -1;

    /// <summary>The host's clock when the ducking last stepped (`0x1804a75b8`).</summary>
    private double _duckedAt;

    private SoundMixer(List<Row> rows, List<Row> groups, List<(string Name, float[] Values)> mixers)
    {
        _rows = rows;
        _groups = groups;
        _mixers = mixers;
        Choose(DefaultName);
    }

    /// <summary>Loads the script, or answers null, which plays everything at 1, and says so.</summary>
    /// <param name="read">Opens a content path, or answers null when absent.</param>
    /// <param name="log">Where a missing or broken script is reported.</param>
    /// <returns>The mixer, or null.</returns>
    /// <remarks>The engine calls `Error` for a missing script and stops; the viewer plays on (docs/ABOVE-VALVE.md).</remarks>
    public static SoundMixer? Load(Func<string, byte[]?> read, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(read);

        SoundMixer? mixer = read(ScriptPath) is { } script ? Read(script) : null;

        if (mixer is null)
        {
            log.LogWarning("{Message}", $"{ScriptPath} is missing or broken; every sound plays unmixed, louder than in TF2");
        }

        return mixer;
    }

    /// <summary>Reads the script as <c>0x1800260a0</c> does; null for one it would not get through.</summary>
    /// <param name="script">The file.</param>
    /// <returns>The mixer, or null.</returns>
    /// <remarks>
    /// The engine's tokenizer here is `COM_Parse` (<c>0x180177190</c>), which also breaks a bare token at a bracket, a colon or
    /// a quote; every token of the shipped script is quoted or a brace, which <see cref="KeyValuesTokens"/> reads the same.
    /// </remarks>
    internal static SoundMixer? Read(ReadOnlySpan<byte> script)
    {
        KeyValuesTokens tokens = new(KeyValuesTokens.Decode(script));

        // Whatever comes before the first brace is not looked at, "GROUPRULES" included.
        while (tokens.Next() is { } heading)
        {
            if (heading.Text == "{")
            {
                return ReadRows(tokens) is { } rows ? ReadMixers(tokens, rows) : null;
            }
        }

        return null;
    }

    private static List<Row>? ReadRows(KeyValuesTokens tokens)
    {
        List<Row> rows = [];

        while (rows.Count < MaxRows)
        {
            if (tokens.Next() is not { } first)
            {
                return null;
            }

            if (first.Text == "}")
            {
                break;
            }

            string[] columns = new string[11];
            columns[0] = first.Text;

            for (int column = 1; column < columns.Length; column++)
            {
                if (tokens.Next() is not { } token)
                {
                    return null;
                }

                columns[column] = token.Text;
            }

            rows.Add(new Row
            {
                Group = Kept(columns[0]),
                Directory = Kept(columns[1]),
                ClassName = Kept(columns[2]),
                Channel = ChannelNumber(columns[3]),
                MinLevel = Number(columns[4], -1),
                MaxLevel = Number(columns[5], -1),
                Priority = Number(columns[6], 50),
                IsDucked = Number(columns[7], 0) != 0,
                CausesDucking = Number(columns[8], 0) != 0,
                DuckTo = Number(columns[9], 50) * 0.01f,
                Threshold = Number(columns[10], 50) * 0.01f,
            });
        }

        return rows;
    }

    private static SoundMixer? ReadMixers(KeyValuesTokens tokens, List<Row> rows)
    {
        List<Row> groups = [];

        foreach (Row row in rows)
        {
            if (row.Group.Length > 0 && groups.Exists(group => Same(group.Group, row.Group)))
            {
                continue;
            }

            row.Id = groups.Count;
            groups.Add(row);
        }

        List<(string Name, float[] Values)> mixers = [];

        while (mixers.Count < MaxMixers && tokens.Next() is { Text.Length: > 0 } name)
        {
            float[] values = new float[groups.Count];
            Array.Fill(values, Unset);

            while (true)
            {
                if (tokens.Next() is not { } token)
                {
                    return null;
                }

                if (token.Text == "{")
                {
                    continue;
                }

                if (token.Text == "}")
                {
                    break;
                }

                if (tokens.Next() is not { } value)
                {
                    return null;
                }

                // A group no rule names is id -1, which the engine writes before the array, over the mixer's name.
                if (groups.Find(group => Same(group.Group, token.Text)) is { } named)
                {
                    values[named.Id] = (float)CStdlib.Atof(value.Text);
                }
            }

            mixers.Add((Kept(name.Text), values));
        }

        return mixers.Count > 0 ? new SoundMixer(rows, groups, mixers) : null;
    }

    private static string Kept(string text) => text.Length > MaxName ? text[..MaxName] : text;

    private static int Number(string text, int empty) => text.Length == 0 ? empty : CStdlib.Atoi(text);

    /// <summary>A channel's number; -1 for none, and 0 for a name the engine has not, whose field it leaves zeroed.</summary>
    private static int ChannelNumber(string text) => text.ToUpperInvariant() switch
    {
        "" => -1,
        "CHAN_STATIC" => SoundScript.StaticChannel,
        "CHAN_WEAPON" => SoundScript.WeaponChannel,
        "CHAN_VOICE" => SoundScript.VoiceChannel,
        "CHAN_VOICE2" => SoundScript.VoiceChannel2,
        "CHAN_BODY" => 4,
        "CHAN_ITEM" => 3,
        _ => 0,
    };

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>`snd_soundmixer`'s value, which the next <see cref="Paint"/> chooses the mix by.</summary>
    public string Asked { get; set; } = DefaultName;

    /// <summary>Chooses the mix by name, as each paint does (<c>0x1800268a0</c>); a name no mixer has keeps the last.</summary>
    /// <param name="name">The mixer's name.</param>
    internal void Choose(string name)
    {
        // The present name first, as the engine asks it: every frame but a change ends here.
        if (_chosen >= 0 && Same(_mixers[_chosen].Name, name))
        {
            return;
        }

        for (int mixer = 0; mixer < _mixers.Count; mixer++)
        {
            if (Same(_mixers[mixer].Name, name))
            {
                _chosen = mixer;
                return;
            }
        }
    }

    /// <summary>`snd_disable_mixer_duck`, which the engine reads at each spatialise and again before a step.</summary>
    public bool DuckingOff { get; set; }

    /// <summary>
    /// `host_time`, the clock the ducking steps by (engine.dll `0x1807571c4`, sound services `+0x20`): <see cref="Core.Scene.DemoHost.HostTime"/>,
    /// which stands still while playback is paused, runs at its speed, and is a movie's own while one records.
    /// </summary>
    public float HostTime { get; set; }

    /// <summary>A channel's groups, decided once, at its start (<c>0x180027350</c>, <c>0x180025e40</c>).</summary>
    /// <param name="source">What the channel plays, and whose it is.</param>
    /// <param name="channel">Its `CHAN_*`.</param>
    /// <returns>The group ids in order, those the engine holds as -1 left out.</returns>
    public int[] GroupsOf(MixSource source, int channel)
    {
        if (source.Name is not { } sent)
        {
            return [];
        }

        string name = sent.Replace('\\', '/');

        // Both starts take 256 off a compatibility-mode soundlevel before they ask (0x18002e9f9).
        int level = source.SoundLevel > 255 ? source.SoundLevel - 256 : source.SoundLevel;
        List<int> groups = [];
        int directories = 0;
        int matches = 0;

        foreach (Row row in _rows)
        {
            if (row.Directory.Length > 0 &&
                (directories == MaxMatches || !name.Contains(row.Directory, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            directories += row.Directory.Length > 0 ? 1 : 0;

            if ((row.ClassName.Length > 0 && source.ClassName?.Contains(row.ClassName, StringComparison.OrdinalIgnoreCase) != true) ||
                (row.Channel >= 0 && row.Channel != channel) ||
                (row.MinLevel >= 0 && level < row.MinLevel) ||
                (row.MaxLevel >= 0 && level > row.MaxLevel))
            {
                continue;
            }

            if (row.Id >= 0)
            {
                groups.Add(row.Id);
            }

            if (++matches == MaxMatches)
            {
                break;
            }
        }

        return [.. groups];
    }

    /// <summary>What a channel's gain is multiplied by before its ears share it (<c>0x18002a10e</c>-<c>0x18002a1dd</c>).</summary>
    /// <param name="groups">What <see cref="GroupsOf"/> answered at its start.</param>
    /// <returns>The first of its groups' values the chosen mixer has, times the least duck of the groups up to it.</returns>
    public float Of(int[] groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        float least = 1f;

        if (_chosen < 0)
        {
            return least;
        }

        float[] values = _mixers[_chosen].Values;

        foreach (int group in groups)
        {
            if (!DuckingOff && _groups[group].IsDucked)
            {
                least = Math.Min(least, _groups[group].Duck);
            }

            if (values[group] >= 0f)
            {
                return values[group] * least;
            }
        }

        return least;
    }

    /// <summary>
    /// A frame's paints: the mix chosen by <see cref="Asked"/> (<c>0x180046910</c>), then the ducking between groups stepped, at
    /// most once every tenth of a second (<c>0x180026940</c>). Both after the frame's channels were spatialised, which the next
    /// frame's hear.
    /// </summary>
    /// <param name="ducking">The ConVars: the attack and release times are the speech ducker's own.</param>
    /// <param name="speechDuck">The speech ducker's duck: below 1, no group ducks another.</param>
    /// <param name="channels">Each channel's groups, and its gain as last spatialised, its mix included.</param>
    public void Paint(SpeechDucking ducking, float speechDuck, ReadOnlySpan<(int[] Groups, float Volume)> channels)
    {
        Choose(Asked);

        if (DuckingOff || Math.Abs(HostTime - _duckedAt) < 0.1)
        {
            return;
        }

        _duckedAt = HostTime;

        if (!Measure(channels))
        {
            return;
        }

        foreach (Row row in _rows)
        {
            if (!row.IsDucked)
            {
                continue;
            }

            row.Target = speechDuck >= 1f && IsOver(row) ? row.DuckTo : 1f;
            Step(row, ducking);
        }
    }

    /// <summary>Whether a causing group of higher priority than a row's plays over its threshold.</summary>
    private bool IsOver(Row row)
    {
        foreach (Row other in _rows)
        {
            if (row.Priority < other.Priority && other.CausesDucking && other.Threshold < other.Total)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Sums what each causing group plays at; answers whether any ducked group sounds.</summary>
    private bool Measure(ReadOnlySpan<(int[] Groups, float Volume)> channels)
    {
        foreach (Row row in _rows)
        {
            row.Total = 0f;
        }

        bool ducks = false;

        foreach ((int[] groups, float volume) in channels)
        {
            if (!(volume > 0f))
            {
                continue;
            }

            foreach (int group in groups)
            {
                Row row = _groups[group];
                row.Total += row.CausesDucking ? volume : 0f;
                ducks |= row.IsDucked;
            }
        }

        return ducks;
    }

    /// <summary>One step of a duck toward its target, landing on it.</summary>
    private static void Step(Row row, SpeechDucking ducking)
    {
        if (row.Duck.CompareTo(row.Target) == 0)
        {
            return;
        }

        bool rising = row.Duck <= row.Target;
        float step = (1f - row.DuckTo) * (DuckInterval / (rising ? ducking.ReleaseTime : ducking.AttackTime));

        row.Duck = rising ? Math.Min(row.Duck + step, row.Target) : Math.Max(row.Duck - step, row.Target);
    }

    /// <summary>
    /// As a playthrough to here would have it, for a reload, which stops every channel (D270): the mix <see cref="Asked"/> asks
    /// for already chosen, and every duck at 1, where one settles with nothing sounding over it.
    /// </summary>
    public void Settle()
    {
        Choose(Asked);

        foreach (Row row in _rows)
        {
            row.Target = 1f;
            row.Duck = 1f;
        }
    }
}

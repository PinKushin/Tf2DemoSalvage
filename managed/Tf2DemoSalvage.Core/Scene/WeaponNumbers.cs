using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`ETFWeaponType` as a demo has it and as TF2 has it now (tf_shareddefs.h:405-524, B1300).</summary>
/// <remarks>
/// New weapons are added at the list's end, but until 2010 some came in its middle, and moved all behind them. *Read* in the clients' own name lists
/// (`g_aWeaponNames`), and *measured* as `weapon` beside `weaponid` in `player_death` of 25 demos:
/// <code>
///                          2007, 2008   July 2009   January to June 2010   from July 2010
/// scattergun                   15           17               16                  16
/// rocket launcher              21           23               22                  22
/// a sticky (GRENADE_PIPEBOMB)  34           36               35                  35
/// the scout's pistol           38           42               41                  42
/// a pipe (GRENADE_DEMOMAN)     49           53               52                  53
/// </code>
/// **The schema says which came yet**: `BAT_WOOD`, `GRENADE_STUNBALL`, `GRENADE_JAR` and `GRENADE_JAR_MILK` with a class of their own each. One more stood before the
/// knife in July 2009 and was gone in January 2010; no weapon used it, and it is taken to have come with the wooden bat and gone as the sword came (*interpolated*, both: no demo between is at hand,
/// nor one with the bat and no jar, February to May 2009). "July 2010" is where the milk came, and the demos on either side are of May and November.
/// The protocol is 15 on both sides of three of these.
/// </remarks>
public sealed class WeaponNumbers
{
    /// <summary>`TF_WEAPON_CROWBAR`, which nobody carries: where the one that is gone stood.</summary>
    private const int Crowbar = 6;

    /// <summary>The last protocol with a demo of other numbers.</summary>
    private const int LastOldProtocol = 15;

    /// <summary>Those that came in the middle, by the server class each came with.</summary>
    private static readonly (int Number, string Class)[] s_cameLater =
    [
        (2, "CTFBat_Wood"),
        (38, "CTFStunBall"),
        (39, "CTFProjectile_Jar"),
        (40, "CTFProjectile_JarMilk"),
    ];

    /// <summary>The first number behind all of them: what was added since stands where it stood.</summary>
    private const int Behind = 41;

    /// <summary>Today's number by the demo's, up to where all differ alike; null for a demo with today's.</summary>
    private readonly int[]? _now;

    /// <summary>What is added to a number behind those.</summary>
    private readonly int _moved;

    private WeaponNumbers(int[]? now)
    {
        _now = now;
        _moved = Behind - (now?.Length ?? Behind);
    }

    /// <summary>Today's.</summary>
    public static WeaponNumbers Todays { get; } = new(null);

    /// <summary>A demo's.</summary>
    /// <param name="schema">Its schema.</param>
    /// <param name="protocol">Its network protocol: from 16 on, June 2011, every demo has today's.</param>
    /// <returns>Them.</returns>
    public static WeaponNumbers Of(DemoSchema schema, int protocol)
    {
        ArgumentNullException.ThrowIfNull(schema);

        // One converted for today's TF2 (B1297) keeps its protocol and classes, and has the numbers of now with the objects' mode.
        if (protocol > LastOldProtocol || ObjectNumbers.HaveMode(schema) is true)
        {
            return Todays;
        }

        HashSet<string> classes = [.. schema.ServerClasses.Select(static serverClass => serverClass.ClassName)];

        List<int> now = [.. Enumerable.Range(0, Behind).Where(number => Array.TrueForAll(s_cameLater, one => one.Number != number || classes.Contains(one.Class)))];

        if (classes.Contains(s_cameLater[0].Class) && !classes.Contains("CTFSword"))
        {
            now.Insert(now.IndexOf(Crowbar), Crowbar);
        }

        return now.SequenceEqual(Enumerable.Range(0, Behind)) ? Todays : new WeaponNumbers([.. now]);
    }

    /// <summary>A number of the demo's as TF2 has it now.</summary>
    /// <param name="recorded">The number.</param>
    /// <returns>Today's.</returns>
    public int Now(int recorded)
    {
        if (_now is null || recorded < 0)
        {
            return recorded;
        }

        return recorded < _now.Length ? _now[recorded] : recorded + _moved;
    }

    /// <summary>A temp entity with the weapon it names as TF2 numbers it now.</summary>
    /// <param name="effect">The effect.</param>
    /// <returns>It; the same for one of a demo with today's numbers.</returns>
    internal DecodedTempEntity Now(DecodedTempEntity effect) => _now is null
        ? effect
        : effect with
        {
            State = [.. effect.State.Select(property => property.Definition.Property.Name == "m_iWeaponID"
                ? property with { Value = PropertyValue.FromInt(Now((int)property.Value.AsInt)) }
                : property)],
        };

    /// <summary>What an event says, with the weapon as TF2 numbers it now.</summary>
    /// <param name="said">Its values.</param>
    /// <returns>Them; the same ones for an event without a weapon or a demo with today's numbers.</returns>
    internal IReadOnlyDictionary<string, object?> Now(IReadOnlyDictionary<string, object?> said) =>
        _now is not null && said.TryGetValue("weaponid", out object? sent) && sent is IConvertible number
            ? new Dictionary<string, object?>(said) { ["weaponid"] = (short)Now(number.ToInt32(CultureInfo.InvariantCulture)) }
            : said;
}

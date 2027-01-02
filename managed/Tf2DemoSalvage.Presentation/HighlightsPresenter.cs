using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>One row of the list of moments, as text.</summary>
/// <param name="Time">When, as minutes and seconds of the demo.</param>
/// <param name="What">What and who.</param>
public readonly record struct HighlightRow(string Time, string What);

/// <summary>Owns the list of an open demo's moments: the rows a choice of kind and a search leave, and where each one jumps to (D300 step 2).</summary>
public sealed class HighlightsPresenter
{
    /// <summary>How long before a moment the picture is put, in seconds: enough to see it coming.</summary>
    public const double LeadIn = 5d;

    /// <summary>How the log begins a line for each jump.</summary>
    public const string JumpedTo = "moment: ";

    /// <summary>The choices of kind, and what each leaves.</summary>
    private static readonly (string Name, Func<Highlight, bool> Has)[] Choices =
    [
        ("Worth a look", static one => one.Kinds != HighlightKinds.None),
        ("Airshots", static one => one.Kinds.HasFlag(HighlightKinds.Airshot)),
        ("Streaks", static one => one.Kinds.HasFlag(HighlightKinds.Streak)),
        ("Medic picks", static one => one.Kinds.HasFlag(HighlightKinds.Medic)),
        ("Headshots", static one => one.Kinds.HasFlag(HighlightKinds.Headshot)),
        ("Backstabs", static one => one.Kinds.HasFlag(HighlightKinds.Backstab)),
        ("Big lives", static one => one.Kinds.HasFlag(HighlightKinds.Life)),
        ("Every death", static one => one.Victim is not null),
    ];

    private IReadOnlyList<Highlight> _all = [];
    private IReadOnlyList<Highlight> _shown = [];
    private double _interval = PlaybackClock.DefaultIntervalPerTick;
    private int _choice;
    private string _search = string.Empty;

    /// <summary>The kinds to choose from, in order.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [.. Choices.Select(static choice => choice.Name)];

    /// <summary>How many rows are shown.</summary>
    public int Count => _shown.Count;

    /// <summary>Whether the demo has any moment at all, whatever is chosen.</summary>
    public bool HasAny => _all.Count > 0;

    /// <summary>Takes another demo's moments; the kind and the search stay.</summary>
    /// <param name="highlights">Them; none for no demo.</param>
    /// <param name="interval">Its seconds a tick.</param>
    public void Open(IReadOnlyList<Highlight> highlights, double interval)
    {
        ArgumentNullException.ThrowIfNull(highlights);
        _all = highlights;
        _interval = interval > 0d ? interval : PlaybackClock.DefaultIntervalPerTick;
        Filter(_choice, _search);
    }

    /// <summary>Leaves the moments of a kind that have a text in them.</summary>
    /// <param name="choice">Which of <see cref="Kinds"/>; one that is none of them is the first.</param>
    /// <param name="search">A part of a name or a weapon; empty for all.</param>
    public void Filter(int choice, string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        _choice = choice >= 0 && choice < Choices.Length ? choice : 0;
        _search = search.Trim();
        _shown = [.. _all.Where(Choices[_choice].Has).Where(one => _search.Length == 0 || What(one).Contains(_search, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>A row's text, or null for one the list no longer has.</summary>
    /// <param name="index">The row.</param>
    /// <returns>It.</returns>
    public HighlightRow? Row(int index) => At(index) is { } one ? new HighlightRow(Clock(one.Tick * _interval), What(one)) : null;

    /// <summary>Where a row jumps to and whom it follows, or null for one the list no longer has.</summary>
    /// <param name="index">The row.</param>
    /// <returns>The tick, some seconds before the moment or as a life begins, and the player's entity.</returns>
    public (int Tick, int Player)? Jump(int index)
    {
        if (At(index) is not { } one)
        {
            return null;
        }

        int before = one.Kinds.HasFlag(HighlightKinds.Life) ? 0 : (int)Math.Round(LeadIn / _interval);
        return (Math.Max(0, one.Tick - before), one.Player);
    }

    private Highlight? At(int index) => index >= 0 && index < _shown.Count ? _shown[index] : null;

    private string What(Highlight one)
    {
        if (one.Kinds.HasFlag(HighlightKinds.Streak))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{one.Kills} kills in {Math.Max(1d, Math.Ceiling((one.End - one.Tick) * _interval)):0} s: {one.Name}");
        }

        if (one.Kinds.HasFlag(HighlightKinds.Life))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{one.Kills} kills in one life of {Clock((one.End - one.Tick) * _interval)}: {one.Name}");
        }

        List<string> kinds = [];

        if (one.Kinds.HasFlag(HighlightKinds.Airshot))
        {
            kinds.Add("airshot");
        }

        if (one.Kinds.HasFlag(HighlightKinds.Headshot))
        {
            kinds.Add("headshot");
        }

        if (one.Kinds.HasFlag(HighlightKinds.Backstab))
        {
            kinds.Add("backstab");
        }

        if (one.Kinds.HasFlag(HighlightKinds.Medic))
        {
            kinds.Add(one.Charge is { } charge ? string.Create(CultureInfo.InvariantCulture, $"Medic at {charge}%") : "Medic");
        }

        string said = kinds.Count == 0 ? string.Empty : $"{char.ToUpperInvariant(kinds[0][0])}{string.Join(", ", kinds)[1..]}: ";

        string with = Weapon(one.Weapon) is { Length: > 0 } weapon ? $" ({weapon})" : string.Empty;

        return one.Kills == 0 ? $"{said}{one.Victim} died" : $"{said}{one.Name} > {one.Victim}{with}";
    }

    /// <summary>A weapon as the kill feed's picture of it is named, without what every projectile's begins with.</summary>
    private static string Weapon(string? weapon) =>
        (weapon ?? string.Empty).Replace("tf_projectile_", string.Empty, StringComparison.Ordinal).Replace('_', ' ');

    private static string Clock(double seconds)
    {
        // A tick is 0.015 as a float, a hair less: tick 1000 is at 15 seconds all the same.
        TimeSpan at = TimeSpan.FromSeconds(Math.Max(0d, seconds) + 0.001d);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)at.TotalMinutes}:{at.Seconds:00}");
    }
}

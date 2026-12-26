using System;
using System.IO;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>
/// The sound ConVars, read from <c>engine.dll</c>'s own registrations, and what <c>cvarlist.log</c> makes of them.
/// </summary>
/// <remarks>
/// **These are absent from the SDK entirely**, so unlike the movement set there is no published
/// declaration to check against. The values below were read from the engine's ConVar registrations
/// on 2026-08-27 by the method in `docs/memory/a-default-is-not-a-constant.md`: find the single
/// `push` of the name string, read the two pushes before it, follow the default pointer.
///
/// <code>
/// push 0x00004000     ; flags = FCVAR_CHEAT
/// push &lt;default&gt;  ; the default, as a string pointer
/// push &lt;name&gt;     ; "snd_gain_min"
/// </code>
///
/// **The game's own dump cuts the fraction off.** `tf/cvarlist.log` prints `snd_gain_min : 0` for `"0.01"` and
/// `snd_obscured_gain_dB : -2` for `"-2.70"`, as it prints 0 for `snd_mixahead`'s 0.1. Read until B1039 as the dump
/// reporting some value in force; it is the same value, as a whole number. So a whole number in it settles nothing.
///
/// **This corrects a memory written the same morning**, which said the dump "beats scanning PE
/// strings by a wide margin". It beats the *adjacency* trick, which this session also disproved —
/// `snd_refdist` and `snd_refdb` do have their defaults pooled immediately before their names, and
/// `snd_gain_min`'s sits in a different section altogether, with the four names packed
/// consecutively and no literal between them. What the dump does not beat is the registration.
///
/// So the rule is: **registration first, dump as a cross-check, adjacency never.**
/// </remarks>
public sealed class SoundConVarConformanceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>Read from the registrations in <c>engine.dll</c>, 2026-08-27.</summary>
    /// <remarks>`snd_obscured_gain_dB`'s (B1039) from the build of 2026-12-23: name at `0x180001d31`, default at `0x180001d2a`.</remarks>
    private static readonly (string Name, string Default, string Dumped)[] Declared =
    [
        ("snd_refdist", "36", "36"),
        ("snd_refdb", "60", "60"),
        ("snd_gain", "1", "1"),
        ("snd_gain_max", "1", "1"),
        ("snd_foliage_db_loss", "4", "4"),
        ("snd_gain_min", "0.01", "0"),
        ("snd_obscured_gain_dB", "-2.70", "-2"),
    ];

    [Test]
    public void Declarations_ForEverySoundConVar_MatchTheEnginesRegistration()
    {
        foreach ((string name, string expected, _) in Declared)
        {
            EngineConVars.ByName(name).Default.ShouldBe(expected);
        }
    }

    [Test]
    public void Declarations_ForEverySoundConVar_AreCheatProtectedAndNotReplicated()
    {
        foreach ((string name, _, _) in Declared)
        {
            EngineConVar declared = EngineConVars.ByName(name);

            declared.Cheat.ShouldBeTrue($"{name} registers FCVAR_CHEAT (0x4000)");
            declared.Replicated.ShouldBeFalse($"{name} is the watcher's, not the server's");
        }
    }

    /// <summary>That the shipped dump is each default with its fraction cut off.</summary>
    /// <remarks>If a TF2 update makes the dump print `0.01`, this test fails and the note above goes.</remarks>
    [Test]
    public void ShippedCvarList_ForTheSoundConVars_IsTheWholePartOfEachDefault()
    {
        string listing = File.ReadAllText(GameInstall.RequireFile("cvarlist.log"));

        foreach ((string name, _, string dumped) in Declared)
        {
            Match row = Regex.Match(
                listing,
                $"^{Regex.Escape(name)} +: +([^ ]+) +:",
                RegexOptions.Multiline,
                TimeSpan.FromSeconds(10));

            row.Success.ShouldBeTrue($"{name} appears in the game's own dump");

            row.Groups[1].Value.ShouldBe(dumped, name);
        }
    }

    /// <summary>That the SDK really does lack these, so the binary was not a shortcut.</summary>
    /// <remarks>
    /// **A control for the claim in this class's remarks.** "Not in the SDK" is an absence, and an
    /// absence found by a search is a fact about the search until something proves the search
    /// works — so this looks for a ConVar that IS there in the same sweep.
    /// </remarks>
    [Test]
    public void Sdk_ForTheSoundConVars_DeclaresNoneOfThem()
    {
        if (!SourceSdk.Available)
        {
            Skip.Because(SourceSdk.Missing);
        }

        SourceSdk.Names(
                "src/game/client",
                "*.cpp",
                new Regex(@"ConVar[^;\n]*""(cl_showpos)""", RegexOptions.None, Limit),
                recursive: true)
            .ShouldNotBeEmpty("the control: a client ConVar the SDK does declare");

        SourceSdk.Names(
                "src/game",
                "*.cpp",
                new Regex(
                    @"ConVar[^;\n]*""(snd_refdist|snd_refdb|snd_gain|snd_gain_min)""",
                    RegexOptions.None,
                    Limit),
                recursive: true)
            .ShouldBeEmpty("the sound ConVars are engine-side and absent from the SDK");
    }
}

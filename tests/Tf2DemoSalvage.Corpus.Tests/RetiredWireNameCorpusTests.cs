using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// The pre-2013 wire name for the model scale, proved against the clients that sent it.
/// </summary>
/// <remarks>
/// **This is the exclusion list in `SendTableConformanceTests` earning its keep.** That test checks
/// every property this decoder looks for against the table the SDK declares it in, and
/// <c>m_flModelWidthScale</c> is in no send table there — the 2013 server calls it
/// <c>m_flModelScale</c>. The engine keeps only a receive-side record,
/// <c>RecvPropFloat(RECVINFO_NAME(m_flModelScale, m_flModelWidthScale))</c>
/// (<c>c_baseanimating.cpp:181</c>, "for demo compatibility only"), and a receive table has no
/// block structure to say which TABLE the name belongs to.
///
/// **So the pair comes from the demos, and this is the file that says so** (B271). An exclusion
/// justified by prose is an exclusion nobody re-checks; one pinned to real bytes goes red the day
/// it stops being true.
///
/// **This belongs in the corpus and not in `Core.Tests`, which is the D38 test.** The question is
/// "what did the 2007 client's own schema declare", and a synthetic fixture cannot answer it — it
/// would only restate what the fixture's author believed. Only these files know.
/// </remarks>
public sealed partial class RetiredWireNameCorpusTests
{
    /// <summary>The property, and the table the era clients declare it in.</summary>
    private const string Property = "m_flModelWidthScale";

    /// <summary>What TF2 renamed it to, no earlier than the 2013 build.</summary>
    private const string Modern = "m_flModelScale";

    /// <summary>The table both names live in.</summary>
    private const string Table = "DT_BaseAnimating";

    [Test]
    public void Schema_OnEveryPre2013EraSpecimen_DeclaresTheRetiredScaleName()
    {
        foreach (string name in new[]
        {
            "tf2-2007-build3258-spec-pov-cp_granary",
            "tf2-2008-build3420-spec-pov-cp_granary",
            "tf2-2009-build3862-spec-pov-cp_granary",
            "tf2-2010-build4231-spec-pov-cp_granary",
            "tf2-2011-build4604-spec-pov-cp_granary",
        })
        {
            DemoSchema schema = SchemaOf(name);

            Declares(schema, Property).ShouldBeTrue(
                $"{name} is a pre-2013 recording and its client sent the model scale as " +
                $"{Property}; this is the pair SendTableConformanceTests excludes from the SDK " +
                $"check, and it is only legitimate while these files say so");

            // **The control, and it is what makes the assertion above mean something.** If both
            // names were present the exclusion would be unnecessary and the "era split" claim
            // false — the reader would simply find the modern one.
            Declares(schema, Modern).ShouldBeFalse(
                $"{name} must NOT also declare {Modern}, or there was never a rename to handle");
        }
    }

    /// <remarks>
    /// **The other half of the split**, without which the first test is compatible with "every demo
    /// declares the old name" — including modern ones, which would mean the fallback in
    /// <c>EntityState.ModelScale</c> is doing all the work and the primary lookup none.
    /// </remarks>
    [Test]
    public void Schema_OnThePost2013Specimens_DeclaresOnlyTheModernScaleName()
    {
        foreach (string name in new[]
        {
            "tf2-2013-build1729296-spec-stv-cp_granary",
            "tf2-live-build11138802-spec-stv-cp_granary",
            "z1800",
        })
        {
            DemoSchema schema = SchemaOf(name);

            Declares(schema, Modern).ShouldBeTrue($"{name} is 2013 or later");
            Declares(schema, Property).ShouldBeFalse(
                $"{name} is 2013 or later and its client had stopped sending {Property}");
        }
    }

    /// <summary>Names today's TF2 no longer sends, each beside the one that took its place where the code asks for it.</summary>
    private static readonly string[] OldClientsOnly =
    [
        "DT_TFPlayer.m_flLastDamageTime", // c_tf_player.cpp:3804, "Renamed"
        "DT_ObjectSentrygun.m_bShielded",
        "DT_TFWeaponBottle.m_bBroken",
        "DT_BaseCombatCharacter.m_iTeamNum",
        "DT_TFPlayerScoringDataExclusive.m_iHealth",
        "DT_TFPlayerShared.m_bAirDash", // today `m_iAirDash`
        "DT_TFRagdoll.m_iPlayerIndex", // today `m_hPlayer`
    ];

    /// <summary>
    /// Every `"DT_x.m_y"` written in the source is declared so by today's TF2, but for the old clients' own. `SendTableConformanceTests` asks it of the
    /// decoder's list alone, and `m_bMultipleTrains`, asked of the wrong table elsewhere, was false in every payload race (B1354).
    /// </summary>
    [Test]
    public void Source_EveryWireName_IsInTodaysSchema()
    {
        DirectoryInfo root = new(TestContext.CurrentContext.TestDirectory);

        while (!File.Exists(Path.Combine(root.FullName, "Tf2DemoSalvage.slnx")))
        {
            root = root.Parent ?? throw new InvalidOperationException("no repository root above the test directory");
        }

        // An array's or a vector's own elements are named after it: `m_vecVelocity` for `m_vecVelocity[0]`.
        HashSet<string> declared =
        [
            .. SchemaOf("tf2-live-build11138802-spec-pov-cp_granary").Tables
                .SelectMany(table => table.Properties.Select(property => $"{table.Name}.{property.Name.Split('[')[0]}")),
        ];

        // And a struct's own name, onto which its members' are put: `m_fog` for `m_fog.enable`.
        declared.UnionWith([.. declared.Select(static name => string.Join('.', name.Split('.')[..^1]))]);

        string separator = Path.DirectorySeparatorChar.ToString();
        string[] named =
        [
            .. Directory.EnumerateFiles(Path.Combine(root.FullName, "managed"), "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal) && !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal))
                .SelectMany(path => NamesIn(File.ReadAllText(path), declared))
                .Distinct(StringComparer.Ordinal),
        ];

        named.Length.ShouldBeGreaterThan(450, "the control: the names are found");
        named.Where(name => !declared.Contains(name)).ShouldBe(OldClientsOnly, ignoreOrder: true);
    }

    /// <summary>
    /// The names written whole, and those put onto a constant of the same file, `$"{Table}.m_x"` or `Table + ".m_x"`; with two constants of one name, the
    /// one that has the property. *Not seen*: a table that is a parameter or another file's.
    /// </summary>
    private static IEnumerable<string> NamesIn(string source, HashSet<string> declared)
    {
        foreach (Match whole in WireName().Matches(source))
        {
            yield return whole.Groups[1].Value;
        }

        ILookup<string, string> tables = TableConstant().Matches(source).ToLookup(static one => one.Groups[1].Value, static one => one.Groups[2].Value);

        foreach (Match built in BuiltName().Matches(source))
        {
            string[] names = [.. tables[built.Groups["table"].Value].Select(table => $"{table}.{built.Groups["name"].Value}")];

            if (names.Length > 0)
            {
                yield return names.FirstOrDefault(declared.Contains) ?? names[0];
            }
        }
    }

    [GeneratedRegex(@"""(DT_\w+\.m_[\w.]+)")]
    private static partial Regex WireName();

    [GeneratedRegex(@"\b(\w+) = ""(DT_\w+)""")]
    private static partial Regex TableConstant();

    [GeneratedRegex(@"(?:\$""\{(?<table>\w+)\}|\b(?<table>\w+) \+ "")\.(?<name>m_[\w.]+)")]
    private static partial Regex BuiltName();

    /// <summary>Whether a demo's own schema puts a property in <see cref="Table"/>.</summary>
    private static bool Declares(DemoSchema schema, string property) =>
        schema.Tables
            .Where(table => string.Equals(table.Name, Table, StringComparison.Ordinal))
            .SelectMany(table => table.Properties)
            .Any(declared => string.Equals(declared.Name, property, StringComparison.Ordinal));

    /// <summary>The entity schema a demo carries, which is this project's whole premise.</summary>
    private static DemoSchema SchemaOf(string name)
    {
        byte[] bytes = File.ReadAllBytes(Corpus.Demo(name));

        ushort protocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol;

        foreach (DemoCommand command in
            DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.DataTables)
            {
                return SendTableParser.Parse(command.Payload.Span, protocol);
            }
        }

        throw new InvalidDataException($"{name} carries no dem_datatables.");
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>The two lookups: a name off the wire, exact; a name a person typed, in any case (B791 review 8).</summary>
public sealed class EngineConVarsLookupTests
{
    /// <remarks>
    /// **The console finds a typed name in any case** (*interpolated*: `CCvar::FindCommandBase` is in the closed `vstdlib`),
    /// and answers with the ConVar's own spelling; a name off the wire is the engine's spelling and is looked up exactly.
    /// </remarks>
    [TestCase("mat_wireframe")]
    [TestCase("MAT_WIREFRAME")]
    [TestCase("Mat_Wireframe")]
    public void TryByConsoleName_AnyCase_FindsTheConVarUnderItsOwnName(string typed)
    {
        EngineConVars.TryByConsoleName(typed, out EngineConVar? declared).ShouldBeTrue();
        declared.Name.ShouldBe("mat_wireframe");
    }

    /// <remarks>
    /// **A declared default's number is `atof`'s** (B823 review 3, Fable): the engine registers `"0.1f"` for
    /// `tf_rd_points_approach_interval` (tf_logic_robot_destruction.cpp:56) and reads 0.1 (`convar.cpp:792`), where
    /// `float.Parse` threw. A default with no number at its start still throws: asking for one is a caller's mistake.
    /// </remarks>
    [Test]
    public void Number_ADefaultWithATrailingSuffix_IsWhatAtofReads()
    {
        EngineConVars.ByName("tf_rd_points_approach_interval").Number.ShouldBe(0.1f);
        Should.Throw<System.InvalidOperationException>(() => new EngineConVar("x", "tf", Replicated: false, Cheat: false).Number);
    }

    /// <remarks>
    /// Asking `ConVars` for an undeclared name throws, and in the prediction that ends the viewer in the middle of a demo: a
    /// pyro's airblast (`tf_flamethrower_burstammo`), then a medic's Vaccinator (`weapon_medigun_resist_num_chunks`), both found
    /// by review and neither by a test (B945). The HUD reads one as empty instead. So every name written where one is asked for is
    /// looked up here, from the source.
    /// ponytail: a name held in a constant, or asked of something not called `ConVars`, is not seen; a wider search by hand found
    /// 62 names, all declared (review 4).
    /// </remarks>
    [Test]
    public void ByName_EveryNameTheCodeAsksConVarsFor_IsDeclared()
    {
        string managed = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "managed"));
        List<string> asked =
        [
            .. Directory.EnumerateFiles(managed, "*.cs", SearchOption.AllDirectories)
                .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", System.StringComparison.Ordinal))
                .SelectMany(static path => Regex.Matches(File.ReadAllText(path), """ConVars(?:Of\([^)]*\))?\)?[?!]?\.(?:Number|GetInt|GetBool|GetFloat)\(\s*"([^"]+)"\s*\)"""))
                .Select(static match => match.Groups[1].Value)
                .Distinct(),
        ];

        asked.ShouldContain("tf_flamethrower_burstammo", "the control: the search sees the prediction's names");
        asked.Where(static name => !EngineConVars.TryByName(name, out _)).ShouldBeEmpty();
    }

    [Test]
    public void TryByName_AnotherCase_FindsNothing()
    {
        EngineConVars.TryByName("mat_wireframe", out _).ShouldBeTrue("the control: the engine's own spelling");
        EngineConVars.TryByName("MAT_WIREFRAME", out _).ShouldBeFalse();
    }
}

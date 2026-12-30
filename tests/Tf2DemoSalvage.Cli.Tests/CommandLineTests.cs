using Tf2DemoSalvage.Cli;

namespace Tf2DemoSalvage.Cli.Tests;

/// <summary>
/// The argument grammar.
/// </summary>
/// <remarks>
/// The tool's only user-facing surface, and until now the only untested one. Argument parsing
/// is where a command-line program is quietly wrong most easily: an option that consumes the
/// wrong number of arguments shifts everything after it, and a flag that silently loses to
/// another produces the wrong output with no complaint. Neither is reachable from a test that
/// only inspects the output of a successful run.
/// </remarks>
public sealed class CommandLineTests
{
    [Test]
    public void Parse_ADemoAlone_TakesItAsTheDemoPathWithTheDumpFormat()
    {
        CommandLine line = CommandLine.Parse(["a.dem"]);

        line.DemoPath.ShouldBe("a.dem");
        line.Error.ShouldBeNull();
        line.Format.ShouldBe(OutputFormat.Dump);
    }
    [TestCase("-s", OutputFormat.Summary)]
    [TestCase("--summary", OutputFormat.Summary)]
    [TestCase("-t", OutputFormat.Trace)]
    [TestCase("--trace", OutputFormat.Trace)]
    [TestCase("-j", OutputFormat.JsonLines)]
    [TestCase("--jsonl", OutputFormat.JsonLines)]
    public void Parse_AFormatFlag_SelectsItsFormat(string flag, OutputFormat expected)
    {
        CommandLine.Parse(["a.dem", flag]).Format.ShouldBe(expected);
    }

    [Test]
    public void Parse_DashOThenAPath_ConsumesTheFollowingArgument()
    {
        // The measurement is the flag *after* the path, not the path itself. An option that
        // failed to consume its value would leave "out.txt" to be read as an option, and the
        // trace flag behind it is what shows whether the cursor landed where it should.
        CommandLine line = CommandLine.Parse(["a.dem", "-o", "out.txt", "--trace"]);

        line.OutputPath.ShouldBe("out.txt");
        line.Format.ShouldBe(OutputFormat.Trace);
        line.Error.ShouldBeNull();
    }

    [Test]
    public void Parse_AnOutputPathThatLooksLikeAFlag_IsStillTakenAsThePath()
    {
        // A value is a value. Treating "-s" here as a format flag would silently write the
        // summary to standard output instead of writing a dump to a file called "-s".
        CommandLine.Parse(["a.dem", "-o", "-s"]).OutputPath.ShouldBe("-s");
    }

    [Test]
    public void Parse_AnEntityLimit_ImpliesEntities()
    {
        // Asking for a limit without asking for entities describes a run that would do nothing
        // with either. Reading it as a request for both is the interpretation that cannot be a
        // mistake.
        CommandLine line = CommandLine.Parse(["a.dem", "--trace", "--entity-limit", "5"]);

        line.EntitySnapshotLimit.ShouldBe(5);
        line.IncludeEntities.ShouldBeTrue();
    }

    [Test]
    public void Parse_EntitiesWithoutALimit_IncludesEntitiesWithNoLimit()
    {
        CommandLine line = CommandLine.Parse(["a.dem", "-t", "-e"]);

        line.IncludeEntities.ShouldBeTrue();
        line.EntitySnapshotLimit.ShouldBe(0);
    }
    [TestCase(new[] { "a.dem", "-o" }, "-o requires a path")]
    [TestCase(new[] { "a.dem", "--entity-limit" }, "--entity-limit requires a count")]
    [TestCase(new[] { "a.dem", "-x" }, "unrecognised option '-x'")]
    public void Parse_MalformedArguments_AreReportedRatherThanIgnored(string[] args, string expected)
    {
        CommandLine.Parse(args).Error.ShouldBe(expected);
    }
    [TestCase("nonsense")]
    [TestCase("-3")]
    public void Parse_AnEntityLimitThatIsNotACount_IsAnError(string value)
    {
        // Negative and non-numeric both, because a limit is used as a comparison bound - a
        // negative one would silently expand nothing while looking like it asked for something.
        CommandLine.Parse(["a.dem", "--entity-limit", value]).Error.ShouldNotBeNull();
    }

    [Test]
    public void Parse_NoArguments_IsAnError()
    {
        CommandLine.Parse([]).Error.ShouldNotBeNull();
    }
    [TestCase("-h")]
    [TestCase("--help")]
    [TestCase("/?")]
    public void Parse_AHelpFlag_IsRecognisedAndIsNotAnError(string flag)
    {
        CommandLine line = CommandLine.Parse([flag]);

        line.HelpRequested.ShouldBeTrue();
        line.Error.ShouldBeNull();
    }

    [Test]
    public void Parse_RepeatedFormatFlags_KeepsTheLast()
    {
        // Documenting the rule rather than leaving it to whichever branch happens to run last.
        CommandLine.Parse(["a.dem", "-t", "-s"]).Format.ShouldBe(OutputFormat.Summary);
        CommandLine.Parse(["a.dem", "-s", "-t"]).Format.ShouldBe(OutputFormat.Trace);
    }

    [Test]
    public void Parse_NoFlags_LeavesEntitiesOffAndUnlimited()
    {
        // The defaults, asserted rather than assumed. Mutation testing found this: flipping
        // the initial value of `entities` to true survived the entire suite, because every
        // test that cared about entities had asked for them.
        CommandLine line = CommandLine.Parse(["a.dem"]);

        line.IncludeEntities.ShouldBeFalse();
        line.EntitySnapshotLimit.ShouldBe(0);
        line.OutputPath.ShouldBeNull();
        line.HelpRequested.ShouldBeFalse();
    }

    [Test]
    public void Parse_AnEntityLimitOfZero_IsValidAndMeansAll()
    {
        // Zero is the documented "no limit" value, so rejecting it is a bug rather than
        // strictness. Mutation testing found this too: changing the guard from `limit < 0` to
        // `limit <= 0` survived, because no test had ever passed zero.
        CommandLine line = CommandLine.Parse(["a.dem", "--entity-limit", "0"]);

        line.Error.ShouldBeNull();
        line.EntitySnapshotLimit.ShouldBe(0);
        line.IncludeEntities.ShouldBeTrue();
    }
    [TestCase("--output")]
    [TestCase("-o")]
    public void Parse_EitherOutputSpelling_TakesThePath(string flag)
    {
        CommandLine.Parse(["a.dem", flag, "out.txt"]).OutputPath.ShouldBe("out.txt");
    }
    [TestCase("--entities")]
    [TestCase("-e")]
    public void Parse_EitherEntitySpelling_IncludesEntities(string flag)
    {
        CommandLine.Parse(["a.dem", flag]).IncludeEntities.ShouldBeTrue();
    }

    [Test]
    public void Error_NoDemoOrABadLimit_NamesWhatWasWrong()
    {
        // The messages are the only thing a user sees when a command line is rejected, so they
        // are behaviour. Every one of these survived mutation to an empty string.
        CommandLine.Parse([]).Error.ShouldBe("no demo given");
        CommandLine.Parse(["a.dem", "--entity-limit", "nope"]).Error
            .ShouldBe("--entity-limit needs a non-negative number, not 'nope'");
    }

    [Test]
    public void Parse_AnInvalidCommandLine_HasNoDemoPathToActOn()
    {
        // Error and DemoPath are checked together deliberately: a caller that tested only for
        // a null Error would otherwise be handed a path-shaped value to open.
        CommandLine line = CommandLine.Parse(["a.dem", "-x"]);

        line.Error.ShouldNotBeNull();
        line.DemoPath.ShouldBeEmpty();
    }

    [Test]
    public void Parse_HelpFlag_CarriesNoDemoPath()
    {
        CommandLine.Parse(["--help"]).DemoPath.ShouldBeEmpty();
    }
    [TestCase("-a")]
    [TestCase("--asm")]
    public void Parse_TheAsmFlag_SelectsTheAssemblyFormat(string flag)
    {
        CommandLine.Parse(["demo.dem", flag]).Format.ShouldBe(OutputFormat.Assembly);
    }

    [Test]
    public void Compile_WithoutAnOutputPath_IsRefused()
    {
        // A demo is binary and standard output is text. Allowing it would write a file that looks
        // plausible in a terminal and does not play - a failure with no error message, which is
        // the worst shape a CLI mistake can take.
        CommandLine line = CommandLine.Parse(["demo.dasm", "-c"]);

        line.Error.ShouldNotBeNull();
        line.Error.ShouldContain("-o");
    }

    /// <summary>`--mend` writes a demo, so it wants a path, and it is no compile (D309).</summary>
    [TestCase("-o", new[] { "a.dem", "-m" })]
    [TestCase("no other form", new[] { "a.dem", "-m", "-c", "-o", "b.dem" })]
    [TestCase("no other form", new[] { "a.dem", "-m", "-t", "-o", "b.dem" })]
    [TestCase("no other form", new[] { "a.dem", "-m", "-e", "-o", "b.dem" })]
    public void Parse_MendWithoutAPathOrWithAnotherForm_IsRefused(string refused, string[] arguments) =>
        CommandLine.Parse(arguments).Error.ShouldNotBeNull().ShouldContain(refused);

    [Test]
    public void Parse_MendWithAPath_IsAccepted()
    {
        CommandLine line = CommandLine.Parse(["a.dem", "--mend", "-o", "b.dem"]);

        line.Error.ShouldBeNull();
        (line.Mend, line.OutputPath).ShouldBe((true, "b.dem"));
    }

    [Test]
    public void Compile_WithAnOutputPath_IsAccepted()
    {
        CommandLine line = CommandLine.Parse(["demo.dasm", "--compile", "-o", "out.dem"]);

        line.Error.ShouldBeNull();
        line.Compile.ShouldBeTrue();
        line.OutputPath.ShouldBe("out.dem");
    }
}

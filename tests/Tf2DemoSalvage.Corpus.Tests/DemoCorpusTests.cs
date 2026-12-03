using System.IO;

using Tf2DemoSalvage.Probe;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>The corpus lookup the probes and this suite share (<see cref="DemoCorpus"/>).</summary>
public sealed class DemoCorpusTests
{
    /// <summary>
    /// **A name that matches nothing says so, and what was searched** (B876 session 5l, item 2): a probe asked for a demo a
    /// worktree lacks printed nothing at all. The message names the fragment and the committed corpus directory; the
    /// control, a name every committed specimen carries, finds one and writes no such line.
    /// </summary>
    [Test]
    public void Find_ANameNoDemoCarries_SaysWhatItSearched()
    {
        using StringWriter log = new();

        DemoCorpus.Find("no-demo-is-named-this", log).ShouldBeNull();

        string said = log.ToString();
        said.ShouldContain("DEMO NOT FOUND: \"no-demo-is-named-this\"");
        said.ShouldContain(Path.Combine("tools", "corpus", "demos"));
        said.ShouldContain(Path.Combine("tools", "corpus", "local"));
    }

    /// <summary>The control: a committed specimen's name is found, and nothing is reported missing.</summary>
    [Test]
    public void Find_ACommittedSpecimensName_FindsItAndReportsNothingMissing()
    {
        using StringWriter log = new();

        DemoCorpus.Find("cp_granary", log).ShouldNotBeNull();

        log.ToString().ShouldNotContain("DEMO NOT FOUND");
    }
}

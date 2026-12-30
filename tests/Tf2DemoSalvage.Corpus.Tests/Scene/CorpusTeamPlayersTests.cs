using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **`player_array` under the name a real server gives it** (B1311): `SendPropArray2` writes its argument's quotation marks into the name
/// (`dt_send.h:795`), which only a recording can hold us to; a fixture says what its author believes.
/// </summary>
public sealed class CorpusTeamPlayersTests
{
    private const string Demo = "tf2-live-build11138802-spec-pov-cp_granary";

    [Test]
    public void TeamsAt_TheLiveGranaryRecording_HoldTheRecorder()
    {
        if (Corpus.Demo(Demo) is not { } path)
        {
            Assert.Ignore($"{Demo}.dem is not available");
            return;
        }

        CorpusPlay.Of(path).AtTheEnd().Frame.ShouldNotBeNull().Teams.ShouldNotBeNull().SelectMany(static team => team.Players).ShouldNotBeEmpty();
    }
}

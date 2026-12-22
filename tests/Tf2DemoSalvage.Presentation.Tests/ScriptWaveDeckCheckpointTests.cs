using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A seek deals the wave playing there would** (D270): a script's available waves (`FUN_180005680`'s list) carry every
/// wave emitted since the level loaded, so a host's checkpoint copies its deck with it (<see cref="StateCopy"/>); the draws
/// do not need keeping, as each deal reseeds the stream from the sound's own position.
/// </summary>
public sealed class ScriptWaveDeckCheckpointTests
{
    private const string Script = "Test.Explode";

    private static ScriptWaveDeck Copy(ScriptWaveDeck deck) => StateCopy.Of(deck, new HashSet<object>());

    /// <summary>
    /// One deal of a three-wave script clears wave 0; a copy taken then deals wave 1 next, as the played deck does. The
    /// control: a fresh deck deals wave 0 again.
    /// </summary>
    [Test]
    public void Copy_ADeckAfterADeal_DealsTheWaveThePlayedDeckDealsNext()
    {
        ScriptWaveDeck played = new();
        played.Pick(Script, 3, 0, emitted: true).ShouldBe(0, "the instrument: the first deal");

        ScriptWaveDeck sought = Copy(played);

        new ScriptWaveDeck().Pick(Script, 3, 0, emitted: true).ShouldBe(0, "the control: nothing kept, wave 0 again");
        sought.Pick(Script, 3, 0, emitted: true).ShouldBe(played.Pick(Script, 3, 0, emitted: true));
    }

    /// <summary>Deals after the copy, on the deck it came from or on a copy of it, leave it as taken.</summary>
    [Test]
    public void Copy_DealsAfterIt_LeaveItAsTaken()
    {
        ScriptWaveDeck played = new();
        played.Pick(Script, 3, 0, emitted: true);
        ScriptWaveDeck kept = Copy(played);
        played.Pick(Script, 3, 0, emitted: true);

        Copy(kept).Pick(Script, 3, 0, emitted: true);

        kept.Available(Script, 3).ShouldBe(2);
    }
}

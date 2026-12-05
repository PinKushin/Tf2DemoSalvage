namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A seek deals the wave playing there would** (D270): a script's available waves (`FUN_180005680`'s list) carry every
/// wave emitted since the level loaded, so a checkpoint keeps them; the draws do not need keeping, as each deal reseeds the
/// stream from the sound's own position.
/// </summary>
public sealed class ScriptWaveDeckCheckpointTests
{
    private const string Script = "Test.Explode";

    /// <summary>
    /// One deal of a three-wave script clears wave 0; a deck restored from the copy taken then deals wave 1 next, as the
    /// played deck does. The control: a fresh deck deals wave 0 again.
    /// </summary>
    [Test]
    public void Restore_ADeckSavedAfterADeal_DealsTheWaveThePlayedDeckDealsNext()
    {
        ScriptWaveDeck played = new();
        played.Pick(Script, 3, 0, emitted: true).ShouldBe(0, "the instrument: the first deal");
        SavedScriptWaves saved = played.Save();

        ScriptWaveDeck sought = new();
        sought.Restore(saved);

        new ScriptWaveDeck().Pick(Script, 3, 0, emitted: true).ShouldBe(0, "the control: nothing kept, wave 0 again");
        sought.Pick(Script, 3, 0, emitted: true).ShouldBe(played.Pick(Script, 3, 0, emitted: true));
    }

    /// <summary>The copy is a value: deals after it, on the deck it came from or one restored from it, leave it as taken.</summary>
    [Test]
    public void Save_DealsAfterTheCopy_LeaveItAsTaken()
    {
        ScriptWaveDeck played = new();
        played.Pick(Script, 3, 0, emitted: true);
        SavedScriptWaves saved = played.Save();
        played.Pick(Script, 3, 0, emitted: true);

        ScriptWaveDeck first = new();
        first.Restore(saved);
        first.Pick(Script, 3, 0, emitted: true);

        ScriptWaveDeck second = new();
        second.Restore(saved);
        second.Available(Script, 3).ShouldBe(2);
    }
}

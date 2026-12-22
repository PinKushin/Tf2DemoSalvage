using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A host's record of what its temp entities made, read by index across its chunks and copied with a checkpoint.</summary>
public sealed class EffectLogTests
{
    [Test]
    public void Indexer_AcrossTwoFullChunksAndATail_ReadsEachInAddOrder()
    {
        EffectLog<int> log = Filled(130);

        (log.Count, log[0], log[63], log[64], log[127], log[128], log[129]).ShouldBe((130, 0, 63, 64, 127, 128, 129));
        log.ShouldBe(Enumerable.Range(0, 130));
    }

    [TestCase(-1)]
    [TestCase(130)]
    public void Indexer_OutsideWhatWasAdded_Throws(int index) =>
        Should.Throw<System.ArgumentOutOfRangeException>(() => Filled(130)[index]);

    /// <remarks>
    /// A checkpoint is a <see cref="StateCopy"/> of the host: what the original adds after it must not reach the copy, a
    /// full chunk included, and the copy reads what the original held at the copy.
    /// </remarks>
    [Test]
    public void StateCopy_ThenAddingToTheOriginal_LeavesTheCopyAsItWas()
    {
        EffectLog<int> original = Filled(100);
        EffectLog<int> copy = StateCopy.Of(original, new HashSet<object>());

        for (int value = 100; value < 200; value++)
        {
            original.Add(value);
        }

        (copy.Count, original.Count).ShouldBe((100, 200));
        copy.ShouldBe(Enumerable.Range(0, 100));
    }

    private static EffectLog<int> Filled(int count)
    {
        EffectLog<int> log = new();

        for (int value = 0; value < count; value++)
        {
            log.Add(value);
        }

        return log;
    }
}

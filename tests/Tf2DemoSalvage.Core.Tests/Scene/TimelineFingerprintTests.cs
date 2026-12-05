using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The fingerprint's reflection walk refuses a value it can never finish (B873 review 8, item 7): review 7's walk recursed
/// into `VisionModels.AtCreation`, then a property answering a new record each read, until the test host died of a stack
/// overflow while the run printed "Passed!" with tests unrun.
/// </summary>
public sealed class TimelineFingerprintTests
{
    /// <summary>A property that answers a new object of its own type each read throws, naming the type, at the depth cap.</summary>
    [Test]
    public void OfAnswer_AValueWhosePropertyAnswersANewSelf_ThrowsNamingTheType()
    {
        InvalidOperationException thrown = Should.Throw<InvalidOperationException>(() => TimelineFingerprint.OfAnswer(new Endless(1)));

        thrown.Message.ShouldContain(typeof(Endless).FullName!);
    }

    /// <summary>The control: a finite nested value is hashed, with every value counted.</summary>
    [Test]
    public void OfAnswer_AFiniteNestedValue_HashesEveryValue()
    {
        (string hash, long values) = TimelineFingerprint.OfAnswer(new Nested(1, new Nested(2, null)));

        // Each level writes its two property names and their values; the innermost `Inner` is "null": 2 + 2 + 2 + 1.
        values.ShouldBe(7);
        hash.ShouldNotBeNullOrEmpty();
    }

    /// <summary>A record whose property makes a new one each read, as `AtCreation` did.</summary>
    /// <param name="Depth">A value, so the walk has something to hash at each level.</param>
    internal sealed record Endless(int Depth)
    {
        /// <summary>A new record, never the same one.</summary>
        public Endless Next => new(Depth + 1);
    }

    /// <summary>A finite nest.</summary>
    /// <param name="Value">A value.</param>
    /// <param name="Inner">The next level, or null.</param>
    internal sealed record Nested(int Value, Nested? Inner);
}

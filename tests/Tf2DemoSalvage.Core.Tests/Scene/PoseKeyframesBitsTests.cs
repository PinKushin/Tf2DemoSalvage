using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The keyframe store's sharing compares every float of a pose by its bits, nested ones included (B876 item 8):
/// `float`'s equality calls −0 and +0 equal, and a restated +0 after a −0 would be stored as the −0.
/// </summary>
public sealed class PoseKeyframesBitsTests
{
    private static SceneSprite Sprite(float scale) => new(scale, 255, 0f, 10f, 4f, 1f, ScaleIsWorldSpace: false);

    [Test]
    public void SameValues_ASpriteScaleOfMinusZeroAgainstPlusZero_IsDifferent() =>
        PoseKeyframes.SameValues(new ScenePose { Sprite = Sprite(-0f) }, new ScenePose { Sprite = Sprite(0f) }).ShouldBeFalse();

    [Test]
    public void SameValues_TheSameSpriteTwice_IsTheSame() =>
        PoseKeyframes.SameValues(new ScenePose { Sprite = Sprite(0f) }, new ScenePose { Sprite = Sprite(0f) }).ShouldBeTrue();

    [Test]
    public void SameValues_AGestureStartOfMinusZeroAgainstPlusZero_IsDifferent()
    {
        static ScenePose With(double started) =>
            new() { Gestures = [new SceneGesture(default, "ACT_X", 1, AutoKill: false, started)] };

        PoseKeyframes.SameValues(With(-0d), With(0d)).ShouldBeFalse();
        PoseKeyframes.SameValues(With(0d), With(0d)).ShouldBeTrue();
    }

    /// <summary>A record carrying a float behind a type no comparer reaches.</summary>
    private sealed record Unreachable(Dictionary<int, float> Floats);

    /// <remarks>**Completeness by construction**: a float the builder cannot reach throws rather than compares as equal.</remarks>
    [Test]
    public void Bits_ATypeHidingAFloatInADictionary_Throws() =>
        Should.Throw<TypeInitializationException>(() => PoseKeyframes.Bits<Unreachable>.Same(new([]), new([])))
            .InnerException.ShouldBeOfType<InvalidOperationException>();
}

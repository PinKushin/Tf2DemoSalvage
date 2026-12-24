using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What the host reads off an item entity (<see cref="ItemFields"/>).</summary>
public sealed class ItemFieldsTests
{
    /// <summary>An item's attributes keep their object while they say the same: the scene remembers its answers by it (B1002).</summary>
    [Test]
    public void Kept_AWireSayingTheSame_IsTheOneHeldAndAnotherIsTheNew()
    {
        static EconAttributeWire Wire(int style, int forDemos = 2, bool valid = true) => new([new(542, style)], [new(1, forDemos)], valid);
        EconAttributeWire held = Wire(1);
        EconAttributeWire styled = Wire(2);
        EconAttributeWire forDemos = Wire(1, forDemos: 3);
        EconAttributeWire invalid = Wire(1, valid: false);

        ItemFields.Kept(held, Wire(1)).ShouldBeSameAs(held);
        ItemFields.Kept(held, styled).ShouldBeSameAs(styled);
        ItemFields.Kept(held, forDemos).ShouldBeSameAs(forDemos);
        ItemFields.Kept(held, invalid).ShouldBeSameAs(invalid);
        ItemFields.Kept(null, styled).ShouldBeSameAs(styled);
        ItemFields.Kept(held, null).ShouldBeNull();
    }
}

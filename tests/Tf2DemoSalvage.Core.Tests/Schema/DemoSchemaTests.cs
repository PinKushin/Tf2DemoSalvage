using System;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Schema;

public sealed class DemoSchemaTests
{
    /// <remarks>
    /// **A name the schema carries twice answers the first in wire order** (B933 part 2): the lookup was a scan, and
    /// the name index that replaced it must keep the scan's answer. The control: a name it does not carry is null.
    /// </remarks>
    [Test]
    public void FindTable_ANameCarriedTwice_AnswersTheFirstInWireOrder()
    {
        SendTable first = new("DT_Twice", NeedsDecoder: false, []);
        SendTable second = new("DT_Twice", NeedsDecoder: true, []);
        DemoSchema schema = new([new SendTable("DT_Other", false, []), first, second], []);

        schema.FindTable("DT_Twice").ShouldBeSameAs(first);
        schema.FindTable("DT_Missing").ShouldBeNull("the control: an absent name");
        schema.FindTable("dt_twice").ShouldBeNull("compared with case, as the scan did");
    }

    /// <remarks>
    /// **A `with` that replaces the tables answers from the new ones**: the index belongs to the list it was built from,
    /// so a copy with other tables must not read the first schema's.
    /// </remarks>
    [Test]
    public void FindTable_ACopyWithOtherTables_AnswersFromItsOwn()
    {
        SendTable original = new("DT_A", NeedsDecoder: false, []);
        SendTable replacement = new("DT_A", NeedsDecoder: true, []);
        DemoSchema schema = new([original], []);

        schema.FindTable("DT_A").ShouldBeSameAs(original, "the condition: the first schema indexed");
        (schema with { Tables = [replacement] }).FindTable("DT_A").ShouldBeSameAs(replacement);
    }
}

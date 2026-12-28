using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>Names a real demo's updates add, which borrow their beginnings from names the update did not send (B1087).</summary>
public sealed class CorpusStringTableNameTests
{
    /// <summary>
    /// Each name z1800's updates add to `DynamicModels` is a whole path. Three were not: `player/items/all_class/yeti_park_cap_Scout.mdl`,
    /// `eti_park_cap_Engineer.mdl` and `all_class/dueling_medal.mdl`.
    /// </summary>
    [Test]
    public void MessagesOf_TheModelsZ1800AddsAsItPlays_AreWholePaths()
    {
        byte[] demo = File.ReadAllBytes(Corpus.Demo("z1800"));
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(demo).NetworkProtocol };
        List<string> added = [];

        foreach (DemoCommand command in DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)))
        {
            foreach (UpdateStringTableMessage update in (DemoStringTables.MessagesOf(command, state) ?? []).OfType<UpdateStringTableMessage>())
            {
                if (state.StringTableName(update.TableId) == "DynamicModels")
                {
                    added.AddRange(update.Entries.Select(static entry => entry.Text).OfType<string>());
                }
            }
        }

        added.ShouldContain("models/player/items/all_class/yeti_park_cap_Scout.mdl");
        added.ShouldContain("models/player/items/all_class/yeti_park_cap_Engineer.mdl");
        added.ShouldContain("models/player/items/all_class/dueling_medal.mdl");
        added.ShouldAllBe(static name => name.StartsWith("models/", StringComparison.Ordinal) && name.EndsWith(".mdl", StringComparison.Ordinal));
    }
}

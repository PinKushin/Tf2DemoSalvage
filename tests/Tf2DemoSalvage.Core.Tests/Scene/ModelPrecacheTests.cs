using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Turning an entity's <c>m_nModelIndex</c> into a model path.
/// </summary>
/// <remarks>
/// **This is how Valve's client does it, and the entity lump plays no part.** A health pack, a
/// dropped weapon and a door are all networked entities; the client reads
/// <c>m_nModelIndex</c> — <c>RecvPropInt(RECVINFO(m_nModelIndex), 0,
/// RecvProxy_IntToModelIndex16_BackCompatible)</c> in <c>c_baseentity.cpp</c> — and looks the
/// number up in the <c>modelprecache</c> string table. Reading the map's entity lump instead would
/// place them where the map put them, which is only where they are before anyone picks one up.
/// </remarks>
public sealed class ModelPrecacheTests
{
    [Test]
    public void Path_ForAnIndex_IsTheEntryAtThatIndex()
    {
        ModelPrecache precache = new();

        precache.Apply(
        [
            Entry(0, ""),
            Entry(1, "models/items/medkit_small.mdl"),
            Entry(2, "models/items/ammopack_large.mdl"),
        ]);

        precache.Path(1).ShouldBe("models/items/medkit_small.mdl");
        precache.Path(2).ShouldBe("models/items/ammopack_large.mdl");
    }

    [Test]
    public void Path_ForZero_IsNothing()
    {
        // Index zero is the engine's "no model", and the table's first entry is an empty string
        // that exists to occupy it. A viewer that drew entry zero would draw every entity that has
        // no model at all.
        ModelPrecache precache = new();

        precache.Apply([Entry(0, ""), Entry(1, "models/props/crate.mdl")]);

        precache.Path(0).ShouldBeNull();
    }

    /// <remarks>
    /// **`Names` answers what the tables hold NOW, without case** (B873 review 2, item 9): its set is built on the first ask,
    /// so an entry applied after that ask — a model precached mid-match — and one replaced away must both be seen. The
    /// control is the first ask, before either change.
    /// </remarks>
    [Test]
    public void Names_AfterAnEntryIsAddedOrReplaced_AnswersTheTableAsItNowIs()
    {
        ModelPrecache precache = new();
        precache.Apply([Entry(0, ""), Entry(1, "models/props/crate.mdl")]);

        precache.Names("MODELS/props/crate.mdl").ShouldBeTrue("the control, asked without case");
        precache.Names("models/props/barrel.mdl").ShouldBeFalse();

        precache.Apply([Entry(2, "models/props/barrel.mdl")]);
        precache.Names("models/props/barrel.mdl").ShouldBeTrue("added after the first ask");

        precache.Replace([Entry(0, ""), Entry(1, "models/props/drum.mdl")]);
        precache.Names("models/props/crate.mdl").ShouldBeFalse("replaced away");
        precache.Names("models/props/drum.mdl").ShouldBeTrue();
    }

    [Test]
    public void Path_ForAnIndexTheTableNeverCarried_IsNothing()
    {
        ModelPrecache precache = new();

        precache.Apply([Entry(0, ""), Entry(1, "models/props/crate.mdl")]);

        precache.Path(7).ShouldBeNull();
    }

    [Test]
    public void Apply_AnUpdateAtAnIndex_ReplacesThatEntryOnly()
    {
        // Updates arrive with their own indices and the rest of the table is untouched. Rebuilding
        // from an update alone would leave a table holding one model.
        ModelPrecache precache = new();

        precache.Apply(
            [Entry(0, ""), Entry(1, "models/props/crate.mdl"), Entry(2, "models/props/barrel.mdl")]);
        precache.Apply([Entry(2, "models/props/pallet.mdl")]);

        precache.Path(1).ShouldBe("models/props/crate.mdl", "untouched by the update");
        precache.Path(2).ShouldBe("models/props/pallet.mdl");
    }

    [Test]
    public void Path_ANegativeIndex_IsADynamicModelAndHasNoEntry()
    {
        // Negative indices are models the client precached itself, which a recording of someone
        // else's session cannot resolve. Returning null says so; treating the number as an index
        // would read some unrelated entry and place a wrong model with total confidence.
        ModelPrecache precache = new();

        precache.Apply([Entry(0, ""), Entry(1, "models/props/crate.mdl")]);

        precache.Path(-1).ShouldBeNull();
    }

    [Test]
    public void OnProtocol20AndBelow_AnIndexBelowMinusOne_IsUnpacked()
    {
        // **Valve's own back-compatibility, transcribed from RecvProxy_IntToModelIndex16_Back-
        // Compatible in recvproxy.cpp:** on protocol 20 and earlier the engine wrote these packed,
        // and the client expands them with modelIndex = -2 - ((-2 - modelIndex) << 1).
        //
        // -3 unpacks to -4: -2 - ((-2 - -3) << 1) = -2 - 2 = -4.
        ModelPrecache.Unpack(-3, protocol: 20).ShouldBe(-4);
    }

    [Test]
    public void OnProtocol20AndBelow_MinusOne_IsLeftAlone()
    {
        // The condition is "< -1", so -1 itself is not packed. A reader that unpacked it too would
        // turn "no model" into a plausible negative index.
        ModelPrecache.Unpack(-1, protocol: 20).ShouldBe(-1);
    }

    [Test]
    public void AboveProtocol20_ANegativeIndex_IsLeftAlone()
    {
        // The control for the pair above: the same input on a later protocol must come back
        // unchanged, or the unpacking is being applied everywhere and the protocol test is dead.
        ModelPrecache.Unpack(-3, protocol: 24).ShouldBe(-3);
    }

    [Test]
    public void Path_ForANetworkedDynamicIndex_ReadsTheDynamicTable()
    {
        // **A negative index is a dynamic model, and the engine states the arithmetic exactly**
        // (`public/engine/ivmodelinfo.h:90`):
        //
        //   If index < -1, then the model is DYNAMIC and has a DYNAMIC INDEX of (-2 - index)
        //   - if the dynamic index is ODD, then the model is CLIENT ONLY
        //   - if the dynamic index is EVEN, then the model is NETWORKED
        //     and has a dynamic model string table index of (dynamic index)>>1
        //
        // So -48 is dynamic index 46, even, entry 23 of the DynamicModels table. Measured on
        // cp_process: every cosmetic in the demo arrives this way, which is why players drew
        // bare-headed while modelprecache resolved everything else fine.
        ModelPrecache precache = new();

        precache.ApplyDynamic([Entry(23, "models/player/items/all_class/hwn_spellbook.mdl")]);

        precache.Path(-48).ShouldBe("models/player/items/all_class/hwn_spellbook.mdl");
    }

    [Test]
    public void Path_ForAClientOnlyDynamicIndex_NamesNothing()
    {
        // **The odd case is genuinely absent, not merely unread.** A client-only dynamic model
        // lives in the recording client's own m_LocalDynamicModels and is never networked, so a
        // demo of somebody else's session cannot name it. Halving it anyway would land on a real
        // entry of the networked table and draw a confidently wrong model — this is the control
        // that keeps the shift from being applied to both parities.
        ModelPrecache precache = new();

        precache.ApplyDynamic([Entry(23, "models/player/items/all_class/hwn_spellbook.mdl")]);

        // -49 is dynamic index 47, odd, client only. Its naive halving is also 23.
        precache.Path(-49).ShouldBeNull();
    }

    [Test]
    public void Path_ForMinusOne_IsStillNothing()
    {
        // -1 means "no model" and is not a dynamic index: IsDynamicModelIndex is `< -1`.
        ModelPrecache precache = new();

        precache.ApplyDynamic([Entry(0, "models/should/not/win.mdl")]);

        precache.Path(-1).ShouldBeNull();
    }

    [Test]
    public void Path_ForAPrecachedIndex_IgnoresTheDynamicTable()
    {
        // **The bystander.** Adding a second table must not change what the first one answers.
        ModelPrecache precache = new();

        precache.Apply([Entry(7, "models/props/door.mdl")]);
        precache.ApplyDynamic([Entry(7, "models/player/items/hat.mdl")]);

        precache.Path(7).ShouldBe("models/props/door.mdl");
    }

    private static StringTableEntry Entry(int index, string text) =>
        new(index, text, Array.Empty<byte>());
}

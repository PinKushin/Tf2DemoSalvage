using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// An old demo's sequence numbers, translated into today's models by name (B380, D160).
/// </summary>
/// <remarks>
/// **A networked <c>m_nSequence</c> indexes the model the recording client loaded**, merged with its
/// includes by label (<c>virtualmodel_t::AppendSequences</c>, `studio_virtualmodel.cpp:142`), and the
/// client resolves it against whatever model IT has. Valve later reordered some models: the 2008 sticky
/// launcher reads <c>idle, fire, draw, …</c> and today's <c>ref, idle, fire, draw, …</c>, so the demo's
/// <c>draw</c> (2) plays as today's <c>fire</c>. Today's model is put in the old order by LABEL where it is loaded,
/// so the demo's number is its own animation again.
///
/// **Where the label is gone, the ACTIVITY.** Six old labels have no sequence of that name today — the
/// melee <c>swing</c> became <c>swing_a</c> to <c>swing_c</c> — and the activity is the key the engine
/// asks a weapon animation by: <c>SendWeaponAnim( ACT_VM_HITCENTER )</c>. The engine picks among several
/// sequences of one activity by weighted random (<c>SelectWeightedSequence</c>); this takes the first,
/// which is a named divergence rather than a guess at the dice.
/// </remarks>
public sealed class SequenceErasConformanceTests
{
    private static readonly IReadOnlyList<EraSequence> StickyLauncher2008 =
    [
        new("idle", "ACT_VM_IDLE"),
        new("fire", "ACT_VM_PRIMARYATTACK"),
        new("draw", "ACT_VM_DRAW"),
        new("autofire", "ACT_VM_PULLBACK"),
        new("reload_start", "ACT_RELOAD_START"),
        new("reload_loop", "ACT_VM_RELOAD"),
        new("reload_end", "ACT_RELOAD_FINISH"),
    ];

    /// <summary>Today's sticky launcher, as the live install ships it.</summary>
    private static readonly IReadOnlyList<EraSequence> StickyLauncherToday =
    [
        new("ref", string.Empty),
        new("idle", "ACT_VM_IDLE"),
        new("fire", "ACT_VM_PRIMARYATTACK"),
        new("draw", "ACT_VM_DRAW"),
        new("autofire", "ACT_VM_PULLBACK"),
        new("reload_start", "ACT_RELOAD_START"),
        new("reload_loop", "ACT_VM_RELOAD"),
        new("reload_end", "ACT_RELOAD_FINISH"),
    ];

    /// <remarks>
    /// **The owner's defect, exactly.** The 2008 demo deploys the launcher on sequence 2, which was
    /// <c>draw</c>; today's <c>draw</c> is 3. Reading 2 against today's file plays <c>fire</c> and holds its
    /// last frame — the launcher thrust forward with no hand.
    /// </remarks>
    [Test]
    public void InOrderOf_The2008StickyLaunchersSequence2_IsTodaysDraw()
    {
        Translate(StickyLauncher2008, 2, StickyLauncherToday).ShouldBe(3);
    }

    /// <remarks>
    /// **The control: a label at the same index in both eras translates to itself** — the 2008
    /// <c>fire</c> is 1 and today's <c>fire</c> is 2, so even an unshifted-looking name moves.
    /// </remarks>
    [Test]
    public void InOrderOf_AnyOldSequence_IsFoundByItsLabel()
    {
        Translate(StickyLauncher2008, 1, StickyLauncherToday).ShouldBe(2);
    }

    /// <remarks>
    /// **The label decides where it can, not the activity.** The 2008 knife's three stabs all answer to
    /// <c>ACT_VM_HITCENTER</c>, so an activity lookup lands on <c>stab_a</c> for every one of them; only the
    /// label keeps <c>stab_b</c> as <c>stab_b</c>. The two tests above cannot tell label-first from
    /// activity-first — their activities are unique — and this one can.
    /// </remarks>
    [Test]
    public void InOrderOf_ASequenceWhoseActivityIsShared_IsFoundByLabelNotActivity()
    {
        IReadOnlyList<EraSequence> knife2008 =
        [
            new("draw", "ACT_VM_DRAW"),
            new("idle", "ACT_VM_IDLE"),
            new("stab_a", "ACT_VM_HITCENTER"),
            new("stab_b", "ACT_VM_HITCENTER"),
            new("stab_c", "ACT_VM_HITCENTER"),
        ];

        IReadOnlyList<EraSequence> knifeToday =
        [
            new("ref", string.Empty),
            new("draw", "ACT_VM_DRAW"),
            new("idle", "ACT_VM_IDLE"),
            new("stab_a", "ACT_VM_HITCENTER"),
            new("stab_b", "ACT_VM_HITCENTER"),
            new("stab_c", "ACT_VM_HITCENTER"),
        ];

        Translate(knife2008, 3, knifeToday).ShouldBe(4);
    }

    /// <remarks>
    /// **A label gone today falls back to its activity.** The 2008 shovel's <c>swing</c> (3) has no
    /// namesake now. The fixture puts an unrelated sequence at index 3 today, so a translation that
    /// kept the index — or matched anything but the activity — lands on the wrong one.
    /// </remarks>
    [Test]
    public void InOrderOf_ALabelGoneToday_TakesTheFirstSequenceWithItsActivity()
    {
        IReadOnlyList<EraSequence> shovel2008 =
        [
            new("ref", string.Empty),
            new("draw", "ACT_VM_DRAW"),
            new("idle", "ACT_VM_IDLE"),
            new("swing", "ACT_VM_HITCENTER"),
        ];

        IReadOnlyList<EraSequence> shovelToday =
        [
            new("ref", string.Empty),
            new("draw", "ACT_VM_DRAW"),
            new("idle", "ACT_VM_IDLE"),
            new("inspect_start", "ACT_PRIMARY_VM_INSPECT_START"),
            new("swing_a", "ACT_VM_HITCENTER"),
            new("swing_b", "ACT_VM_HITCENTER"),
        ];

        Translate(shovel2008, 3, shovelToday).ShouldBe(4);

        // Its `swing_b` is not there to be picked by chance, which 2008 had not; the inspection, an activity 2008 had not, stands last.
        StudioSequenceTable table = InOrder(shovel2008, shovelToday);
        table.Count.ShouldBe(5);
        table.At(4).ShouldBe((0, 3));
    }

    /// <remarks>
    /// **An old copy's own machete is already in the demo's order** (B1070): the list has today's hands' names for it, and the file `ref`, `idle`,
    /// `draw`, `swing_a` and `swing_b` (read in the 2008 install), so found by activity its second swing was its first. A number past the file's
    /// last is its first, as anywhere. The control has the same activities and one name of the list's, so it goes by name.
    /// </remarks>
    [Test]
    public void InOrderOf_AFileOfThatTimeUnderNamesOfItsOwn_KeepsItsNumbers()
    {
        IReadOnlyList<EraSequence> list =
        [
            new("m_idle", string.Empty), new("m_idle", "ACT_VM_IDLE"), new("m_draw", "ACT_VM_DRAW"),
            new("m_swing_a", "ACT_VM_HITCENTER"), new("m_swing_b", "ACT_VM_HITCENTER"),
        ];

        EraSequence[] file =
        [
            new("ref", string.Empty), new("idle", "ACT_VM_IDLE"), new("draw", "ACT_VM_DRAW"),
            new("swing_a", "ACT_VM_HITCENTER"), new("swing_b", "ACT_VM_HITCENTER"),
        ];

        int[] Numbers(IReadOnlyList<EraSequence> of, IReadOnlyList<EraSequence> model) => [.. of.Select((_, number) => Translate(of, number, model))];

        Numbers(list, file).ShouldBe([0, 1, 2, 3, 4]);
        Numbers([.. list, new("later", "ACT_VM_SECONDARYATTACK")], file).ShouldBe([0, 1, 2, 3, 4, 0], "the file has fewer");
        Numbers(list, [.. file, new("swing_c", "ACT_VM_HITCENTER")]).ShouldBe([0, 1, 2, 3, 4], "the file has more");

        // Not in the list's order: by activity, as before.
        Numbers(list, [file[0], file[2], file[1], file[3], file[4]]).ShouldBe([0, 2, 1, 3, 3]);

        file[3] = new("m_swing_b", "ACT_VM_HITCENTER");
        Translate(list, 4, file).ShouldBe(3);
    }

    /// <remarks>
    /// **Neither the name nor the activity exists today, so it plays the old list's number 0**, after what the engine does with a number past
    /// the model's last (<c>SetSequence( 0 )</c>, `c_baseanimating.cpp:1967-1970`). Keeping the old index would play some other
    /// animation that nothing in the demo asked for.
    /// </remarks>
    [Test]
    public void InOrderOf_WhenNothingTodayAnswers_IsTheOldListsFirst()
    {
        IReadOnlyList<EraSequence> today = [new("ref", string.Empty), new("fire", "ACT_VM_PRIMARYATTACK"), new("idle", "ACT_VM_IDLE")];

        Translate([new("idle", "ACT_VM_IDLE"), new("gone", "ACT_GONE")], 1, today).ShouldBe(2);
        Translate([new("gone", "ACT_GONE"), new("idle", "ACT_VM_IDLE")], 0, today).ShouldBe(0, "the old list's first is gone itself");
    }

    /// <remarks>
    /// **What only today's model has stands after the old list**, each once, so a lookup by name still finds it and no number of the demo's is taken.
    /// </remarks>
    [Test]
    public void InOrderOf_TodaysOwnSequences_StandAfterTheOldList()
    {
        StudioSequenceTable table = InOrder(StickyLauncher2008, StickyLauncherToday);

        table.Count.ShouldBe(StickyLauncherToday.Count);
        table.At(StickyLauncher2008.Count).ShouldBe((0, 0), "ref, which 2008 had not");
        table.At(StickyLauncherToday.Count).ShouldBeNull();
    }

    /// <remarks>A demo's own number is what every reader of the model gets for a name, so the client's prediction and the demo's updates agree.</remarks>
    [Test]
    public void OrderOf_ADemosProtocolAndClasses_GivesItsModelsLists()
    {
        CarriedItems before = new() { NetworkProtocol = 24 };
        before.ServerClasses.Add("CTFPlayer");
        CarriedItems after = new() { NetworkProtocol = 24 };
        after.ServerClasses.UnionWith(["CTFPlayer", "CTFSpellBook"]);

        Func<string, IReadOnlyList<EraSequence>?> order = SequenceEras.Shipped.OrderOf(before).ShouldNotBeNull();
        order("models/weapons/c_models/c_scout_arms.mdl").ShouldNotBeNull()[16].Label.ShouldBe("p_draw");
        order("models/props/crate.mdl").ShouldBeNull();
        SequenceEras.Shipped.OrderOf(after).ShouldBeNull();
        SequenceEras.Shipped.OrderOf([]).ShouldBeNull("no demo");
    }

    [Test]
    public void Parse_AProtocolLine_NamesItsEra()
    {
        SequenceEras eras = SequenceEras.Parse("protocol 14 2008\nera 2008\n");

        eras.EraFor(14, Classes()).ShouldBe("2008");
        eras.EraFor(24, Classes()).ShouldBeNull("a protocol with no line has no table");
    }

    /// <remarks>**One protocol, two lists**: 24 was TF2's from before the change to today, so the demo's own schema says which side it is of.</remarks>
    [Test]
    public void Parse_AProtocolLineUntilAClass_NamesItsEraForASchemaWithoutIt()
    {
        SequenceEras eras = SequenceEras.Parse("protocol 24 2013 until CTFSpellBook\n");

        eras.EraFor(24, Classes("CTFPlayer")).ShouldBe("2013");
        eras.EraFor(24, Classes("CTFPlayer", "CTFSpellBook")).ShouldBeNull();
        eras.EraFor(24, Classes()).ShouldBeNull("a demo whose schema could not be read tells nothing");
    }

    [TestCase("protocol 24 2013 until")]
    [TestCase("protocol 24 2013 since CTFSpellBook")]
    public void Parse_AProtocolLineHalfWritten_IsRefused(string line)
    {
        Should.Throw<InvalidDataException>(() => SequenceEras.Parse(line));
    }

    /// <remarks>
    /// **Each number is one a demo of that date carries** when the weapon is taken out (the `hands-era` probe, docs/measurements/2026-12-26-hands-by-date.md): the
    /// pistol, the shotgun, the shovel, the grenade launcher and the scattergun. The soldier's list grew by four between June and October 2011, and all moved by
    /// one at Halloween 2013, which is today's.
    /// </remarks>
    [TestCase(16, "c_models/c_scout_arms", 16, "p_draw")]
    [TestCase(16, "c_models/c_soldier_arms", 23, "draw")]
    [TestCase(18, "c_models/c_soldier_arms", 27, "draw")]
    [TestCase(21, "c_models/c_demo_arms", 23, "g_draw")]
    [TestCase(22, "c_models/c_soldier_arms", 14, "s_draw")]
    [TestCase(24, "c_models/c_scout_arms", 16, "p_draw")]
    [TestCase(24, "c_models/c_soldier_arms", 27, "draw")]
    [TestCase(15, "v_models/v_scattergun_scout", 0, "draw")]
    [TestCase(15, "v_models/v_stickybomb_launcher_demo", 2, "draw")]
    [TestCase(16, "v_models/v_stickybomb_launcher_demo", 2, "draw")]
    public void Shipped_AWeaponTakenOut_IsItsDrawInTheDemosEra(int protocol, string model, int number, string label)
    {
        SequenceEras shipped = SequenceEras.Shipped;
        string era = shipped.EraFor(protocol, Classes("CTFPlayer")).ShouldNotBeNull();

        shipped.For(era, $"models/weapons/{model}.mdl").ShouldNotBeNull()[number].Label.ShouldBe(label);
    }

    /// <remarks>The control on the other side: these stood as today by then, and are read as they come.</remarks>
    [TestCase(18, "v_models/v_scattergun_scout")]
    [TestCase(21, "v_models/v_stickybomb_launcher_demo")]
    public void Shipped_AWeaponAlreadyInTodaysOrder_HasNoList(int protocol, string model)
    {
        SequenceEras.Shipped.For(SequenceEras.Shipped.EraFor(protocol, Classes())!, $"models/weapons/{model}.mdl").ShouldBeNull();
    }

    private static HashSet<string> Classes(params string[] names) => [.. names];

    /// <remarks>
    /// **Looked up ignoring case and slash direction**, because a model path from the wire and one in the
    /// table were written by different tools on different machines.
    /// </remarks>
    [Test]
    public void Parse_AModelLine_IsFoundIgnoringCaseAndSlashes()
    {
        SequenceEras eras = SequenceEras.Parse(
            "era 2008\nmodels/weapons/v_models/v_x.mdl\tidle:ACT_VM_IDLE\tref:\n");

        IReadOnlyList<EraSequence>? found = eras.For("2008", "MODELS\\Weapons\\v_models\\V_X.mdl");

        found.ShouldNotBeNull();
        found.Count.ShouldBe(2);
        found[0].ShouldBe(new EraSequence("idle", "ACT_VM_IDLE"));
        found[1].ShouldBe(new EraSequence("ref", string.Empty));
    }

    [Test]
    public void Parse_AModelTheEraDoesNotList_HasNoTable()
    {
        SequenceEras.Parse("era 2008\n").For("2008", "models/props/anything.mdl").ShouldBeNull();
    }

    /// <remarks>
    /// **The file that ships, read as the program reads it** — the output-level check that the table
    /// is embedded, parsed and carries the owner's case: the 2008 sticky launcher's index 2 is
    /// <c>draw</c>, under protocol 14.
    /// </remarks>
    [Test]
    public void Shipped_For2008_CarriesTheStickyLaunchersDraw()
    {
        SequenceEras shipped = SequenceEras.Shipped;

        shipped.EraFor(14, Classes()).ShouldBe("2008");
        shipped.For("2008", "models/weapons/v_models/v_stickybomb_launcher_demo.mdl")![2].Label
            .ShouldBe("draw");
    }

    private static int Translate(
        IReadOnlyList<EraSequence> old, int sequence, IReadOnlyList<EraSequence> today) =>
        InOrder(old, today).At(sequence)?.Local ?? -1;

    private static StudioSequenceTable InOrder(IReadOnlyList<EraSequence> old, IReadOnlyList<EraSequence> today)
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
            [(0, [.. today.Select(static entry => new StudioSequence(0, 0, Label: entry.Label, Activity: entry.Activity))])];

        return StudioSequenceTable.Merge(groups).InOrderOf(groups, old);
    }
}

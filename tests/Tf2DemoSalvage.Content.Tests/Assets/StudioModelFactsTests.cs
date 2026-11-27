using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>What the build hands `OnNewModel` for a model path, read from the model's own header (B870).</summary>
public sealed class StudioModelFactsTests
{
    private const string Sentry = "models/buildables/sentry1.mdl";

    /// <summary>
    /// **The pose parameters' count and loop flags, and the static-prop bit, as the header states them** — a hand-built
    /// header with `aim_pitch` (no loop) and `aim_yaw` (loop 360), flagged `STUDIOHDR_FLAGS_STATIC_PROP`.
    /// </summary>
    [Test]
    public void FactsOf_AHeaderWithTwoParametersAndTheStaticPropBit_ReportsBoth()
    {
        StudioModelFacts facts = new(path => path == Sentry ? Header(StudioModelFlags.StaticProp, ("aim_pitch", 0f), ("aim_yaw", 360f)) : null);

        ModelFacts read = facts.FactsOf(Sentry).ShouldNotBeNull();

        read.PoseParameterLoops.ShouldBe([false, true]);
        read.StaticProp.ShouldBeTrue();
        read.SequenceLoops.ShouldNotBeNull()(0).ShouldBeFalse("a model with no sequences loops nothing");
    }

    /// <summary>
    /// **Each merged sequence's `STUDIO_LOOPING`, asked of the sequence the model PLAYS**: sequence 0 loops and 1 does not;
    /// −1 and one past the end play 0 (`c_baseanimating.cpp:1967-1970`), so they loop too.
    /// </summary>
    [Test]
    public void AsPlayed_TwoSequencesOneLooping_AnswersByThePlayedSequence()
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
            [(0, [new StudioSequence(0, StudioFlags.SequenceLooping), new StudioSequence(0, 0)])];

        Func<int, bool> loops = StudioModelFacts.AsPlayed(
            StudioModelFacts.LoopingFlags(StudioSequenceTable.Merge(groups), groups));

        (loops(0), loops(1), loops(-1), loops(5)).ShouldBe((true, false, true, true));
    }

    /// <summary>
    /// **A sequence from an included model is looked up in ITS group**: merged sequence 1 is group 1's local 0, which loops,
    /// while group 0's only sequence does not.
    /// </summary>
    [Test]
    public void LoopingFlags_ASequenceFromAnIncludedModel_ReadsItsOwnGroup()
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
        [
            (0, [new StudioSequence(0, 0, Label: "idle")]),
            (1, [new StudioSequence(0, StudioFlags.SequenceLooping, Label: "spin")]),
        ];

        StudioModelFacts.LoopingFlags(StudioSequenceTable.Merge(groups), groups).ShouldBe([false, true]);
    }

    /// <summary>The control: no flags and no parameters read as none, not as a default model.</summary>
    [Test]
    public void FactsOf_AHeaderWithNoParametersOrFlags_ReportsNone()
    {
        StudioModelFacts facts = new(_ => Header(0));

        ModelFacts read = facts.FactsOf(Sentry).ShouldNotBeNull();

        read.PoseParameterLoops.ShouldBeEmpty();
        read.StaticProp.ShouldBeFalse();
    }

    /// <summary>
    /// **A weapon's world model is the schema's answer, handed through as asked** (B873); with no schema, null — the
    /// no-install answer, which sets no model.
    /// </summary>
    [Test]
    public void WeaponWorldModel_WithAndWithoutTheSchema_IsItsAnswerOrNull()
    {
        WeaponModelQuestion question = new("CWeaponMedigun", 211, null, 5, 2, null, _ => null, 0);

        new StudioModelFacts(_ => null, new Echo())
            .ShouldSatisfyAllConditions(
                facts => facts.WeaponWorldModel(question).ShouldBe(new WeaponModelAnswer("211 CWeaponMedigun 5", false)),
                facts => facts.CreatedViewModel(question).ShouldBe("view 211"),
                facts => facts.TauntProp(30000, 6).ShouldBe("prop 30000 6"),
                facts => facts.AttributeHook("set_weapon_mode", 1f, []).ShouldBe(2f),
                facts => facts.HalloweenOrFullMoon(_ => null, 2).ShouldBeTrue("forwarded"),
                facts => facts.HalloweenOrFullMoon(_ => null, 0).ShouldBeFalse("forwarded, with its argument"),
                facts => facts.WatcherConVar("tf_spectate_pyrovision").ShouldBeNull("no watcher's cvars given"));

        StudioModelFacts none = new(_ => null);

        none.ShouldSatisfyAllConditions(
            facts => facts.WeaponWorldModel(question).ShouldBeNull(),
            facts => facts.CreatedViewModel(question).ShouldBeNull(),
            facts => facts.TauntProp(30000, 6).ShouldBeNull(),
            facts => facts.AttributeHook("set_weapon_mode", 1f, []).ShouldBe(1f, "the value unchanged"),
            facts => facts.HalloweenOrFullMoon(_ => null, 2).ShouldBeFalse("no install: no holiday"));
    }

    /// <summary>
    /// **The watcher's cvars ride on the facts, and the copy shares the header cache** (B873 review 4, item 7): a model read
    /// once is not read again by the facts made for the watcher. The control is the original, which answers no cvar.
    /// </summary>
    [Test]
    public void ForWatcher_ACvarAndTheCache_AreAnsweredAndShared()
    {
        int reads = 0;
        StudioModelFacts install = new(_ =>
        {
            reads++;
            return null;
        });

        _ = install.FactsOf("models/a.mdl");
        StudioModelFacts watcher = install.ForWatcher(name => name == "tf_spectate_pyrovision" ? "1" : null);
        _ = watcher.FactsOf("models/a.mdl");

        reads.ShouldBe(1, "the header cache is shared");
        watcher.WatcherConVar("tf_spectate_pyrovision").ShouldBe("1");
        install.WatcherConVar("tf_spectate_pyrovision").ShouldBeNull();
    }

    /// <summary>Answers each weapon question with what it was asked, so a forwarding reader is seen to forward.</summary>
    private sealed class Echo : IWeaponModelFacts
    {
        public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question) =>
            new($"{question.Item} {question.WeaponClass} {question.OwnerClass}", FromScript: false);

        public string? CreatedViewModel(WeaponModelQuestion question) => $"view {question.Item}";

        public string? TauntProp(int tauntItem, int playerClass) => $"prop {tauntItem} {playerClass}";

        public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources) => value + 1f;

        public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) => mapHolidayType == 2;
    }

    /// <summary>
    /// **No file, or one that is not a studio model, is the engine's no-header answer**: null, so the build resizes
    /// nothing (`c_baseanimating.cpp:1042-1072`).
    /// </summary>
    [Test]
    public void FactsOf_AMissingOrUnreadableModel_IsNull()
    {
        new StudioModelFacts(_ => null).FactsOf("*12").ShouldBeNull();
        new StudioModelFacts(_ => new byte[512]).FactsOf(Sentry).ShouldBeNull();
        new StudioModelFacts(_ => throw new System.IO.IOException("locked")).FactsOf(Sentry).ShouldBeNull();
    }

    /// <summary>
    /// **A failed read is remembered too** (B870 review 4): an unreadable or invalid model is read once, so every build
    /// of the session — the whole timeline and a window walk — gets the same answer.
    /// </summary>
    /// <param name="locked">Whether the read fails with `IOException` rather than returning bytes that are no model.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void FactsOf_AFailedReadTwice_ReadsTheFileOnce(bool locked)
    {
        int reads = 0;
        StudioModelFacts facts = new(_ =>
        {
            reads++;
            return locked ? throw new System.IO.IOException("locked") : new byte[512];
        });

        (facts.FactsOf(Sentry), facts.FactsOf(Sentry)).ShouldBe((null, null));
        reads.ShouldBe(1);
    }

    /// <summary>
    /// **An include that cannot be read is skipped, not the model**, as the draw path skips it: the root's own parameter and
    /// static-prop bit still answer.
    /// </summary>
    [Test]
    public void FactsOf_AnIncludeThatCannotBeRead_KeepsTheRootsFacts()
    {
        byte[] root = Header(StudioModelFlags.StaticProp, ("aim_pitch", 0f));

        // One `mstudiomodelgroup_t` at 480: label index, then a name index relative to the entry, naming "inc.mdl" at 500.
        BinaryPrimitives.WriteInt32LittleEndian(root.AsSpan(336), 1);
        BinaryPrimitives.WriteInt32LittleEndian(root.AsSpan(340), 480);
        BinaryPrimitives.WriteInt32LittleEndian(root.AsSpan(484), 20);
        "inc.mdl"u8.CopyTo(root.AsSpan(500));

        StudioModelFacts facts = new(path => path == Sentry ? root : throw new System.IO.IOException("locked"));

        ModelFacts read = facts.FactsOf(Sentry).ShouldNotBeNull();

        (read.PoseParameterLoops.Count, read.StaticProp).ShouldBe((1, true));
    }

    /// <summary>A model is read once however often the recording sets it.</summary>
    [Test]
    public void FactsOf_TheSamePathTwice_ReadsTheFileOnce()
    {
        int reads = 0;
        StudioModelFacts facts = new(_ =>
        {
            reads++;
            return Header(0, ("aim_pitch", 0f));
        });

        facts.FactsOf(Sentry).ShouldBeSameAs(facts.FactsOf(Sentry));
        reads.ShouldBe(1);
    }

    /// <summary>
    /// A 512-byte studio header: `IDST`, version 48, the flags word, and `numlocalposeparameters` /
    /// `localposeparamindex` at 300 and 304 pointing at `mstudioposeparamdesc_t` entries (name, flags, start, end, loop).
    /// </summary>
    private static byte[] Header(int flags, params (string Name, float Loop)[] parameters)
    {
        const int entries = 320;
        const int stride = 20;
        const int names = entries + (8 * stride);

        byte[] file = new byte[512];
        "IDST"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 48);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(StudioLayout.HeaderFlagsOffset), flags);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(300), parameters.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(304), parameters.Length > 0 ? entries : 0);

        int name = names;

        for (int index = 0; index < parameters.Length; index++)
        {
            int at = entries + (index * stride);

            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), name - at);
            BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(at + 8), -1f);
            BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(at + 12), 1f);
            BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(at + 16), parameters[index].Loop);

            System.Text.Encoding.ASCII.GetBytes(parameters[index].Name).CopyTo(file, name);
            name += parameters[index].Name.Length + 1;
        }

        return file;
    }
}

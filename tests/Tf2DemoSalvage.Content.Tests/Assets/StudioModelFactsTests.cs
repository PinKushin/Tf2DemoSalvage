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
                facts => facts.LoadoutSlot(10, 3).ShouldBe(13),
                facts => facts.EyeGlow(2002, 5, 3).ShouldBe("glow 2002 5 3"),
                facts => facts.HalloweenOrFullMoon(_ => null, 2).ShouldBeTrue("forwarded"),
                facts => facts.HalloweenOrFullMoon(_ => null, 0).ShouldBeFalse("forwarded, with its argument"));

        StudioModelFacts none = new(_ => null);

        none.ShouldSatisfyAllConditions(
            facts => facts.WeaponWorldModel(question).ShouldBeNull(),
            facts => facts.CreatedViewModel(question).ShouldBeNull(),
            facts => facts.TauntProp(30000, 6).ShouldBeNull(),
            facts => facts.AttributeHook("set_weapon_mode", 1f, []).ShouldBe(1f, "the value unchanged"),
            facts => facts.LoadoutSlot(10, 3).ShouldBe(0),
            facts => facts.EyeGlow(2002, 5, 3).ShouldBeNull(),
            facts => facts.HalloweenOrFullMoon(_ => null, 2).ShouldBeFalse("no install: no holiday"));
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

        public int LoadoutSlot(int item, int playerClass) => item + playerClass;

        public string? EyeGlow(int effect, int count, int team) => $"glow {effect} {count} {team}";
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
    /// of the session — the whole demo and a window walk — gets the same answer.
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
    /// **The merged facts the build asks of a model, from one hand-built file**: two pose parameters, two sequences — a run
    /// that travels 200 units a second and a stand that does not — each claiming an activity. Every value was put there by
    /// <see cref="ModelWithSequences"/>, and the ground speed must equal what the bytes-reading
    /// <see cref="StudioMergedModel"/> (the scene's `SkinnedModel` base) answers.
    /// </summary>
    [Test]
    public void FactsOf_AModelWithSequences_AnswersPoseSequenceActivityAndGroundSpeed()
    {
        byte[] file = ModelWithSequences();
        StudioModelFacts facts = new(_ => file);

        ModelFacts read = facts.FactsOf(Sentry).ShouldNotBeNull();

        read.PoseParameters.ShouldBe([new ModelPoseParameter("move_x", -1f, 1f, 0f), new ModelPoseParameter("aim_yaw", -1f, 1f, 360f)]);
        read.SequenceCount.ShouldBe(2);
        read.SequenceActivity.ShouldNotBeNull()(0).ShouldBe("ACT_MP_RUN");
        read.SequenceActivity(1).ShouldBe("ACT_MP_STAND_PRIMARY");
        read.SequenceActivity(2).ShouldBe(string.Empty);
        read.SelectWeightedSequence.ShouldNotBeNull()("ACT_MP_STAND_PRIMARY", -1, 7UL).ShouldBe(1);
        read.SelectWeightedSequence("ACT_MP_RUN", -1, 0UL).ShouldBe(0);
        read.SelectWeightedSequence("ACT_NOPE", -1, 0UL).ShouldBe(-1);
        read.ActivityTotalWeight.ShouldNotBeNull()("ACT_MP_RUN").ShouldBe(1L);
        read.ActivityTotalWeight("ACT_NOPE").ShouldBe(0L);

        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups = [(0, StudioSequences.Read(file))];
        StudioMergedModel bytes = new(
            [file], StudioSequenceTable.Merge(groups), groups, StudioSequences.PoseParameters(file), [[0, 1]]);

        read.SequenceGroundSpeed.ShouldNotBeNull()(0, [0f, 0f]).ShouldBe(200f);
        read.SequenceGroundSpeed(0, [0f, 0f]).ShouldBe(bytes.GroundSpeed(0, [0f, 0f]));
        read.SequenceGroundSpeed(1, [0f, 0f]).ShouldBe(0f, "the control: a standing sequence travels nowhere");
        read.SequenceGroundSpeed(5, [0f, 0f]).ShouldBe(0f);
    }

    /// <remarks>
    /// B380: the host asks a model by the demo's own numbers (which activity, how fast, does it loop), so they are its facts' too, and a lookup answers in them.
    /// The control is the same file asked without an order.
    /// </remarks>
    [Test]
    public void FactsOf_AModelNumberedAsAnOlderTf2Did_AnswersByThoseNumbers()
    {
        byte[] file = ModelWithSequences();
        StudioModelFacts today = new(_ => file);
        ModelFacts then = today.NumberedAs(path => path == Sentry
            ? [new EraSequence("gone", "ACT_GONE"), new EraSequence(string.Empty, "ACT_MP_STAND_PRIMARY"), new EraSequence(string.Empty, "ACT_MP_RUN")]
            : null).FactsOf(Sentry).ShouldNotBeNull();

        then.SequenceActivity.ShouldNotBeNull()(1).ShouldBe("ACT_MP_STAND_PRIMARY");
        then.SequenceActivity(2).ShouldBe("ACT_MP_RUN");
        then.SelectWeightedSequence.ShouldNotBeNull()("ACT_MP_STAND_PRIMARY", -1, 0UL).ShouldBe(1);
        then.SequenceGroundSpeed.ShouldNotBeNull()(2, [0f, 0f]).ShouldBe(200f);
        then.SequenceActivity(0).ShouldBe("ACT_MP_RUN", "an animation today's file has not is its first");
        today.FactsOf(Sentry)!.SequenceActivity!(0).ShouldBe("ACT_MP_RUN");
        today.NumberedAs(null).ShouldBeSameAs(today);
    }

    /// <summary>
    /// <see cref="Header"/> extended: sequence 0 at 512 plays animation 0 (30 fps, 31 frames, one movement block of 200 units
    /// a second along +X for the whole cycle) as `ACT_MP_RUN`; sequence 1 plays animation 1 (no movement) as
    /// `ACT_MP_STAND_PRIMARY`. Offsets inside a sequence are relative to it, inside an animation likewise.
    /// </summary>
    private static byte[] ModelWithSequences()
    {
        const int sequences = 512;
        const int animations = sequences + (2 * StudioLayout.SequenceStride);
        const int movement = animations + (2 * 100);
        const int tables = movement + StudioLayout.MovementStride;
        const int strings = tables + 4;

        byte[] file = new byte[strings + 64];
        Header(0, ("move_x", 0f), ("aim_yaw", 360f)).CopyTo(file, 0);

        void Int(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        void Real(int at, float value) => BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(at), value);

        Int(StudioLayout.HeaderSequenceCountOffset, 2);
        Int(StudioLayout.HeaderSequenceIndexOffset, sequences);
        Int(180, 2);
        Int(184, animations);

        string[] labels = ["run", "stand"];
        string[] activities = ["ACT_MP_RUN", "ACT_MP_STAND_PRIMARY"];
        int text = strings;

        for (int index = 0; index < 2; index++)
        {
            int at = sequences + (index * StudioLayout.SequenceStride);

            Int(at + StudioLayout.SequenceLabelOffset, text - at);
            text += System.Text.Encoding.ASCII.GetBytes(labels[index], file.AsSpan(text)) + 1;
            Int(at + StudioLayout.SequenceActivityNameOffset, text - at);
            text += System.Text.Encoding.ASCII.GetBytes(activities[index], file.AsSpan(text)) + 1;
            Int(at + StudioLayout.SequenceActivityWeightOffset, 1);
            Int(at + StudioLayout.SequenceAnimationIndexOffset, tables + (index * 2) - at);
            Int(at + StudioLayout.SequenceGroupSizeOffset, 1);
            Int(at + StudioLayout.SequenceGroupSizeOffset + 4, 1);
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(tables + (index * 2)), (short)index);

            Real(animations + (index * 100) + 8, 30f);
            Int(animations + (index * 100) + 16, 31);
        }

        Int(animations + 20, 1);
        Int(animations + 24, movement - animations);
        Int(movement + StudioLayout.MovementEndFrameOffset, 30);
        Real(movement + StudioLayout.MovementStartVelocityOffset, 200f);
        Real(movement + StudioLayout.MovementEndVelocityOffset, 200f);
        Real(movement + StudioLayout.MovementVectorOffset, 1f);

        return file;
    }

    /// <summary>
    /// A 512-byte studio header: `IDST`, version 48, the flags word, and `numlocalposeparameters` /
    /// `localposeparamindex` at 300 and 304 pointing at `mstudioposeparamdesc_t` entries (name, flags, start, end, loop).
    /// </summary>
    internal static byte[] Header(int flags, params (string Name, float Loop)[] parameters)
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

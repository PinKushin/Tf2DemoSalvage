using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>A studio model merged with its `$includemodel`s, as `virtualmodel_t` merges them: what a sequence's blend and rate read.</summary>
/// <param name="Models">The base model and every animation model it includes, in group order.</param>
/// <param name="Sequences">The merged sequence table a networked sequence number indexes.</param>
/// <param name="Groups">Each group's own sequences, for resolving a merged number back.</param>
/// <param name="PoseParameters">The SHARED pose parameters — the base model's merged with every included model's.</param>
/// <param name="MasterPose">Per group, the map from that group's own pose parameter indices into <paramref name="PoseParameters"/>.</param>
/// <remarks>
/// **One implementation of `Studio_SeqAnims` and `Studio_CPS` for the scene and the build** (B876 session 5e): the scene's
/// skinned model draws with them, and the build's <c>ModelFacts</c> answers `GetSequenceCycleRate` from them, so the two
/// cannot disagree about how fast a sequence plays.
/// </remarks>
public record StudioMergedModel(
    IReadOnlyList<byte[]> Models,
    StudioSequenceTable Sequences,
    IReadOnlyList<(int Group, IReadOnlyList<StudioSequence> Sequences)> Groups,
    IReadOnlyList<StudioPoseParameter> PoseParameters,
    IReadOnlyList<IReadOnlyList<int>> MasterPose)
{
    /// <summary>How many animations a blend grid's cell blends: `Studio_SeqAnims`' three-way split.</summary>
    internal const int BlendCorners = 3;

    /// <summary>`SequenceDuration`'s answer for a sequence the model does not have (`c_baseanimating.cpp:5604-5608`).</summary>
    private const float OutOfRangeDuration = 0.1f;

    /// <summary>`Studio_CPS`: a sequence's cycles a second, blended by the pose parameters.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <param name="poseValues">Every pose parameter, normalised.</param>
    /// <returns>The weighted sum of each blended animation's cycles a second; zero when none animates.</returns>
    /// <remarks>
    /// `bone_setup.cpp:5532-5549`: <c>t += (panim[i]-&gt;fps / (panim[i]-&gt;numframes - 1)) * weight[i]</c> over the animations
    /// `Studio_SeqAnims` picks, skipping a zero weight and an animation of one frame. A player's run is a nine-way blend whose
    /// corners run at different rates, so a one-animation rate stepped the feet at the wrong pace (B172).
    /// </remarks>
    public float BlendedCyclesPerSecond(int sequence, IReadOnlyList<float> poseValues)
    {
        Span<int> animations = stackalloc int[BlendCorners];
        Span<float> weights = stackalloc float[BlendCorners];
        (int group, int count) = BlendedAnimationsInto(sequence, poseValues, animations, weights);
        float rate = 0f;

        for (int corner = 0; corner < count; corner++)
        {
            if (weights[corner] > 0f)
            {
                rate += AnimationCyclesPerSecond(group, animations[corner]) * weights[corner];
            }
        }

        return rate;
    }

    /// <summary>`C_BaseAnimating::GetSequenceCycleRate( hdr, sequence )`, as the engine computes it.</summary>
    /// <param name="sequence">The sequence as the entity holds it — `GetSequence()`, unmapped.</param>
    /// <param name="poseValues">The entity's `m_flPoseParameter`, normalised.</param>
    /// <returns>Cycles a second.</returns>
    /// <remarks>
    /// **The reciprocal of the duration, not `Studio_CPS` itself** (`c_baseanimating.cpp:5258-5267`): `1.0f / t` of
    /// `SequenceDuration`, which is `Studio_Duration`'s `1.0f / cps`, or 0 for a cps of 0 (`bone_setup.cpp:5555-5564`) — two
    /// float divisions, which can differ from the cps by a unit in the last place. A sequence the model does not have lasts
    /// 0.1 s (`c_baseanimating.cpp:5604-5608`), so it plays at 10 cycles a second.
    /// </remarks>
    public float SequenceCycleRate(int sequence, IReadOnlyList<float> poseValues)
    {
        float duration = SequenceDuration(sequence, poseValues);

        return duration != 0f ? 1.0f / duration : duration;
    }

    /// <summary>`C_BaseAnimating::SequenceDuration( hdr, sequence )` (`c_baseanimating.cpp:5604-5608`) over `Studio_Duration`.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <param name="poseValues">The entity's `m_flPoseParameter`, normalised.</param>
    /// <returns>Seconds; 0.1 for a sequence the model does not have, 0 for one whose cps is 0.</returns>
    public float SequenceDuration(int sequence, IReadOnlyList<float> poseValues) =>
        sequence >= 0 && sequence < Sequences.Count
            ? StudioDuration(BlendedCyclesPerSecond(sequence, poseValues))
            : OutOfRangeDuration;

    /// <summary>One animation's `fps / (numframes - 1)`, zero for one frame or fewer (`bone_setup.cpp:5543-5546`).</summary>
    /// <param name="group">The group whose model holds it.</param>
    /// <param name="animation">The group's own animation number.</param>
    /// <returns>Cycles a second.</returns>
    /// <remarks>Read from the group's bytes; a holder that keeps no bytes answers it from a table read once.</remarks>
    protected virtual float AnimationCyclesPerSecond(int group, int animation) =>
        StudioAnimation.CyclesPerSecond(Models[group], animation);

    /// <summary>`Studio_Duration`'s arithmetic on a cps (`bone_setup.cpp:5555-5564`).</summary>
    private static float StudioDuration(float cps) => cps == 0f ? 0f : 1.0f / cps;

    /// <summary>Which animations a sequence blends, and how much each counts, into storage the caller owns.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <param name="poseValues">Every pose parameter, normalised.</param>
    /// <param name="animations">Receives each blended animation, in corner order; at least <see cref="BlendCorners"/> long.</param>
    /// <param name="weights">Receives each one's weight, beside it.</param>
    /// <returns>The group, and how many of the slots were written; zero when the sequence has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="poseValues"/> is null.</exception>
    /// <remarks>
    /// `Studio_SeqAnims` fills the caller's `panim[4]` and `weight[4]` (B589): the per-player simulate and every IK'd
    /// layer of the build asked this per frame, and each answer was a new list and two arrays. **A plain sequence answers
    /// its one animation at full weight**, so the caller has one shape to handle rather than two.
    /// </remarks>
    internal (int Group, int Count) BlendedAnimationsInto(
        int sequence, IReadOnlyList<float> poseValues, Span<int> animations, Span<float> weights)
    {
        ArgumentNullException.ThrowIfNull(poseValues);

        // Stryker disable all : a mutant that empties the guard body leaves 'where'
        // unassigned below (CS0170 on its 'Group'/'Local' fields), and Safe Mode then drops
        // every mutation in this method — B410.
        if (Sequences.At(sequence) is not { } where ||
            where.Group >= Models.Count ||
            where.Local >= Groups[where.Group].Sequences.Count)
        {
            return (0, 0);
        }

        // Stryker restore all
        StudioSequence chosen = Groups[where.Group].Sequences[where.Local];

        if (chosen.Blend is not { Blends: true } grid || poseValues.Count == 0)
        {
            animations[0] = chosen.Animation;
            weights[0] = 1f;

            return (where.Group, 1);
        }

        IReadOnlyList<int> map = where.Group >= 0 && where.Group < MasterPose.Count
            ? MasterPose[where.Group]
            : [];

        (int x, float settingX) = grid.Locate(0, PoseParameters, poseValues, map);
        (int y, float settingY) = grid.Locate(1, PoseParameters, poseValues, map);

        Span<int> corners = stackalloc int[BlendCorners];
        Span<float> cornerWeights = stackalloc float[BlendCorners];
        grid.ThreeWayInto(x, y, settingX, settingY, corners, cornerWeights);

        int count = 0;

        for (int corner = 0; corner < BlendCorners; corner++)
        {
            if (cornerWeights[corner] > 0f)
            {
                animations[count] = corners[corner];
                weights[count] = cornerWeights[corner];
                count++;
            }
        }

        return (where.Group, count);
    }

    /// <summary>How fast a sequence was authored to travel, in units a second.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <param name="poseValues">
    /// A value for each pose parameter, in <see cref="PoseParameters"/> order and normalised,
    /// because they choose which cells of the grid are blended and therefore which animations'
    /// travel is being asked about.
    /// </param>
    /// <returns>The ground speed, or zero when nothing in the blend moves.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="poseValues"/> is null.</exception>
    /// <remarks>
    /// **<c>GetSequenceGroundSpeed</c>** (<c>baseanimating.cpp:1096</c>), which
    /// <c>ComputePoseParam_MoveYaw</c> needs to scale a slow player's blend back towards the
    /// middle of the grid. The blend is resolved the same way the skeleton resolves
    /// it, so the speed reported is that of the animations actually being played rather than of
    /// the sequence's first cell.
    /// </remarks>
    public float GroundSpeed(int sequence, IReadOnlyList<float> poseValues)
    {
        ArgumentNullException.ThrowIfNull(poseValues);

        // Stryker disable all : a mutant that empties the guard body leaves 'where'
        // unassigned below (CS0170 on its 'Group'/'Local' fields), and Safe Mode then drops
        // every mutation in this method — B410.
        if (Sequences.At(sequence) is not { } where ||
            where.Group >= Models.Count ||
            where.Group >= Groups.Count ||
            where.Local >= Groups[where.Group].Sequences.Count)
        {
            return 0f;
        }

        // Stryker restore all
        StudioSequence chosen = Groups[where.Group].Sequences[where.Local];

        if (chosen.Blend is not { Blends: true } grid || poseValues.Count == 0)
        {
            return BlendGroundSpeed(where.Group, [(chosen.Animation, 1f)]);
        }

        IReadOnlyList<int> map = where.Group >= 0 && where.Group < MasterPose.Count
            ? MasterPose[where.Group]
            : [];

        (int x, float settingX) = grid.Locate(0, PoseParameters, poseValues, map);
        (int y, float settingY) = grid.Locate(1, PoseParameters, poseValues, map);

        (int[] animations, float[] weights) = grid.ThreeWay(x, y, settingX, settingY);

        List<(int Animation, float Weight)> blend = new(animations.Length);

        for (int corner = 0; corner < animations.Length; corner++)
        {
            blend.Add((animations[corner], weights[corner]));
        }

        return BlendGroundSpeed(where.Group, blend);
    }

    /// <summary><see cref="StudioMotion.GroundSpeed(ReadOnlyMemory{byte}, IReadOnlyList{ValueTuple{int, float}})"/> of one group's blend.</summary>
    /// <remarks>Read from the group's bytes; a holder that keeps no bytes answers it from tables read once.</remarks>
    protected virtual float BlendGroundSpeed(int group, IReadOnlyList<(int Animation, float Weight)> blend) =>
        StudioMotion.GroundSpeed(Models[group], blend);

    /// <summary>The sequence an activity selects, or −1 when the model claims none.</summary>
    /// <param name="activity">The activity's name, as <c>ACT_MP_RUN</c>.</param>
    /// <returns>A merged sequence number, or −1.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="activity"/> is null.</exception>
    /// <remarks>
    /// **This is how the engine finds an animation, and matching sequence LABELS was not.**
    /// `mstudioseqdesc_t` carries both a label and an activity name, and
    /// <c>SelectWeightedSequence</c> works from the activity: the label is a human name for one
    /// sequence, while the activity is the question the game asks. Selecting by label meant
    /// guessing that a class named its running animation <c>run_PRIMARY</c>, which is true for
    /// TF2's player models by convention and is not what makes the engine find it.
    ///
    /// **The heaviest, for questions that are not the pick.** Whether a model declares an activity
    /// (`HandleDucking`'s crouch-walk test, a replacement row) and the callers not yet ported
    /// (gestures, the corpse rest, the HUD panel) read this. A player's MAIN sequence is rolled
    /// by <see cref="SelectWeightedSequence"/> and held, as the engine does (D233).
    ///
    /// The weight compared is the engine's tuple weight, <c>iabs(actweight)</c> with 0 raised to 1
    /// (`studio.cpp:1822-1829`), so a sequence of weight 0 or below IS chosen when it is the
    /// only one; the engine skips only a sequence with no activity name.
    /// </remarks>
    public int ForActivity(string activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        return Activities().TryGetValue(activity, out ActivityTuples? tuples) ? tuples.Heaviest : -1;
    }

    /// <summary>`LookupSequence`: the merged sequence number whose label is a name.</summary>
    /// <param name="name">A sequence label, matched case-insensitively.</param>
    /// <returns>The sequence number, or −1 when this model has no such sequence.</returns>
    /// <remarks>
    /// **By name because that is what a sequence IS to anyone reading a model.** TF2's own
    /// naming is descriptive - run_PRIMARY, AttackStand_PRIMARY, PRIMARY_airwalk_reload_start -
    /// and the numbers differ per class, so a number hardcoded for the scout means something
    /// else on the heavy.
    ///
    /// Answers −1 rather than a fallback: a class that genuinely lacks a sequence should be
    /// visibly missing it, not quietly playing a different one. One copy for the scene's skinned
    /// model and the build's model facts, which `StartGestureSceneEvent` reads (D283).
    /// </remarks>
    public int Find(string name)
    {
        for (int sequence = 0; sequence < Sequences.Count; sequence++)
        {
            // Stryker disable all : a mutant that empties the guard body leaves 'where'
            // unassigned below (CS0170 on its 'Group'/'Local' fields), and Safe Mode then
            // drops every mutation in this method — B410.
            if (Sequences.At(sequence) is not { } where ||
                where.Group >= Groups.Count ||
                where.Local >= Groups[where.Group].Sequences.Count)
            {
                continue;
            }

            // Stryker restore all
            // **Exact, which is what the engine does and what this got wrong.**
            // Studio_LookupSequence compares labels with stricmp. Matching on Contains instead
            // takes the first LONGER label that happens to embed the wanted one, and TF2 has
            // several: asking a scout for "Stand_PRIMARY" returned sequence 9,
            // "AttackStand_PRIMARY", while the real "stand_PRIMARY" sits at 175 and was never
            // reached.
            //
            // The consequence was not a slightly wrong animation. An attack sequence is an
            // upper-body layer meant to be added onto a base pose, so playing one on its own as
            // an absolute pose leaves the skeleton near its reference — which for a TF2 player
            // is lying on its back. Every player in the viewer was posed that way: the shape
            // differed from rest, so the animation was demonstrably being applied, and the
            // model still never stood up. Measured, scout: this sequence poses to a Z span of
            // 23 where "stand_PRIMARY" gives 59 and "run_PRIMARY" gives 68.
            if (string.Equals(
                Groups[where.Group].Sequences[where.Local].Label,
                name,
                StringComparison.OrdinalIgnoreCase))
            {
                return sequence;
            }
        }

        return -1;
    }

    /// <summary>`CActivityToSequenceMapping::SelectWeightedSequence` (`animation.cpp:277-335`).</summary>
    /// <param name="activity">The activity's name.</param>
    /// <param name="current">The sequence playing now, or −1.</param>
    /// <param name="random">The roll; reduced modulo the activity's total weight, as `RandomInt( 0, total - 1 )`.</param>
    /// <returns>A merged sequence number, or −1 when no sequence answers to the activity.</returns>
    /// <remarks>
    /// The current sequence is KEPT when it answers to the activity with a negative `actweight` (`:291-297`);
    /// otherwise the roll walks the tuples, each weighing <c>iabs(actweight)</c> with 0 raised to 1
    /// (`studio.cpp:1822-1829`), in sequence order (`:329-335`). A player's main sequence comes from here
    /// (D233); <see cref="ForActivity"/>'s heaviest answer is for the existence checks.
    /// </remarks>
    public int SelectWeightedSequence(string activity, int current, ulong random)
    {
        ArgumentNullException.ThrowIfNull(activity);

        if (current >= 0 && ActivityWeightOf(current) < 0 &&
            string.Equals(ActivityOf(current), activity, StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        if (!Activities().TryGetValue(activity, out ActivityTuples? tuples))
        {
            return -1;
        }

        // 64-bit on both sides: a fuzzed total past 32 bits keeps every tuple's slot reachable.
        long value = (long)(random % (ulong)tuples.Total);
        int index = 0;

        while (value >= tuples.Weights[index])
        {
            value -= tuples.Weights[index];
            index++;
        }

        return tuples.Sequences[index];
    }

    /// <summary>
    /// `actData->totalWeight` (`animation.cpp:312`): what `RandomInt( 0, total - 1 )` or prediction's
    /// `SharedRandomInt( "SelectWeightedSequence", 0, total - 1 )` draws below; 0 when no sequence answers to the activity.
    /// </summary>
    /// <param name="activity">The activity's name.</param>
    /// <returns>The total weight.</returns>
    public long ActivityTotalWeight(string activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        return Activities().TryGetValue(activity, out ActivityTuples? tuples) ? tuples.Total : 0;
    }

    /// <summary>The map, built on first use and rebuilt if a `with` copy replaced the tables.</summary>
    private Dictionary<string, ActivityTuples> Activities()
    {
        // B584: the scan below runs once per model, into a map; the engine's equivalent is
        // CActivityToSequenceMapping::Initialize (studio.cpp:1684), built once per header.
        // A benign race: two threads may both build it, and either answer is the same. The map
        // remembers the tables it was built from, because a `with` copy carries this field and
        // may replace Sequences or Groups (tests do).
        ActivityMap? held = _activities;

        if (held is null || !ReferenceEquals(held.Sequences, Sequences) || !ReferenceEquals(held.Groups, Groups))
        {
            held = new ActivityMap(Sequences, Groups, BuildActivities());
            _activities = held;
        }

        return held.Map;
    }

    /// <summary>One activity's tuples, in sequence order, as `CActivityToSequenceMapping` stores them.</summary>
    /// <remarks>
    /// Weights and total are `long`: the engine sums `int`s (`animation.cpp:329-335`), which a fuzzed file can overflow
    /// (undefined in C). A 64-bit sum cannot, for any count of 32-bit weights a model can hold.
    /// </remarks>
    private sealed record ActivityTuples(int[] Sequences, long[] Weights, long Total, int Heaviest);

    /// <summary>An activity map and the tables it was built from.</summary>
    private sealed record ActivityMap(
        StudioSequenceTable Sequences,
        IReadOnlyList<(int Group, IReadOnlyList<StudioSequence> Sequences)> Groups,
        Dictionary<string, ActivityTuples> Map);

    /// <summary>The activity map <see cref="ForActivity"/> reads, built once.</summary>
    private ActivityMap? _activities;

    /// <summary>Every activity's tuples and heaviest sequence.</summary>
    /// <returns>Activity name (any case) to its tuples.</returns>
    private Dictionary<string, ActivityTuples> BuildActivities()
    {
        Dictionary<string, int> map = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, long> weights = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, (List<int> Sequences, List<long> Weights)> tuples = new(StringComparer.OrdinalIgnoreCase);

        for (int sequence = 0; sequence < Sequences.Count; sequence++)
        {
            // Stryker disable all : a mutant that empties the guard body leaves 'where'
            // unassigned below (CS0170), and Safe Mode then drops every mutation here — B410.
            if (Sequences.At(sequence) is not { } where ||
                where.Group >= Groups.Count ||
                where.Local >= Groups[where.Group].Sequences.Count)
            {
                continue;
            }

            // Stryker restore all
            StudioSequence candidate = Groups[where.Group].Sequences[where.Local];

            // The engine's tuple weight: iabs(actweight), and 0 becomes 1 (studio.cpp:1822-1829),
            // so weight 0 and negative weights are selectable. The tuple path is the live one:
            // STUDIO_SEQUENCE_ACTIVITY_LOOKUPS_ARE_SLOW is 0 (studio.h:33, animation.cpp:238-268). An empty name has no activity
            // (animation.cpp:146, studio.cpp:1723). Strictly greater, so the FIRST sequence of
            // the highest weight wins a tie — deterministic where the engine rolls RandomInt.
            // INTERPOLATED (RISKS B601): a fuzzed int.MinValue has no positive abs in 32 bits — C's iabs
            // leaves it negative and the engine's walk is then undefined. Taken in 64 bits it is 2^31, the
            // mathematical abs. Every other weight follows the engine's rule exactly while an activity's weights
            // total below 2^31; past that the engine's own `int` sum overflows and is undefined, and ours, 64-bit,
            // keeps counting — also INTERPOLATED (B601).
            long weight = Math.Max(1L, Math.Abs((long)candidate.ActivityWeight));

            if (candidate.Activity.Length == 0)
            {
                continue;
            }

            if (!tuples.TryGetValue(candidate.Activity, out (List<int> Sequences, List<long> Weights) list))
            {
                list = ([], []);
                tuples[candidate.Activity] = list;
            }

            list.Sequences.Add(sequence);
            list.Weights.Add(weight);

            if (weight > weights.GetValueOrDefault(candidate.Activity))
            {
                weights[candidate.Activity] = weight;
                map[candidate.Activity] = sequence;
            }
        }

        Dictionary<string, ActivityTuples> built = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string activity, (List<int> Sequences, List<long> Weights) list) in tuples)
        {
            long total = 0;

            foreach (long weight in list.Weights)
            {
                total += weight;
            }

            built[activity] = new ActivityTuples([.. list.Sequences], [.. list.Weights], total, map[activity]);
        }

        return built;
    }

    /// <summary>The activity a merged sequence claims, such as <c>ACT_MP_STAND_PRIMARY</c>.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <returns>Its activity name, or empty.</returns>
    // Stryker disable all : a mutant that turns either '&&' into '||' can reach a
    // 'where.Group'/'where.Local' access without 'Sequences.At' having matched, leaving
    // 'where' unassigned (CS0170 on its 'Group'/'Local' fields), and Safe Mode then drops
    // every mutation in this method — B410.
    public string ActivityOf(int sequence) =>
        Sequences.At(sequence) is { } where &&
        where.Group < Groups.Count &&
        where.Local < Groups[where.Group].Sequences.Count
            ? Groups[where.Group].Sequences[where.Local].Activity
            : string.Empty;

    // Stryker restore all

    /// <summary>How strongly a merged sequence claims its activity — <c>actweight</c>.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <returns>Its raw <c>actweight</c>; <see cref="ForActivity"/> compares its absolute value with 0 raised to 1.</returns>
    /// <remarks>
    /// **`SelectWeightedSequence` picks among ties in proportion to this**, so two sequences
    /// claiming one activity is normal and which one runs is a weighting question rather than
    /// a lookup failure.
    /// </remarks>
    // Stryker disable all : a mutant that turns either '&&' into '||' can reach a
    // 'where.Group'/'where.Local' access without 'Sequences.At' having matched, leaving
    // 'where' unassigned (CS0170 on its 'Group'/'Local' fields), and Safe Mode then drops
    // every mutation in this method — B410.
    public int ActivityWeightOf(int sequence) =>
        Sequences.At(sequence) is { } where &&
        where.Group < Groups.Count &&
        where.Local < Groups[where.Group].Sequences.Count
            ? Groups[where.Group].Sequences[where.Local].ActivityWeight
            : 0;

    // Stryker restore all
}

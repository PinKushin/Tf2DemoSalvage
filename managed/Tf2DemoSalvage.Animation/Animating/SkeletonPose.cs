using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>One animation layer accumulated over the base pose.</summary>
/// <param name="Sequence">The layer's sequence.</param>
/// <param name="Cycle">Where in it, as <c>CalcPoseSingle</c> receives the cycle; each animation finds its own frame (B742).</param>
/// <param name="Weight">
/// The layer's own weight, <c>m_flWeight</c>. Clamped to one before it is used, and skipped
/// entirely at or below zero.
/// </param>
/// <param name="BoneWeights">
/// The layer sequence's per-bone weight list — <c>seqdesc.weight( i )</c>. Multiplied by
/// <paramref name="Weight"/> to give <c>SlerpBones</c>' <c>pS2[i]</c>. A bone past the end of this
/// list is left alone, which matches a weightless bone rather than a fully weighted one.
/// </param>
/// <param name="Delta">
/// Whether the layer's sequence carries <c>STUDIO_DELTA</c>, meaning its animation holds a
/// DIFFERENCE rather than a pose. <c>SlerpBones</c> composes those additively instead of blending
/// toward them (<c>bone_setup.cpp:1434</c>), and every TF2 player gesture is one.
/// </param>
/// <param name="Post">
/// Whether a delta layer composes after the base rather than before — <c>STUDIO_POST</c>, which
/// chooses <c>QuaternionMA</c> over <c>QuaternionSM</c>. Meaningless without
/// <paramref name="Delta"/>.
/// </param>
/// <param name="Locks">
/// The IK chains this layer's sequence pins while it plays — <c>mstudioseqdesc_t::pIKLock</c>, and
/// null for the sequences that declare none. Every `AccumulatePose` is bracketed by
/// `AddSequenceLocks` and `SolveSequenceLocks`, so the locks belong to the layer rather than to the
/// entity (B311).
/// </param>
/// <param name="Nested">
/// How many of the layers immediately after this one are accumulated INSIDE its `AccumulatePose` — its own autolayers,
/// recursively (B624). `AddSequenceLayers` runs between `AddSequenceLocks` and `SolveSequenceLocks`
/// (<c>bone_setup.cpp:2424-2454</c>), so this layer's lock bracket closes only after those layers are composed.
/// </param>
/// <param name="Local">
/// How many of those <paramref name="Nested"/> layers, the first ones, are this layer's `AddLocalLayers` subtree (B634):
/// composed into the layer's OWN pose — seeded by `InitPose`, sampled, then layered — before that pose is blended in at
/// <paramref name="Weight"/> (<c>bone_setup.cpp:2433-2440</c>). The rest compose onto the accumulator after it.
/// </param>
/// <param name="World">
/// Whether the layer's sequence carries <c>STUDIO_WORLD</c>, which `SlerpBones` blends in world space through
/// `WorldSpaceSlerp` (<c>bone_setup.cpp:1391-1395</c>, B741).
/// </param>
/// <remarks>
/// **The per-bone list is the whole mechanism, not a refinement.** A gesture's weight list is 1 on
/// the arms and 0 on the legs, which is how a reload plays on a running player without stopping
/// the run. A layer applied without it replaces the entire skeleton.
///
/// **Sampled through the same delegate as the base pose**, so a layer cannot disagree with the
/// base about what a sequence looks like — one route to the model, not two.
/// </remarks>
public readonly record struct PoseLayer(
    int Sequence,
    float Cycle,
    float Weight,
    IReadOnlyList<float> BoneWeights,
    bool Delta = false,
    bool Post = false,
    IReadOnlyList<StudioIkLock>? Locks = null,
    int Nested = 0,
    int Local = 0,
    bool World = false);

/// <summary>
/// A real studio skeleton, driven by whatever the animation says its bones are doing.
/// </summary>
/// <remarks>
/// **The adapter between the architecture and a model.** <see cref="AnimatingEntity"/> owns the
/// caching, the masks and the recursion and knows nothing about <c>.mdl</c> files; this knows about
/// one model and nothing about when it is asked. That is where the SDK splits too —
/// <c>C_BaseAnimating::SetupBones</c> against <c>IBoneSetup</c> and <c>BuildTransformations</c>.
///
/// **The parent transform is read out of the ACCESSOR, not from a private array**, which is the
/// whole reason this composes with the merge. <c>c_baseanimating.cpp:1595</c> is
/// <c>ConcatTransforms( GetBone( hdr-&gt;boneParent(i) ), bonematrix, GetBoneForWrite( i ) )</c> —
/// the same array the merge has already written into — so a bone whose parent came from a wearer
/// rides the wearer's position without anything here knowing a merge happened.
/// </remarks>
public sealed class SkeletonPose : IBonePose
{
    /// <summary>The skeleton as an array, so every per-bone read is in place rather than a copy (finding 101, B587).</summary>
    private readonly StudioBone[] _bones;
    private readonly Func<int, float, IReadOnlyList<float>, IReadOnlyList<StudioBonePose>>
        _animation;

    /// <summary>Creates a pose source whose animation builds into pose storage this skeleton owns.</summary>
    /// <param name="bones">The skeleton, as <see cref="StudioBones.Read"/> returned it.</param>
    /// <param name="animation">
    /// As the other constructor's, given this skeleton's own <see cref="StudioPoseWorkspace"/> to build in. What it
    /// returns is read before the next call, so a pose held in the workspace is never overwritten while in use.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **One workspace per skeleton**, as the engine's bones are set up in storage the entity's setup owns rather than
    /// allocated per pose (finding 88). Per skeleton rather than per model, because a model is posed by two threads.
    /// </remarks>
    public SkeletonPose(
        IReadOnlyList<StudioBone> bones,
        Func<int, float, IReadOnlyList<float>, StudioPoseWorkspace, IReadOnlyList<StudioBonePose>> animation)
        : this(bones, WithOwnWorkspace(animation))
    {
    }

    /// <summary>Creates a pose source over one model's skeleton.</summary>
    /// <param name="bones">The skeleton, as <see cref="StudioBones.Read"/> returned it.</param>
    /// <param name="animation">
    /// Given a sequence, its cycle and the pose parameter values, the local positions and rotations
    /// that animation overrides. Bones it omits keep their rest values, which is most of the
    /// skeleton for most animations.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public SkeletonPose(
        IReadOnlyList<StudioBone> bones,
        Func<int, float, IReadOnlyList<float>, IReadOnlyList<StudioBonePose>> animation)
    {
        ArgumentNullException.ThrowIfNull(bones);
        ArgumentNullException.ThrowIfNull(animation);

        // **An array once, so the per-bone loop can index it by REF rather than by copy.**
        // `StudioBone` is a record struct of about 136 bytes behind an `IReadOnlyList<T>`, so every
        // index in `Build` was an interface dispatch and a full struct copy — and `Build` runs per
        // bone, per posed entity, per frame. `ref readonly` over an array removes the copy
        // altogether rather than reducing it, and needs no `unsafe`: the struct holds a `string` and
        // two `ReadOnlyMemory<T>`, so it is a MANAGED type and cannot be pinned or pointed at.
        //
        // Materialised rather than cast, because the caller may hand over any list; a model's bones
        // do not change after it is read, so the one copy here is paid once per skeleton.
        //
        // **The only copy of the bones this class keeps** (B587). The list was kept beside the array and finding 101
        // moved one loop onto the array; `QuatInterp`, `Jiggle`, the IK rebuild and `FlagsOf` (which the bone merge
        // calls per merged bone) still indexed the list, each a struct copy per bone per pose. `array[i].Field` reads
        // the field in place.
        _bones = bones as StudioBone[] ?? [.. bones];

        _animation = animation;
        _local = new float[bones.Count][];
        _layered = new StudioBonePose[bones.Count];
        _adjusted = new StudioBonePose[bones.Count];
        _overrideOf = new int[bones.Count];

        for (int bone = 0; bone < bones.Count; bone++)
        {
            _local[bone] = new float[12];
        }
    }

    /// <summary>Binds an animation to a workspace of its own, made once.</summary>
    private static Func<int, float, IReadOnlyList<float>, IReadOnlyList<StudioBonePose>> WithOwnWorkspace(
        Func<int, float, IReadOnlyList<float>, StudioPoseWorkspace, IReadOnlyList<StudioBonePose>> animation)
    {
        ArgumentNullException.ThrowIfNull(animation);

        StudioPoseWorkspace workspace = new();

        return (sequence, cycle, poseValues) => animation(sequence, cycle, poseValues, workspace);
    }

    /// <summary>Diagnostic: what every skeleton has spent decoding and blending animation.</summary>
    /// <remarks>
    /// **Static because the question is about the whole pose phase, not one skeleton**, and
    /// plumbing a per-instance total up through AnimatingEntity and EntityModelSet to reach the one
    /// caller that reads it would be a lot of surface for a number that exists to answer one
    /// question: does a 131 ms pose spike come from MORE animation calls or SLOWER ones (B189)?
    ///
    /// Read as a delta either side of a call, the way LightingTicks is. **Added to atomically**, because the threaded bone
    /// setup builds on the pool (finding 105 A3.1): a delta read across a fork, after its join, is then the fork's exact
    /// sum. A delta read WHILE another thread builds (a HUD panel's paint, B5.2) would take that thread's too.
    /// </remarks>
    public static long AnimationTicks
    {
        get => Interlocked.Read(ref _animationTicks);
        set => Interlocked.Exchange(ref _animationTicks, value);
    }

    private static long _animationTicks;

    /// <summary>Diagnostic: how many times the animation callback has been asked for a pose; added to atomically.</summary>
    public static int AnimationCalls
    {
        get => Volatile.Read(ref _animationCalls);
        set => Interlocked.Exchange(ref _animationCalls, value);
    }

    private static int _animationCalls;

    /// <summary>Diagnostic: how many times a skeleton has actually been rebuilt.</summary>
    /// <remarks>
    /// **The number that separates two completely different FPS problems**, and neither could be
    /// told from the other without it. `SetupBones` is called once per drawn entity, but it only
    /// reaches here when the readable-bone cache misses — so:
    ///
    /// - **builds ≈ calls** means the cache is working and the cost is bone MATH.
    /// - **builds ≫ calls** means mask thrash: a wearable asking for bones its owner has not built
    ///   yet forces the OWNER to rebuild, and with several wearables a player can be rebuilt
    ///   repeatedly inside one frame. `_previousMask` exists to damp exactly that
    ///   (`c_baseanimating.cpp:2827`) and has never been checked against real data.
    ///
    /// The two want opposite fixes, which is why this is measured rather than guessed at.
    ///
    /// **Static, matching <see cref="AnimationCalls"/> and carrying the same caveat**: read as a
    /// delta either side of a call, added to atomically (finding 105 A3.1).
    /// </remarks>
    public static int PoseBuilds
    {
        get => Volatile.Read(ref _poseBuilds);
        set => Interlocked.Exchange(ref _poseBuilds, value);
    }

    private static int _poseBuilds;

    /// <inheritdoc/>
    public RootSetupParts LastBuild { get; private set; }

    /// <summary>Which entry of the animation overrides each bone, or −1.</summary>
    /// <remarks>
    /// Allocated once per entity and refilled per build that needs it, per D87: the size is known when the model
    /// is, and a frame has a deadline that RAM does not. A dense pose needs no index and leaves this untouched.
    /// </remarks>
    private readonly int[] _overrideOf;

    /// <summary>The base pose with layers accumulated into it, for a build that has layers.</summary>
    /// <remarks>
    /// **Allocated once per entity, per D87**, and refilled from the rest pose on every build that
    /// uses it. `Accumulate` returns the base list untouched when there are no layers, so an
    /// entity that never gestures never reads this at all — but a player mid-reload would
    /// otherwise allocate a hundred bone poses every frame.
    /// </remarks>
    private readonly StudioBonePose[] _layered;

    /// <summary>Which sequence this entity is playing.</summary>
    /// <remarks>
    /// **State on the entity, not an argument, because that is where the engine keeps it.**
    /// <c>StandardBlendingRules</c> reads <c>GetSequence()</c>, <c>GetCycle()</c> and
    /// <c>GetPoseParameters()</c> off the entity rather than receiving them
    /// (<c>c_baseanimating.cpp:1957</c>) — and it has to, because <c>SetupBones</c> can be reached
    /// through a merge from a child that knows nothing about what its wearer is doing.
    ///
    /// The previous shape took demo time and a closure, which quietly assumed every caller of
    /// SetupBones had the animation state to hand. The merge is exactly the caller that does not.
    /// </remarks>
    public int Sequence { get; set; }

    /// <summary>
    /// The main sequence as <c>SlerpBones</c> composes it, or null when that is a copy: its per-bone weights and its delta
    /// and post flags, at weight 1 (B740).
    /// </summary>
    /// <remarks>
    /// **<c>StandardBlendingRules</c> seeds the bind and runs <c>AccumulatePose</c> on the main sequence at weight 1**,
    /// which ends in <c>SlerpBones</c> (<c>bone_setup.cpp:1405-1500</c>): a bone the sequence weighs at or below zero
    /// keeps the bind, a partial weight slerps from it, and a delta sequence adds onto it. Only a non-delta sequence
    /// weighing every bone exactly one makes that a copy, which is what null says. Asked of the model per build, which
    /// answers from a cache.
    /// </remarks>
    public Func<int, PoseLayer?>? SequenceBlend { get; set; }

    /// <summary>Where in it, as <c>CalcPoseSingle</c> receives the cycle.</summary>
    /// <remarks>
    /// **The cycle, not a frame, because each animation finds its own** (B742): <c>CalcPoseSingle</c> hands the cycle to
    /// each blend-grid corner's <c>CalcAnimation</c> (<c>bone_setup.cpp:1993-2010</c>), which computes
    /// <c>fFrame = cycle * (animdesc.numframes - 1)</c>, then <c>iFrame</c> and <c>s</c> (<c>:913-917</c>). A frame computed
    /// once from the sequence's own animation played every corner with another frame count at the wrong point.
    /// </remarks>
    public float Cycle { get; set; }

    /// <summary>Every pose parameter's value, normalised, in this model's own order.</summary>
    /// <remarks>
    /// Normalised because that is how the engine stores them — <c>m_flPoseParameter</c> is sent over
    /// 0..1 (<c>baseanimating.cpp:243</c>) and the blend grid expects the same range.
    /// </remarks>
    public IReadOnlyList<float> PoseValues { get; set; } = [];

    /// <summary>Where this entity stands, as a row-major 3×4, or null to build in model space.</summary>
    /// <remarks>
    /// **This is what makes the result WORLD space, and it is what makes a merge need no transform
    /// bookkeeping at all.** <c>BuildTransformations</c> concatenates it into every ROOT bone —
    /// <c>ConcatTransforms( cameraTransform, bonematrix, GetBoneForWrite( i ) )</c> at
    /// <c>c_baseanimating.cpp:1591</c>, where <c>cameraTransform</c> came from
    /// <c>AngleMatrix( GetRenderAngles(), GetRenderOrigin(), parentTransform )</c> — and children
    /// inherit it through their parents.
    ///
    /// So a bone-merged item does not need its wearer's origin passed to it, or stored beside its
    /// bones, or applied afterwards: the matrices it copies are already in world space. The
    /// arrangement this replaces carried the wearer's transform alongside the bones and applied it
    /// at draw time, which is the bookkeeping that made a three-deep chain mix two spaces (B180).
    ///
    /// **Null means model space**, which is what a caller wants when it is measuring a skeleton
    /// rather than drawing it — the bind-pose tests do exactly that.
    /// </remarks>
    public IReadOnlyList<float>? EntityTransform { get; set; }

    /// <summary>
    /// `ApplyBoneMatrixTransform` for a left-handed viewmodel: a row-major 3x4 the ROOT bones are
    /// premultiplied by, or null for none (B515).
    /// </summary>
    /// <remarks>
    /// Roots only, after the bone is built — `if (hdr->boneParent(i) == -1) ApplyBoneMatrixTransform(...)`
    /// (`c_baseanimating.cpp:1599-1603`) — so children inherit it through their parent, and a bone the
    /// merge wrote is skipped with the rest of the loop, as the engine's `continue` skips it.
    /// </remarks>
    public IReadOnlyList<float>? RootReflection { get; set; }

    /// <summary>`ShouldFlipViewModel()`, which the jiggle simulation is handed (`c_baseanimating.cpp:1586`).</summary>
    public bool Flipped { get; set; }

    private readonly float[] _reflected = new float[12];

    /// <summary>The layers accumulated over the base pose, in order.</summary>
    /// <remarks>
    /// **<c>C_BaseAnimatingOverlay::AccumulateLayers</c>, in order of <c>m_nOrder</c>**
    /// (<c>c_baseanimatingoverlay.cpp:294</c>). Each layer is accumulated onto the RESULT of the
    /// last, not onto the original base, because the engine's <c>AccumulatePose</c> reads and
    /// writes the same <c>pos</c>/<c>q</c> arrays every time.
    ///
    /// **For a TF2 player these are gestures and nothing else.** The layer array itself is excluded
    /// from a player's send table (<c>tf_player.cpp:774</c>), so what fills these is the
    /// <c>CTEPlayerAnimEvent</c> stream — a reload, a flinch, an attack (B282). For everything that
    /// does send layers, a sentry or a dispenser, they are the wire's own.
    /// </remarks>
    public IReadOnlyList<PoseLayer> Layers { get; set; } = [];

    /// <summary>This entity's bone controller values, normalised, by input index.</summary>
    /// <remarks>
    /// **<c>CalcBoneAdj</c>'s input** (<c>bone_setup.cpp:2462</c>), which
    /// <c>StandardBlendingRules</c> applies after the layers and the autoplay sequences. They bend
    /// one bone each — a sentry's barrel, a door's hinge — and are networked, so unlike most of
    /// what drives a player they are genuinely recoverable from a demo (B288).
    /// </remarks>
    public IReadOnlyList<float> BoneControllers { get; set; } = [];

    /// <summary>The model's own controllers, which say which bone each input drives.</summary>
    /// <remarks>
    /// **Separate from the values, because they come from different places** — this is the model's
    /// and <see cref="BoneControllers"/> is the demo's. A controller names its input through
    /// <c>inputfield</c> rather than by position, so the two are joined by that number and not by
    /// index.
    /// </remarks>
    public IReadOnlyList<StudioBoneController> Controllers { get; set; } = [];

    /// <summary>Where a bone built on an unbuilt parent is reported, or null for nowhere.</summary>
    /// <remarks>
    /// **The one condition that makes a skeleton silently wrong** (B222). A bone whose parent failed
    /// the mask is concatenated onto a slot nothing wrote, so it inherits a stale transform and
    /// lands somewhere unrelated to its siblings. Nothing else in the pipeline can see it: the bone
    /// is finite, non-zero, correctly shaped, and simply in the wrong place.
    /// </remarks>
    public ILogger? Log { get; set; }

    /// <summary>Scratch space for one bone's local transform, reused across frames.</summary>
    /// <remarks>
    /// Allocated once per entity, per D87. This runs once per bone per entity per frame, and a
    /// fresh twelve-float array each time is kilobytes a frame through the collector for nothing.
    /// </remarks>
    private readonly float[][] _local;

    /// <inheritdoc/>
    public int BoneCount => _bones.Length;

    /// <inheritdoc/>
    public int FlagsOf(int bone) => _bones[bone].Flags;

    /// <inheritdoc/>
    public string NameOf(int bone) => _bones[bone].Name;

    /// <inheritdoc/>
    /// <remarks>
    /// **Three reasons a bone is skipped, and they are not the same reason.**
    ///
    /// <list type="bullet">
    /// <item><b>Already written</b> — the merge or, later, the IK solver put it there, and its
    /// children concatenate onto it. Rebuilding it from this model's own animation would undo the
    /// merge (<c>c_baseanimating.cpp:1519</c>).</item>
    /// <item><b>Outside the mask</b> — the caller does not need it. Valve's own first line in the
    /// loop (<c>:1516</c>). This assumes a bone's parents carry at least its own use bits, which
    /// studiomdl guarantees when it compiles the flags; a model that violated it would build a
    /// child on a stale parent.</item>
    /// <item><b>No parent yet built</b> — a malformed skeleton whose parent index points forward.
    /// The bone is written from its local transform alone rather than from a matrix that is still
    /// identity, so it draws unmoved instead of somewhere arbitrary.</item>
    /// </list>
    ///
    /// **Procedural bones are NOT handled here and that is a filed gap, not an oversight** (B182).
    /// A bone with <c>BONE_ALWAYS_PROCEDURAL</c> and a rule falls through to the ordinary path, so
    /// it holds its animated position instead of the rule's — which for a jiggle bone is a hat that
    /// does not sway rather than a hat in the wrong place.
    /// </remarks>
    public void Build(int boneMask, double currentTime, BoneAccessor into, BoneBitList alreadyWritten)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(alreadyWritten);

        _buildMask = boneMask;

        // A head kept is this build's or none, whatever this build does first (B762).
        _headKept = false;

        // Counted HERE rather than at `SetupBones`, because the whole question is how often the
        // readable-bone cache misses and lets a call through to actual work.
        Interlocked.Increment(ref _poseBuilds);

        // **One chain of timestamps, each part the gap to the next** (the 2026-10-31 setup-parts split), so the parts are
        // disjoint and sum to the build exactly; the base's span is the one AnimationTicks has always added.
        long animatedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        IReadOnlyList<StudioBonePose> animated =
            _animation(Sequence, Cycle, PoseValues);

        long accumulateAt = System.Diagnostics.Stopwatch.GetTimestamp();

        Interlocked.Add(ref _animationTicks, accumulateAt - animatedAt);
        Interlocked.Increment(ref _animationCalls);

        _layerSampling = 0;
        _layerSamples = 0;
        _seed = 0;
        _capture = 0;
        _solve = 0;
        _compose = 0;

        // **The layers, over the base pose and in order** (B282). `StandardBlendingRules` runs
        // `AccumulateLayers` straight after the main sequence, and each layer accumulates onto the
        // RESULT of the last rather than onto the original.
        animated = Accumulate(animated);

        long adjustAt = System.Diagnostics.Stopwatch.GetTimestamp();

        // **`CalcBoneAdj`, which `StandardBlendingRules` runs after the layers** (B288). It bends
        // individual bones by the entity's own controller values — a sentry's barrel, a door's
        // hinge — and is the last thing to touch the local pose before it is concatenated.
        animated = Adjust(animated);

        // **`CTFMinigun::StandardBlendingRules`, and this is exactly where it runs** (B347). The
        // override calls `BaseClass::StandardBlendingRules` FIRST and then overwrites one bone
        // (`tf_weapon_minigun.cpp:1068`) — so it lands after everything the base did, `CalcBoneAdj`
        // included, and before the pose is concatenated.
        animated = SpinBarrel(animated);

        if (Root is { } root && _bones.Length != 0)
        {
            animated = Overwritten(animated, 0, root.At, root.Turn);
        }

        // **Indexed once, not searched per bone — and the first version of this did the latter.**
        // It set a `bool` here and then scanned `animated` again INSIDE the per-bone loop, which is
        // O(bones × animated): about 6,400 iterations for an eighty-bone player, times every
        // animated entity, every frame. Measured 2026-08-25: bone posing had gone from ~220 ms of
        // every second to ~400 while lighting IMPROVED, and this was most of it.
        //
        // The arrangement it replaced (StudioBones.Posed) applied overrides by index and was O(n).
        // Losing that was a silent cost — the pose is identical either way, so nothing but a
        // stopwatch could see it.
        //
        // **And a dense pose needs no index at all**: entry `bone` IS bone `bone`, so the loop reads it directly, as
        // `BuildTransformations` reads `pos[i]`/`q[i]`. The view is safe across the loop because nothing in it samples an
        // animation, so the workspace list it may point into is not written until the next build.
        ReadOnlySpan<StudioBonePose> dense = DenseOf(animated);

        // Deliberately NOT suppressed for Stryker, although indexing a dense pose would be harmless: no single mutant
        // here produces only that. Negating the test or emptying the block leaves a SPARSE pose unindexed, so the loop
        // reads a stale or zero `_overrideOf`, and `DensePoseAccumulateDifferentialTests` kills both (measured
        // 2026-10-31, as were both mutants of the loop's `!dense.IsEmpty || _overrideOf[bone] >= 0`).
        if (dense.IsEmpty)
        {
            Array.Fill(_overrideOf, -1);

            for (int entry = 0; entry < animated.Count; entry++)
            {
                int bone = animated[entry].Bone;

                if (bone >= 0 && bone < _bones.Length)
                {
                    _overrideOf[bone] = entry;
                }
            }
        }

        // **Asked once per pose rather than twice per BONE.** Both diagnostics below are guarded on
        // the same level, and `IsEnabled` is a virtual call that walks every registered provider —
        // at ninety-odd posed entities times eighty bones that was about fifteen thousand of them a
        // frame, paid in full on a build where Debug is off and neither block can ever run.
        //
        // The blocks themselves are unchanged and still cost nothing when the level is off; what
        // moved is only where the question is asked.
        ILogger? verbose = Log is { } sink && sink.IsEnabled(LogLevel.Debug) ? Log : null;

        long loopAt = System.Diagnostics.Stopwatch.GetTimestamp();

        for (int bone = 0; bone < _bones.Length; bone++)
        {
            // **One copy of the bone, not two, and the order preserves the short-circuit.**
            // `StudioBone` is a record struct of about 136 bytes — a name, four tuples, two
            // `ReadOnlyMemory<T>` and five ints — held behind `IReadOnlyList<T>`, so every index is
            // an interface dispatch AND a full struct copy. Reading `_bones[bone].Flags` to test
            // the mask and then indexing again for the bone itself paid that twice per bone: at
            // eighty bones times the eighty-odd entities a busy frame poses, roughly 1.7 MB of
            // memcpy a frame to look at one `int`.
            //
            // **The `IsMarked` test stays first** so a bone the merge already wrote is skipped
            // without touching the list at all, which is what the original order bought.
            if (alreadyWritten.IsMarked(bone))
            {
                continue;
            }

            ref readonly StudioBone rest = ref _bones[bone];

            if ((rest.Flags & boneMask) == 0)
            {
                continue;
            }

            (float X, float Y, float Z, float W) rotation = rest.Rotation;
            (float X, float Y, float Z) position = rest.Position;

            if (!dense.IsEmpty || _overrideOf[bone] >= 0)
            {
                StudioBonePose moved = dense.IsEmpty ? animated[_overrideOf[bone]] : dense[bone];

                // **An animated bone that has TRAVELLED is the shape of a bad track** (B222).
                // `c_demo_arms` bones 16 and 17 have the same parent and an identical rest
                // transform — separation zero in the file — and end up 92 units apart in the
                // viewer. Animation moves a bone by a few units; ninety is a decoded position that
                // is wrong, not a pose.
                //
                // Reported against the bone's OWN rest position, so the number is the displacement
                // the animation claims rather than a distance between two bones, which is what
                // makes it attributable to one track.
                if (verbose is { } moved_log)
                {
                    float dx = moved.Position.X - rest.Position.X;
                    float dy = moved.Position.Y - rest.Position.Y;
                    float dz = moved.Position.Z - rest.Position.Z;

                    float travelled = MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz));

                    if (travelled > 20f)
                    {
                        moved_log.LogDebug(
                            "{Message}",
                            $"BONE TRAVELLED: {NameOf(bone)}[{bone}] parent {rest.Parent} moved " +
                            $"{travelled:0.#} units from its rest position by animation — " +
                            $"rest ({rest.Position.X:0.##}, {rest.Position.Y:0.##}, " +
                            $"{rest.Position.Z:0.##}) -> ({moved.Position.X:0.##}, " +
                            $"{moved.Position.Y:0.##}, {moved.Position.Z:0.##})");
                    }
                }

                rotation = moved.Rotation;
                position = moved.Position;
            }

            // Written in place. The allocating overload returns a fresh twelve floats per bone per
            // entity per frame, which measured as 34 gen0 collections a second.
            StudioBones.FromQuaternion(rotation, position, _local[bone]);

            float[] destination = into.BoneForWrite(bone);

            if (rest.Parent >= 0 && rest.Parent < bone)
            {
                // **A bone built on a parent that was never built this pass is built on garbage**
                // (B222). The loop above skips any bone whose flags miss the mask, and a skipped
                // bone's slot is never written — so concatenating onto it uses whatever the accessor
                // happened to hold. The child then lands somewhere unrelated to its siblings and
                // moves erratically while they move smoothly, which is exactly what `c_demo_arms`
                // bone 17 (`vm_weapon_bone_1`) does: 92 units from bone 16 on a 30-unit model.
                //
                // Reported rather than repaired here, because the fix is a question about the MASK
                // — Valve's studiomdl marks a parent as used by whatever uses its children, and if
                // ours does not see that, the mask is what needs widening, not this concatenate.
                if (verbose is { } log &&
                    (_bones[rest.Parent].Flags & boneMask) == 0 &&
                    !alreadyWritten.IsMarked(rest.Parent))
                {
                    log.LogDebug(
                        "{Message}",
                        $"STALE PARENT: bone {NameOf(bone)}[{bone}] flags " +
                        $"0x{_bones[bone].Flags:X} built on parent {NameOf(rest.Parent)}" +
                        $"[{rest.Parent}] flags 0x{_bones[rest.Parent].Flags:X}, which the mask " +
                        $"0x{boneMask:X} skipped");
                }

                StudioBones.Concatenate(into.Bone(rest.Parent), _local[bone], destination);
            }
            else if (EntityTransform is { } placement)
            {
                // **Refused rather than ignored, and that distinction cost a crash to learn.** This
                // read `is { Count: 12 }`, so a matrix of the wrong shape simply did not apply — the
                // model would build in its own space and draw at the map origin, with nothing said
                // anywhere. A caller handed it a sixteen-float MODEL matrix on the first night this
                // existed (D88); the length check that caught that one was somewhere else, by luck.
                //
                // A silent skip on a wrong-shaped input is the failure mode this whole project keeps
                // meeting. Twelve or an exception.
                if (placement.Count != 12)
                {
                    throw new InvalidOperationException(
                        $"An entity placement is a matrix3x4_t of twelve floats, not " +
                        $"{placement.Count}. A sixteen-float model matrix goes through " +
                        $"MatrixConvention.ToBoneMatrix first.");
                }

                // A ROOT bone, and the only place the entity's own position enters. Everything
                // below it inherits world space through its parent — which is why a merged item
                // needs no transform of its own.
                StudioBones.Concatenate(AsSpan(placement), _local[bone], destination);
            }
            else
            {
                _local[bone].CopyTo(destination, 0);
            }

            // **`STUDIO_PROC_JIGGLE`, and it runs on the matrix the concatenate just produced**
            // (B293). That matrix IS Valve's `goalMX` — the bone's local transform on its parent,
            // which is exactly what `BuildTransformations` has in hand where it branches
            // (`c_baseanimating.cpp:1557`). The simulation reads the goal's axes out of it and
            // overwrites it with where the spring actually swung.
            // **`STUDIO_PROC_QUATINTERP`, and it REPLACES what the concatenate just wrote** (B317).
            // `CalcProceduralBone` returns true and `BuildTransformations` then does `continue`
            // (`c_baseanimating.cpp:1527`), so a procedural bone's keyframed rotation never reaches
            // the skeleton at all — this is not an adjustment layered on the animation, it is the
            // other of two answers. Before the jiggle because that is the engine's order, though no
            // bone can take both: `proctype` names one rule.
            QuatInterp(bone, into, destination);

            Jiggle(bone, destination);

            if (rest.Parent < 0 && RootReflection is { } reflection)
            {
                StudioBones.Concatenate(AsSpan(reflection), destination, _reflected);
                _reflected.CopyTo(destination, 0);
            }

            alreadyWritten.Mark(bone);
        }

        long ikAt = System.Diagnostics.Stopwatch.GetTimestamp();

        ReachWithIk(boneMask, into, alreadyWritten);

        long finishAt = System.Diagnostics.Stopwatch.GetTimestamp();

        // **The duck-jump correction, BEFORE the scales** (B314), which is the order
        // `C_TFPlayer::BuildTransformations` uses: the base transformations, then this, then the
        // per-bone scales, then the meathook (`c_tf_player.cpp:8764`).
        //
        // **Every bone this build sets up, by the same vector.** It is a correction to the whole model's placement
        // rather than a pose change: the origin moved when the hull shrank, and this cancels it. A bone outside the mask is
        // skipped (`if ( !( hdr->boneFlags( i ) & boneMask ) ) continue;`, `:8799-8800`, B618): this build did not write it.
        if (DuckJumpOffset != 0f)
        {
            for (int bone = 0; bone < _bones.Length; bone++)
            {
                if ((_bones[bone].Flags & boneMask) == 0)
                {
                    continue;
                }

                float[] matrix = into.BoneForWrite(bone);

                matrix[11] -= DuckJumpOffset;
            }
        }

        // **TF2's three per-bone scales, last of all** (B312), which is where
        // `C_TFPlayer::BuildTransformations` runs them — after the base transformations, after the
        // duck offset, on the finished matrices (`c_tf_player.cpp:8815`). Each is a no-op at 1,
        // which is every value in an ordinary match and the reason nothing missed them.
        PlayerBoneScales.Head(into, _bones, HeadScale);
        PlayerBoneScales.Torso(into, _bones, TorsoScale);
        PlayerBoneScales.Hands(into, _bones, HandScale);

        // **And a decapitated corpse's head taken off, after them** (B746): `C_TFRagdoll::BuildTransformations` runs the
        // three scales and then `BuildDecapitatedTransformations` (`c_tf_player.cpp:8829-8840`).
        if (Decapitated && !BaseTransform)
        {
            // `m_mHeadAttachment` is the head attachment under `m_bBaseTransform` (`ClientThink`, `:1380-1386`): the same build
            // without this pass, so the bones it zeroes are kept as they stood (B762). Like the pass, every one of them
            // whatever the mask, as `GetBoneForWrite` does. Kept arrays, so a frame allocates nothing.
            int[] beheaded = _decapitatedBones ??= PlayerBoneScales.DecapitatedBones(_bones);

            if (_undecapitated is null)
            {
                _undecapitated = new float[beheaded.Length][];

                for (int kept = 0; kept < beheaded.Length; kept++)
                {
                    _undecapitated[kept] = new float[12];
                }
            }

            for (int kept = 0; kept < beheaded.Length; kept++)
            {
                into.Bone(beheaded[kept]).CopyTo(_undecapitated[kept]);
            }

            _headKept = true;

            PlayerBoneScales.DecapitatedAt(into, beheaded);
        }

        // **Then a guitar-smashed corpse's neck** (B762): `BuildNeckScaleTransformations( …, 0.5f, GetClass() )`, under the
        // same base-transform guard (`c_tf_player.cpp:8842-8846`).
        if (HeadSmashClass is { } smashed && !BaseTransform)
        {
            PlayerBoneScales.Neck(into, _bones, 0.5f, smashed);
        }

        LastBuild = new RootSetupParts(
            Base: accumulateAt - animatedAt,
            Accumulate: adjustAt - accumulateAt,
            Sampling: _layerSampling,
            Samples: _layerSamples,
            Adjust: loopAt - adjustAt,
            Loop: ikAt - loopAt,
            Ik: finishAt - ikAt,
            Finish: System.Diagnostics.Stopwatch.GetTimestamp() - finishAt,
            Seed: _seed,
            Capture: _capture,
            Solve: _solve,
            Compose: _compose);
    }

    /// <summary>The layers' own samples in the build under way, carried into <see cref="LastBuild"/>.</summary>
    private long _layerSampling;

    /// <summary>How many layer samples <see cref="_layerSampling"/> timed.</summary>
    private long _layerSamples;

    /// <summary>Of the build under way's accumulate: the rest seed and the base's copy or overlay.</summary>
    private long _seed;

    /// <summary>Of the build under way's accumulate: every IK-lock capture.</summary>
    private long _capture;

    /// <summary>Of the build under way's accumulate: every IK-lock solve.</summary>
    private long _solve;

    /// <summary>Of the build under way's accumulate: each layer's per-bone pass after its sample.</summary>
    private long _compose;

    /// <summary>Pulls each chain's end to where its rules ask — <c>CIKContext::SolveDependencies</c>.</summary>
    /// <remarks>
    /// **After the bones are built, which is where <c>SetupBones</c> runs it.** IK reads WORLD
    /// matrices — a chain's end has to be somewhere before it can be moved somewhere else — so it
    /// cannot happen inside the per-bone loop.
    ///
    /// **Only <c>IK_SELF</c> reaches the solver, and that is measured rather than assumed** (B296).
    /// Of the scout's 2035 rules, 1829 are <c>IK_RELEASE</c> and solve nothing, 206 are
    /// <c>IK_SELF</c>, and TF2 declares none of the other four types anywhere.
    ///
    /// **The descendants have to be rebuilt afterwards.** Moving a chain's three bones leaves
    /// everything hanging off them concatenated onto where they used to be — a hand solved onto a
    /// weapon would drag its fingers behind it. Valve avoids this by rebuilding chains on demand
    /// through <c>BuildBoneChain</c>; here the bones are already ordered parents-before-children,
    /// so one more pass from the lowest bone that moved is enough and is cheaper.
    /// </remarks>
    /// <summary>Whether physics drives this entity's bones, the engine's <c>IsRagdoll()</c>; set by its entity each build (B616).</summary>
    /// <remarks>
    /// <c>IsRagdoll()</c> is <c>m_pRagdoll &amp;&amp; m_nRenderFX == kRenderFxRagdoll</c> (`c_baseanimating.cpp:4499-4502`), and
    /// <c>C_TFRagdoll::CreateTFRagdoll</c> sets the render effect just before <c>InitAsClientRagdoll</c> (`c_tf_player.cpp`),
    /// so a TF corpse that simulates is one. *Not modelled:* a gib, which ours also drives from physics and the engine's
    /// <c>C_PhysPropClientside</c> does not count; gib models carry no IK rules.
    /// </remarks>
    public bool IsRagdoll { get; set; }

    private void ReachWithIk(int boneMask, BoneAccessor into, BoneBitList alreadyWritten)
    {
        // `if ( m_pIk && !IsRagdoll() )` (`c_baseanimating.cpp:2990-2991`, B616): no rule is solved on a ragdoll.
        if (IkChains.Count == 0 || IkErrors.Count == 0 || IsRagdoll)
        {
            return;
        }

        _ik ??= new IkContext();

        // The parent list, built once and only for a model that actually has chains — which is
        // players and nothing else.
        _parents ??= [.. _bones.Select(bone => bone.Parent)];

        _ik.Solve(IkChains, IkErrors, into, _parents, _local);

        if (_ik.Solved == 0)
        {
            return;
        }

        // The lowest bone any solved chain touched: everything below it is still correct, and
        // everything above it may be hanging off a bone that moved.
        int from = int.MaxValue;

        // Indexed, as `IsChainBone` is: a `foreach` over either interface boxes an enumerator.
        for (int chain = 0; chain < IkChains.Count; chain++)
        {
            IReadOnlyList<StudioIkLink> links = IkChains[chain].Links;

            for (int link = 0; link < links.Count; link++)
            {
                if (links[link].Bone >= 0 && links[link].Bone < from)
                {
                    from = links[link].Bone;
                }
            }
        }

        for (int bone = from + 1; bone < _bones.Length; bone++)
        {
            int parent = _bones[bone].Parent;

            // **Only a bone whose PARENT was rebuilt, and only where both were built this pass.**
            // A bone the mask skipped has no matrix to concatenate onto, and re-running one that
            // the chain itself just solved would undo the solve.
            if (parent < 0 ||
                parent >= bone ||
                !alreadyWritten.IsMarked(bone) ||
                !alreadyWritten.IsMarked(parent) ||
                (_bones[bone].Flags & boneMask) == 0 ||
                IsChainBone(bone))
            {
                continue;
            }

            StudioBones.Concatenate(into.Bone(parent), _local[bone], into.BoneForWrite(bone));
        }
    }

    /// <summary>Whether a bone is one of the three a chain owns.</summary>
    private bool IsChainBone(int bone)
    {
        // **Indexed, not `foreach`**: both lists are interfaces, so a `foreach` boxes an enumerator
        // per chain per bone per pose — measured at 14 MB a second of garbage on f12.
        for (int chain = 0; chain < IkChains.Count; chain++)
        {
            IReadOnlyList<StudioIkLink> links = IkChains[chain].Links;

            for (int link = 0; link < links.Count; link++)
            {
                if (links[link].Bone == bone)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The model's IK chains, or empty when it declares none.</summary>
    /// <remarks>
    /// **The ROOT model's**, like the bone controllers and the jiggle parameters: the chains index
    /// the skeleton being posed. Every TF2 player model declares four — <c>rhand</c>, <c>lhand</c>,
    /// <c>rfoot</c>, <c>lfoot</c>, three links each — and a prop declares none.
    /// </remarks>
    public IReadOnlyList<StudioIkChain> IkChains { get; set; } = [];

    /// <summary>The MAIN sequence's IK locks, if it declares any.</summary>
    /// <remarks>
    /// **A layer's locks ride on the layer; these are the base sequence's** (B311), because the
    /// engine brackets every `AccumulatePose` and the first of them is the main sequence. Its
    /// "before" is the bind pose, since that is what `InitPose` left in `pos`/`q`.
    /// </remarks>
    public IReadOnlyList<StudioIkLock> Locks { get; set; } = [];

    /// <summary>How far to lower the whole skeleton for a crouch jump, in units.</summary>
    /// <remarks>
    /// **Already multiplied by the hull difference** — the caller owns the twenty units, because
    /// the hull sizes are TF2's game rules rather than anything a skeleton knows
    /// (`tf_gamerules.cpp:1313`). This carries the finished distance so the pose applies it without
    /// re-deriving it, which is the B243 rule about a value having one route.
    ///
    /// **Zero for everything that is not an airborne crouching player** (B314), which is most of a
    /// frame — a prop, a weapon, a player on the ground.
    /// </remarks>
    public float DuckJumpOffset { get; set; }

    /// <summary>TF2's per-bone head scale — <c>m_flHeadScale</c>, 1 for everything ordinary.</summary>
    /// <remarks>
    /// **Three fields, because the engine runs three different passes** and only one of them is a
    /// scale in the ordinary sense; see <see cref="PlayerBoneScales"/> (B312).
    /// </remarks>
    public float HeadScale { get; set; } = 1f;

    /// <summary>TF2's per-bone torso scale — <c>m_flTorsoScale</c>.</summary>
    public float TorsoScale { get; set; } = 1f;

    /// <summary>TF2's per-bone hand scale — <c>m_flHandScale</c>.</summary>
    public float HandScale { get; set; } = 1f;

    /// <summary>Whether this is a decapitated corpse, whose head <see cref="PlayerBoneScales.Decapitated"/> takes off (B746).</summary>
    public bool Decapitated { get; set; }

    /// <summary>
    /// A guitar-smashed corpse's class, whose neck <see cref="PlayerBoneScales.Neck"/> compresses (<c>IsHeadSmash</c>, B762);
    /// null for everything else.
    /// </summary>
    public int? HeadSmashClass { get; set; }

    /// <summary>
    /// A bone the last build's decapitation zeroed, as it stood before: what <c>m_mHeadAttachment</c> is read from
    /// (<c>C_TFRagdoll::ClientThink</c>, <c>c_tf_player.cpp:1380-1386</c>, B762). Null for any other bone or build.
    /// </summary>
    /// <param name="bone">The bone.</param>
    /// <returns>Its model-space matrix with the head on, or null.</returns>
    public float[]? Undecapitated(int bone)
    {
        if (!_headKept || _decapitatedBones is not { } beheaded || _undecapitated is not { } kept)
        {
            return null;
        }

        int at = Array.IndexOf(beheaded, bone);

        return at >= 0 ? kept[at] : null;
    }

    /// <summary>The last decapitating build's copies of <see cref="_decapitatedBones"/>, in the same order.</summary>
    private float[][]? _undecapitated;

    /// <summary>The bones a decapitation zeroes, found once.</summary>
    private int[]? _decapitatedBones;

    /// <summary>Whether the last build kept <see cref="_undecapitated"/>.</summary>
    private bool _headKept;

    /// <summary>
    /// <c>m_bBaseTransform</c>: a build that wants the bones with the head still on (<c>c_tf_player.cpp:8836</c>), as the
    /// ragdoll's seed does; set through <see cref="AnimatingEntity.BaseTransform"/>.
    /// </summary>
    public bool BaseTransform { get; set; }

    /// <summary>How many of <see cref="Layers"/>, from the front, the main sequence's lock bracket encloses.</summary>
    /// <remarks>
    /// **The main sequence's own autolayers** (B625): its `AccumulatePose` runs both autolayer passes before
    /// `SolveSequenceLocks` (<c>bone_setup.cpp:2439</c>, <c>:2449</c>, <c>:2451-2454</c>), so its bracket closes after them
    /// rather than before the first layer. Zero closes it straight after the base, which is right for a sequence that
    /// layers nothing.
    /// </remarks>
    public int BaseNested { get; set; }

    /// <summary>How many of <see cref="Layers"/>, from the front, are the main sequence's own `AddLocalLayers` pass.</summary>
    /// <remarks>
    /// They compose into the main sequence's `pos2` before `SlerpBones` blends it in (<c>bone_setup.cpp:2436-2440</c>).
    /// That is the accumulator itself when the blend is a copy, and an own pose when <see cref="SequenceBlend"/> is not
    /// (B740). Zero when the sequence has none.
    /// </remarks>
    public int BaseLocal { get; set; }

    /// <summary>The lock bracket at one nesting depth, built the first time a bracket that deep opens.</summary>
    /// <param name="depth">How many brackets are already open around it.</param>
    /// <remarks>
    /// **One per DEPTH, because brackets nest and each holds its own capture** (B625). Valve's `seq_ik` is a local of each
    /// `AccumulatePose` (<c>bone_setup.cpp:2424</c>), so a nested autolayer's capture cannot overwrite its parent's; one
    /// shared <see cref="IkLocks"/> would, and the parent would then pin to where its child found the foot.
    ///
    /// **Lazily, like the IK context beside it**, because a prop declares no chains and most sequences no locks — so the
    /// arrays this allocates would be per-entity waste on almost everything drawn. A deeper bracket's first use allocates
    /// once and is kept.
    /// </remarks>
    private IkLocks Bracket(int depth)
    {
        _parents ??= [.. _bones.Select(bone => bone.Parent)];

        IkLocks[] held = _brackets;

        if (depth >= held.Length)
        {
            // **Grown by REPLACEMENT, never in place**, so a counter read on another thread holds a complete array: it sees
            // the old set or the new one, never a list mid-`Add` (the B624 review). A new depth is a once-per-skeleton event.
            IkLocks[] grown = new IkLocks[depth + 1];
            held.CopyTo(grown, 0);

            int[] flags = [.. _bones.Select(bone => bone.Flags)];

            for (int at = held.Length; at < grown.Length; at++)
            {
                grown[at] = new IkLocks(_parents, flags);
            }

            Volatile.Write(ref _brackets, grown);
            held = grown;
        }

        return held[depth];
    }

    /// <summary>The mask the build in progress was asked for, the IK context's <c>m_boneMask</c>; set where it starts (B628).</summary>
    private int _buildMask = ~0;

    /// <summary>Every rule that asked for something this frame, with its target and weight.</summary>
    /// <remarks>
    /// **Computed on the scene side because the blend weights live there.** A rule's influence is
    /// accumulated across the same animations its sequence blends, so the caller that knows which
    /// they are and how much each counts is the one that can weigh a rule — carrying the answer
    /// here rather than recomputing it from the model (B243).
    ///
    /// **Gathered from EVERY accumulated sequence, not just the main one** (B297).
    /// `AccumulatePose` calls `AddDependencies` for each sequence it accumulates, and
    /// `AddSequenceLayers` then recurses — so an autolayer's rules count too. That matters here
    /// more than anywhere: TF2's aim matrices are autolayers of the movement sequences, and every
    /// solving rule in the game lives on them.
    /// </remarks>
    public IReadOnlyList<(StudioIkRule Rule, Vector3 Position, Quaternion Rotation, float Weight)>
        IkErrors { get; set; } = [];

    /// <summary>How many chains the last build actually solved.</summary>
    public int SolvedChains => _ik?.Solved ?? 0;

    /// <summary>How many sequence IK locks were applied while this pose was built.</summary>
    /// <remarks>
    /// **The wiring question, answerable only from production** (B311). The unit tests prove a lock
    /// pins an effector when `IkLocks` is called; this says whether anything calls it on a real
    /// demo, which is the half that has shipped broken three times this session.
    /// </remarks>
    public int AppliedLocks
    {
        get
        {
            int applied = 0;
            IkLocks[] held = Volatile.Read(ref _brackets);

            for (int at = 0; at < held.Length; at++)
            {
                applied += held[at].Applied;
            }

            return applied;
        }
    }

    /// <summary>Of those, how many moved the effector, and the furthest one.</summary>
    /// <remarks>
    /// **"It ran" and "it mattered" are different claims** (B311). A lock whose remembered position
    /// already equals where the sequence left the foot solves to the same place, so a count of
    /// solves cannot tell a pose needing no correction from a correction computing zero.
    /// </remarks>
    /// <remarks>
    /// Summed over every depth's bracket, the furthest the largest of them: each carries its own, from the solve that did
    /// the work (B243).
    /// </remarks>
    public (int Moved, float Furthest) LockEffect
    {
        get
        {
            (int moved, float furthest) = (0, 0f);
            IkLocks[] held = Volatile.Read(ref _brackets);

            for (int at = 0; at < held.Length; at++)
            {
                moved += held[at].Moved;
                furthest = MathF.Max(furthest, held[at].FurthestMove);
            }

            return (moved, furthest);
        }
    }

    /// <summary>The IK state, created on the first entity that actually has a chain.</summary>
    private IkContext? _ik;

    /// <summary>One lock bracket per nesting depth, grown as deeper brackets first open (B625).</summary>
    /// <remarks>
    /// **An array replaced whole, read through a snapshot**: the counters above may be read while a build adds a depth, and
    /// the old `_held?.Applied` was a tear-free read. Today the only reader (`AppliedIkLocks`, `IkLockEffect`, read by the
    /// `bone-flags` probe) runs after `Instances` returns, so after the bone-setup join; this keeps that true for any future
    /// reader rather than relying on it.
    /// </remarks>
    private IkLocks[] _brackets = [];

    /// <summary>The scopes open during one accumulate, innermost last: lock brackets and local poses, each with its close.</summary>
    private readonly List<OpenScope> _open = [];

    /// <summary>Where the next layer composes: the accumulator, or the innermost open local scope's own pose (B634).</summary>
    private StudioBonePose[] _target = [];

    /// <summary>How many local scopes are open, which is the depth of the next one's own pose.</summary>
    private int _locals;

    /// <summary>One own pose per local-scope depth, grown as deeper scopes first open (B634).</summary>
    private readonly List<StudioBonePose[]> _scratch = [];

    /// <summary>One open `AccumulatePose` scope: a lock bracket (<paramref name="Locks"/>) or a local pose (<paramref name="Own"/>).</summary>
    /// <param name="Close">The index of the last layer inside it.</param>
    /// <param name="On">The pose the bracket captured on, or the local scope's own pose.</param>
    /// <param name="Locks">A lock bracket's locks, solved on <paramref name="On"/> at the close; null for a local pose.</param>
    /// <param name="Own">A local pose's blend at the close; null for a lock bracket.</param>
    private readonly record struct OpenScope(
        int Close,
        StudioBonePose[] On,
        IReadOnlyList<StudioIkLock>? Locks,
        OwnPose? Own);

    /// <summary>How a local scope's own pose is blended into its parent when it closes (B634).</summary>
    /// <param name="Into">The parent pose.</param>
    /// <param name="Layer">The layer whose pose it is, for its weights and flags: one of <see cref="Layers"/>, or the main
    /// sequence's <see cref="SequenceBlend"/> (B740).</param>
    /// <param name="Weight">That layer's weight, clamped to one.</param>
    private readonly record struct OwnPose(StudioBonePose[] Into, PoseLayer Layer, float Weight);

    /// <summary>Each bone's parent, built once for a model with chains.</summary>
    private int[]? _parents;

    /// <summary>Accumulates every layer over the base pose, as <c>AccumulateLayers</c> does.</summary>
    /// <param name="basePose">What the main sequence produced.</param>
    /// <returns>The base pose with the layers accumulated into it.</returns>
    /// <remarks>
    /// **<c>C_BaseAnimatingOverlay::AccumulateLayers</c> then <c>SlerpBones</c>**
    /// (<c>c_baseanimatingoverlay.cpp:294</c>, <c>bone_setup.cpp:1373</c>). Each layer:
    ///
    /// <code>
    ///   if (fWeight &gt; 1) fWeight = 1;                 // clamped, never extrapolated
    ///   pS2[i] = s * seqdesc.weight( i );              // per bone
    ///   if ( s2 &lt;= 0.0f ) continue;                    // untouched, not blended by zero
    ///   s1 = 1.0 - s2;
    ///   QuaternionSlerp( q2[i], q1[i], s1, q3 );
    ///   pos1[i] = pos1[i] * s1 + pos2[i] * s2;
    /// </code>
    ///
    /// **Returns the base pose unchanged when there is nothing to do**, which is the common case —
    /// most entities have no layers and most gesture slots are empty — so a frame pays one branch
    /// rather than an allocation.
    ///
    /// **The rest pose fills a bone the base sequence did not override.** The base pose is a sparse
    /// list: a sequence that animates only the arms returns only arm bones. A layer weighted onto a
    /// bone the base left out has to blend against something, and the engine's <c>q1</c> holds the
    /// bind pose there because <c>InitPose</c> seeded it.
    ///
    /// **Reproduced:** <c>BONE_FIXED_ALIGNMENT</c>, which chooses <c>QuaternionSlerpNoAlign</c> over
    /// <c>QuaternionSlerp</c> in Valve's own <c>SlerpBones</c> (<c>bone_setup.cpp:1492</c>) — see the
    /// branch below, keyed on <see cref="StudioBoneFlags.FixedAlignment"/>. This was believed unread
    /// by this project's <c>.mdl</c> parser; it is read (<c>StudioBones</c> decodes bone flags at
    /// offset 160) and this method has used it since. **Measured on <c>tf2-2026-pub-pov-clean</c> at
    /// tick 14051: no model sets the flag** — 0 of 924 bones across 37 skinned models — so the branch
    /// is correct and currently unexercised by real content.
    /// </remarks>
    private IReadOnlyList<StudioBonePose> Accumulate(IReadOnlyList<StudioBonePose> basePose)
    {
        // The main sequence's own `SlerpBones`, or null when it is a copy (B740).
        PoseLayer? main = SequenceBlend?.Invoke(Sequence);

        if (Layers.Count == 0 && Locks.Count == 0 && main is null)
        {
            return basePose;
        }

        StudioBonePose[] result = _layered;
        bool locked = Locks.Count > 0 && IkChains.Count > 0;

        // **The accumulate split** (docs/measurements/2026-10-31-accumulate-parts.md): seed, lock capture, lock solve and
        // compose, each the gap between two stamps of one chain, so no tick lands in two of them. Each lock bracket starts at the stamp that
        // ended the step before it and its end stamp starts the next, so a pose without locks pays no extra read for them.
        long seedingAt = System.Diagnostics.Stopwatch.GetTimestamp();

        // **A dense base is copied, not re-expanded** (docs/measurements/2026-10-31-setup-bones-read.md §5). Valve's
        // `pos`/`q` are seeded once by `InitPose` and the main sequence lands in them (`bone_setup.cpp:1782`, `:2393`);
        // a base that already names every bone in order overwrites a whole seed, so seeding it first was work that
        // changed no bit. **Still a copy and not a view**: the first layer's sample reuses the workspace list this
        // base lives in, so the base has to leave it before any layer is sampled.
        ReadOnlySpan<StudioBonePose> dense = StudioPoseBlend.AsDense(basePose, result.Length);

        if (locked || dense.IsEmpty || main is not null)
        {
            SeedBind(result);
        }

        // **The MAIN sequence's bracket, and its "before" is the BIND pose** (B311). The engine's
        // first `AccumulatePose` runs on `pos`/`q` straight out of `InitPose`, so
        // `AddSequenceLocks` records where the chain ends in the rest skeleton — which is why a
        // locked sequence holds a foot at its bind position rather than at wherever the previous
        // frame left it. That is why the seed above stays whenever a lock will read it.
        _open.Clear();
        _target = result;
        _locals = 0;

        if (locked)
        {
            long capturingAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _seed += capturingAt - seedingAt;

            Bracket(0).Capture(Locks, IkChains, result, _buildMask);

            seedingAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _capture += seedingAt - capturingAt;
        }

        // The main sequence's own `pos2`, when its local layers must compose into it before it is blended in (B740).
        StudioBonePose[]? mainOwn = null;

        if (main is { } blend)
        {
            if (BaseLocal > 0)
            {
                // **`CalcPoseSingle` into `pos2`, `AddLocalLayers( pos2 )`, THEN `SlerpBones`** (`bone_setup.cpp:2436-2440`):
                // with weights that are not a copy, the local layers land in the sequence's own pose and are weighed with
                // it. Seeded as `CalcAnimation` seeds a bone the sample does not name: identity for a delta, else the bind.
                mainOwn = Scratch(_locals);

                if (dense.IsEmpty)
                {
                    if (blend.Delta)
                    {
                        SeedIdentity(mainOwn);
                    }
                    else
                    {
                        SeedBind(mainOwn);
                    }
                }

                Overlay(basePose, dense, mainOwn);
            }
            else
            {
                // **Composed onto the bind as `SlerpBones` at weight 1 composes it** (B740): skipped at or below zero,
                // slerped from the bind by a partial weight, added for a delta.
                ComposeLayer(blend, 1f, basePose, result);
            }
        }
        else
        {
            Overlay(basePose, dense, result);
        }

        long seededAt = System.Diagnostics.Stopwatch.GetTimestamp();
        _seed += seededAt - seedingAt;

        // **The main sequence's bracket stays OPEN over its own autolayers** (B625): `AccumulatePose` runs
        // `AddLocalLayers` and `AddSequenceLayers` before `SolveSequenceLocks` (`bone_setup.cpp:2439`, `:2449`,
        // `:2451-2454`), and those are the first `BaseNested` layers.
        //
        // **The main sequence's local layers compose straight onto `result`** (B634) when its blend is a copy, because
        // then `result` IS its own `pos2`: `SlerpBones` at the literal 1.0 (`c_baseanimating.cpp:1986`). Otherwise they
        // compose into `mainOwn`, which closes after the last of them by the main sequence's own blend (B740) — inside
        // the lock bracket, as `SlerpBones` precedes `SolveSequenceLocks`.
        if (locked)
        {
            _open.Add(new OpenScope(BaseNested - 1, result, Locks, null));
        }

        if (mainOwn is not null && main is { } mainBlend)
        {
            _open.Add(new OpenScope(BaseLocal - 1, mainOwn, null, new OwnPose(result, mainBlend, 1f)));
            _locals++;
            _target = mainOwn;
        }

        long last = CloseBrackets(-1, seededAt);

        int skipThrough = -1;

        // **Indexed, not `foreach`** (the setup-bones read's M6): `Layers` is an interface, so a `foreach` boxed an
        // enumerator per build, and the sample loop below one per weighted layer — 21.4 a rebuild on f12 (2026-10-31).
        //
        // **An index loop cannot detect a list changed under it, as a `foreach` would have thrown; nothing can change it.**
        // `Layers` and `IkErrors` are refilled in place only by the scene's `BuildBlend`, which runs from this entity's own
        // `BeforeBuild` at the top of its `SetupBones`, once a frame, and for the threaded pre-pass's roots on the calling
        // thread before the fork: `EntityModelSetPrePoseTests.Instances_ThreadedPrePass_RunsEveryRootsFirstBlendOnTheCallerBeforeTheFork`.
        for (int index = 0; index < Layers.Count; index++)
        {
            PoseLayer layer = Layers[index];

            // **A weight-0 layer's local subtree is not accumulated** (B634): it would compose into the layer's own `pos2`,
            // which `SlerpBones` at 0 then discards (`bone_setup.cpp:2440`, `if (s2 <= 0.0f) continue;`), so the result is
            // Valve's. Brackets that close inside the range still close.
            if (index <= skipThrough)
            {
                last = CloseBrackets(index, last);
                continue;
            }

            // **No weight test on the bracket** (B626). A layer reaching here at weight 0 is an autolayer whose window
            // computed zero, and `AddSequenceLayers` accumulates it regardless (`bone_setup.cpp:2209`): `AccumulatePose`
            // only clamps (`:2408`), so its capture and solve run and its nested layers sit inside them. An OVERLAY at zero
            // never gets here — `if (fWeight > 0)` is at the overlay walk (`c_baseanimatingoverlay.cpp:356`), which the
            // scene side keeps.
            float weight = MathF.Min(1f, layer.Weight);

            // **Each layer is its own `AccumulatePose`, so each carries its own lock bracket**
            // (B311). This is the case TF2 actually ships: every one of the 814 locking sequences
            // under `models/player/` is an aim matrix or an attack stand, and the aim matrices
            // arrive here as autolayers. Their "before" is the pose as the previous layers left it,
            // not the bind pose — which is what the engine's `pos`/`q` hold at that point.
            bool holds = layer.Locks is { Count: > 0 } && IkChains.Count > 0;

            // Where this layer composes: the accumulator, or the own pose of the local layer it sits under (B634).
            StudioBonePose[] target = _target;

            long sampledAt = System.Diagnostics.Stopwatch.GetTimestamp();

            if (holds)
            {
                Bracket(_open.Count).Capture(layer.Locks!, IkChains, target, _buildMask);
                _open.Add(new OpenScope(index + Math.Max(0, layer.Nested), target, layer.Locks, null));

                long capturedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _capture += capturedAt - sampledAt;
                sampledAt = capturedAt;
            }

            // The first `Local` of the `Nested` layers are this one's `AddLocalLayers` subtree; a count past `Nested` is
            // malformed and held to it, so the subtree cannot outlive the bracket that encloses it.
            int local = Math.Clamp(layer.Local, 0, Math.Max(0, layer.Nested));

            // **A zero weight composes nothing, so it is not sampled**: `SlerpBones` skips every bone on
            // `if (s2 <= 0.0f) continue;`, so Valve's `CalcPoseSingle` there is work whose result is discarded.
            if (weight <= 0f)
            {
                skipThrough = index + local;
                last = CloseBrackets(index, sampledAt);
                continue;
            }

            IReadOnlyList<StudioBonePose> sampled =
                _animation(layer.Sequence, layer.Cycle, PoseValues);

            long composingAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _layerSampling += composingAt - sampledAt;
            _layerSamples++;

            // **A layer with a local pass gets a pose of its own** (B634), Valve's `pos2`: `InitPose` (`bone_setup.cpp:2433`),
            // `CalcPoseSingle` into it (`:2436`), then `AddLocalLayers` composes the next `local` layers there (`:2439`). The
            // scope closes after them, and only then is the pose blended in at this layer's weight (`:2440`).
            if (local > 0)
            {
                StudioBonePose[] own = Scratch(_locals);
                ReadOnlySpan<StudioBonePose> whole = StudioPoseBlend.AsDense(sampled, own.Length);

                // **What a bone the sample does not name holds**: `CalcAnimation` writes every weighted bone, the bind
                // pose for an ordinary animation and identity for a delta one — `q.Init( 0, 0, 0, 1 ); pos.Init( 0, 0, 0 )`
                // under `if (animdesc.flags & STUDIO_DELTA)` (`bone_setup.cpp:1110-1121`). A bone weighted 0 keeps
                // `InitPose`'s bind, and the blend never reads it. Keyed on the SEQUENCE's delta bit, which every
                // shipped local sequence shares with its animation (none is delta: `sequence-flags`, 2026-11-01).
                if (whole.IsEmpty)
                {
                    if (layer.Delta)
                    {
                        SeedIdentity(own);
                    }
                    else
                    {
                        SeedBind(own);
                    }
                }

                Overlay(sampled, whole, own);

                _open.Add(new OpenScope(index + local, own, null, new OwnPose(target, layer, weight)));
                _locals++;
                _target = own;

                long ownAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _seed += ownAt - composingAt;
                last = CloseBrackets(index, ownAt);
                continue;
            }

            ComposeLayer(layer, weight, sampled, target);

            long composedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _compose += composedAt - composingAt;

            // `if (seqdesc.numiklocks) seq_ik.SolveSequenceLocks( seqdesc, pos, q );` — the closing half, after the layer
            // AND everything nested in it has been composed: this layer's own if it nests nothing, and its ancestors'
            // when it is the last of their subtrees.
            last = CloseBrackets(index, composedAt);
        }

        // A bracket whose nesting ran past the list — a `BaseNested` with no layers to enclose, or a malformed count —
        // still closes, because its capture ran.
        CloseBrackets(int.MaxValue, last);

        return result;
    }

    /// <summary><c>SlerpBones</c> (<c>bone_setup.cpp:1373</c>): a layer's sample composed onto a pose at the layer's weight.</summary>
    /// <param name="layer">The layer.</param>
    /// <param name="weight">Its weight, already clamped to one.</param>
    /// <param name="sampled">Its sample, sparse or dense.</param>
    /// <param name="result">The pose it composes onto, in place.</param>
    /// <remarks>
    /// **A `STUDIO_WORLD` sequence is blended in world space** (B741): `SlerpBones` returns through `WorldSpaceSlerp`
    /// before any per-bone work (<c>:1391-1395</c>), which needs the whole skeleton. A dense sample is passed as it is; a
    /// sparse one is laid over what `CalcAnimation` gives an unnamed bone, the identity for a delta animation and, as
    /// <see cref="WorldSpaceBlend"/> notes, *interpolated* the bind otherwise.
    /// </remarks>
    private void ComposeLayer(in PoseLayer layer, float weight, IReadOnlyList<StudioBonePose> sampled, StudioBonePose[] result)
    {
        if (layer.World)
        {
            if (weight > 0f && layer.BoneWeights is { } weights)
            {
                WorldSpaceBlend.Slerp(_bones, _buildMask, result, WholeOf(layer, sampled), weights, weight, _worldBlend);
            }

            return;
        }

        for (int entry = 0; entry < sampled.Count; entry++)
        {
            ComposeBone(layer, weight, sampled[entry], result);
        }
    }

    /// <summary>One bone of <c>SlerpBones</c>: a layer's value composed onto a pose at the layer's weight.</summary>
    /// <param name="layer">The layer, for its per-bone weights and its delta flags.</param>
    /// <param name="weight">Its weight, already clamped to one.</param>
    /// <param name="over">The layer's value for one bone.</param>
    /// <param name="result">The pose it composes onto, in place.</param>
    private void ComposeBone(in PoseLayer layer, float weight, in StudioBonePose over, StudioBonePose[] result)
    {
        int bone = over.Bone;

        // Stryker disable all : the condition spans two lines, so 'disable once' cannot
        // reach it (measured). A mutant that empties the guard body leaves 'weights'
        // unassigned below (CS0165), and Safe Mode then drops every mutation in this
        // method — B410.
        if (bone < 0 || bone >= result.Length ||
            layer.BoneWeights is not { } weights || bone >= weights.Count)
        {
            return;
        }

        // Stryker restore all

        float s2 = weight * weights[bone];

        // **`s2` is not clamped**: `SlerpBones` clamps the layer's `s` to one (`bone_setup.cpp:1386-1389`), which the
        // callers do, and multiplies it by the bone's weight unclamped (`:1418`, `:1426`), so a weight above one
        // extrapolates (B740 review).
        if (s2 <= 0f)
        {
            return;
        }

        StudioBonePose under = result[bone];

        // **A delta layer ADDS; it does not blend toward** (B284). `SlerpBones` splits on
        // the sequence's `STUDIO_DELTA` before it does anything else
        // (`bone_setup.cpp:1434`):
        //
        //     if ( seqdesc.flags & STUDIO_POST ) QuaternionMA( q1[i], s2, q2[i], q1[i] );
        //     else                               QuaternionSM( s2, q2[i], q1[i], q1[i] );
        //     pos1[i] = pos1[i] + pos2[i] * s2;
        //
        // **Every TF2 player gesture takes this branch**, measured on `scout.mdl`:
        // `PRIMARY_reload_start` and `jumpland_primary` both carry the delta bit on the
        // sequence AND on the animation behind it. Slerping toward one instead replaces the
        // skeleton with a difference — which is not a pose at all — and lays the player
        // flat on the ground.
        if (layer.Delta)
        {
            result[bone] = new StudioBonePose(
                bone,
                (under.Position.X + (over.Position.X * s2),
                 under.Position.Y + (over.Position.Y * s2),
                 under.Position.Z + (over.Position.Z * s2)),
                layer.Post
                    ? StudioBones.ScaleAfter(under.Rotation, s2, over.Rotation)
                    : StudioBones.ScaleBefore(s2, over.Rotation, under.Rotation));

            return;
        }

        float s1 = 1f - s2;

        // **`BONE_FIXED_ALIGNMENT` picks the blend that does NOT re-align** (B292):
        //
        //     if ( pStudioHdr->boneFlags(i) & BONE_FIXED_ALIGNMENT )
        //         QuaternionSlerpNoAlign( q2[i], q1[i], s1, q3 );
        //     else
        //         QuaternionSlerp( q2[i], q1[i], s1, q3 );
        //
        // (`bone_setup.cpp:1492`). Aligning negates the target when it points the long way
        // round, which is normally what keeps a limb from swinging through the body — but
        // on a bone the animator has declared constrained, that negation flips it out of
        // its authored range instead.
        //
        // **Valve's argument order is kept — layer first, base second, at `s1` — in both forms.**
        // `SlerpNoAlign`'s antipodal arm builds a perpendicular out of its SECOND argument, so the
        // other order would change the result in exactly the case the flag exists for. The
        // aligning form is not symmetric either (B629): `QuaternionAlign` may negate the SECOND
        // argument, so swapping the pair can flip the result's sign, which later sums of
        // quaternions carry, and the trigonometry rounds differently at `s1` than at `s2`.
        result[bone] = new StudioBonePose(
            bone,
            ((under.Position.X * s1) + (over.Position.X * s2),
             (under.Position.Y * s1) + (over.Position.Y * s2),
             (under.Position.Z * s1) + (over.Position.Z * s2)),
            (_bones[bone].Flags & StudioBoneFlags.FixedAlignment) != 0
                ? StudioBones.SlerpNoAlign(over.Rotation, under.Rotation, s1)
                : StudioBones.Slerp(over.Rotation, under.Rotation, s1));
    }

    /// <summary>Closes every open scope that ends at or before a layer, innermost first.</summary>
    /// <param name="index">The layer just accumulated; −1 for the base.</param>
    /// <param name="from">The stamp the last span ended at, where the first close's span begins.</param>
    /// <returns>The stamp the last close ended at, or <paramref name="from"/> when none ran.</returns>
    /// <remarks>
    /// **Innermost first is the engine's order** (B625): a nested `AccumulatePose` returns, solving its own locks, before
    /// its parent reaches `SolveSequenceLocks` (<c>bone_setup.cpp:2449-2454</c>). Each solve uses the bracket at its own
    /// depth, which holds that sequence's capture and no other, and solves the pose it captured on.
    ///
    /// **A local scope closes by blending its own pose in** (B634): `SlerpBones( q, pos, …, q2, pos2, flWeight )`
    /// (<c>bone_setup.cpp:2440</c>) after `AddLocalLayers` has run, and before the same sequence's non-local autolayers and
    /// its own solve — which LIFO gives, because its bracket was opened before its pose was sampled. Every close is stamped
    /// from the end of the span before it, so no tick is counted in two parts: a solve in `solve`, a blend in `compose`.
    /// </remarks>
    private long CloseBrackets(int index, long from)
    {
        while (_open.Count > 0 && _open[^1].Close <= index)
        {
            OpenScope scope = _open[^1];
            _open.RemoveAt(_open.Count - 1);

            if (scope.Own is { } own)
            {
                _locals--;
                _target = own.Into;

                ComposeLayer(own.Layer, own.Weight, scope.On, own.Into);

                long blendedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _compose += blendedAt - from;
                from = blendedAt;
            }
            else if (scope.Locks is { } locks)
            {
                Bracket(_open.Count).Solve(locks, IkChains, scope.On);

                long solvedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _solve += solvedAt - from;
                from = solvedAt;
            }
        }

        return from;
    }

    /// <summary>How many times a pose was seeded from the bind pose, counted where it is seeded (B243).</summary>
    /// <remarks>
    /// The witness that a dense pose skips the seed. It counted the skeleton's list reads until B587 took the bones off
    /// the list; an array read is not observable, so the seed is counted where it runs.
    /// </remarks>
    internal int RestSeeds { get; private set; }

    /// <summary>Writes the bind pose into every bone — <c>InitPose</c>.</summary>
    private void SeedBind(StudioBonePose[] onto)
    {
        RestSeeds++;

        for (int bone = 0; bone < _bones.Length; bone++)
        {
            onto[bone] = new StudioBonePose(bone, _bones[bone].Position, _bones[bone].Rotation);
        }
    }

    /// <summary>Writes the identity into every bone — what `CalcAnimation` gives a delta animation's unnamed bone.</summary>
    private static void SeedIdentity(StudioBonePose[] onto)
    {
        for (int bone = 0; bone < onto.Length; bone++)
        {
            onto[bone] = new StudioBonePose(bone, (0f, 0f, 0f), (0f, 0f, 0f, 1f));
        }
    }

    /// <summary>Writes a sampled pose over a whole one: copied when it is dense, entry by entry when it is sparse.</summary>
    /// <param name="pose">The sample.</param>
    /// <param name="dense">The sample as a span when it already names every bone in order, else empty.</param>
    /// <param name="onto">The pose written.</param>
    private static void Overlay(IReadOnlyList<StudioBonePose> pose, ReadOnlySpan<StudioBonePose> dense, StudioBonePose[] onto)
    {
        if (!dense.IsEmpty)
        {
            dense.CopyTo(onto);
            return;
        }

        for (int entry = 0; entry < pose.Count; entry++)
        {
            StudioBonePose moved = pose[entry];

            if (moved.Bone >= 0 && moved.Bone < onto.Length)
            {
                onto[moved.Bone] = moved;
            }
        }
    }

    /// <summary>A world layer's sample over every bone: itself when dense, else laid over its unnamed bones' value.</summary>
    private IReadOnlyList<StudioBonePose> WholeOf(in PoseLayer layer, IReadOnlyList<StudioBonePose> sampled)
    {
        ReadOnlySpan<StudioBonePose> dense = StudioPoseBlend.AsDense(sampled, _bones.Length);

        if (!dense.IsEmpty)
        {
            return sampled;
        }

        _worldLayer ??= new StudioBonePose[_bones.Length];

        if (layer.Delta)
        {
            SeedIdentity(_worldLayer);
        }
        else
        {
            SeedBind(_worldLayer);
        }

        Overlay(sampled, dense, _worldLayer);

        return _worldLayer;
    }

    /// <summary>A sparse world layer's whole sample, kept so a steady state allocates nothing.</summary>
    private StudioBonePose[]? _worldLayer;

    /// <summary>`WorldSpaceSlerp`'s three matrix pools, kept for the same reason.</summary>
    private readonly WorldSpaceBlend.Workspace _worldBlend = new();

    /// <summary>The own pose of a local scope at one depth, made the first time a scope that deep opens (B634).</summary>
    /// <remarks>One per depth because local scopes nest, and kept, so a steady state allocates nothing.</remarks>
    private StudioBonePose[] Scratch(int depth)
    {
        while (_scratch.Count <= depth)
        {
            _scratch.Add(new StudioBonePose[_bones.Length]);
        }

        return _scratch[depth];
    }

    /// <summary>The bone a procedural barrel spin overwrites, or -1 when there is none.</summary>
    /// <remarks>
    /// **Resolved by NAME upstream**, because the engine does: `m_iBarrelBone = LookupBone("barrel")`
    /// (<c>tf_weapon_minigun.cpp:1048</c>), `LookupBone("procedural_chamber")` for the grenade
    /// launcher (<c>tf_weapon_grenadelauncher.cpp:602</c>). An index rather than a name here so this
    /// layer does no string work per frame.
    /// </remarks>
    public int BarrelBone { get; set; } = -1;

    /// <summary>The rotation that bone is given, replacing whatever the animation put there.</summary>
    /// <remarks>
    /// **A rotation rather than an angle, so this layer knows nothing about weapons.** Which bone
    /// spins and how fast is <c>MinigunBarrel</c>'s business in the scene layer; what happens here
    /// is that one bone's rotation is overwritten, which is a fact about posing.
    /// </remarks>
    public (float X, float Y, float Z, float W) BarrelRotation { get; set; } = (0f, 0f, 0f, 1f);

    /// <summary>How many times this pose has actually WRITTEN a barrel rotation into a bone.</summary>
    /// <remarks>
    /// **Counted where the write happens, because a count kept upstream measures intent** (B243).
    /// `EntityModels` knew it had a minigun and a bone index and counted that; breaking the write
    /// itself left every assertion green, which a sabotage found. This is the same shape as
    /// <c>AppliedLocks</c> for the IK bracket: the number the caller reports is carried out of the
    /// code that did the work, never recomputed beside it.
    /// </remarks>
    public int SpunBarrels { get; private set; }

    /// <summary>`pos[0]`, and `q[0]` if it turns it, as a class's own `BuildTransformations` writes them before its base's (`teleport_vortex.cpp:447-479`, B1399).</summary>
    public ((float X, float Y, float Z) At, (float X, float Y, float Z, float W)? Turn)? Root { get; set; }

    /// <summary>Bends bones by the entity's controller values — <c>CalcBoneAdj</c>.</summary>
    /// <param name="pose">The pose so far.</param>
    /// <returns>The pose with the controllers applied.</returns>
    /// <remarks>
    /// **<c>bone_setup.cpp:2462</c>**, and the whole of it:
    ///
    /// <code>
    ///   i = pbonecontroller->inputfield;
    ///   value = controllers[i];
    ///   if (value &lt; 0) value = 0;
    ///   if (value &gt; 1.0) value = 1.0;
    ///   value = (1.0 - value) * pbonecontroller->start + value * pbonecontroller->end;
    ///   switch(pbonecontroller->type &amp; STUDIO_TYPES)
    ///   {
    ///   case STUDIO_XR: a0.Init( value * (M_PI / 180.0), 0, 0 ); AngleQuaternion( a0, q0 );
    ///                   QuaternionSM( 1.0, q0, q[k], q[k] ); break;
    ///   ...
    ///   case STUDIO_X:  pos[k].x += value; break;
    ///   }
    /// </code>
    ///
    /// **A rotation is in DEGREES and a translation is in units**, which the engine shows by
    /// converting only the former. Scaling both the same way would rotate a bone by a fraction of a
    /// degree or slide it fifty units.
    ///
    /// **The rotation composes with `QuaternionSM` at weight one**, which is the same additive
    /// composition a delta layer uses — the controller turns the bone FROM where the animation left
    /// it rather than replacing it.
    ///
    /// **Returns the pose untouched when there is nothing to do**, which is almost every entity:
    /// a model with no controllers, or a demo that never sent a value.
    /// </remarks>
    /// <summary>Overwrites the barrel bone's rotation, as the weapon's override does.</summary>
    /// <remarks>
    /// **An ASSIGNMENT, not a composition**, which is the whole character of this step:
    /// `AngleQuaternion( RadianEuler( 0, 0, m_flBarrelAngle ), q[m_iBarrelBone] )` writes over
    /// whatever `fire_loop` animated onto that bone. Composing instead would add the spin to an
    /// already-spinning barrel and double its rate while firing.
    ///
    /// **The engine writes the bone whether or not the animation listed it.** `q[]` is the whole
    /// array by then, seeded by `InitPose`, so a sparse pose that omits the barrel still has to gain
    /// it here — dropping it would leave the barrel at its bind rotation exactly when the model has
    /// nothing to say about it, which is idle: the case a viewer looks at most.
    ///
    /// **No bone-mask test, because the override has none.** `CalcBoneAdj` checks
    /// <c>boneFlags(k) &amp; boneMask</c> and this does not; adding one would be our economy rather
    /// than Valve's, and `docs/memory/a-budget-rule-must-not-gate-a-correctness-rule.md` records
    /// what that costs.
    /// </remarks>
    private IReadOnlyList<StudioBonePose> SpinBarrel(IReadOnlyList<StudioBonePose> pose)
    {
        if (BarrelBone < 0 || BarrelBone >= _bones.Length)
        {
            return pose;
        }

        SpunBarrels++;

        return Overwritten(pose, BarrelBone, null, BarrelRotation);
    }

    /// <summary>A pose with one bone's place, rotation or both written over, whether or not the pose listed it.</summary>
    private List<StudioBonePose> Overwritten(
        IReadOnlyList<StudioBonePose> pose, int bone, (float X, float Y, float Z)? at, (float X, float Y, float Z, float W)? turn)
    {
        List<StudioBonePose> written = new(pose.Count + 1);
        bool wrote = false;

        for (int entry = 0; entry < pose.Count; entry++)
        {
            StudioBonePose moved = pose[entry];

            if (moved.Bone == bone)
            {
                moved = new StudioBonePose(bone, at ?? moved.Position, turn ?? moved.Rotation);
                wrote = true;
            }

            written.Add(moved);
        }

        if (!wrote)
        {
            written.Add(new StudioBonePose(bone, at ?? _bones[bone].Position, turn ?? _bones[bone].Rotation));
        }

        return written;
    }

    private IReadOnlyList<StudioBonePose> Adjust(IReadOnlyList<StudioBonePose> pose)
    {
        if (Controllers.Count == 0 || BoneControllers.Count == 0)
        {
            return pose;
        }

        StudioBonePose[] adjusted = _adjusted;

        // A dense pose is copied rather than re-expanded, as in `Accumulate`: `CalcBoneAdj` works in place on the
        // dense `pos`/`q` (`bone_setup.cpp:2462`), and seeding under a pose that names every bone changes no bit.
        ReadOnlySpan<StudioBonePose> dense = DenseOf(pose);

        if (!dense.IsEmpty)
        {
            dense.CopyTo(adjusted);
        }
        else
        {
            SeedBind(adjusted);

            for (int entry = 0; entry < pose.Count; entry++)
            {
                StudioBonePose moved = pose[entry];

                if (moved.Bone >= 0 && moved.Bone < adjusted.Length)
                {
                    adjusted[moved.Bone] = moved;
                }
            }
        }

        bool touched = false;

        for (int at = 0; at < Controllers.Count; at++)
        {
            StudioBoneController controller = Controllers[at];
            int bone = controller.Bone;

            if (bone < 0 || bone >= adjusted.Length ||
                controller.InputField < 0 || controller.InputField >= BoneControllers.Count)
            {
                continue;
            }

            // **`if (pStudioHdr->boneFlags( k ) & boneMask)`** (`bone_setup.cpp:2480`), which wraps
            // the whole body of the engine's loop — a bone outside the mask does not even have its
            // lerp computed. Production asks for `BONE_USED_BY_ANYTHING`, so this rejects a bone
            // used by no hitbox, no attachment and no vertex at any LOD.
            //
            // **Every one of those flags reads "bone (or CHILD) is used by"**, so such a bone has no
            // descendant used by anything either and bending it was already invisible. This is
            // Valve's economy rather than Valve's correctness — and it becomes correctness the
            // moment a caller asks for a mask narrower than everything.
            if ((_bones[bone].Flags & StudioBoneFlags.UsedByAnything) == 0)
            {
                continue;
            }

            float value = controller.Value(BoneControllers[controller.InputField]);

            StudioBonePose current = adjusted[bone];

            (float X, float Y, float Z) position = current.Position;
            (float X, float Y, float Z, float W) rotation = current.Rotation;

            switch (controller.Axis)
            {
                case StudioBoneController.TranslateX:
                    position.X += value;
                    break;

                case StudioBoneController.TranslateY:
                    position.Y += value;
                    break;

                case StudioBoneController.TranslateZ:
                    position.Z += value;
                    break;

                case StudioBoneController.RotateX:
                    rotation = StudioBones.ScaleBefore(
                        1f, StudioAnimation.FromEulerRadians(Radians(value), 0f, 0f), rotation);
                    break;

                case StudioBoneController.RotateY:
                    rotation = StudioBones.ScaleBefore(
                        1f, StudioAnimation.FromEulerRadians(0f, Radians(value), 0f), rotation);
                    break;

                case StudioBoneController.RotateZ:
                    rotation = StudioBones.ScaleBefore(
                        1f, StudioAnimation.FromEulerRadians(0f, 0f, Radians(value)), rotation);
                    break;

                default:
                    continue;
            }

            adjusted[bone] = new StudioBonePose(bone, position, rotation);
            touched = true;
        }

        return touched ? adjusted : pose;
    }

    /// <summary>A pose's entries when it is dense, without re-scanning the two arrays this class keeps dense itself.</summary>
    /// <param name="pose">The pose so far.</param>
    /// <returns>The entries, one per bone in order, or empty when the pose is any other shape.</returns>
    /// <remarks>
    /// **<see cref="_layered"/> and <see cref="_adjusted"/> are dense by construction.** Each is first filled whole -
    /// seeded per bone or copied from a dense pose - and every later write lands at index <c>bone</c> with
    /// <c>Bone == bone</c>: the overlay writes <c>moved</c> at <c>moved.Bone</c>, a layer and a controller build
    /// <c>new StudioBonePose(bone, …)</c>, and <c>IkLocks.Solve</c> writes <c>pose[bone] with { … }</c> or
    /// <c>new StudioBonePose(bone, …)</c>. Asking <see cref="StudioPoseBlend.AsDense"/> about them would only re-prove
    /// that; any other list, a barrel's or the workspace's, is asked.
    /// </remarks>
    private ReadOnlySpan<StudioBonePose> DenseOf(IReadOnlyList<StudioBonePose> pose)
    {
        // Stryker disable once Logical : a cost branch no output can tell apart - with `&&` neither array is recognised, so each is scanned by AsDense, which answers its own storage: the same bits and the same bone reads, only slower. The Boolean negation stays live: it hands a list to the cast and fails
        if (ReferenceEquals(pose, _layered) || ReferenceEquals(pose, _adjusted))
        {
            return (StudioBonePose[])pose;
        }

        return StudioPoseBlend.AsDense(pose, _bones.Length);
    }

    /// <summary>Degrees as radians, which is the engine's <c>value * (M_PI / 180.0)</c>.</summary>
    /// <param name="degrees">The controller's value.</param>
    /// <returns>The same angle in radians.</returns>
    private static float Radians(float degrees) => degrees * (MathF.PI / 180f);

    /// <summary>Runs a bone's spring physics over the matrix the concatenate produced.</summary>
    /// <param name="bone">Which bone.</param>
    /// <param name="destination">The bone's matrix, read as the goal and written as the result.</param>
    /// <remarks>
    /// **On <see cref="RealTime"/>, not on the build's time** (B615): `BuildJiggleTransformations( i,
    /// gpGlobals->realtime, … )` (<c>c_baseanimating.cpp:1586</c>), so a paused, slowed or rewound demo keeps its springs
    /// on the wall clock.
    ///
    /// **The gate is Valve's PAIR** (<c>c_baseanimating.cpp:1545</c>):
    /// <c>(boneFlags(i) &amp; BONE_ALWAYS_PROCEDURAL) &amp;&amp; (pBone-&gt;proctype &amp;
    /// STUDIO_PROC_JIGGLE)</c>. <see cref="StudioJiggleBones.Read"/> applies the second half, so a
    /// bone that is procedural by some other rule reads back null and falls through unchanged —
    /// which is what the engine does too, since `CalcProceduralBone` handles those four earlier and
    /// they never reach this branch.
    ///
    /// **Returns before doing anything when the model carries no jiggle bone at all**, which is
    /// almost every model: 22 of 379 bones on a real map, and most of those on two cosmetics.
    ///
    /// **Not reproduced: the parent's unscale**, and it is provably inert here rather than merely
    /// believed to be. Valve divides a parent matrix out by its own scale before building the goal
    /// so a big-head effect does not inflate the chain hanging off it (<c>:1567</c>), under a guard
    /// that only fires when that matrix is actually scaled:
    ///
    /// <code>
    ///   float fScale = Square( parentMX[0][0] ) + Square( parentMX[1][0] ) + Square( parentMX[2][0] );
    ///   if ( fScale > Square( 1.0001f ) ) { … MatrixScaleBy( 1/sqrt(fScale), parentMX ); }
    /// </code>
    ///
    /// **Checked: nothing in this project scales a bone matrix.** `m_flModelScale` is applied at the
    /// ENTITY transform, alongside position and angles, so every bone matrix reaching here is
    /// unscaled and `fScale` is one. The branch would run and do nothing.
    ///
    /// **What would make it reachable is `BuildBigHeadTransformations`** (`c_tf_player.cpp:8482`),
    /// a per-BONE scale that TF2 runs on every player build from `m_flHeadScale` — a networked
    /// field present in the send tables of every demo checked, decoded by nothing here and applied
    /// by nothing here (B312). At its default of 1 it too is inert, which is why no measurement has
    /// ever shown its absence.
    /// </remarks>
    private void Jiggle(int bone, float[] destination)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'model'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (JiggleSource is not { } model)
        {
            return;
        }

        if ((_bones[bone].Flags & StudioBoneFlags.AlwaysProcedural) == 0)
        {
            return;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'jiggle'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (StudioJiggleBones.Read(model, bone) is not { } jiggle)
        {
            return;
        }

        _jiggle ??= new JiggleBones();

        _jiggle.Build(
            bone,
            (float)RealTime,
            jiggle,
            destination,
            destination,

            // `this->ShouldFlipViewModel()` (`c_baseanimating.cpp:1586`), B515.
            flipped: Flipped,
            held: HoldsJiggle,
            jumps: JiggleJumps,
            pause: JigglePause);
    }

    /// <summary>Runs a bone's <c>STUDIO_PROC_QUATINTERP</c> rule, if it has one.</summary>
    /// <param name="bone">The bone being built.</param>
    /// <param name="into">The bones built so far, for the control and the two parents.</param>
    /// <param name="destination">The bone's world matrix, overwritten when the rule applies.</param>
    /// <remarks>
    /// **The control bone must already be built**, which is Valve's own assumption rather than one
    /// added here: `CalcProceduralBone` reads `bonetoworld.GetBone( pProc->control )` from inside
    /// the same forward walk. On TF2's player models the control is `bip_hand_L`/`bip_hand_R` and
    /// the driven bone is `hlp_forearm_L`/`hlp_forearm_R`, which the bone order satisfies.
    ///
    /// **A control that is the ROOT is refused rather than reproduced.** The engine's `bonematrix`
    /// is uninitialised on that path and concatenated anyway (`bone_setup.cpp:4709, 4769`), so there
    /// is no behaviour to copy — this leaves the bone at its animated transform. Measured
    /// unreachable on every model that carries the rule (B317): each control has a parent.
    /// </remarks>
    private void QuatInterp(int bone, BoneAccessor into, float[] destination)
    {
        // **The flag first, because it is the most selective test on the hottest loop.** Measured
        // on `serveme-627619-stv-2026-08-07`: 22 of 540 bones are procedural at all, so this one
        // comparison turns away 96% of the work before anything else is touched.
        if ((_bones[bone].Flags & StudioBoneFlags.AlwaysProcedural) == 0)
        {
            return;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'model'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (JiggleSource is not { } model)
        {
            return;
        }

        int parent = _bones[bone].Parent;

        if (parent < 0)
        {
            return;
        }

        // **Cached, because this is per bone per frame and the read allocates.** The rule is a
        // property of the MODEL and cannot change while a skeleton lives, so re-parsing it every
        // frame would be work proportional to nothing.
        if (!_quatInterp.TryGetValue(bone, out StudioQuatInterp? rule))
        {
            rule = StudioQuatInterp.Read(model, bone);
            _quatInterp[bone] = rule;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'driven'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (rule is not { } driven)
        {
            return;
        }

        int controlParent = _bones[driven.Control].Parent;

        if (controlParent < 0)
        {
            return;
        }

        Span<float> was = stackalloc float[12];

        destination.CopyTo(was);

        QuatInterpBones.Build(
            driven,
            into.Bone(driven.Control),
            into.Bone(controlParent),
            into.Bone(parent),
            destination);

        QuatInterpBonesBuilt++;

        QuatInterpFurthestMove =
            MathF.Max(QuatInterpFurthestMove, QuatInterpBones.Moved(was, destination));
    }

    /// <summary>The furthest any rule has moved a bone from where the animation had put it.</summary>
    /// <remarks>
    /// **The count says the rule RAN; this says it MATTERED.** A rule whose triggers happened to
    /// reproduce the animated pose would score a full count and change nothing on screen, which is
    /// the distinction `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#it-ran-and-it-mattered-are-two-claims` exists for — and the
    /// same pair `IkLocks` reports as applied-versus-moved.
    /// </remarks>
    public float QuatInterpFurthestMove { get; private set; }

    /// <summary>How many bones this skeleton has posed by a quaternion-interpolation rule.</summary>
    /// <remarks>
    /// **Counted where the work happens, not derived from how many bones declare the rule.** A
    /// count computed by a second route is free to be right while the code does nothing, which is
    /// the fault `docs/memory/instrument-bugs-outnumber-decoder-bugs.md` collects — and the wiring
    /// test asserts on this rather than on a model's declaration for exactly that reason.
    /// </remarks>
    public int QuatInterpBonesBuilt { get; private set; }

    /// <summary>Each bone's rule, parsed once. A null value means "asked, and it has none".</summary>
    private readonly Dictionary<int, StudioQuatInterp?> _quatInterp = [];

    /// <summary>The model bytes a jiggle bone's parameters are read from, or null for none.</summary>
    /// <remarks>
    /// **The ROOT model's**, because `pProcedure()` is an offset from the bone structure and the
    /// bones being posed are the root model's. An included animation model has its own bone table
    /// and its own offsets, and reading one against the other lands on arbitrary bytes.
    /// </remarks>
    /// <remarks>
    /// **Assign this from an expression that is already nullable, never from a `byte[]` conditional
    /// with a `null` arm** (B333). `byte[]` converts implicitly to `ReadOnlyMemory&lt;byte&gt;`, so
    /// such a conditional decides its own type as `byte[]` and lifts the RESULT — which turns a
    /// null array into <c>Empty</c>, a perfectly present value. `EntityModels` set this with exactly
    /// that shape, so both `is not { } model` guards in this file were dead: a skinned model
    /// carrying no models at all arrived here as a present, zero-byte one.
    ///
    /// Nothing was visibly wrong, because `StudioJiggleBones.Read` is total and answers null for a
    /// span too short to describe itself — the guard's job was being done one call further on, by
    /// accident, and would stop being done the moment that reader gained a fixture it could parse.
    ///
    /// `byte[]?` would make the mistake inexpressible, which is what
    /// `docs/memory/nullable-pattern-on-a-struct-is-dead-code.md` recommends, and CA1819 forbids an
    /// array property. So the type stays and the ASSIGNMENT carries the burden.
    /// </remarks>
    public ReadOnlyMemory<byte>? JiggleSource { get; set; }

    /// <summary>`gpGlobals->realtime`: the wall clock, in seconds, which jiggle bones step on (B615).</summary>
    /// <remarks>
    /// **Not the build's time.** `C_BaseAnimating::BuildTransformations` hands `BuildJiggleTransformations` the real time
    /// (`c_baseanimating.cpp:1586`), which pause, demo speed and a seek leave running. Set per frame by whoever poses
    /// the entity; zero until then.
    /// </remarks>
    public double RealTime { get; set; }

    /// <summary>Whether the viewer is paused, which holds every jiggle bone where it is (D279, above Valve; B912).</summary>
    /// <remarks>Set per frame beside <see cref="RealTime"/>; never by a pause recorded in the demo, which TF2 plays through.</remarks>
    public bool HoldsJiggle { get; set; }

    /// <summary>The transport's count of jumps: a held jiggle bone re-seeds after one (D279 review 3).</summary>
    public int JiggleJumps { get; set; }

    /// <summary>Which of the viewer's pauses a held build is in: a held jiggle bone's first build in a new one (D279 review 4).</summary>
    public int JigglePause { get; set; }

    /// <summary>How many of this entity's bones the spring simulation has actually run on.</summary>
    /// <remarks>
    /// **Carried from where the work happened, not recomputed** (B243). A count built by asking the
    /// model how many bones carry the flag would be a second reading of the model and would report
    /// the same number whether or not `Jiggle` was ever reached — which is exactly the wiring
    /// question worth asking, since the reader, the flag and the simulation were all correct in
    /// isolation and none of that says production calls them.
    /// </remarks>
    public int JigglingBones => _jiggle?.Simulated ?? 0;

    /// <summary>The spring state, created on the first jiggle bone this entity actually has.</summary>
    /// <remarks>
    /// **Lazily, exactly as the engine does it** — `if (!m_pJiggleBones) m_pJiggleBones = new
    /// CJiggleBones;` inside the branch (`c_baseanimating.cpp:1580`). Most entities have no jiggle
    /// bone and allocate nothing.
    /// </remarks>
    private JiggleBones? _jiggle;

    /// <summary>Scratch for the controller pass, allocated once per entity.</summary>
    private readonly StudioBonePose[] _adjusted;

    /// <summary>The entity transform as a span, copied only when it is not already an array.</summary>
    /// <remarks>
    /// A <c>float[]</c> passes through without allocating, which is what every caller on the draw
    /// path supplies. The copy exists so the property can take any list, and it costs twelve floats
    /// on a path nobody hot uses.
    /// </remarks>
    private ReadOnlySpan<float> AsSpan(IReadOnlyList<float> placement)
    {
        if (placement is float[] array)
        {
            return array;
        }

        for (int cell = 0; cell < 12; cell++)
        {
            _placement[cell] = placement[cell];
        }

        return _placement;
    }

    /// <summary>Scratch for the entity transform when it arrives as something other than an array.</summary>
    private readonly float[] _placement = new float[12];
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// What `C_BaseAnimating::OnNewModel` reads of a model, from the installed game's files, for the build (B870).
/// </summary>
/// <param name="readFile">Opens a game file by path; null when absent.</param>
/// <param name="weapons">
/// The install's <see cref="IWeaponModelFacts"/>, which this reader cannot answer from a model file (B873); null for none,
/// the no-install answer: no model, no prop, the hook's value unchanged.
/// </param>
/// <remarks>
/// **The studio header alone, with what it includes**: the pose parameters merged across the base model and its
/// `$includemodel`s in group order (`StudioPoseParameterMerge`), `STUDIOHDR_FLAGS_STATIC_PROP`, and each merged sequence's
/// `STUDIO_LOOPING`. The same reads `PropModels` makes when it loads a model to draw, without the geometry. Cached per path:
/// a match sets a few hundred models tens of thousands of times.
/// </remarks>
public sealed class StudioModelFacts(
    Func<string, byte[]?> readFile, IWeaponModelFacts? weapons = null) : IModelFacts
{
    /// <summary>
    /// The reader these facts open files through — the install's archives, or a level's pakfile ahead of them: an
    /// instrument, so a caller can say which facts a decode read without comparing objects.
    /// </summary>
    public Func<string, byte[]?> Reader => readFile;

    /// <summary>These facts for a demo of an older TF2: the same files, their animations numbered as they were then (B380).</summary>
    /// <param name="order">A model's list of that time by its path, null for one that did not differ; null for a demo of today's.</param>
    /// <returns>Facts with a cache of their own; these ones for null.</returns>
    public StudioModelFacts NumberedAs(Func<string, IReadOnlyList<EraSequence>?>? order) =>
        order is null ? this : new StudioModelFacts(readFile, weapons) { SequenceOrder = order };

    private Func<string, IReadOnlyList<EraSequence>?>? SequenceOrder { get; init; }

    /// <summary>The per-path header cache.</summary>
    private ConcurrentDictionary<string, ModelFacts?> Cache { get; } = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question) => weapons?.WeaponWorldModel(question);

    /// <inheritdoc/>
    public string? CreatedViewModel(WeaponModelQuestion question) => weapons?.CreatedViewModel(question);

    /// <inheritdoc/>
    public string? TauntProp(int tauntItem, int playerClass) => weapons?.TauntProp(tauntItem, playerClass);

    /// <inheritdoc/>
    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources) =>
        weapons?.AttributeHook(attributeClass, value, sources) ?? value;

    /// <inheritdoc/>
    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) =>
        weapons?.HalloweenOrFullMoon(serverConVar, mapHolidayType) ?? false;

    /// <inheritdoc/>
    public int LoadoutSlot(int item, int playerClass) => weapons?.LoadoutSlot(item, playerClass) ?? 0;

    /// <inheritdoc/>
    public string? EyeGlow(int effect, int count, int team) => weapons?.EyeGlow(effect, count, team);

    /// <inheritdoc/>
    public ModelFacts? FactsOf(string modelPath)
    {
        if (Cache.TryGetValue(modelPath, out ModelFacts? known))
        {
            return known;
        }

        try
        {
            return Cache.GetOrAdd(modelPath, readFile(modelPath) is { } root ? Read(root, SequenceOrder?.Invoke(modelPath)) : null);
        }
        catch (Exception failure) when (failure is InvalidDataException or IOException)
        {
            // Not a studio model this reader can load, or a file the archives could not read (`PropModels.Find` catches the
            // same pair): no facts, which the build treats as unknown for a `.mdl` (B873). One bad file must not stop the
            // demo opening; the viewer reports it when it loads it to draw. **Cached either way** (B870 review 4): an
            // uncached read failure let two reads of the same bytes disagree, and re-read a bad
            // archive entry on every update that set the model.
            return Cache.GetOrAdd(modelPath, value: null);
        }
    }

    /// <summary>
    /// Each merged sequence's events, read once: a player's animations and their events live in the model his includes, so
    /// his own file declares none.
    /// </summary>
    private static Func<int, IReadOnlyList<StudioEvent>> EventsOf(
        StudioSequenceTable table, List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups)
    {
        IReadOnlyList<StudioEvent>[] events = new IReadOnlyList<StudioEvent>[table.Count];
        for (int sequence = 0; sequence < events.Length; sequence++)
        {
            events[sequence] = table.At(sequence) is { } where &&
                where.Group < groups.Count &&
                where.Local < groups[where.Group].Sequences.Count
                    ? groups[where.Group].Sequences[where.Local].FiredEvents
                    : [];
        }

        return sequence => (uint)sequence < (uint)events.Length ? events[sequence] : [];
    }

    /// <summary>
    /// `Studio_FindAttachment` plus one over the root model's own attachments, the ones the model is drawn with: TF2's
    /// animation includes declare none.
    /// </summary>
    private static Func<string, int> AttachmentsOf(byte[] root)
    {
        string[] names = [.. StudioAttachment.Read(root).Select(attachment => attachment.Name)];
        return name => Array.FindIndex(names, declared => string.Equals(declared, name, StringComparison.OrdinalIgnoreCase)) + 1;
    }

    /// <summary>Each merged sequence's fade, read once so the cache holds no model file.</summary>
    private static Func<int, SequenceFade> FadesOf(
        List<byte[]> files, StudioSequenceTable table, List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups)
    {
        SequenceFade[] fades =
            [.. Enumerable.Range(0, table.Count).Select(sequence => StudioSequenceFade.Of(files, table, groups, sequence))];

        return sequence => (uint)sequence < (uint)fades.Length ? fades[sequence] : default;
    }

    private ModelFacts Read(byte[] root, IReadOnlyList<EraSequence>? era)
    {
        StudioModelInfo model = StudioModel.Read(root);

        List<byte[]> files = Files(root);
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
            [.. files.Select((file, group) => (group, StudioSequences.Read(file)))];

        StudioSequenceTable table = StudioSequenceTable.Merge(groups).InOrderOf(groups, era);

        (IReadOnlyList<StudioPoseParameter> pose, IReadOnlyList<IReadOnlyList<int>> masterPose) =
            StudioPoseParameterMerge.Merge([.. files.Select(file => StudioSequences.PoseParameters(file))]);

        bool[] looping = LoopingFlags(table, groups);
        StudioRates rates = new(files, table, groups, pose, masterPose);

        // An activity by the name the demo's TF2 had for it, where the animation in that place answers to another today (B1041): the recorder's own
        // `SendWeaponAnim( ACT_VM_PRIMARYATTACK )` of a flamethrower that is read as today's hands, whose fire is `ACT_PRIMARY_VM_PRIMARYATTACK`.
        // One whose animation is gone altogether is number 0's, as its number is (`InOrderOf`).
        Dictionary<string, string> renamed = new(StringComparer.OrdinalIgnoreCase);
        for (int at = 0; at < (era?.Count ?? 0); at++)
        {
            if (era![at].Activity is { Length: > 0 } old && rates.ForActivity(old) < 0 && rates.ActivityOf(at) is { Length: > 0 } today)
            {
                renamed.TryAdd(old, today);
            }
        }

        string Named(string activity) => renamed.GetValueOrDefault(activity, activity);

        // **The root header's controllers alone** (B876): `CStudioHdr::numbonecontrollers` and `pBonecontroller` read the
        // model's own `studiohdr_t`, not its includes.
        return new ModelFacts([.. pose.Select(parameter => parameter.Loop != 0f)], model.IsStaticProp, AsPlayed(looping))
        {
            BoneControllers =
            [
                .. StudioBoneControllers.Read(root).Select(
                    controller => new ModelBoneController(controller.Type, controller.Start, controller.End, controller.InputField)),
            ],
            SequenceLooping = AsWritten(looping),
            SequenceCycleRate = rates.SequenceCycleRate,
            PoseParameters = [.. pose.Select(parameter => new ModelPoseParameter(parameter.Name, parameter.Start, parameter.End, parameter.Loop))],
            SequenceCount = table.Count,
            SequenceActivity = rates.ActivityOf,
            SelectWeightedSequence = (activity, playing, roll) => rates.SelectWeightedSequence(Named(activity), playing, roll),
            ActivityTotalWeight = activity => rates.ActivityTotalWeight(Named(activity)),
            DeclaresActivity = activity => rates.ForActivity(Named(activity)) >= 0,
            SequenceGroundSpeed = rates.GroundSpeed,
            LookupSequence = rates.Find,
            SequenceDuration = rates.SequenceDuration,
            SequenceEvents = EventsOf(table, groups),
            SequenceFade = FadesOf(files, table, groups),
            FindBodygroup = model.FindBodygroup,
            SetBodygroup = (group, value, body) => model.WithBodygroup(body, group, value),
            LookupAttachment = AttachmentsOf(root),
            AttachmentCount = StudioAttachment.Read(root).Count,
            Effects = StudioModelEffects.Read(StudioModel.KeyValueText(root).Span),
            FindTransitionSequence = StudioTransitions.Read(files, table, StudioModelGroups.Read(root).Count > 0).FindTransitionSequence,
        };
    }

    /// <summary>The merged model's sequences and blend grids, with each animation's rate read once instead of its bytes.</summary>
    /// <remarks>
    /// **The scene's `Studio_CPS` and `GetSequenceCycleRate`, inherited, not a copy** (B876 session 5e). The sequences and
    /// pose parameters are kept because the rate blends by the pose drawn; the model files are not, so a cached model holds
    /// one float per animation rather than its animation data.
    /// </remarks>
    internal sealed record StudioRates : StudioMergedModel
    {
        private readonly float[][] _rates;

        /// <summary>Each animation's travel over one whole cycle, read once, for <see cref="BlendGroundSpeed"/>.</summary>
        private readonly (float X, float Y, float Z, float Yaw)?[][] _travel;

        public StudioRates(
            List<byte[]> files,
            StudioSequenceTable table,
            List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups,
            IReadOnlyList<StudioPoseParameter> pose,
            IReadOnlyList<IReadOnlyList<int>> masterPose)
            : base([.. files.Select(_ => Array.Empty<byte>())], table, groups, pose, masterPose)
        {
            _rates =
            [
                .. files.Select(file => Enumerable.Range(0, StudioAnimation.Count(file))
                    .Select(animation => StudioAnimation.CyclesPerSecond(file, animation))
                    .ToArray()),
            ];
            _travel =
            [
                .. files.Select(file => Enumerable.Range(0, StudioAnimation.Count(file))
                    .Select(animation => StudioMotion.Position(file, animation, 1f))
                    .ToArray()),
            ];
        }

        protected override float AnimationCyclesPerSecond(int group, int animation) =>
            animation >= 0 && animation < _rates[group].Length ? _rates[group][animation] : 0f;

        protected override float BlendGroundSpeed(int group, IReadOnlyList<(int Animation, float Weight)> blend) =>
            StudioMotion.GroundSpeed(
                blend,
                (Rates: _rates[group], Travel: _travel[group]),
                static (held, animation) => animation >= 0 && animation < held.Rates.Length ? held.Rates[animation] : 0f,
                static (held, animation) => animation >= 0 && animation < held.Travel.Length ? held.Travel[animation] : null);
    }

    /// <summary>`IsSequenceLooping( hdr, sequence )` as written: false out of range (`game/shared/animation.cpp:572-580`, B876).</summary>
    internal static Func<int, bool> AsWritten(bool[] looping) =>
        sequence => sequence >= 0 && sequence < looping.Length && looping[sequence];

    /// <summary>
    /// The merged pose parameters <see cref="FactsOf"/> reads its loop flags from — names, ranges and loops — for an
    /// instrument comparing two models (the `vision-poses` probe, B873 review 8, item 8); null without the file.
    /// </summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>The parameters, in the merged order.</returns>
    public IReadOnlyList<StudioPoseParameter>? PoseParametersOf(string modelPath) =>
        readFile(modelPath) is { } root ? MergedPoseParameters(Files(root)) : null;

    /// <summary>The root model and the `$includemodel`s it reads, in group order.</summary>
    private List<byte[]> Files(byte[] root) => [root, .. StudioModelGroups.Read(root).Select(Include).OfType<byte[]>()];

    private static IReadOnlyList<StudioPoseParameter> MergedPoseParameters(List<byte[]> files) =>
        StudioPoseParameterMerge.Merge([.. files.Select(file => StudioSequences.PoseParameters(file))]).Item1;

    /// <summary>An `$includemodel`'s bytes, or null when it cannot be read — skipped as `PropModels.Find` skips it (B870 review 5).</summary>
    /// <remarks>
    /// One unreadable include drops that file and keeps the root and the others, as the draw path does; a failure here
    /// must not make the whole model "no facts" while the viewer draws it from the same files.
    /// </remarks>
    private byte[]? Include(string path)
    {
        try
        {
            return readFile(path);
        }
        catch (IOException)
        {
            // The draw path logs the same file when it loads the model (`PropModels.Find`); here it is one include fewer.
            return null;
        }
    }

    /// <summary>One flag per merged sequence, so the cache holds a bool each rather than every parsed sequence.</summary>
    /// <remarks>
    /// **Its own method so the returned delegate closes over the array alone** (B870 review 3, Sonnet): two lambdas in one
    /// scope share one closure object, which kept the table and every include's sequences alive per cached model.
    /// </remarks>
    internal static bool[] LoopingFlags(
        StudioSequenceTable table, List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups)
    {
        bool[] looping = new bool[table.Count];

        for (int sequence = 0; sequence < looping.Length; sequence++)
        {
            looping[sequence] = table.At(sequence) is { } where &&
                where.Group < groups.Count &&
                where.Local < groups[where.Group].Sequences.Count &&
                groups[where.Group].Sequences[where.Local].Loops;
        }

        return looping;
    }

    /// <summary>
    /// `IsSequenceLooping( GetSequence() )` of the sequence the model PLAYS — 0 for one out of range
    /// (`c_baseanimating.cpp:1967-1970`), as `PropModels.SkinnedModel.Played` answers it.
    /// </summary>
    internal static Func<int, bool> AsPlayed(bool[] looping) =>
        sequence => looping.Length > 0 && looping[sequence >= 0 && sequence < looping.Length ? sequence : 0];
}

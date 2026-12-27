using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using static Tf2DemoSalvage.Content.Assets.StudioLayout;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// The other models a model borrows its animations from.
/// </summary>
/// <remarks>
/// **A TF2 player model carries almost none of its own animation.** Measured: scout.mdl declares
/// 306 sequences and two local animations of one frame each — the reference pose that stands it
/// upright, and nothing more. The 1,012 animations it actually plays are in
/// <c>scout_animations.mdl</c>, five megabytes of it, named here.
///
/// <c>studiohdr_t.numincludemodels</c> at 336 and <c>includemodelindex</c> at 340, entries of
/// eight bytes: a label index and a name index, both relative to the entry. The offsets are
/// counted from <c>studio.h</c>'s published field order and anchored on <c>numbodyparts</c> at
/// 232, which this project had already verified against real files — and a health pack reporting
/// zero includes is the control that says they are not landing on arbitrary data.
/// </remarks>
public static class StudioModelGroups
{
    /// <summary>Most models one may include, as a guard against a malformed header.</summary>
    private const int MaximumGroups = StudioReaderLimits.IncludedModels;

    /// <summary>Reads the paths of the models this one includes.</summary>
    /// <param name="file">The <c>.mdl</c>'s bytes.</param>
    /// <returns>The paths in declaration order, which is the order their sequences merge in.</returns>
    public static IReadOnlyList<string> Read(ReadOnlyMemory<byte> file)
    {
        ReadOnlySpan<byte> bytes = file.Span;

        if (bytes.Length < HeaderIncludeIndexOffset + 4)
        {
            return [];
        }

        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderIncludeCountOffset..]);
        int at = BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderIncludeIndexOffset..]);

        if (count <= 0 || count > MaximumGroups)
        {
            return [];
        }

        if (at < 0 || (long)at + ((long)count * ModelGroupStride) > bytes.Length)
        {
            return [];
        }

        List<string> paths = new(count);

        for (int index = 0; index < count; index++)
        {
            int entry = at + (index * ModelGroupStride);

            string name = StudioStrings.At(
                bytes, entry + BinaryPrimitives.ReadInt32LittleEndian(bytes[(entry + ModelGroupNameOffset)..]));

            if (name.Length > 0)
            {
                // Backslashes, because the tools that wrote these ran on Windows and the archives
                // are keyed with forward slashes.
                paths.Add(name.Replace('\\', '/'));
            }
        }

        return paths;
    }
}

/// <summary>
/// One model's sequences merged with those of the models it includes.
/// </summary>
/// <remarks>
/// **This is what a demo's <c>m_nSequence</c> actually indexes.** The engine builds a
/// <c>virtualmodel_t</c> whose sequence list spans the base model and every model it includes, and
/// <c>AppendSequences</c> (<c>public/studio_virtualmodel.cpp:142</c>) merges them **by label**:
/// the base model's sequences first, then each included model contributes only those whose names
/// are not already present.
///
/// Merging by name rather than concatenating is the part that matters. An animation model
/// re-declares sequences the base model already has, so concatenating would shift every later
/// index and resolve a demo's sequence number to the wrong animation from that point on.
///
/// **A virtual sequence resolves to a group and a local sequence**, and that group's own model
/// holds both the sequence description and the animation it names — so the virtual ANIMATION list
/// never has to be built, which is most of the complexity avoided.
/// </remarks>
public sealed class StudioSequenceTable
{
    private readonly List<(int Group, int Local)> _entries;

    private StudioSequenceTable(List<(int Group, int Local)> entries) => _entries = entries;

    /// <summary>How many sequences the merged list holds.</summary>
    public int Count => _entries.Count;

    /// <summary>Merges several models' sequences the way the engine does.</summary>
    /// <param name="groups">Each model's group number and its own sequences, base model first.</param>
    /// <returns>The merged table.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="groups"/> is null.</exception>
    public static StudioSequenceTable Merge(
        IReadOnlyList<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        List<(int Group, int Local)> entries = [];
        List<bool> declared = [];
        Dictionary<string, int> byLabel = new(StringComparer.OrdinalIgnoreCase);

        foreach ((int group, IReadOnlyList<StudioSequence> sequences) in groups)
        {
            for (int local = 0; local < sequences.Count; local++)
            {
                StudioSequence sequence = sequences[local];

                // An unnamed sequence cannot be matched by name, so it is kept rather than folded
                // into whatever other unnamed one came first.
                // Stryker disable once : removing TryGetValue leaves 'already' undeclared at lines below, CS0165
                if (sequence.Label.Length == 0 ||
                    !byLabel.TryGetValue(sequence.Label, out int already))
                {
                    if (sequence.Label.Length > 0)
                    {
                        byLabel[sequence.Label] = entries.Count;
                    }

                    entries.Add((group, local));
                    declared.Add(sequence.IsForwardDeclaration);
                    continue;
                }

                // **A forward declaration is replaced, not skipped.** A player model holds the
                // NAME of every sequence it can play and an empty animation behind it; the real
                // one arrives with an included animation model. Valve replaces in place so the
                // index does not move - a demo's sequence number has to keep meaning the same
                // thing - and skips only when what is already there is real.
                if (!declared[already])
                {
                    continue;
                }

                entries[already] = (group, local);
                declared[already] = sequence.IsForwardDeclaration;
            }
        }

        return new StudioSequenceTable(entries);
    }

    /// <summary>The same sequences, numbered as an older TF2 numbered them (B380, D160).</summary>
    /// <param name="groups">The groups this table was merged from.</param>
    /// <param name="era">The model's list in that TF2, number by number; null for one that did not differ, which is this table.</param>
    /// <returns>The table: the old list's numbers first, then what today's model has beside, of activities the old list has not.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="groups"/> is null.</exception>
    /// <remarks>
    /// **A demo's number is an index into the model the recording client loaded**, and the engine resolves it against whatever model it has. So the
    /// model is put in the demo's order where it is loaded, and everything that holds a number (the demo's updates, the client's own prediction, a
    /// lookup by name) means the same animation by it. Translating the demo's numbers instead left the readers that come before the translation, and
    /// those that write a number of their own, in the other order.
    ///
    /// **By label, then by activity** where the label is gone: the melee `swing` became `swing_a` to `swing_c`, and the activity is what the server
    /// asked for (`SendWeaponAnim( ACT_VM_HITCENTER )`). The engine picks among several of one activity by weighted random; this takes the first. A
    /// number whose animation is gone plays the old list's number 0 (today's, when that is gone too), our choice after what the engine does with a number past the model's last
    /// (`SetSequence( 0 )`, `c_baseanimating.cpp:1967-1970`).
    /// </remarks>
    public StudioSequenceTable InOrderOf(
        IReadOnlyList<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups, IReadOnlyList<EraSequence>? era)
    {
        ArgumentNullException.ThrowIfNull(groups);

        if (era is null || _entries.Count == 0)
        {
            return this;
        }

        (int Group, int Local)?[] found = IsOfThatTime()
            ? [.. era.Select((_, number) => At(number))]
            : [.. era.Select(Today)];
        (int Group, int Local) first = found.FirstOrDefault() ?? _entries[0];
        List<(int Group, int Local)> entries = [.. found.Select(place => place ?? first)];
        HashSet<(int Group, int Local)> named = [.. entries];

        // Another of an activity the old list has would be picked among them by chance (`SelectWeightedSequence`), and that TF2 had it not.
        // By today's name too, where the old animation answers to another now (B1041).
        HashSet<string> acts = era.Select(static old => old.Activity).Concat(entries.Select(entry => Sequence(entry).Activity))
            .Where(static activity => activity.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        entries.AddRange(_entries.Where(entry => !named.Contains(entry) && !acts.Contains(Sequence(entry).Activity)));
        return new StudioSequenceTable(entries);

        // A user's old copy of the flamethrower or the machete (D303) is already in the list's order, under names of its own (`swing_b`): their lists
        // are written with the names of the hands that stand in for them today, and by activity alone its second swing was its first (B1070).
        // One with more animations than the list, of a later year, is in its order as far as the list goes.
        bool IsOfThatTime() =>
            _entries.Zip(era).All(pair => string.Equals(Sequence(pair.First).Activity, pair.Second.Activity, StringComparison.OrdinalIgnoreCase))
            && !_entries.Exists(entry => era.Any(old => string.Equals(old.Label, Sequence(entry).Label, StringComparison.OrdinalIgnoreCase)));

        (int Group, int Local)? Today(EraSequence old)
        {
            int at = _entries.FindIndex(entry => old.Label.Length > 0 && string.Equals(Sequence(entry).Label, old.Label, StringComparison.OrdinalIgnoreCase));

            if (at < 0)
            {
                at = _entries.FindIndex(entry => old.Activity.Length > 0 && string.Equals(Sequence(entry).Activity, old.Activity, StringComparison.OrdinalIgnoreCase));
            }

            return at < 0 ? null : _entries[at];
        }

        StudioSequence Sequence((int Group, int Local) entry) => groups[entry.Group].Sequences[entry.Local];
    }

    /// <summary>Which model and which of its own sequences a virtual sequence number means.</summary>
    /// <param name="sequence">The number a demo networked.</param>
    /// <returns>The group and its local sequence index, or <c>null</c> when out of range.</returns>
    /// <remarks>
    /// **Null rather than a fallback.** A demo can name a sequence a later game version added, and
    /// answering with some other animation would play convincing motion that never happened. A number of an older list whose
    /// animation is gone is in range, and was settled where the list was ordered (<see cref="InOrderOf"/>).
    /// </remarks>
    public (int Group, int Local)? At(int sequence) =>
        sequence >= 0 && sequence < _entries.Count ? _entries[sequence] : null;
}

/// <summary>One sequence of an older TF2's model: its label and its activity (B380).</summary>
/// <param name="Label">The sequence's name, which is what it is matched to today by.</param>
/// <param name="Activity">Its activity, or empty: the fallback key when the label is gone today.</param>
public readonly record struct EraSequence(string Label, string Activity);

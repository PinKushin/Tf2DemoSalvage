using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What <c>GetInterpolationInfo</c> answers: the pair, the spline's third sample, and whether the answer
/// is settled (B370).
/// </summary>
/// <param name="Older">The entry at or before the target.</param>
/// <param name="Newer">Its later neighbour, or the same entry when the value holds.</param>
/// <param name="Oldest">The entry before <paramref name="Older"/>, for the spline.</param>
/// <param name="NoMoreChanges">
/// The engine's <c>pNoMoreChanges</c> — that a rising current time cannot change this answer, so the
/// entity leaves the interpolation list until an update re-adds it (<c>interpolatedvar.h:832</c> and
/// <c>:865</c>).
///
/// **This is the whole of the engine's scheduling, and it is why this project's was a divergence.** The
/// engine never predicts WHEN an answer will change. It interpolates every frame for everything on
/// <c>g_InterpolationList</c> and drops an entity when its own history says nothing more is coming —
/// `if ( bNoMoreChanges ) RemoveFromInterpolationList()` (<c>c_baseanimating.cpp:4478</c>) — and a later
/// update puts it back through `PostDataUpdate`. Predicting boundary ticks instead is a second mechanism
/// that has to agree with the sampler, and measured on granary it disagreed on 2.9% of ticks, by up to
/// 12.47 units.
/// </param>
public readonly record struct Bracketing(int Older, int Newer, int Oldest, bool NoMoreChanges);

/// <summary>A `Reset()` a history did not store (B878): the tick it ran at, the entries before it, and the value it seeded.</summary>
/// <param name="Time">Its `curtime` — the arrival of the update that reset.</param>
/// <param name="Seed">The newest entry received by then; every entry after it arrived after the reset.</param>
/// <param name="Values">
/// `m_pValue` when it ran — the update's NETWORKED value, which is not always an entry: a cycle latches only when the
/// animation time changed (`c_baseentity.cpp:2583`), and `Reset()` seeds whatever was just unpacked
/// (`interpolatedvar.h:745`).
/// </param>
/// <param name="Stamp">
/// Its <c>curtime</c> on the stamp axis, where that differs from the arrival (<see cref="ClientClock"/>, B880 review 10);
/// null for the arrival itself.
/// </param>
/// <param name="FirstLatched">
/// Whether the first update received at <paramref name="Time"/> latched (B891 review 14). Every update there resets (the
/// parity still differs from the setup's), so a later one's latch compared with the reset before it, not with the stored
/// head: the anchored copy's flag reads the stored history through that first latch only.
/// </param>
public readonly record struct HistoryAnchor(
    int Time, int Seed, ReadOnlyMemory<float> Values, int? Stamp = null, bool FirstLatched = true);

/// <summary>
/// One registered variable's interpolation history, appended and searched as the engine's is (B382).
/// </summary>
/// <remarks>
/// **This is `CInterpolatedVarArrayBase`, and the shape is the point.** The engine keeps one of these per
/// registered variable — origin, angles, cycle, pose parameters, every overlay layer — and
/// `OnLatchInterpolatedVariables` appends to each whose latch group fired
/// (<c>c_baseentity.cpp:2814</c>). This project kept ONE list of whole poses and tried to recover which
/// clock each entry belonged to, which is B382.
///
/// **An entry is <c>m_nMaxCount</c> floats and knows nothing about what they mean.** The engine stores
/// `Type m_pValue[m_nMaxCount]` and loops `for ( int i = 0; i &lt; m_nMaxCount; i++ )` in every operation;
/// naming the components here would need one type per variable group and make a third group cost a new
/// type rather than a new width. The values are held flat rather than as an array per entry because a
/// long recording appends tens of thousands of them.
///
/// **Entries are never collapsed.** `NoteChanged` calls `AddToHead` unconditionally
/// (<c>interpolatedvar.h:649</c>); its "differs/identical" result is a hint that lets the caller skip
/// interpolation work, never a reason to omit the entry. A door held open therefore leaves several
/// entries carrying the same position at different changetimes — which is exactly what gives the
/// Hermite spline a third sample equal to its second, so the curve leaves that position with no
/// incoming velocity.
///
/// **Nothing is pruned, and that is the one licensed difference.** The engine deletes with
/// `RemoveEntriesPreviousTo( currentTime - interpolation_amount - EXTRA_INTERPOLATION_HISTORY_STORED )`
/// at the end of `Interpolate()` (<c>interpolatedvar.h:1057</c>), keeping `Truncate( i + 3 )` — it can,
/// because a live client never seeks backwards. A viewer does, so the entries stay and the SEARCH is
/// bounded instead, by <c>arrivedBy</c> alone. The owner set that requirement: *"we
/// should be able to get valve parity there and still scrub and rewind the demo, we just have to make it
/// work in both directions."*
///
/// **After a delay rise the prune is visible, so it is answered too** (B860): the delayed target can fall below what the
/// earlier frames' cuts left, and <see cref="PrunedFloor"/> answers the oldest entry the engine would still hold.
/// </remarks>
public sealed class InterpolatedHistory
{
    private int _width;

    /// <summary>Each entry's changetime, in the caller's unit: whole ticks for a latch on the wire, frame seconds for one per frame.</summary>
    /// <remarks>
    /// **A float because the engine's changetime is a float TIME, not a tick** (B876 session 5g) — the size an int was, so a
    /// history copies no more than before (D217), and exact for whole ticks below 2^24 (70 hours at 66.7 ticks a second).
    /// The per-frame
    /// `LATCH_ANIMATION_VAR` latch stamps `GetLastChangeTime` = `GetAnimTime()` (`c_baseentity.cpp:5970-5972`), which the
    /// previous `FrameAdvance` set to that frame's `curtime` (`c_baseanimating.cpp:5525`). Comparisons that the engine
    /// makes with its `0.0001f` epsilon make it here too (<see cref="ChangeEpsilon"/>); on whole ticks it changes nothing.
    /// The scheduler's int answers (<see cref="HeadChangeTime"/>, <see cref="LatestChangeTime"/>,
    /// <see cref="PrunedFloor"/>) belong to tick histories, whose changetimes are whole.
    /// </remarks>
    private readonly List<float> _changeTimes = [];

    /// <summary>
    /// The engine's changetime epsilon, `0.0001f` (`interpolatedvar.h:711`, `:844`, `:851`, `:1393`).
    /// </summary>
    private const double ChangeEpsilon = 0.0001f;

    private readonly List<int> _received = [];

    private readonly List<float> _values = [];

    /// <summary>Where each entry's components START in <see cref="_values"/>.</summary>
    /// <remarks>
    /// **Carried rather than computed as <c>index * _width</c>, because the list is a MIXED stride**
    /// (B386). <see cref="SetMaxCount"/> moves the width and <see cref="Reset"/> deletes nothing, so a
    /// history that outlives a model change holds entries of two widths at once — which the engine
    /// never does, because its `ClearHistory()` throws the old ones away.
    ///
    /// A single stride was therefore right until the first width change and wrong for every entry
    /// after it, in one of two ways: past the end when the width GREW, which threw
    /// <c>ArgumentOutOfRangeException</c> out of <c>Slice</c> and killed a headless capture; and
    /// inside a neighbour's components when it SHRANK, which returned the wrong floats and said
    /// nothing. The second is why the fix is the offset and not a bounds check — a clamp turns the
    /// loud half into the silent one.
    ///
    /// An entry's STORED width is the distance to the next offset, so it needs no second list; the width it
    /// was appended UNDER is <see cref="_widths"/>, since an entry may store fewer (B870).
    /// </remarks>
    private readonly List<int> _offsets = [];

    /// <summary>For each entry, the history's width when it was appended — the engine's <c>m_nMaxCount</c> then (B870).</summary>
    /// <remarks>
    /// One generation shares it, because a width change is a wipe, so this is the width an interpolation over the entry
    /// runs: components past it are not interpolated, and the stored ones short of it read as zero.
    /// </remarks>
    private readonly List<byte> _widths = [];

    private readonly List<int> _generationStarts = [];

    /// <summary>For each entry, the tick a later append FLUSHED it, or <see cref="Never"/>.</summary>
    /// <remarks>
    /// **`bFlushNewer`, held as a bound rather than performed as a deletion** — see <see cref="Add"/>.
    /// </remarks>
    private readonly List<int> _flushedAt = [];

    /// <summary>The flush tick of an entry nothing has flushed.</summary>
    private const int Never = int.MaxValue;

    private bool[] _looping;

    private int _generation;

    private int _lastGeneration = -1;

    /// <summary>A history whose entries carry a fixed number of components.</summary>
    /// <param name="width">How many floats an entry holds — the engine's <c>m_nMaxCount</c>.</param>
    /// <remarks>
    /// **The width is per variable, and the engine's widths are the variables' own**: three for
    /// `m_iv_vecOrigin`, three for `m_iv_angRotation`, one for `m_iv_flCycle`, and for
    /// `m_iv_flPoseParameter` <c>MAXSTUDIOPOSEPARAM</c> until a model is set and **the model's own parameter count**
    /// after — `m_iv_flPoseParameter.SetMaxCount( hdr->GetNumPoseParameters() )` (<c>c_baseanimating.cpp:1124</c>), with
    /// entries storing a prefix (B870).
    /// Where this project merges two of them into one history it is because they share a latch group and
    /// therefore a changetime, and the risk entry carries the equivalence argument and what would falsify
    /// it.
    /// </remarks>
    /// <param name="storesPrefix">
    /// Whether an entry may store fewer components than the width, the rest reading as +0 — the pose-parameter history's
    /// shape (B870). Every other history keeps the exact-width check.
    /// </param>
    public InterpolatedHistory(int width, bool storesPrefix = false)
    {
        _width = Math.Max(1, width);
        _looping = new bool[_width];
        _storesPrefix = storesPrefix;
    }

    private readonly bool _storesPrefix;

    /// <summary>Resizes an entry, wiping the history when the width actually changes.</summary>
    /// <param name="newmax">The new component count.</param>
    /// <param name="at">The tick a wipe's replacement entries are stamped with.</param>
    /// <param name="values">The current value, which a wipe seeds the history with.</param>
    /// <remarks>
    /// **`SetMaxCount`, and the wipe is the engine's** (<c>interpolatedvar.h:1272</c>):
    ///
    /// <code>
    /// bool changed = ( newmax != m_nMaxCount ) ? true : false;
    /// newmax = MAX(1,newmax);        // BUGBUG: Support 0 length properly?
    /// m_nMaxCount = newmax;
    /// if ( changed )                 // Wipe everything any time this changes!!!
    /// {
    ///     … m_bLooping = new byte[m_nMaxCount]; memset( m_bLooping, 0, … );
    ///     Reset();
    /// }
    /// </code>
    ///
    /// **Called from `OnNewModel` and sized by the MODEL**, which is why a two-parameter sentry's history
    /// is two floats an entry and not twenty-four. Getting that wrong is not only wasteful, it is
    /// measurable: a width of <c>MAXSTUDIOPOSEPARAM</c> for every track put a corpus test host at 11 GB.
    ///
    /// **The looping flags are wiped with it**, which is the engine's order too — `SetLooping` is called
    /// per parameter immediately after, out of `Pose.loop != 0.0f` (<c>c_baseanimating.cpp:1130</c>), so
    /// anything set before a resize is deliberately discarded.
    ///
    /// **Note the engine's own bug, preserved.** `changed` is computed BEFORE the `MAX(1, …)` clamp, so
    /// asking for 0 when the width is already 1 reports a change and wipes the history. Kept, because a
    /// model with no pose parameters really does re-seed here.
    /// </remarks>
    /// <param name="stamp">The reset's <c>curtime</c> on the stamp axis, or null for <paramref name="at"/> (B880 review 10).</param>
    public void SetMaxCount(int newmax, int at, ReadOnlySpan<float> values, int? stamp = null)
    {
        bool changed = newmax != _width;

        _width = Math.Max(1, newmax);

        if (!changed)
        {
            return;
        }

        _looping = new bool[_width];

        Reset(at, values, stamp);
    }

    /// <summary>Starts the variable's life over, holding at the value it has now.</summary>
    /// <param name="at">The tick to stamp the replacement entries with — the engine's <c>curtime</c>.</param>
    /// <param name="values">The current value, which every replacement entry carries.</param>
    /// <remarks>
    /// **`Reset()`, and the interesting part is that it adds THREE** (<c>interpolatedvar.h:740</c>):
    ///
    /// <code>
    /// ClearHistory();
    /// if ( m_pValue )
    /// {
    ///     AddToHead( gpGlobals->curtime, m_pValue, false );
    ///     AddToHead( gpGlobals->curtime, m_pValue, false );
    ///     AddToHead( gpGlobals->curtime, m_pValue, false );
    ///     memcpy( m_LastNetworkedValue, m_pValue, m_nMaxCount * sizeof( Type ) );
    /// }
    /// </code>
    ///
    /// **Three, so that `oldest` is VALID but degenerate.** `GetInterpolationInfo` takes
    /// `oldestindex = i+1` and sets `m_bHermite` only on `dt2 > 0.0001f` (<c>:851</c>); three entries
    /// sharing one changetime make `dt2` zero, so the first blend after a reset is LINEAR. Two entries
    /// would give an invalid `oldest` and the same linear result; one would not bracket at all. The count
    /// is the mechanism, not a margin.
    ///
    /// **Nothing is deleted, because a viewer can scrub backwards and a client cannot** — the one licensed
    /// difference, applied here as it is to the prune. `ClearHistory` becomes a GENERATION boundary that
    /// <see cref="Bracket"/> will not walk back across, so a lookup answers exactly what the client's
    /// freshly-reset history would have held, and a scrub to before the reset still finds the old entries.
    /// </remarks>
    /// <param name="stamp">
    /// <c>curtime</c> on the stamp axis where it differs from the arrival — the engine's server clock (<see cref="ClientClock"/>,
    /// B880 review 10); null for <paramref name="at"/>.
    /// </param>
    public void Reset(int at, ReadOnlySpan<float> values, int? stamp = null)
    {
        _generation++;
        _resetStarts.Add(_changeTimes.Count);

        // **Three entries at one changetime, and they do NOT flush each other.** `Reset` passes
        // `bFlushNewer = false` where `NoteChanged` passes true (<c>interpolatedvar.h:745</c> against
        // <c>:649</c>) — which is the whole point: three entries sharing one changetime is exactly what a
        // flush would collapse, and it is what makes `dt2` zero and the first blend after a reset linear.
        // Routing these through the flushing path left ONE entry and destroyed the mechanism.
        for (int entry = 0; entry < ResetEntries; entry++)
        {
            Add(stamp ?? at, at, values, flushNewer: false);
        }
    }

    /// <summary>How many entries <see cref="Reset"/> seeds, which is Valve's three.</summary>
    private const int ResetEntries = 3;

    /// <summary>How many entries the history holds.</summary>
    public int Count => _changeTimes.Count;

    /// <summary>
    /// Drops entries received before <paramref name="cut"/>, keeping <paramref name="tail"/> of them (D217 step 3).
    /// </summary>
    /// <param name="cut">The earliest tick a later question can be asked at, less its lookback.</param>
    /// <param name="tail">How many entries before the cut to keep, for the spline's older samples.</param>
    /// <remarks>
    /// **Indices here are relative and that is safe**: <see cref="Bracketing"/> is produced and consumed within one call
    /// on the same history, never held across a trim. A generation that began before the cut starts at the first kept
    /// entry, which every answer at or after the cut already reaches no lower than.
    /// </remarks>
    internal void DropReceivedBefore(int cut, int tail)
    {
        int drop = DropCount(cut, tail);

        if (drop > 0)
        {
            RemoveOldest(drop);
        }

        _held = null;
    }

    /// <summary>
    /// Keeps, at the next trim at <paramref name="cut"/>, every entry the engine's list still held there too: from the first
    /// of its generation, unflushed by the cut, at or above <paramref name="floor"/> (B920 lead's review, the trim property
    /// test's seed 65). Every question about that trim's drop then answers it (<see cref="DropCount"/>).
    /// </summary>
    /// <param name="cut">The trim's cut.</param>
    /// <param name="floor">The lowest changetime the list held at the cut, its pruned floor over every variable.</param>
    /// <remarks>
    /// A later entry stamped below every kept one flushes them (`AddToHead`, <c>interpolatedvar.h:707-718</c>), and the
    /// spline's third sample is then the entry below it in the engine's list, which no prune had removed: a tail counted
    /// by arrival alone dropped it.
    /// </remarks>
    internal void HoldFrom(int cut, double floor) => _held = (cut, floor);

    /// <summary>The held floor <see cref="HoldFrom"/> set for the next trim, or null.</summary>
    private (int Cut, double Floor)? _held;

    /// <summary>
    /// The arrival of the oldest entry <see cref="DropReceivedBefore"/> would keep, or null for an empty history.
    /// </summary>
    /// <param name="cut">As <see cref="DropReceivedBefore"/>.</param>
    /// <param name="tail">As <see cref="DropReceivedBefore"/>.</param>
    /// <returns>That arrival tick.</returns>
    internal int? OldestKeptBy(int cut, int tail) =>
        _changeTimes.Count == 0 ? null : _received[Math.Max(0, DropCount(cut, tail))];

    /// <summary>
    /// Whether <see cref="DropReceivedBefore"/> would drop anything, and if so the entry a spline whose older sample is
    /// the first one kept reads as its third (B920 round 7): the newest older entry of that entry's run.
    /// </summary>
    /// <param name="cut">As <see cref="DropReceivedBefore"/>.</param>
    /// <param name="tail">As <see cref="DropReceivedBefore"/>.</param>
    /// <param name="previous">
    /// The anchor the last trim carried, which still stands when every entry dropped now was flushed and the run
    /// reaches the first entry (round 8, item 2).
    /// </param>
    /// <param name="before">That entry as an anchor, or null when the kept entry starts its run.</param>
    /// <returns>True when entries would be dropped.</returns>
    /// <remarks>
    /// An entry live at the trim is flushed later only by an append that flushes every live entry kept after it: an
    /// append flushes newest-first and stops at the first older changetime (<see cref="Add"/>). That append's
    /// changetime is then at or below the anchor's, below the cut, which sets the reader's floor. A changetime off the
    /// tick grid has no anchor (its time is an int).
    /// </remarks>
    internal bool DropsBefore(int cut, int tail, HistoryAnchor? previous, out HistoryAnchor? before)
    {
        int drop = DropCount(cut, tail);

        if (drop <= 0)
        {
            before = previous;
            return false;
        }

        // The previous trim's anchor is not judged again here: an append that flushed it flushed every kept entry too,
        // and is stamped below the cut, so the reader's floor drops the third sample then (`SmoothVelocityAt`,
        // B920 round 10).
        before = _generationStarts[drop] == 0 ? previous : null;

        // **Live now, not at the cut** (B920 round 9, the sweep): a window asks from its checkpoint on, after every
        // arrival the trim saw, so an entry a re-send flushed between the cut and the checkpoint is flushed for every
        // question.
        for (int index = drop - 1; index >= _generationStarts[drop]; index--)
        {
            if (_flushedAt[index] == Never)
            {
                double time = _changeTimes[index];
                before = Math.Floor(time) < time ? null : new HistoryAnchor((int)time, 0, ValuesAt(index).ToArray());
                break;
            }
        }

        return true;
    }

    // Nothing is received before `int.MinValue`, and `cut − 1` would wrap to `int.MaxValue` and drop all but the tail.
    private int DropCount(int cut, int tail)
    {
        int drop = cut == int.MinValue ? 0 : Math.Min(LastReceivedAtOrBefore(cut - 1) + 1 - tail, _changeTimes.Count - 1);
        int last = LastReceivedAtOrBefore(cut);

        // Every entry the engine's list still held at the cut is kept too (<see cref="HoldFrom"/>).
        for (int index = 0; _held is { } held && held.Cut == cut && last >= 0 && index < drop; index++)
        {
            if (_generationStarts[index] == _generationStarts[last] && _flushedAt[index] >= cut && _changeTimes[index] >= held.Floor)
            {
                return index;
            }
        }

        return drop;
    }

    /// <summary>`RemoveEntriesPreviousTo`: deletes what the engine's prune deletes, for a history appended live (B876 session 5g).</summary>
    /// <param name="time">The cut, `curtime − interpolation_amount − EXTRA_INTERPOLATION_HISTORY_STORED`.</param>
    /// <remarks>
    /// **The engine's, transcribed** (`interpolatedvar.h:782-795`): newest first, at the first entry older than the cut
    /// keep it and two more, `Truncate( i + 3 )`, and delete the rest. Only for a history that is never asked about an
    /// earlier moment — the per-frame latch, whose history a seek rebuilds (`NoteChanged` prunes it every latch,
    /// `:667`); a history read for a scrub keeps every entry and answers the bound (<see cref="PrunedFloor"/>). A flushed
    /// entry is not in the engine's list, so it is neither counted nor kept.
    /// **It allocates** (B920 round 4, item 6): each drop carries the dropped changes in three arrays of the entry's
    /// width (<see cref="CarryChangesAcross"/>), so a per-latch caller pays them every latch.
    /// </remarks>
    public void RemoveEntriesPreviousTo(double time)
    {
        int kept = -1;

        for (int index = _changeTimes.Count - 1; index >= 0; index--)
        {
            if (_flushedAt[index] != Never)
            {
                continue;
            }

            if (kept >= 0 || _changeTimes[index] < time)
            {
                if (kept < 0)
                {
                    kept = 0;
                }

                if (++kept == ResetEntries)
                {
                    RemoveOldest(index);
                    return;
                }
            }
        }
    }

    /// <summary>Deletes the first <paramref name="drop"/> entries.</summary>
    private void RemoveOldest(int drop)
    {
        if (drop <= 0)
        {
            return;
        }

        int values = _offsets[drop];

        // The shift and the clear together under the memo's lock, so no memoized read can rebuild from the old indices
        // between them (B860 review 18, Sonnet); other readers are kept off by the build order, not by this (review 19).
        lock (_memoLock)
        {
            CarryChangesAcross(drop);
            _changeTimes.RemoveRange(0, drop);
            _received.RemoveRange(0, drop);
            _flushedAt.RemoveRange(0, drop);
            _offsets.RemoveRange(0, drop);
            _widths.RemoveRange(0, drop);
            _generationStarts.RemoveRange(0, drop);
            _values.RemoveRange(0, values);

            for (int index = 0; index < _offsets.Count; index++)
            {
                _offsets[index] -= values;
                _generationStarts[index] = Math.Max(0, _generationStarts[index] - drop);
            }

            // A reset's start may go negative: its later entries, if kept, are still the reset's (`IsResetEntry`).
            for (int index = 0; index < _resetStarts.Count; index++)
            {
                _resetStarts[index] -= drop;
            }

            _resetStarts.RemoveAll(start => start + ResetEntries <= 0);

            _memos = null;
            _lowestSettleAsked = int.MaxValue;
        }

        // A trim runs before every checkpoint, and a copy copies a list's whole capacity, not its count (D217 step 4).
        _changeTimes.TrimIfSparse();
        _received.TrimIfSparse();
        _flushedAt.TrimIfSparse();
        _offsets.TrimIfSparse();
        _widths.TrimIfSparse();
        _generationStarts.TrimIfSparse();
        _values.TrimIfSparse();
    }

    /// <summary>
    /// What a drop of the first <paramref name="drop"/> entries must keep for <see cref="IsChange"/> and
    /// <see cref="LatestChange"/> to answer as before it (B920): the values of the entry before the new oldest, and per
    /// component the arrival of its latest change among the dropped entries.
    /// </summary>
    /// <remarks>
    /// `NoteChanged` decides a change once, against the head it meets (<c>interpolatedvar.h:633-640</c>), and
    /// `RemoveEntriesPreviousTo` only truncates (<c>:782-795</c>). A new oldest entry that starts its own generation is
    /// a change whatever came before, so it needs neither — **unless a `Reset` started it** (the B920 port onto B891
    /// review 13): a reset's entries are no change (<see cref="IsChange"/>), so the walk passes over them into the
    /// dropped generation before, as the engine's flag survives `ClearHistory`.
    /// </remarks>
    private void CarryChangesAcross(int drop)
    {
        if (_generationStarts[drop] == drop && !IsResetEntry(drop))
        {
            _beforeOldest = null;
            _changedBefore = null;
            _heldBefore = null;
            return;
        }

        int[] changed = new int[_widths[drop]];
        float[] held = new float[changed.Length];
        Array.Fill(changed, NoChange);
        Array.Fill(held, float.NaN);
        int open = changed.Length;

        for (int index = drop - 1; index >= 0 && open > 0; index--)
        {
            // Within the older entry's width: a reset that widened the history passes into entries without its new
            // components, which no change before it can name.
            for (int component = 0; component < changed.Length && component < _widths[index]; component++)
            {
                // `IsChange`, so a reset's entries are passed over as the latest-change walk passes them (B891 review 13).
                if (changed[component] == NoChange && IsChange(index, component, 1))
                {
                    changed[component] = _received[index];
                    held[component] = HeldFrom(index, drop);
                    open--;
                }
            }
        }

        for (int component = 0; open > 0 && component < changed.Length; component++)
        {
            if (changed[component] == NoChange && _changedBefore is { } older && component < older.Length)
            {
                changed[component] = older[component];

                // NaN said the held entry was a kept one, the first from the oldest on still held; this drop may take
                // it, so it is asked again over what is dropped now (B920 round 5, item 4).
                // A carried one an entry since has flushed is asked again too (B920 round 9, the sweep).
                float carried = _heldBefore is { } heldOlder && component < heldOlder.Length
                    ? heldOlder[component]
                    : float.NaN;
                held[component] = float.IsNaN(carried) || FlushedByAKeptEntry(carried, _changeTimes.Count - 1)
                    ? HeldFrom(0, drop)
                    : carried;
            }
        }

        _changedBefore = changed;
        _heldBefore = held;
        _beforeOldest = ValuesAt(drop - 1).ToArray();
    }

    /// <summary>
    /// The changetime <see cref="LatestChangeTime"/> answers for a change at <paramref name="index"/>: the first entry
    /// from it on, before <paramref name="drop"/>, not flushed by the oldest kept arrival, or NaN when every one was
    /// and the answer is a kept entry (B920 round 4, item 3).
    /// </summary>
    /// <remarks>
    /// A kept entry that flushes it later is the reader's to see (<see cref="FlushedByAKeptEntry"/>, B920 round 9).
    /// </remarks>
    private float HeldFrom(int index, int drop)
    {
        int keptFrom = _received[drop];

        for (int entry = index; entry < drop; entry++)
        {
            if (_flushedAt[entry] > keptFrom)
            {
                return _changeTimes[entry];
            }
        }

        return float.NaN;
    }

    /// <summary>
    /// Whether a kept entry through <paramref name="last"/> flushed the dropped entry a carried held changetime names
    /// (B920 round 9, the sweep): every dropped entry still live at the trim, it and those after it among them.
    /// </summary>
    /// <remarks>
    /// An append flushes newest-first while the entry's changetime is above its own and stops at the first that is not
    /// (<see cref="Add"/>, `interpolatedvar.h:709-714`). The live entries rise in changetime from the held one, so an
    /// append below the held changetime's flush line reaches it through every live entry after it, kept or dropped.
    /// One the trim saw had already flushed it there, and the carry named a later entry.
    /// **It asks flushed kept entries too, and that is safe** (round 10, Sonnet): one flushed by the tick asked was
    /// flushed by a later arrival by then, stamped at or below it, which is live or flushed in turn by one lower still;
    /// the last of that chain is live, through <paramref name="last"/>, and no higher, so it answers the same.
    /// </remarks>
    // ponytail: scans the kept entries on each call, only for a change a trim dropped; a flush tick carried beside the
    // held changetime if a profile ever shows it.
    private bool FlushedByAKeptEntry(float held, int last)
    {
        for (int index = 0; index <= last; index++)
        {
            if (held + ChangeEpsilon > _changeTimes[index])
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The held changetime of the change <see cref="ChangedBefore"/> answers, or NaN for a kept entry's.
    /// </summary>
    private float HeldBefore(int first, int count)
    {
        if (_changedBefore is not { } changed || _heldBefore is not { } held)
        {
            return float.NaN;
        }

        int latest = NoChange;
        float time = float.NaN;
        int end = count < 0 ? changed.Length : Math.Min(first + count, changed.Length);

        for (int component = Math.Max(0, first); component < end; component++)
        {
            if (changed[component] > latest)
            {
                latest = changed[component];
                time = held[component];
            }
        }

        return time;
    }

    /// <summary>Per component, <see cref="HeldFrom"/> of its carried change, or NaN (B920 round 4, item 3).</summary>
    private float[]? _heldBefore;

    /// <summary>
    /// An entry that starts a generation: the first appended after a reset, not the first a trim kept (B920).
    /// </summary>
    private bool IsGenerationStart(int index) =>
        index == _generationStarts[index] && (index > 0 || _beforeOldest is null);

    /// <summary>
    /// Whether an entry's components equal those of the entry appended before it, dropped or not (B920).
    /// </summary>
    private bool SameAsBefore(int index, int first, int count) =>
        Same(ValuesAt(index), index > 0 ? ValuesAt(index - 1) : _beforeOldest, first, count);

    /// <summary>The latest change a trim dropped, as an arrival, or null when it dropped none (B920).</summary>
    private int? ChangedBefore(int first, int count)
    {
        if (_changedBefore is not { } changed)
        {
            return null;
        }

        int latest = NoChange;
        int end = count < 0 ? changed.Length : Math.Min(first + count, changed.Length);

        for (int component = Math.Max(0, first); component < end; component++)
        {
            latest = Math.Max(latest, changed[component]);
        }

        return latest == NoChange ? null : latest;
    }

    /// <summary><see cref="_changedBefore"/>'s slot for a component no dropped entry changed.</summary>
    private const int NoChange = int.MinValue;

    /// <summary>The entry before the oldest kept, when a trim dropped it from that entry's generation (B920).</summary>
    private float[]? _beforeOldest;

    /// <summary>
    /// Per component, the arrival of its latest change a trim dropped, or <see cref="NoChange"/> (B920).
    /// </summary>
    private int[]? _changedBefore;

    /// <summary>How many components an entry carries — the engine's <c>m_nMaxCount</c>.</summary>
    /// <remarks>
    /// Read by the caller filling an entry, so the copy is the width the history actually has rather than
    /// the width the caller assumed. <see cref="SetMaxCount"/> is what moves it.
    /// </remarks>
    public int Width => _width;

    /// <summary>The tick one entry's value applied.</summary>
    /// <param name="index">Which entry, oldest first.</param>
    /// <returns>
    /// Its changetime, which is the clock its latch group stamps: <c>GetSimulationTime()</c> for a
    /// simulation-latched variable, <c>GetAnimTime()</c> for an animation-latched one
    /// (<c>c_baseentity.cpp:2808</c>).
    /// </returns>
    public double ChangeTimeAt(int index) => _changeTimes[index];

    /// <summary>One entry's changetime, the anchor's reset entries reading as its arrival (B878).</summary>
    /// <param name="index">An entry, or <see cref="AnchorSlot"/>.</param>
    /// <param name="anchor">The anchor <see cref="BracketAnchored"/> was asked with.</param>
    /// <returns>The changetime the engine's entry carries.</returns>
    public double ChangeTimeAt(int index, HistoryAnchor? anchor) =>
        index == AnchorSlot && anchor is { } reset ? reset.Stamp ?? reset.Time : _changeTimes[index];

    /// <summary>The tick an entry arrived, and the tick a later append flushed it.</summary>
    /// <param name="index">Which entry, oldest first.</param>
    /// <returns>Its arrival, and its flush tick or <see cref="int.MaxValue"/> when nothing flushed it.</returns>
    /// <remarks>
    /// **For a diagnostic to report the history the sampler USED, carried rather than recomputed** (B243).
    /// A probe that rebuilt liveness from the keyframes would be checking its own arithmetic; these are the
    /// numbers <see cref="Bracket"/> reads.
    /// </remarks>
    public (int Received, int FlushedAt) ArrivalAt(int index) => (_received[index], _flushedAt[index]);

    /// <summary>The first entry of the run an entry belongs to: the last `Reset` at or before it (B920 round 8).
    /// </summary>
    /// <param name="index">The entry.</param>
    /// <returns>That run's first index.</returns>
    internal int RunStartOf(int index) => _generationStarts[index];

    /// <summary>Whether an entry is the history's head — `m_VarHistory.Head()` — by a tick (B876 review 1).</summary>
    /// <param name="index">The entry.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>True when it is the newest live entry of the generation in force.</returns>
    public bool IsHead(int index, int arrivedBy)
    {
        int available = LastReceivedAtOrBefore(arrivedBy);

        return available >= 0 && index == Head(_generationStarts[available], arrivedBy);
    }

    /// <summary>The newest entry received by a tick, or −1 (B876 review 1).</summary>
    /// <param name="arrivedBy">The tick.</param>
    /// <returns>Its index.</returns>
    public int NewestReceivedBy(int arrivedBy) => LastReceivedAtOrBefore(arrivedBy);

    /// <summary>The first entry of the generation an entry belongs to: the floor <see cref="BracketVariable"/> walks to.</summary>
    /// <param name="index">The entry.</param>
    /// <returns>The index the last <see cref="Reset"/> before it began at, or 0.</returns>
    /// <remarks>
    /// For the per-place probe (B880 review 12d, item 1): an entry below this is one `ClearHistory` deleted, and the probe
    /// reported such an entry as unbracketed with no reason. The value <see cref="BracketVariable"/> reads (B243). Also
    /// the bound B891's walks take (review 12), and how a probe tells `Reset()`'s three apart from latches.
    /// </remarks>
    internal int GenerationStartAt(int index) => _generationStarts[index];

    /// <summary>One entry's components, in the order they were appended.</summary>
    /// <param name="index">Which entry, oldest first.</param>
    /// <returns>Exactly the width the history had when this entry was added.</returns>
    /// <remarks>
    /// **Addressed by where it was WRITTEN, not by the current width** (B386) — see
    /// <see cref="_offsets"/> for what a fixed stride cost and why the width is per entry.
    /// </remarks>
    public ReadOnlySpan<float> ValuesAt(int index) =>
        CollectionsMarshal.AsSpan(_values).Slice(_offsets[index], WidthAt(index));

    /// <summary>One entry's components, the anchor's reset entries reading as the anchor's own (B878).</summary>
    /// <param name="index">An entry, or <see cref="AnchorSlot"/>.</param>
    /// <param name="anchor">The anchor <see cref="BracketAnchored"/> was asked with.</param>
    /// <returns>The components the engine's entry carries.</returns>
    public ReadOnlySpan<float> ValuesAt(int index, HistoryAnchor? anchor) =>
        index == AnchorSlot && anchor is { } reset ? reset.Values.Span : ValuesAt(index);

    /// <summary>The history's width when an entry was appended, which its generation interpolates over (B870).</summary>
    /// <param name="index">Which entry, oldest first.</param>
    /// <returns>The engine's <c>m_nMaxCount</c> for that entry.</returns>
    public int WidthOf(int index) => _widths[index];

    /// <summary>How many components one entry carries, which is its own width and not the history's.</summary>
    /// <param name="index">Which entry, oldest first.</param>
    /// <returns>The distance to the next entry's offset, or to the end of the values for the last.</returns>
    private int WidthAt(int index) =>
        (index + 1 < _offsets.Count ? _offsets[index + 1] : _values.Count) - _offsets[index];

    /// <summary>Marks one component as wrapping, so blends take the short way round.</summary>
    /// <param name="looping">Whether it wraps.</param>
    /// <param name="index">Which component.</param>
    /// <remarks>
    /// **`SetLooping( bool looping, int iArrayIndex = 0 )`** (<c>interpolatedvar.h:490</c>), and the
    /// engine sets it from the model rather than once: `m_iv_flCycle.SetLooping( IsSequenceLooping(
    /// GetSequence() ) )` (<c>c_baseanimating.cpp:4472</c>), `m_iv_flPoseParameter.SetLooping(
    /// Pose.loop != 0.0f, i )` (<c>:1130</c>). It decides which of two blends every loop in the class
    /// uses — `LoopingLerp` against `Lerp`, and `LoopingLerp_Hermite` against `Lerp_Hermite`.
    /// </remarks>
    public void SetLooping(bool looping, int index = 0) => _looping[index] = looping;

    /// <summary>Appends an entry, unconditionally.</summary>
    /// <param name="changeTime">The tick the value applied.</param>
    /// <param name="received">The tick the packet carrying it arrived.</param>
    /// <param name="values">The components: the history's width, or up to it where the history stores a prefix (B870).</param>
    /// <param name="flushNewer">
    /// Whether this append discards the entries at or after its own changetime — `AddToHead`'s third
    /// argument. **`NoteChanged` passes true and `Reset` passes false**
    /// (<c>interpolatedvar.h:649</c> against <c>:745</c>), and the difference is load-bearing rather than
    /// incidental: `Reset` seeds THREE entries sharing one changetime, which is precisely what a flush
    /// collapses. Defaulting to true because a latch is the ordinary caller.
    /// </param>
    /// <remarks>
    /// **No comparison against the head, deliberately.** `AddToHead` is unconditional
    /// (<c>interpolatedvar.h:649</c>), and the identical entries that produces are load-bearing: they are
    /// what makes a restated pose's third spline sample equal to its second.
    ///
    /// **Oldest first, where the engine's list is newest first.** The engine walks from the head because
    /// its list is short and freshly pruned; ours is a whole recording and is searched, so ascending
    /// order is what a binary search needs. The ORDER of the walk is preserved in <see cref="Bracket"/>,
    /// which is what has to match.
    ///
    /// **The generation is which run of the variable's life this entry belongs to**, bumped by
    /// <see cref="Reset"/> and never by anything else. It is <c>ClearHistory</c> expressed as a boundary
    /// rather than a deletion, so a scrub backwards still has the older entries to answer with.
    ///
    /// **And it FLUSHES every live entry at or after its own changetime** (B384). `NoteChanged` passes
    /// <c>bFlushNewer = true</c> (<c>interpolatedvar.h:649</c>), and that branch of `AddToHead` deletes:
    ///
    /// <code>
    /// // Get rid of anything that has a timestamp after this sample. The server might have
    /// // corrected our clock and moved us back, so our current changeTime is less than a
    /// // changeTime we added samples during previously.
    /// while ( m_VarHistory.Count() )
    /// {
    ///     if ( (m_VarHistory[0].changetime+0.0001f) &gt; changeTime )
    ///         m_VarHistory.RemoveAtHead();
    ///     else
    ///         break;
    /// }
    /// </code>
    ///
    /// The epsilon makes it at-or-after, so on a tick axis it is <c>changetime &gt;= changeTime</c>, and
    /// **a history therefore cannot hold two entries at one changetime.** B382's claim that "`AddToHead`
    /// is unconditional" was half this function: unconditional about identical VALUES, and flushing on
    /// TIME. The restatement argument survives, because a restatement carries a LATER changetime.
    ///
    /// **Measured cost of getting it wrong:** on `20130518_0313_cp_granary_blu_blu` a closing shutter
    /// sends three 4.5-unit steps stamped with one applied time, so the pair ended at the FIRST of them
    /// and then switched to the last — a 9.15-unit jump in a tenth of a tick, and a door that reads slow
    /// because its smooth stretch covers less ground while the jumps make the distance up.
    ///
    /// **Recorded rather than deleted, for the same reason as the prune and the reset.** The engine
    /// flushes at the moment of receipt and never seeks backwards; a viewer does, so the entry stays and
    /// <see cref="Bracket"/> ignores it from the tick it was flushed at.
    /// </remarks>
    public void Add(double changeTime, int received, ReadOnlySpan<float> values, bool flushNewer = true)
    {
        // **Shorter only where the history stores a prefix, and it reads back as zeros** (B870): a pose-parameter entry
        // stores what the wire stated, and a slot it never sent is zero in the engine's fixed array too.
        if (values.Length > _width || (!_storesPrefix && values.Length != _width))
        {
            throw new ArgumentException(
                $"a {_width}-component history was given {values.Length} values", nameof(values));
        }

        // Walk the LIVE entries newest-first and stop at the first that predates this one, which is where
        // the engine's `break` is. An already-flushed entry is not in the engine's list at all, so it is
        // skipped rather than treated as the head.
        for (int index = _changeTimes.Count - 1; flushNewer && index >= 0; index--)
        {
            if (_flushedAt[index] != Never)
            {
                continue;
            }

            // `(m_VarHistory[0].changetime+0.0001f) > changeTime` removes; anything else breaks
            // (`interpolatedvar.h:711`).
            if (_changeTimes[index] + ChangeEpsilon <= (float)changeTime)
            {
                break;
            }

            _flushedAt[index] = received;
        }

        // Where this generation's run began, carried forward rather than searched for: the boundary has to
        // be found on every lookup, and walking back to it would make one sample O(run).
        _generationStarts.Add(
            _changeTimes.Count == 0 || _generation != _lastGeneration
                ? _changeTimes.Count
                : _generationStarts[^1]);

        _lastGeneration = _generation;

        _changeTimes.Add((float)changeTime);
        _received.Add(received);
        _flushedAt.Add(Never);

        // **Before the components, so it records where they land** (B386). This is the entry's
        // address; `index * _width` was a guess about it that a width change falsifies.
        _offsets.Add(_values.Count);
        _widths.Add(checked((byte)_width));

        foreach (float value in values)
        {
            _values.Add(value);
        }
    }

    /// <summary>The two entries whose changetimes bracket a moment, as the engine picks them.</summary>
    /// <param name="target">The moment being drawn, already an interpolation delay behind.</param>
    /// <param name="arrivedBy">
    /// The tick being played, so nothing that arrived after it is considered. This is the REACH bound,
    /// and it is the whole of the licensed difference from the engine: entries are all retained so a
    /// scrub backwards still has data, and the search sees only what the client's own history would
    /// have held at that moment. Cheap because the list is in arrival order, so the unavailable
    /// entries are always a suffix of it.
    /// </param>
    /// <returns>
    /// The older and newer indices and the older's own predecessor for the spline, or null when the
    /// history cannot bracket the moment at all. <c>Older == Newer</c> means the value holds.
    /// </returns>
    /// <remarks>
    /// **`GetInterpolationInfo`, transcribed** (<c>interpolatedvar.h:815</c>): walk newest-first, keep
    /// going while an entry's changetime is later than the target, stop at the first at or before it. So
    /// the pair always brackets the target ON THE CHANGETIME, whatever order the entries arrived in —
    /// which is B377, and why a search on arrival was the jitter.
    ///
    /// <code>
    /// if ( targettime &lt; older_change_time ) { pInfo-&gt;newer = pInfo-&gt;older; continue; }
    /// …
    /// if ( pInfo-&gt;newer == varHistory.InvalidIndex() ) { pInfo-&gt;newer = pInfo-&gt;older; return true; }
    /// </code>
    ///
    /// **`Oldest` is the entry before `Older`, and the engine takes it unconditionally** —
    /// `int oldestindex = i+1;` — gating only whether HERMITE applies on
    /// <c>dt2 = older_change_time - oldest_change_time &gt; 0.0001f</c>. That gate lives in
    /// <see cref="TimeFixup(Bracketing, Span{float}, ReadOnlySpan{bool})"/>, because it is about the curve rather than
    /// about the neighbours.
    ///
    /// **No age bound on the older neighbour, and that is deliberate.** One was written here and removed:
    /// `RemoveEntriesPreviousTo` keeps `Truncate( i + 3 )`, which RETAINS the first entry past the cutoff
    /// plus two more, so the engine will interpolate from an arbitrarily old entry when that is the only
    /// older one it has. Refusing it would be this project's own rule rather than Valve's — the pruning
    /// bounds how MANY entries are kept, never how old the bracketing pair may be.
    /// </remarks>
    public Bracketing? Bracket(double target, int arrivedBy) => BracketVariable(target, arrivedBy, 0, -1);

    /// <summary>
    /// <see cref="Bracket"/> for one engine variable of several this history holds (B860 review 2, Fable):
    /// `bNoMoreChanges` compares that variable's own entries (`COMPARE_HISTORY`, <c>interpolatedvar.h:865</c>), so origin
    /// can settle while the angles sharing its entries still turn.
    /// </summary>
    /// <param name="target">The moment being drawn.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count; negative for the whole entry.</param>
    /// <returns>As <see cref="Bracket"/>, settled by those components alone.</returns>
    public Bracketing? BracketVariable(double target, int arrivedBy, int first, int count)
    {
        // **The history the client would have held**, which is every entry received by now and no others.
        // Nothing is deleted to achieve it, so playing the same moment again after a scrub gives the same
        // answer.
        int available = LastReceivedAtOrBefore(arrivedBy);

        if (available < 0)
        {
            return null;
        }

        // **And back only as far as the last `Reset()`**, which cleared the history in the engine and is a
        // boundary here so a scrub backwards keeps its data. Crossing it would interpolate from a run of
        // the variable's life the client had already thrown away.
        int floor = _generationStarts[available];

        // Enter the walk near the target rather than at the newest entry of a whole recording: the
        // engine's history is pruned to the window, so it never walks far, and ours would be O(match).
        int start = Math.Clamp(IndexAtOrBefore(target), floor, available);

        // **The binary search ran over an array that still holds FLUSHED entries, and their changetimes
        // are not monotonic with the live ones** (B370). The engine never has this problem: its flush
        // deletes, so its list contains only live entries and their changetimes ascend, which is what
        // makes its newest-first walk exact. Ours keeps them so a scrub can still reach them, so
        // `IndexAtOrBefore` can land BELOW the true position — and the downward walk then returns at the
        // first live entry it meets, which is older than the right one. Measured on granary before this
        // loop existed: 3 to 5 per cent of history entries were not drawn at their own changetime, the
        // worst by 111 units, a whole door travel.
        //
        // So climb until the next entry is neither flushed nor still at or before the target. From a
        // correct start that is zero steps; it is bounded by the run of flushed entries beside the target,
        // which is a handful — duplicates from one changetime, or one clock correction.
        int entry = Math.Min(start + 1, available);

        // **Climb until the CURRENT entry could serve as `newer`, which is live and past the target.** Three
        // earlier versions tested the NEXT entry and each stopped one short: an entry with a changetime past
        // the target is exactly the `newer` candidate, so halting in front of it left the downward walk
        // starting below it, never seeing it, and reporting `newer` as unset — which reads as "the target is
        // past everything" and sets `NoMoreChanges`. On granary that parked entity 328 with a pair pinned at
        // changetime 13920 while the history's head was 13921, and drew it 12.47 units behind.
        //
        // Testing the current entry subsumes all three clauses the earlier versions needed separately: a
        // flushed entry cannot be `newer`, nor can one at or before the target, and a run sharing one
        // changetime is walked through because every member but the last is flushed.
        while (entry < available &&
               (_flushedAt[entry] <= arrivedBy || _changeTimes[entry] <= target))
        {
            entry++;
        }

        int newer = -1;

        for (int index = entry; index >= floor; index--)
        {
            // **An entry a later update FLUSHED is not in the client's history at all** (B384), so the walk
            // steps over it exactly as the engine's walk never sees it. Bounded by `arrivedBy` and not by
            // "was it ever flushed", because a scrub to before the flush must still find it.
            if (_flushedAt[index] <= arrivedBy)
            {
                continue;
            }

            if (_changeTimes[index] > target)
            {
                newer = index;
                continue;
            }

            int oldest = Older(index, floor, arrivedBy);

            if (newer < 0)
            {
                // `if ( pInfo->newer == varHistory.InvalidIndex() ) { pInfo->newer = pInfo->older;
                //   if ( pNoMoreChanges ) *pNoMoreChanges = 1; return true; }` (`interpolatedvar.h:832`)
                // — the target is past every entry, so the pair is the same entry, the value holds, and a
                // rising current time cannot change that until an update arrives.
                return new Bracketing(index, index, oldest, NoMoreChanges: true);
            }

            return new Bracketing(index, newer, oldest, Settled(index, newer, oldest, floor, arrivedBy, first, count));
        }

        // The target precedes every entry this run holds: the oldest LIVE one is all a client would have had — "Didn't find
        // any", `older = newer`, the last walked (`interpolatedvar.h:877-882`). Not the run's first entry, which a later latch
        // stamped at or before it may have flushed (B878 review 1): the walk's last `newer` is the oldest still held.
        // **NOT settled**: time is rising toward entries this answer has not reached yet.
        int held = newer >= 0 ? newer : floor;

        return new Bracketing(held, held, held, NoMoreChanges: false);
    }

    /// <summary>The index <see cref="BracketAnchored"/> answers for the anchor's reset entries, which are not stored.</summary>
    public const int AnchorSlot = -1;

    /// <summary>The anchor for a reset at a tick: that tick, the newest entry received by it, and the value it seeded.</summary>
    /// <param name="time">The arrival the reset ran at — `Reset()`'s `curtime`.</param>
    /// <param name="values">The networked value the reset seeded, the history's width.</param>
    /// <returns>The anchor, or null when nothing had arrived by then.</returns>
    /// <param name="stamp">The reset's <c>curtime</c> on the stamp axis, or null for <paramref name="time"/>.</param>
    /// <param name="firstLatched">Whether the first update at <paramref name="time"/> latched (<see cref="HistoryAnchor.FirstLatched"/>).</param>
    public HistoryAnchor? AnchorAt(int time, ReadOnlyMemory<float> values, int? stamp = null, bool firstLatched = true) =>
        LastReceivedAtOrBefore(time) is int seed && seed >= 0
            ? new HistoryAnchor(time, seed, values, stamp, firstLatched)
            : null;

    /// <summary>
    /// <see cref="BracketVariable"/> over the history the engine holds after a `Reset()` this history did not store (B878) —
    /// an entity whose bones were not set up across a parity change.
    /// </summary>
    /// <param name="target">The moment being drawn.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <param name="anchor">The reset: its tick, the newest entry received by then, and the value it seeded.</param>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count; negative for the whole entry.</param>
    /// <returns>
    /// The pair, with <see cref="AnchorSlot"/> for the reset's three entries (read through
    /// <see cref="ChangeTimeAt(int, HistoryAnchor?)"/> and <see cref="ValuesAt(int, HistoryAnchor?)"/>); the plain answer
    /// when a real reset after the anchor opened a newer generation, or when the pair and its third sample arrived after it.
    /// </returns>
    /// <remarks>
    /// **The engine's list, built and walked as the engine does.** `Reset()` clears and adds three entries at its time
    /// holding the value just latched (`interpolatedvar.h:740-751`); each later latch is `AddToHead` with the flush, removing
    /// newer-or-equal entries from the head first (`:649`), which can remove the reset's three. Then
    /// `GetInterpolationInfo` (`:815-888`), newest first: a target past every entry holds the newest and is settled; one
    /// before every entry holds the OLDEST walked ("Didn't find any", `:877-882`) — the reset's, unless a flush took them.
    /// **Only near the anchor**: once the pair's third sample arrived after it, every entry the walk reads is the plain
    /// history's, so that answer is returned without building anything.
    /// </remarks>
    public Bracketing? BracketAnchored(double target, int arrivedBy, HistoryAnchor anchor, int first = 0, int count = -1)
    {
        Bracketing? plain = BracketVariable(target, arrivedBy, first, count);
        int available = LastReceivedAtOrBefore(arrivedBy);

        if (plain is not { } pair || anchor.Seed > available || _received[_generationStarts[available]] > anchor.Time ||
            (pair.Oldest != pair.Older && _received[pair.Oldest] > anchor.Time))
        {
            return plain;
        }

        // **Every entry since the reset**, since any later latch can flush the ones before it; a long stretch rents rather
        // than allocates (review 4, Fable: a target near a reset with many latches after it allocated on every sample).
        int capacity = available - anchor.Seed + ResetEntries;
        int[]? rented = capacity <= 64 ? null : ArrayPool<int>.Shared.Rent(capacity);

        try
        {
            Span<int> list = rented is null ? stackalloc int[64] : rented;

            return WalkAnchored(target, available, anchor, list, first, count);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<int>.Shared.Return(rented);
            }
        }
    }

    /// <summary><see cref="BracketAnchored"/>'s list built in <paramref name="list"/> and walked.</summary>
    private Bracketing WalkAnchored(double target, int available, HistoryAnchor anchor, Span<int> list, int first, int count)
    {
        int length = 0;

        for (; length < ResetEntries; length++)
        {
            list[length] = AnchorSlot;
        }

        for (int index = anchor.Seed + 1; index <= available; index++)
        {
            double changed = _changeTimes[index];

            while (length > 0 && ChangeTimeAt(list[length - 1], anchor) >= changed)
            {
                length--;
            }

            list[length++] = index;
        }

        int newer = -1;

        for (int position = length - 1; position >= 0; position--)
        {
            int older = list[position];
            double olderTime = ChangeTimeAt(older, anchor);

            if (target < olderTime)
            {
                newer = position;
                continue;
            }

            if (newer < 0)
            {
                return new Bracketing(older, older, older, NoMoreChanges: true);
            }

            int newerEntry = list[newer];

            if (ChangeTimeAt(newerEntry, anchor) - olderTime <= ChangeEpsilon)
            {
                return new Bracketing(older, newerEntry, older, NoMoreChanges: false);
            }

            bool hasOldest = position > 0;
            int oldest = hasOldest ? list[position - 1] : older;
            bool spline = hasOldest && olderTime - ChangeTimeAt(oldest, anchor) > ChangeEpsilon;
            bool settled = newer == length - 1 && SameAt(newerEntry, older, anchor, first, count) &&
                (!spline || SameAt(newerEntry, oldest, anchor, first, count));

            return new Bracketing(older, newerEntry, oldest, settled);
        }

        int held = list[newer < 0 ? 0 : newer];

        return new Bracketing(held, held, held, NoMoreChanges: false);
    }

    /// <summary>
    /// The engine's list after an unseen reset (B878) as a history of its own: `Reset()`'s three entries at the anchor,
    /// then every latch received after the anchor's seed by <paramref name="arrivedBy"/>, each flushing as `AddToHead` does.
    /// Null where the stored history needs no copy: it holds a reset received after the anchor, or its newest generation
    /// is exactly the anchor's reset (<see cref="HoldsReset"/>) — the ordinary seen restart. The stored history then holds
    /// the same entries since the reset as the engine's list, and `LastListedTarget` stops at the generation's
    /// `ClearHistory` (B879 review 8), so the two prune alike under one floor rule (B891).
    /// </summary>
    /// <param name="anchor">The reset.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>The copy, or null.</returns>
    /// <remarks>
    /// **For the questions the anchored walk cannot answer** (B879): what the engine's list prunes to, and when its
    /// variable last changed and settled. `NoteChanged` compares a latch with the list's HEAD (`interpolatedvar.h:636`),
    /// which after a reset is the seed, so a latch that repeats a value the stored history held before the reset re-arms
    /// the engine's variable where the stored history sees no change; and the reset's entries carry the arrival, not a
    /// changetime, so the prune keeps a different tail. Every question asked of this copy is asked of that list.
    /// Built only while a delay rise is in reach of the target, once per reset; a trim frees it with the other memos.
    /// </remarks>
    internal InterpolatedHistory? AnchoredCopy(HistoryAnchor anchor, int arrivedBy)
    {
        int available = LastReceivedAtOrBefore(arrivedBy);

        if (anchor.Seed > available || _received[_generationStarts[available]] > anchor.Time)
        {
            return null;
        }

        // **A reset the stored history ran itself, at the anchor's tick with the anchor's seed, IS the engine's list** (B879
        // review 2, Fable): the timeline stores the parity change that a view kept as its anchor, so for an ordinary seen
        // restart the copy would rebuild the generation already held — every latch since, on every sample in a rise. Only
        // when the anchor's seed is the reset's LAST entry (review 3, the cavecrew reviewer): an entry stored after the
        // reset at the same tick is not in the engine's list, which the copy replays from the seed on; and a generation
        // trimmed into its reset entries is not the engine's three. And only a RESET (review 3, Fable): a history's first
        // entry also starts a generation, one latch at its animation time, where a reset's three carry the arrival. So
        // each of the three is checked whole (review 4, the cavecrew reviewer): a trim clamps a generation's start to its
        // first kept entry, which leaves two reset entries and a later one passing a check of the first alone.
        if (HoldsReset(_generationStarts[available], anchor))
        {
            return null;
        }

        // **Built through the tick asked, and extended by doubling** (B891 review 14, item 8): every question asked of the
        // copy is bounded by the tick (`arrivedBy`, a frame no later than it), and an entry received after that tick changes
        // nothing at or before it — its flush is stamped at its own arrival — so a copy built through any later entry answers
        // each tick as one built through it does (`PrunedFloorMemoTests`). Review 12 built the seed's whole generation at
        // once: 13.7 ms for a first sample over 60,000 entries (the `anchored-copy-cost` probe), past a 1 ms frame. A tick past
        // what the kept copy holds builds a NEW copy over at least twice as many entries, published by reference, so no copy
        // another thread reads is ever mutated, and a generation of n entries costs at most 2n appends over all its
        // extensions. Any tick that needs a copy lies in that generation: an entry after the seed arrived after the reset,
        // so a later generation began after it and is refused above.
        Memos read;
        int needed = available;
        int previous = anchor.Seed;

        lock (_memoLock)
        {
            read = _memos ??= new Memos();

            if (read.Copies.TryGetValue((anchor.Time, anchor.Seed), out CopyKept? known) &&
                anchor.Values.Span.SequenceEqual(known.Values))
            {
                if (known.Through >= needed)
                {
                    return known.Copy;
                }

                previous = known.Through;
            }
        }

        int bound = Math.Max(needed, anchor.Seed + Math.Max(64, 2 * (previous - anchor.Seed)));

        // **Built outside the lock** (B891 review 13): every other memo of this history would wait on it. Two threads may
        // both build; the copy reaching further is kept, and either answers the ticks it covers alike.
        InterpolatedHistory copy = new(_width, _storesPrefix)
        {
            _source = this,
            _sourceAt = anchor.Time,
            _sourceFlagBy = anchor.FirstLatched ? anchor.Time : anchor.Time - 1,
        };
        _looping.AsSpan(0, Math.Min(_looping.Length, copy._looping.Length)).CopyTo(copy._looping);
        copy.Reset(anchor.Time, anchor.Values.Span, anchor.Stamp);

        int generation = _generationStarts[anchor.Seed];
        int index = anchor.Seed + 1;

        for (; index <= bound && index < _changeTimes.Count && _generationStarts[index] == generation; index++)
        {
            copy.Add(_changeTimes[index], _received[index], ValuesAt(index));
        }

        // The generation's end reached: no later tick needs more.
        int through = index <= bound ? int.MaxValue : bound;
        BeforeMemoMerge?.Invoke();

        lock (_memoLock)
        {
            if (read.Copies.TryGetValue((anchor.Time, anchor.Seed), out CopyKept? first) &&
                anchor.Values.Span.SequenceEqual(first.Values) && first.Through >= Math.Max(needed, through))
            {
                return first.Copy;
            }

            read.Copies[(anchor.Time, anchor.Seed)] = new CopyKept(anchor.Values.ToArray(), copy, through);

            // Counted where kept (B891 review 14): a copy a second builder lost to the first is dropped, not used.
            if (CountingCosts)
            {
                Interlocked.Increment(ref s_copiesBuilt);
                Interlocked.Add(ref s_copyEntries, copy.Count);
            }
            CopiesKept++;

            return copy;
        }
    }

    /// <summary>How many entries the anchored copies built held in all, across every history: the copies' size, carried.</summary>
    internal static long CopyEntries => Interlocked.Read(ref s_copyEntries);

    private static long s_copyEntries;

    /// <summary>How many anchored copies this history kept, under the memo lock: the per-history twin of <see cref="CopiesBuilt"/>, which parallel tests share.</summary>
    internal int CopiesKept { get; private set; }

    /// <summary>How many anchored copies were built, across every history: carried for the cost probe (B243).</summary>
    internal static long CopiesBuilt => Interlocked.Read(ref s_copiesBuilt);

    private static long s_copiesBuilt;

    /// <summary>
    /// When the generation holding the newest entry received by <paramref name="arrivedBy"/> began: its first entry's
    /// arrival — for a `Reset()` or a `SetMaxCount`, the `ClearHistory` before which no frame's prune reached this list;
    /// for a history's first-ever entry, an arrival before which nothing had arrived to prune anyway; and for a generation
    /// a trim cut into, its first kept entry's arrival (<see cref="DropReceivedBefore"/> clamps the start there), a real
    /// pruning frame whose earlier prunes reached only entries the trim dropped (B891).
    /// </summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>The arrival, or null when nothing has arrived.</returns>
    internal int? GenerationArrival(int arrivedBy)
    {
        int available = LastReceivedAtOrBefore(arrivedBy);

        return available < 0 ? null : _received[_generationStarts[available]];
    }

    /// <summary>
    /// Whether the generation at <paramref name="start"/> opens with exactly the anchor's `Reset()`: its three entries,
    /// each received and changed at the anchor's tick holding the anchor's seed, and the anchor's seed the last of them.
    /// </summary>
    /// <param name="start">The generation's first stored entry.</param>
    /// <param name="anchor">The view's reset.</param>
    /// <returns>Whether the stored generation is the engine's list for that reset.</returns>
    private bool HoldsReset(int start, HistoryAnchor anchor)
    {
        if (anchor.Seed != start + ResetEntries - 1)
        {
            return false;
        }

        for (int entry = start; entry < start + ResetEntries; entry++)
        {
            // **And live past the anchor's tick** (review 5, the cavecrew reviewer and Sonnet): `Reset()` adds without
            // flushing (`AddToHead( …, false )`, `interpolatedvar.h:746-748`), and every entry the engine's list adds later arrives after the anchor, so
            // an entry flushed by the anchor's tick was flushed by something that list never held — three same-tick latches
            // each flushing the one before, or a reset entry a same-tick latch flushed under a trim.
            // The changetime the reset stamped: its curtime on the stamp axis (B880 review 10), whole, so the epsilon is exact.
            if (_received[entry] != anchor.Time ||
                Math.Abs(_changeTimes[entry] - ChangeTimeAt(AnchorSlot, anchor)) > ChangeEpsilon ||
                _flushedAt[entry] <= anchor.Time || !SameBits(ValuesAt(entry), anchor.Values.Span))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether two entries — either may be the anchor's — hold the same bits over one variable.</summary>
    private bool SameAt(int left, int right, HistoryAnchor anchor, int first, int count)
    {
        ReadOnlySpan<float> a = ValuesAt(left, anchor);
        ReadOnlySpan<float> b = ValuesAt(right, anchor);
        int end = count < 0 ? Math.Max(a.Length, b.Length) : first + count;

        return SameBits(Within(a, first, end), Within(b, first, end));
    }

    /// <summary>Whether a rising current time can still change this pair's answer.</summary>
    /// <param name="older">The entry at or before the target.</param>
    /// <param name="newer">Its later neighbour.</param>
    /// <param name="oldest">The spline's third sample.</param>
    /// <param name="arrivedBy">The tick being played, which decides what the head is.</param>
    /// <returns><c>true</c> when the answer is settled until an update arrives.</returns>
    /// <remarks>
    /// **The second of the engine's two <c>pNoMoreChanges</c> sites, transcribed**
    /// (<c>interpolatedvar.h:865</c>):
    ///
    /// <code>
    /// // If pInfo->newer is the most recent entry we have, and all 2 or 3 other
    /// // entries are identical, then we're always going to return the same value
    /// // if currentTime increases.
    /// if ( pNoMoreChanges &amp;&amp; pInfo-&gt;newer == m_VarHistory.Head() )
    /// {
    ///      if ( COMPARE_HISTORY( pInfo-&gt;newer, pInfo-&gt;older ) )
    ///      {
    ///         if ( !pInfo-&gt;m_bHermite || COMPARE_HISTORY( pInfo-&gt;newer, pInfo-&gt;oldest ) )
    ///             *pNoMoreChanges = 1;
    ///      }
    /// }
    /// </code>
    ///
    /// **`Head()` is the NEWEST entry**, which in this oldest-first list is the last one live at
    /// <paramref name="arrivedBy"/>. **`COMPARE_HISTORY` compares VALUES**, not changetimes: the answer is
    /// settled when the newest entry is the one being interpolated toward and every sample in play already
    /// holds the same value, so advancing the clock lands on that value however long it runs.
    ///
    /// **The hermite clause is not optional.** With a spline, a third sample that differs still bends the
    /// curve between two identical endpoints, so the answer keeps moving even though the pair does not.
    /// </remarks>
    /// <param name="floor">The generation boundary the walk stopped at, so the head is the same one.</param>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count; negative for the whole entry.</param>
    private bool Settled(int older, int newer, int oldest, int floor, int arrivedBy, int first, int count)
    {
        // **The SAME floor the walk used, and passing a different one was a defect.** `Head` searched the
        // whole array while `Bracket`'s walk stops at the generation boundary, so on granary it reported an
        // entry the search could not reach — head `ct 13921` against a pair pinned at `ct 13920` — and the
        // answer was called settled against a comparison the sampler never makes. Two functions that had to
        // agree, with nothing making them: the track then parked past the moment it started moving, drawing
        // 12.47 units behind.
        if (newer != Head(floor, arrivedBy) || !Same(newer, older, first, count))
        {
            return false;
        }

        // `!pInfo->m_bHermite` — with no third sample in play the pair alone decides. The engine reaches this only inside
        // `if ( dt > 0.0001f )` (`interpolatedvar.h:844`), which always holds here: `Bracket` picks `newer` with a
        // changetime past the target and `older` at or before it, so the pair is a tick apart at least (B860 review 31,
        // Sonnet — a `longer <= 0` term that called such a pair settled was dead, and is gone).
        // **A trim's dropped entry is still the third sample** (the B920 port onto B891, the window sweep's seed 90): with no
        // live entry kept before the older in a generation the trim cut into, the entry before the oldest kept is the one
        // the stored history would bracket with — and the floor's check (`Unpruned`) decides afterwards whether the engine
        // still held it, as it does for any stored one.
        if (oldest == older && _beforeOldest is { } before && _generationStarts[older] == 0)
        {
            return Same(ValuesAt(newer), before, first, count);
        }

        double shorter = _changeTimes[older] - _changeTimes[oldest];

        return shorter <= ChangeEpsilon || Same(newer, oldest, first, count);
    }

    /// <summary>
    /// Whether a pair settles when the engine holds no third sample below it (B891 review 14, Fable): its newer is the
    /// head and both hold the same value over the variable.
    /// </summary>
    /// <param name="pair">The pair <see cref="BracketVariable"/> answered.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count; negative for the whole entry.</param>
    /// <returns>Whether <see cref="Settled"/> holds once its third sample is dropped.</returns>
    /// <remarks>
    /// The caller decides that the engine pruned the sample <see cref="Older"/> finds: with `older` the oldest entry left,
    /// `IsIdxValid( oldestindex )` is false, `m_bHermite` stays false (<c>interpolatedvar.h:851-859</c>), and the settle at
    /// <c>:865-870</c> compares the pair alone. This history keeps pruned entries for a scrub, so `Older` still finds one.
    /// </remarks>
    public bool SettledWithoutOldest(Bracketing pair, int arrivedBy, int first, int count)
    {
        int available = LastReceivedAtOrBefore(arrivedBy);

        return available >= 0 && pair.Older != pair.Newer &&
            pair.Newer == Head(_generationStarts[available], arrivedBy) && Same(pair.Newer, pair.Older, first, count);
    }

    /// <summary>The changetime of the newest entry held, or null when nothing is live.</summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>Its changetime — the last moment this history can interpolate toward.</returns>
    /// <remarks>
    /// **For a scheduler that skips frames, which the engine never does** (B370). An answer reported as
    /// settled is settled for a RISING TARGET, and the target runs an interpolation delay behind the tick
    /// — so the moment it reaches this changetime is the moment the newest entry starts being interpolated
    /// toward. That is `changetime + delay` in tick terms, and it is not the entry's ARRIVAL: measured on
    /// granary, scheduling only arrivals left four ticks drawing a door up to 12.47 units behind, because
    /// the wake fired eight ticks before the pair actually moved.
    /// </remarks>
    public int? HeadChangeTime(int arrivedBy) =>
        LastReceivedAtOrBefore(arrivedBy) is int last && last >= 0 &&
        Head(_generationStarts[last], arrivedBy) is int head && head >= 0
            ? (int)_changeTimes[head]
            : null;

    /// <summary>The tick the newest entry received by a tick arrived on — the last latch (B860).</summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>Its arrival tick, or null when nothing has arrived.</returns>
    public int? LatestArrival(int arrivedBy) =>
        LastReceivedAtOrBefore(arrivedBy) is int last && last >= 0 ? _received[last] : null;

    /// <summary>
    /// The tick the newest entry received by a tick that CHANGED some of the components arrived on — the last latch that
    /// re-armed that variable (B860 review 2, Fable).
    /// </summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <param name="first">The variable's first component in an entry.</param>
    /// <param name="count">How many components the variable has; negative for the whole entry.</param>
    /// <returns>
    /// Its arrival tick, or null when nothing has arrived. A change a trim dropped answers its arrival, carried: an
    /// entry the history no longer holds (B920 round 4, item 4).
    /// </returns>
    /// <remarks>
    /// `NoteChanged` adds the entry whatever it holds, but returns true only when the value differs from the history's head
    /// (`memcmp` against `m_VarHistory[0]`, <c>interpolatedvar.h:633-639</c>), and only then does the latch set the
    /// variable's `m_bNeedsToInterpolate` (<c>c_baseentity.cpp:2828-2829</c>). One history here holds several engine
    /// variables (origin and angles share an entry), so the caller names which components are the one variable. The first
    /// entry of an empty history is a change; **a reset's entries are not** (`IsChange`, B891 review 13): `Reset()` is
    /// `ClearHistory` and three `AddToHead`s with no `NoteChanged` (<c>interpolatedvar.h:740-752</c>), so a restart at the
    /// head's value leaves the variable as it was. Until review 13 the reset counted, which B860 review 16 had reasoned
    /// cost listed frames only; Sonnet's fixture (`Motion_AnUnseenResetAtTheHeadsValueInsideTheRise_IsSettled`) showed
    /// `Motion` reporting a settled entity as changing. **A trim is not a generation** (B920): the oldest entry it keeps
    /// is compared with the dropped entry before it, and a change it dropped is answered as before it.
    /// </remarks>
    public int? LatestChange(int arrivedBy, int first, int count)
    {
        // Under the memo's lock with the index it reads, so a trim cannot move the entry between (B860 merge review 2).
        lock (_memoLock)
        {
            if (LatestChangeIndex(arrivedBy, first, count) is int index && index >= 0)
            {
                return _received[index];
            }

            // A change a trim dropped, carried (B920); an anchored copy's earlier flag is its source's (B891 review 13).
            if (LastReceivedAtOrBefore(arrivedBy) >= 0 && ChangedBefore(first, count) is { } dropped)
            {
                return dropped;
            }
        }

        return _source is { } source ? source.LatestChange(Math.Min(arrivedBy, _sourceFlagBy), first, count) : null;
    }

    /// <summary>
    /// For an <see cref="AnchoredCopy"/>, the last arrival of the source whose latches compared with the source's own head
    /// (B891 review 14; Fable, the cavecrew reviewer): the reset's tick when the first update there latched — its latch came
    /// before its reset (`c_baseanimating.cpp:4686`, `:4747`) — else the tick before. A later update at the reset's tick
    /// latched after a reset and compared with its seed (`interpolatedvar.h:633-649`), which the stored history does not
    /// hold; such a latch is taken to restate the seed, exactly so when the tick's updates carry one networked value.
    /// </summary>
    private int _sourceFlagBy;

    /// <summary>
    /// For an <see cref="AnchoredCopy"/>, the history it was copied from: what the variable's flag was before the copy's
    /// reset, which the copy does not hold (B891 review 13). `ClearHistory` leaves `m_bNeedsToInterpolate` alone, so with no
    /// re-arming latch since the reset the variable is as the update's own latch, in the source, left it.
    /// </summary>
    private InterpolatedHistory? _source;

    /// <summary>The copy's reset tick: frames before it pruned and bracketed the source's list.</summary>
    private int _sourceAt;

    /// <summary>The history a frame interpolated: the source for a copy's frames before its reset, else this one.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The list the engine held at that frame.</returns>
    internal InterpolatedHistory ListAt(int frame) => _source is { } source && frame < _sourceAt ? source : this;

    /// <summary>
    /// The changetime of the entry <see cref="LatestChange"/> names: the value a held variable keeps (B860 review 3).
    /// For a change a trim dropped, the changetime the untrimmed history answered, carried (B920 round 4, item 4).
    /// </summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">How many components; negative for the whole entry.</param>
    /// <returns>
    /// Its changetime, or the carried one for a dropped change, which may name no entry the history still holds; null
    /// when nothing has arrived.
    /// </returns>
    /// <remarks>
    /// The entry that changed it may since have been flushed by a later same-valued latch (B860 review 7, Fable): the first
    /// entry from it on that is still held carries the same value — nothing changed the variable since — and a live
    /// changetime, so sampling there is a fraction of zero on a real entry.
    /// </remarks>
    public int? LatestChangeTime(int arrivedBy, int first, int count)
    {
        lock (_memoLock)
        {
            int last = LastReceivedAtOrBefore(arrivedBy);
            int change = LatestChangeIndex(arrivedBy, first, count);

            // A change a trim dropped answers the changetime the untrimmed history held it at, carried (B920 round 4,
            // item 3); when every dropped entry from it on was flushed, the first kept entry still held, which carries
            // its value.
            if (change < 0 && last >= 0 && ChangedBefore(first, count) is not null)
            {
                float held = HeldBefore(first, count);

                if (!float.IsNaN(held) && !FlushedByAKeptEntry(held, last))
                {
                    return (int)held;
                }

                change = 0;
            }

            for (int index = change; index >= 0 && index <= last; index++)
            {
                if (_flushedAt[index] > arrivedBy)
                {
                    return (int)_changeTimes[index];
                }
            }

            if (change >= 0 || _source is null)
            {
                return null;
            }
        }

        // No latch re-armed the copy's variable since its reset: the value is the source's last change, which the reset's
        // seed repeats (the update's latch met it as the head and armed nothing), so sampling the copy there answers the seed.
        return _source.LatestChangeTime(Math.Min(arrivedBy, _sourceFlagBy), first, count);
    }

    /// <summary>The newest entry received by a tick that changed the components, or −1.</summary>
    /// <remarks>
    /// Compared with the entry appended before it, which is the head it met: `NoteChanged` `memcmp`s against
    /// `m_VarHistory[0]` BEFORE its `AddToHead` flushes the newer entries (<c>interpolatedvar.h:633-649</c>), so an entry
    /// this latch flushes is still the head it compares with; and an entry appended earlier cannot have been flushed before
    /// this one arrived, since only a later append flushes (B860 review 6, Sonnet).
    ///
    /// **Memoized per variable as the stretches of entries already examined, each starting at a change, with the changes in
    /// them** (B860 merge reviews 1-11). A player standing still latches the same origin every tick, so the walk back to his
    /// last real change ran the whole rest on every call. Every bounded single-cache design that followed lost one way:
    /// filling from the first entry scanned the whole history; one run thrashed, kept a gap or walked every time; two runs
    /// overlapped and evicted the one in use. A call inside a stretch is a binary search; any other walks back from its tick
    /// only to the first change or to the end of the stretch below, records what it found, and joins touching stretches —
    /// so each entry is examined at most once per walk that completes (a throw records nothing, and a retry walks again),
    /// and nothing is evicted. A trim clears it. The memo is asked
    /// only inside rise windows, so what it holds is the changes in the stretches those windows reached (*reasoned*).
    /// </remarks>
    private int LatestChangeIndex(int arrivedBy, int first, int count)
    {
        // `last` inside the lock too, so a trim cannot shorten the lists between reading it and examining to it (review 19).
        lock (_memoLock)
        {
            int last = LastReceivedAtOrBefore(arrivedBy);

            if (last < 0)
            {
                return -1;
            }

            Memos memos = _memos ??= new Memos();
            List<Stretch> stretches = memos.ChangeOf.TryGetValue((first, count), out List<Stretch>? known) ? known : [];
            int at = StretchAtOrBefore(stretches, last);

            if (at >= 0 && last <= stretches[at].End)
            {
                return stretches[at].NewestAtOrBefore(last);
            }

            // Nothing examined at `last`: walk back from it to the first change, or to the stretch below. The walk records
            // nothing in the memo (only the examined count), so a throw from `Same` leaves the memo as it was.
            Stretch? below = at >= 0 ? stretches[at] : null;
            Stretch? above = at + 1 < stretches.Count ? stretches[at + 1] : null;
            int change = WalkBackToChange(last, below?.End ?? -1, first, count);
            int answer = below is not null && change <= below.End ? below.Newest : change;

            // A step forward appends to the stretch below and a step back prepends to the one above, so neither allocates
            // nor copies (merge reviews 3-5 and review 24 had made both so; B860 merge review 12, lead and cavecrew).
            if (below is not null && change <= below.End + 1)
            {
                if (change > below.End)
                {
                    below.Later.Add(change);
                }

                below.End = last;
                JoinAbove(stretches, at);
            }
            else if (above is not null && last + 1 == above.Start)
            {
                above.Earlier.Add(change);
            }
            else
            {
                stretches.Insert(at + 1, new Stretch(change, last));
            }

            memos.ChangeOf[(first, count)] = stretches;

            return answer;
        }
    }

    /// <summary>The last stretch starting at or before <paramref name="index"/>, or -1.</summary>
    private static int StretchAtOrBefore(List<Stretch> stretches, int index)
    {
        int low = 0;
        int high = stretches.Count - 1;
        int found = -1;

        while (low <= high)
        {
            int middle = (low + high) / 2;

            if (stretches[middle].Start <= index)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>
    /// Joins the stretch above into one when they touch, moving the smaller one's changes into the larger, so filling gaps
    /// one at a time costs what it moves at most log-many times per change rather than the whole memo each time.
    /// </summary>
    private static void JoinAbove(List<Stretch> stretches, int at)
    {
        if (at + 1 >= stretches.Count || stretches[at].End + 1 != stretches[at + 1].Start)
        {
            return;
        }

        Stretch lower = stretches[at];
        Stretch upper = stretches[at + 1];

        if (lower.Count >= upper.Count)
        {
            for (int i = upper.Earlier.Count - 1; i >= 0; i--)
            {
                lower.Later.Add(upper.Earlier[i]);
            }

            lower.Later.AddRange(upper.Later);
            lower.End = upper.End;
            stretches.RemoveAt(at + 1);
        }
        else
        {
            for (int i = lower.Later.Count - 1; i >= 0; i--)
            {
                upper.Earlier.Add(lower.Later[i]);
            }

            upper.Earlier.AddRange(lower.Earlier);
            stretches.RemoveAt(at);
        }
    }

    /// <summary>
    /// Walking back from <paramref name="from"/>: the first change above <paramref name="floor"/>, or the floor when none
    /// lies above it. With a floor of -1 the walk ends on a change, since a generation start is one, or at -1 when the
    /// change was dropped by a trim (B920; <see cref="ChangedBefore"/> answers it).
    /// </summary>
    private int WalkBackToChange(int from, int floor, int first, int count)
    {
        int change = from;

        while (change > floor)
        {
            _entriesExamined++;

            if (IsChange(change, first, count))
            {
                break;
            }

            change--;
        }

        return change;
    }

    /// <summary>How many entries the latest-change walks have examined, for a test of the walk's floor.</summary>
    internal long EntriesExamined
    {
        get
        {
            lock (_memoLock)
            {
                return _entriesExamined;
            }
        }
    }

    /// <summary>How many changes a variable's latest-change memo holds, for a test to see what a walk kept.</summary>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count.</param>
    /// <returns>The count, or zero when the variable has no memo.</returns>
    internal int ChangesHeld(int first, int count)
    {
        lock (_memoLock)
        {
            int held = 0;

            if (_memos is { } memos && memos.ChangeOf.TryGetValue((first, count), out List<Stretch>? stretches))
            {
                foreach (Stretch stretch in stretches)
                {
                    held += stretch.Count;
                }
            }

            return held;
        }
    }

    /// <summary>
    /// Whether an entry's latch re-armed a variable: it differs from the one before it, or starts a history that is not a
    /// reset (an empty history's first latch, or a trim's first kept entry). **A reset's entries never are** (B891 review
    /// 13, Sonnet F1): `Reset()` is `ClearHistory` and three `AddToHead`s with no `NoteChanged` (`interpolatedvar.h:740-752`),
    /// and only a `NoteChanged` returning true sets `m_bNeedsToInterpolate` (`c_baseentity.cpp:2828-2829`); the update's own
    /// latch, stored before them, compared with the head before the reset (`c_baseanimating.cpp:4686`, `:4747`). So the walk
    /// passes over a reset into the generation before it, as the engine's flag survives `ClearHistory`. A width change is a
    /// reset too (`SetMaxCount`, `:1272`), and the walk then compares entries within each generation only: a reset entry is
    /// never compared, and the latch after it compares with the reset's third, of its own width.
    /// </summary>
    private bool IsChange(int index, int first, int count) =>
        !IsResetEntry(index) && (IsGenerationStart(index) || !SameAsBefore(index, first, count));

    /// <summary>Whether an entry is one of a <see cref="Reset"/>'s three.</summary>
    private bool IsResetEntry(int index)
    {
        int at = _resetStarts.BinarySearch(index);
        int start = at >= 0 ? at : ~at - 1;

        return start >= 0 && index < _resetStarts[start] + ResetEntries;
    }

    /// <summary>Where each <see cref="Reset"/>'s three begin, ascending; a trim leaves a partly dropped one negative.</summary>
    private readonly List<int> _resetStarts = [];

    /// <summary>How many <see cref="Reset"/> calls this history holds: counted by the call, for a probe's control (B243).</summary>
    internal int ResetCount => _resetStarts.Count;

    /// <summary>
    /// One prune of the engine's list, carried for the same-tick-latch probe (B891 review 13): <see cref="Truncated"/>, the
    /// replay's own step, rather than a second reading of it.
    /// </summary>
    /// <param name="start">The oldest entry still held.</param>
    /// <param name="through">The newest append the list holds.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="cut">Its cut.</param>
    /// <returns>The new oldest entry, or null when the prune removed nothing.</returns>
    internal int? PruneOnce(int start, int through, int frame, double cut) => Truncated(start, through, frame, cut);

    /// <summary>
    /// A stretch of entries the latest-change memo examined, from its first change through <see cref="End"/>, and every
    /// change in it: <see cref="Earlier"/> newest first, then <see cref="Later"/> ascending, never empty.
    /// </summary>
    private sealed class Stretch
    {
        /// <summary>A stretch holding one change, examined through <paramref name="end"/>.</summary>
        /// <param name="change">The change, its first entry.</param>
        /// <param name="end">The last entry examined.</param>
        public Stretch(int change, int end)
        {
            Later.Add(change);
            End = end;
        }

        /// <summary>Changes below <see cref="Later"/>, newest first: a step back adds here.</summary>
        public List<int> Earlier { get; } = [];

        /// <summary>Changes ascending: a step forward adds here.</summary>
        public List<int> Later { get; } = [];

        /// <summary>The last entry examined.</summary>
        public int End { get; set; }

        /// <summary>
        /// The first entry, always a change; or -1 when a trim dropped the change, which <see cref="ChangedBefore"/>
        /// answers (B920).
        /// </summary>
        public int Start => Earlier.Count > 0 ? Earlier[^1] : Later[0];

        /// <summary>The newest change.</summary>
        public int Newest => Later[^1];

        /// <summary>How many changes it holds.</summary>
        public int Count => Earlier.Count + Later.Count;

        /// <summary>The newest change at or before <paramref name="index"/>, which is at or past <see cref="Start"/>.</summary>
        /// <param name="index">An entry in the stretch.</param>
        /// <returns>The change.</returns>
        public int NewestAtOrBefore(int index)
        {
            if (Later[0] <= index)
            {
                int at = Later.BinarySearch(index);

                return Later[at >= 0 ? at : ~at - 1];
            }

            // Earlier descends, so the first at or before `index` is the newest; Start guarantees there is one.
            int low = 0;
            int high = Earlier.Count - 1;

            while (low < high)
            {
                int middle = (low + high) / 2;

                if (Earlier[middle] <= index)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            return Earlier[low];
        }
    }

    /// <summary>The memos, made by the first read that needs one: most histories never enter a rise window (review 18).</summary>
    private Memos? _memos;

    /// <summary>Guards the memos, which a read extends: samplers read one history from more than one thread.</summary>
    /// <remarks>
    /// A trim shifts the lists and clears the memos under it too, which protects the MEMO reads only: `BracketVariable`,
    /// the floors and `ValuesAt` read the lists unlocked, and a trim computes its drop before the lock and reallocates after
    /// it. That is safe because trims run before any sampler exists (the timeline's build refuses samples while it trims),
    /// not because of this lock (B860 review 19, Fable). Nor does `Add` clear the settle cursors: they rely on the same
    /// build-before-sample order, which the model reset keeps since B870 moved it into the build.
    /// </remarks>
    private readonly object _memoLock = new();

    /// <summary>Entries the walks examined, under <see cref="_memoLock"/>; read by <see cref="EntriesExamined"/>.</summary>
    private long _entriesExamined;

    /// <summary>What <see cref="LatestChangeIndex"/> and <see cref="SettleFrame{TState}"/> remember.</summary>
    private sealed class Memos
    {
        /// <summary>For each variable, the stretches of entries examined, ascending and disjoint.</summary>
        public Dictionary<(int First, int Count), List<Stretch>> ChangeOf { get; } = [];

        /// <summary>Scan cursors, keyed by what the scan depends on.</summary>
        /// <remarks>
        /// One per schedule, variable and re-arming tick, freed only by a trim: for a variable that changes every tick, one
        /// per frame a rise window examined — bounded by the windows' frames (*reasoned*, review 27, Fable). One clock, the
        /// playthrough's, on every path (D270).
        /// </remarks>
        public Dictionary<SettleKey, (int Through, int? Settled)> Cursors { get; } = [];

        /// <summary>
        /// The cursors a trim carried from the untrimmed history (<see cref="PrimeSettle"/>), started from when none is
        /// kept: under the track's own schedule, whichever instance holds it (B920 round 5).
        /// </summary>
        public Dictionary<(int First, int Count, int Changed), (int Through, int? Settled)> Primed { get; } = [];

        /// <summary>The pruned floor's replay, the start after each frame from the generation's first or a trim's cut (B891 review 12).</summary>
        /// <remarks>One per schedule step, variable, generation and trim cut, freed only by a trim (B920 port, part 6).</remarks>
        public Dictionary<(object Schedule, int First, int Count, int Generation, int Carried), FloorStarts> Floors { get; } = [];

        /// <summary>
        /// A trim's carried entries still held after each frame from its cut, per schedule step, variable and cut
        /// (<see cref="HeldAfter"/>), freed only by a trim.
        /// </summary>
        public Dictionary<(object Schedule, int First, int Count, int Cut), List<(int Low, int High)>> Held { get; } = [];

        /// <summary>The furthest-aiming pruning frame through a frame, per schedule step, variable and generation.</summary>
        public Dictionary<(object Schedule, int First, int Count, int Cleared), FurthestPruning> Furthest { get; } = [];

        /// <summary>The engine's list after each unseen reset, by the reset's tick and seed, with the value it seeded.</summary>
        public Dictionary<(int Time, int Seed), CopyKept> Copies { get; } = [];
    }

    /// <summary>An anchored copy kept: the seed it was built from, and the last source entry it holds (B891 review 14).</summary>
    /// <param name="Values">The anchor's seed values the copy was built from.</param>
    /// <param name="Copy">The copy; never extended once published.</param>
    /// <param name="Through">The last source index it holds, or <see cref="int.MaxValue"/> for the whole generation.</param>
    private sealed record CopyKept(float[] Values, InterpolatedHistory Copy, int Through)
    {
    }

    /// <summary>The latest pruning frame aiming furthest among those through <see cref="Through"/>, or none (B891 review 12).</summary>
    /// <param name="Through">The last frame the answer covers.</param>
    /// <param name="Target">That frame's target.</param>
    /// <param name="Frame">That frame.</param>
    /// <param name="Found">Whether any frame through it pruned.</param>
    internal readonly record struct FurthestPruning(int Through, double Target, int Frame, bool Found);

    /// <summary>What <c>ScenePropTrack.LastListedTarget</c> last answered for a key, if anything (B891 review 12).</summary>
    /// <param name="key">The schedule step, the variable's components and the generation's arrival.</param>
    /// <param name="known">The answer, through some frame.</param>
    /// <returns>Whether one is kept.</returns>
    /// <remarks>Valid once the history is built, as the settle cursors are; a trim clears it.</remarks>
    internal bool TryFurthest((object Schedule, int First, int Count, int Cleared) key, out FurthestPruning known)
    {
        lock (_memoLock)
        {
            known = default;
            return _memos is { } memos && memos.Furthest.TryGetValue(key, out known);
        }
    }

    /// <summary>Keeps <see cref="TryFurthest"/>'s answer for a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="answer">The answer.</param>
    internal void KeepFurthest((object Schedule, int First, int Count, int Cleared) key, FurthestPruning answer)
    {
        lock (_memoLock)
        {
            (_memos ??= new Memos()).Furthest[key] = answer;
        }
    }

    /// <summary>A settle cursor's key.</summary>
    private readonly record struct SettleKey(object Schedule, int First, int Count, int Changed);

    /// <summary>
    /// The first frame from <paramref name="changed"/> through <paramref name="last"/> at which
    /// <paramref name="settles"/> holds, memoized (B860 merge review).
    /// </summary>
    /// <param name="schedule">The schedule the frames' targets come from: part of the key, since another gives other frames.</param>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count.</param>
    /// <param name="changed">The re-arming latch's tick, where the scan starts.</param>
    /// <param name="last">The last frame to ask.</param>
    /// <param name="state">What <paramref name="settles"/> needs, passed so the callback captures nothing (review 18).</param>
    /// <param name="settles">Whether a frame settled the variable: a function of the frame alone for one key.</param>
    /// <param name="askedFrom">
    /// The first frame <paramref name="settles"/> can answer yes for, when later than <paramref name="changed"/>: the
    /// scan starts there, the key unchanged (B920 round 1, item 2).
    /// </param>
    /// <typeparam name="TState">The callback's state.</typeparam>
    /// <returns>That frame, or null when none through <paramref name="last"/> did.</returns>
    /// <remarks>
    /// A variable that never settles — a standing player re-latched every tick never has its newest entry as `newer` —
    /// scanned every frame since its last change on every call. The scan's answer at a frame does not depend on when it
    /// is asked, so the cursor carries on from where the last call stopped; a trim clears it. The first scan for a key
    /// still walks from the change, once (*not measured* on a populated demo).
    /// **Valid only once the history is built through the frames asked**: an entry appended later at a tick a cursor has
    /// passed would change that frame's answer. The timeline builds every track before any sample (review 19, Sonnet);
    /// an incremental build would have to clear the memos on such an append.
    /// </remarks>
    /// <param name="own">
    /// Whether <paramref name="schedule"/> is the track's own, the one a trim primed under (<see cref="PrimeSettle"/>).
    /// </param>
    internal int? SettleFrame<TState>(
        object schedule, int first, int count, int changed, int last, TState state, Func<int, TState, bool> settles,
        int askedFrom = int.MinValue, bool own = false)
    {
        ArgumentNullException.ThrowIfNull(settles);

        SettleKey key = new(KeyOf(schedule), first, count, changed);
        Memos read;
        int through;

        lock (_memoLock)
        {
            read = _memos ??= new Memos();
            int? settled;
            (through, settled) = read.Cursors.TryGetValue(key, out (int Through, int? Settled) known) ||
                (own && read.Primed.TryGetValue((first, count, changed), out known))
                ? known
                : (Math.Max(changed, askedFrom) - 1, null);

            if (settled is { } found)
            {
                return found <= last ? found : null;
            }
        }

        // **The scan runs outside the lock** (B891 review 13): its callback reads the history's other memos, which take this
        // lock again — the latest change, and since review 13 the frame's pruned floor — and the re-entry was the
        // `Monitor.Enter_Slowpath` the profile of the single-threaded cost probe charged to the memo lock (no other thread
        // ran, so it was recursion, not contention). Each frame's answer is a function of the frame for one key, so a
        // thread that scanned meanwhile found the same frames; the cursor only moves forward.
        int? settledAt = null;

        for (int frame = through + 1; frame <= last; frame++)
        {
            if (frame == through + 1)
            {
                // Read by a test of where scans start (B920 round 1, item 2); only the first frame can be the lowest.
                lock (_memoLock)
                {
                    _lowestSettleAsked = Math.Min(_lowestSettleAsked, frame);
                }
            }

            if (settles(frame, state))
            {
                settledAt = frame;
                break;
            }
        }

        // Into the memo read above: the memo holds frames, not indices, so a trim between cannot make it wrong, and a memo a
        // trim replaced is no longer read.
        lock (_memoLock)
        {
            if (last > through &&
                (!read.Cursors.TryGetValue(key, out (int Through, int? Settled) now) ||
                    (now.Settled is null && now.Through < (settledAt ?? last))))
            {
                read.Cursors[key] = (settledAt ?? last, settledAt);
            }
        }

        return settledAt;
    }

    /// <summary>
    /// The lowest frame any <see cref="SettleFrame{TState}"/> scan has asked since the last trim (or construction), for
    /// a test of its start; a trim resets it.
    /// </summary>
    internal int LowestSettleAsked
    {
        get
        {
            lock (_memoLock)
            {
                return _lowestSettleAsked;
            }
        }
    }

    private int _lowestSettleAsked = int.MaxValue;

    /// <summary>
    /// Restores a <see cref="SettleFrame{TState}"/> cursor a trim cleared, as the untrimmed history answered it (B876 review
    /// 3, item 5): a variable armed before the cut and scanned from there would otherwise rescan entries the trim dropped.
    /// </summary>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count.</param>
    /// <param name="changed">The arming tick the scan starts at.</param>
    /// <param name="through">The last frame the scan asked.</param>
    /// <param name="settled">The settle frame it found, or null.</param>
    /// <remarks>
    /// **Under the track's own schedule, not an instance of it** (B920 round 5): a checkpoint trims before the
    /// window's `Finish` builds the schedule it samples under, a new instance, so a key on the trim's instance was
    /// never read. The trim computes the cursor under the schedule of the con vars read by then
    /// (`DemoTimeline.Builder.Trim`), which gives every frame through the cut the delay the finished schedule gives it;
    /// only a scan asked under its own schedule (<see cref="SettleFrame{TState}"/>'s <c>own</c>) starts from it.
    /// </remarks>
    internal void PrimeSettle(int first, int count, int changed, int through, int? settled)
    {
        lock (_memoLock)
        {
            (_memos ??= new Memos()).Primed[(first, count, changed)] = (through, settled);
        }
    }

    /// <summary>A settle cursor's schedule key: the whole schedule a prefix belongs to (B876 review 4, item 2).</summary>
    private static object KeyOf(object schedule) => schedule is InterpolationSchedule stepped ? stepped.Family : schedule;

    /// <summary>
    /// Where the engine's list started before the frame <paramref name="cutAt"/> ran (B860 review 10, B891 review 11).
    /// </summary>
    /// <param name="threshold">The cut of <paramref name="cutAt"/>, no lower than any earlier frame's in the generation.</param>
    /// <param name="cutAt">The frame.</param>
    /// <param name="generation">The generation's first entry.</param>
    /// <param name="cutEarlier">Whether an entry, by index, was already gone from the engine's history.</param>
    /// <returns>An index every older live entry of the generation was pruned before; the generation's first when none was.</returns>
    /// <remarks>
    /// A prune removes the OLDEST live entries (`Truncate( i + 3 )`, <c>interpolatedvar.h:791</c>) and the live list is
    /// in arrival order (<see cref="Truncated"/>), so what earlier frames removed is a prefix of the live entries: the
    /// newest pruned one ends it. Every pruned entry lies below the cut of the frame that removed it, which is no higher
    /// than <paramref name="threshold"/>, so the walk starts at the newest live entry below it.
    /// </remarks>
    private int StartBefore(double threshold, int cutAt, int generation, Func<int, bool> cutEarlier)
    {
        for (int index = LastReceivedAtOrBefore(cutAt - 1); index >= generation; index--)
        {
            if (_flushedAt[index] <= cutAt - 1 || _changeTimes[index] >= threshold)
            {
                continue;
            }

            if (cutEarlier(index))
            {
                return index + 1;
            }
        }

        return generation;
    }

    /// <summary>Whether an entry is in the engine's list after the append at <paramref name="through"/>, on its frame.</summary>
    /// <param name="index">The entry, received by then.</param>
    /// <param name="through">The last append counted: an entry received on <paramref name="frame"/>, or any earlier one.</param>
    /// <param name="frame">The frame.</param>
    /// <remarks>
    /// **Each append flushes as it arrives** (B891 review 11, the cavecrew reviewer): `AddToHead` removes every entry at or
    /// after its own changetime (<c>interpolatedvar.h:707-718</c>), so an entry flushed on this frame left the list at
    /// the first later append of this frame stamped at or before it, not at the frame's start. The flush is stored as a
    /// tick (<see cref="Add"/>), which is why the append is found again here. A `Reset()` sibling (<c>:745</c>) shares its
    /// generation's changetime without flushing; it is mistaken for a flusher only of an entry a later latch of the same
    /// frame flushes, and only on a boundary where every live entry is the reset's own, above that frame's cut.
    /// </remarks>
    private bool LiveAfter(int index, int through, int frame)
    {
        int flushed = _flushedAt[index];

        if (flushed != frame)
        {
            return flushed > frame;
        }

        for (int other = index + 1; other <= through; other++)
        {
            if (_received[other] == frame && _generationStarts[other] == _generationStarts[index] &&
                _changeTimes[other] <= _changeTimes[index])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The prune points of one frame, in order: every append received on it, or the frame's end when none was (B891 review 11).
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The first and last append received on it, or an empty range ending at the last received before it.</returns>
    /// <remarks>
    /// **Every latch prunes on its own, in arrival order, with its own flush** (`NoteChanged`, <c>interpolatedvar.h:649</c>
    /// then <c>:667</c>), and the frame's `Interpolate` prunes after them at the same cut (<c>:1057</c>), which repeats the
    /// last latch's prune and removes nothing more: `Truncate( i + 3 )` on a list already cut there finds the same entry.
    /// So a frame with appends prunes once per append, and a frame with none prunes once if the variable is listed.
    /// </remarks>
    private (int First, int Last) AppendsOn(int frame) =>
        (LastReceivedAtOrBefore(frame - 1) + 1, LastReceivedAtOrBefore(frame));

    /// <summary>
    /// Where the list starts after one `RemoveEntriesPreviousTo`, given where it started before (B891).
    /// </summary>
    /// <param name="start">The oldest entry still held before the prune; everything older is gone.</param>
    /// <param name="through">The newest append the list holds: the latch pruning, or the last received by the frame.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="cut">Its cut.</param>
    /// <returns>The new oldest entry, or null when the prune removed nothing.</returns>
    /// <remarks>
    /// `Truncate( i + 3 )` keeps the newest entry older than the cut and the two before it (<c>interpolatedvar.h:782-795</c>).
    /// **The live entries are oldest first in arrival order with rising changetimes** (B891 review 11, Codex asked): by
    /// induction over appends, since each `AddToHead` with `bFlushNewer` removes every live entry at or after its own
    /// changetime before it adds itself at the head (<c>:707-718</c>), it is the newest arrival and above every entry left;
    /// a prune removes only the oldest; and `Reset()`'s three share one changetime, so the order is non-decreasing there.
    /// So the walk goes forward from <paramref name="start"/>, stops at the first live entry at or past the cut, and the
    /// third newest before that is the oldest kept.
    /// </remarks>
    private int? Truncated(int start, int through, int frame, double cut)
    {
        int oldest = -1;
        int middle = -1;
        int newest = -1;
        int below = 0;

        for (int index = start; index <= through; index++)
        {
            if (!LiveAfter(index, through, frame))
            {
                continue;
            }

            if (_changeTimes[index] >= cut)
            {
                break;
            }

            (oldest, middle, newest) = (middle, newest, index);
            below++;
        }

        return below > 3 ? oldest : null;
    }

    /// <summary>
    /// One frame's prunes in the engine's order, from where the list started (B891 review 11; B920 round 14, the order
    /// per the coordinator's round-17 decision): each append's `NoteChanged` prune after its own flush, at the latch cut
    /// (<c>interpolatedvar.h:649</c>, then <c>:667</c>), then, if the frame interpolated the variable, its `Interpolate`
    /// prune at the listed cut (<c>:1057</c>).
    /// </summary>
    /// <param name="start">The oldest entry held before the frame.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="rule">The frame's two cuts and whether it interpolated the variable.</param>
    /// <param name="latchesOnly">The drawn frame: its latches prune before it interpolates, its listing after.</param>
    /// <returns>The oldest entry held after it.</returns>
    private int Replay(int start, int frame, PruneRule rule, bool latchesOnly = false)
    {
        (int first, int last) = AppendsOn(frame);

        if (first <= last)
        {
            // `NoteChanged` cuts at the packet's `curtime` (B920 round 14), on the list right after each append's flush.
            double latchCut = rule.LatchCut(frame);

            for (int latch = Math.Max(first, start); latch <= last; latch++)
            {
                if (Truncated(start, latch, frame, latchCut) is { } kept)
                {
                    start = kept;
                }
            }
        }

        // Whether the frame interpolated is asked only when its prune would remove something (B920 port, part 6): it is the
        // costly question, and most frames' cut leaves the list as it was.
        return !latchesOnly && Truncated(start, last, frame, rule.ListedCut(frame)) is { } listed && rule.Listed(frame)
            ? listed
            : start;
    }

    /// <summary>
    /// What fixes a variable's prunes as functions of the frame alone (B920 on B891): the cut a latch read on a frame prunes
    /// at, the cut its `Interpolate` prunes at, and whether it interpolated the variable.
    /// </summary>
    /// <remarks>
    /// The questions go to <see cref="Cuts"/> with the rule as their context, not through closures (B920 port, part 3):
    /// three capturing delegates per floor query were four allocations per variable per sample.
    /// </remarks>
    /// <param name="Cuts">What answers: the track, or a test's fixed cuts.</param>
    /// <param name="History">The variable's history.</param>
    /// <param name="Schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="Variable">Which engine variable of the history.</param>
    /// <param name="Extra">`EXTRA_INTERPOLATION_HISTORY_STORED` in ticks.</param>
    internal readonly record struct PruneRule(
        IPruneCuts Cuts, InterpolatedHistory? History = null, InterpolationSchedule? Schedule = null,
        ScenePropTrack.HistoryVariable Variable = default, double Extra = 0d)
    {
        /// <summary>`NoteChanged`'s cut: the packet's `curtime` less the delay and the extra kept.</summary>
        public double LatchCut(int frame) => Cuts.LatchCut(this, frame);

        /// <summary>`Interpolate`'s cut: the frame's target less the extra kept.</summary>
        public double ListedCut(int frame) => Cuts.ListedCut(this, frame);

        /// <summary>Whether the frame interpolated the variable.</summary>
        public bool Listed(int frame) => Cuts.Listed(this, frame);
    }

    /// <summary>What answers a <see cref="PruneRule"/>'s three questions, given the rule.</summary>
    internal interface IPruneCuts
    {
        /// <summary>`NoteChanged`'s cut at a frame.</summary>
        public double LatchCut(in PruneRule rule, int frame);

        /// <summary>`Interpolate`'s cut at a frame.</summary>
        public double ListedCut(in PruneRule rule, int frame);

        /// <summary>Whether the frame interpolated the variable.</summary>
        public bool Listed(in PruneRule rule, int frame);
    }

    /// <summary>
    /// Whether a frame before <paramref name="cutAt"/> had already cut an entry out of the engine's history (B860 review
    /// 10, Fable).
    /// </summary>
    /// <param name="index">The entry.</param>
    /// <param name="cutAt">The frame whose cut is being taken; only frames before it are asked.</param>
    /// <param name="rule">The frames' two cuts and whether each interpolated the variable.</param>
    /// <param name="lowest">The first frame asked: a trim's cut, whose earlier frames its carry answers (B920).</param>
    /// <returns>
    /// True when some prune of such a frame from the entry's arrival on — each latch's after its own flush at the latch
    /// cut, then the frame's own at the listed cut if it interpolated — held three live entries newer than it below its cut.
    /// </returns>
    /// <remarks>
    /// `Truncate( i + 3 )` keeps the newest entry below the cut and two more (<c>interpolatedvar.h:782-795</c>), so an entry
    /// is deleted exactly when three live entries newer than it are below the cut. An entry that arrived before this one
    /// with a later changetime was flushed by it (`AddToHead`, <c>:649</c>), so every newer entry counted arrived after it,
    /// and none of them can have been cut before it without cutting it too: counting the unflushed ones is enough.
    /// </remarks>
    private bool CutBefore(int index, int cutAt, PruneRule rule, int lowest)
    {
        double changeTime = _changeTimes[index];
        int generation = _generationStarts[index];

        // **No frame before the third newer entry arrived held three** (B860 review 11, Sonnet): the walk starts there, so
        // an entry at rest for a long time costs the frames since its third newer arrival, not every frame since its own.
        int? third = null;

        for (int other = index + 1, newer = 0; other < _received.Count && _received[other] < cutAt; other++)
        {
            if (_generationStarts[other] == generation && _changeTimes[other] > changeTime && ++newer == 3)
            {
                third = _received[other];
                break;
            }
        }

        if (third is not { } earliest)
        {
            return false;
        }

        for (int frame = cutAt - 1; frame >= Math.Max(earliest, lowest); frame--)
        {
            // Each append's prune in turn, on the list as it stood after that append (B891 review 11), at the latch cut;
            // then the frame's own, at the listed cut, if it interpolated the variable (`interpolatedvar.h:667`, `:1057`).
            (int first, int last) = AppendsOn(frame);
            double latchCut = first <= last ? rule.LatchCut(frame) : double.NegativeInfinity;

            for (int through = Math.Max(first, index + 1); latchCut > changeTime && through <= last; through++)
            {
                if (HeldNewerBelow(index, through, frame, latchCut) == 3)
                {
                    return true;
                }
            }

            double listedCut = rule.ListedCut(frame);

            if (listedCut > changeTime && HeldNewerBelow(index, last, frame, listedCut) == 3 && rule.Listed(frame))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// How many entries newer than <paramref name="index"/> and below a cut the list held after the append at
    /// <paramref name="through"/>, up to three.
    /// </summary>
    private int HeldNewerBelow(int index, int through, int frame, double cut)
    {
        double changeTime = _changeTimes[index];
        int generation = _generationStarts[index];
        int newer = 0;

        for (int other = index + 1; other <= through && newer < 3; other++)
        {
            if (_generationStarts[other] == generation && _changeTimes[other] > changeTime && _changeTimes[other] < cut &&
                LiveAfter(other, through, frame))
            {
                newer++;
            }
        }

        return newer;
    }

    /// <summary>
    /// Where a cold floor memo may start instead of the generation's first frame (B920 port, part 6): a frame that pruned,
    /// whose cut is no lower than any earlier frame's in this generation (the furthest-aiming), and that cut.
    /// </summary>
    /// <param name="Threshold">The cut of <paramref name="CutAt"/>.</param>
    /// <param name="CutAt">The frame.</param>
    internal readonly record struct FloorSeed(double Threshold, int CutAt);

    /// <summary>
    /// The changetime of the oldest entry a client holds now, after every frame that pruned the history (B860 review 9,
    /// B891).
    /// </summary>
    /// <param name="lastFrame">The last frame whose prune counts: the frame before the one being drawn.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>That changetime, or null when nothing is live.</returns>
    /// <remarks>
    /// **The engine prunes the list as it stands, at every pruning frame, and a removed entry never returns** (B891,
    /// Fable): `RemoveEntriesPreviousTo` at `Interpolate` (<c>interpolatedvar.h:1057</c>) and at a latch (<c>:667</c>),
    /// `Truncate( i + 3 )` (<c>:791</c>). So an entry is gone exactly when some prune at or after its arrival — each latch's
    /// own, on the list right after that latch's flush, or a listed frame's with no latch (B891 review 11) — held three
    /// live entries newer than it below that prune's cut; the floor is not any one frame's, neither the
    /// furthest-aiming (which may prune nothing: a reset's own entries sit above its cut) nor a maximum of each frame's
    /// kept floor (a later arrival stamped below that is held, since `AddToHead` flushes only newer entries, <c>:707-718</c>).
    /// </remarks>
    /// <remarks>
    /// **Every frame in order, as the engine prunes its one list in place** (B920 port, part 6): from the generation's
    /// first frame, or a trim's cut, to <paramref name="lastFrame"/>, each latch of a frame pruning in turn after its own
    /// flush (<c>:667</c>), then the frame's own prune if it interpolated the variable, latch or none (<c>:1057</c>; `Replay`,
    /// B891 review 11, B920 round 14): the list only ever loses its oldest entries to a prune
    /// and its newest to a flush, so "every entry from here on that is live" is the whole state. Entries that arrive by
    /// <paramref name="arrivedBy"/> after the last frame are pruned only by that frame's own latches (the remark below);
    /// its listing prunes after it interpolates. **Frames a tick apart** (B869): the frame before the drawn one is the
    /// last whose listing pruned.
    /// </remarks>
    /// <param name="variable">
    /// What fixes <paramref name="rule"/>'s three functions as functions of the frame alone: the schedule
    /// instance and the variable's components. Two calls with equal keys must pass the same rule; a fresh key
    /// replays from scratch, which is how the tests compare against an unmemoized replay (B891 review 13 deleted the
    /// separate unmemoized overload, read only by tests, D180).
    /// </param>
    /// <remarks>
    /// **Memoized: each frame's replayed start is remembered**, per schedule step, variable, generation and trim cut, so
    /// a later sample replays only the frames it adds (B891 review 12; B920 port, part 6).
    /// **Exact because every frame's replay is a function of the history and the frame alone**: `Replay` of a frame reads
    /// the appends received by it and flush ticks, which a later append moves only to a tick after that frame — so the
    /// start after frame F is the same whichever later tick asks, and consecutive samples differ by the frames between
    /// them. The tick asked enters only through the generation (a key part) and the final live-entry walk, which runs
    /// every call. Valid once the history is built, as the settle cursors are; a trim clears it. Proved equal to a fresh
    /// key's replay by <c>PrunedFloorMemoTests</c>.
    /// **Until part 6 the memo was keyed on the furthest-aiming frame and its cut** and rebuilt the list before it by a
    /// backward walk; B920's packet-clock latch cut moved that key on most ticks, so most samples walked back afresh
    /// (`docs/measurements/2026-12-07-b920-port-latch-cut-cost.md`, a 110 ms sample). The walk now seeds a cold key only
    /// (<see cref="FloorSeed"/>), and the key no longer holds it (`docs/measurements/2026-12-07-b920-port-linear-floor-memo.md`).
    /// </remarks>
    /// <param name="rule">The frames' two cuts and whether each interpolated the variable.</param>
    /// <param name="seed">
    /// Where a cold memo may start (<see cref="FloorSeed"/>); none replays from the generation's first frame, which is
    /// exact and how the tests compare.
    /// </param>
    /// <param name="carried">
    /// What a trim answered for the frames before its cut (B920 round 12; main keeps no floor across a trim): the cut,
    /// the floor then (negative infinity for none), and the dropped entries still held then. An entry received before the
    /// cut and below that floor is gone; only frames from the cut on are asked of the kept entries, and of the carried
    /// ones (<see cref="WithHeldCarry"/>).
    /// </param>
    /// <remarks>
    /// **The drawn frame's own latches prune before it interpolates** (B920 round 14, the engine model's seed 93): when
    /// <paramref name="arrivedBy"/> is the frame after <paramref name="lastFrame"/>, its appends are replayed at the latch
    /// cut, unmemoized, and its listed prune, which comes after the interpolation, is not.
    /// </remarks>
    internal int? PrunedFloor(
        (object Schedule, int First, int Count) variable, int lastFrame, int arrivedBy, PruneRule rule, TrimCarry? carried,
        FloorSeed? seed = null)
    {
        ArgumentNullException.ThrowIfNull(rule.Cuts);

        int last = LastReceivedAtOrBefore(arrivedBy);

        if (last < 0)
        {
            return null;
        }

        if (CountingCosts)
        {
            Interlocked.Increment(ref s_floorsAsked);
        }

        return WithHeldCarry(
            DrawnFloor(LinearStart(variable, _generationStarts[last], lastFrame, rule, carried, seed), lastFrame, last, arrivedBy, rule),
            variable, lastFrame, arrivedBy, rule, carried);
    }

    /// <summary>
    /// The engine list's start after <paramref name="lastFrame"/>, replayed frame by frame from an origin and memoized per
    /// schedule step, variable, generation and trim cut (B920 port, part 6).
    /// </summary>
    /// <remarks>
    /// **An ask's origin** is the later of the generation's first frame and a trim's cut, or its seed's frame when that is
    /// later still and no later than the frame after the asked one. **A cold ask, or one before the stored memo's origin,
    /// builds a memo from its own origin, which replaces the stored one only if that origin is earlier**; so the origin moves
    /// only down. A seed's frame bounds every earlier cut, so the list before it is a prefix of the live entries removed
    /// (<see cref="StartBefore"/>, B860 review 10); without one a cold key replays the whole generation, which on
    /// `rgl-pug-2026-08-10-pov` cost a 600 ms sample.
    /// </remarks>
    private int LinearStart(
        (object Schedule, int First, int Count) variable, int generation, int lastFrame, PruneRule rule, TrimCarry? carried,
        FloorSeed? seed)
    {
        // A trim's carry answers the frames from its cut on: the drawn frame at the cut replays through `Cut − 1`, so only
        // an ask for an earlier drawn frame replays the kept entries alone. A trimmed window is asked from its cut on, so
        // production never takes that branch (B920 port, part 6 review).
        if (carried is { } trim && lastFrame < trim.Cut - 1)
        {
            carried = null;
        }

        (object, int, int, int, int) key =
            (variable.Schedule, variable.First, variable.Count, generation, carried?.Cut ?? int.MinValue);
        FloorStarts? memo;
        Memos read;
        int through;
        int start;

        lock (_memoLock)
        {
            read = _memos ??= new Memos();

            if (read.Floors.TryGetValue(key, out memo) && lastFrame >= memo.Origin && lastFrame <= memo.Through)
            {
                return memo.StartAfter(lastFrame);
            }
        }

        // A cold key, or an ask before the memo's origin (a rewind): a memo from this ask's origin replaces it, so the
        // frames from there are replayed once rather than on every ask until playback reaches the old origin (B920 port,
        // part 6 review). The replaced memo's later frames are replayed again as they are asked: equal values.
        if (memo is null || lastFrame < memo.Origin)
        {
            int origin = Math.Max(_received[generation], carried?.Cut ?? int.MinValue);

            // A seed bounds the frames before its own; a frame asked before it replays from the origin.
            if (seed is { } seeded && seeded.CutAt > origin && seeded.CutAt <= lastFrame + 1)
            {
                origin = seeded.CutAt;
            }

            int first = OriginStart(origin, generation, rule, carried, origin == seed?.CutAt ? seed : null);
            FloorStarts fresh = new(origin - 1, first);

            lock (_memoLock)
            {
                if (!read.Floors.TryGetValue(key, out memo) || fresh.Origin < memo.Origin)
                {
                    memo = fresh;
                    read.Floors[key] = memo;
                }
            }
        }

        // **Checked again under the lock that reads where the memo ends** (B920 port, part 6 review, Fable): another reader
        // may have carried it past this frame since the first look, and replaying from its end would answer a later frame.
        lock (_memoLock)
        {
            if (lastFrame <= memo.Through)
            {
                return memo.StartAfter(lastFrame);
            }

            through = memo.Through;
            start = memo.Changes[^1].Start;
        }

        // A miss: this call replays frames (B891 review 13, Haiku — counted after the lookup, so a hit is not a replay).
        if (CountingCosts)
        {
            Interlocked.Increment(ref s_floorsReplayed);
        }

        List<(int Frame, int Start)>? changes = null;

        for (int frame = through + 1; frame <= lastFrame; frame++)
        {
            int next = Replay(start, frame, rule);

            if (CountingCosts)
            {
                Interlocked.Increment(ref s_framesReplayed);
            }

            if (next != start)
            {
                (changes ??= []).Add((frame, next));
                start = next;
            }
        }

        BeforeMemoMerge?.Invoke();

        // **The replay runs outside the lock** (B891 review 12, the profile): its callbacks take the same lock for the
        // settle cursors. **No trim lands between the two locks** (B891 review 14): `TrimBefore`'s one production caller is
        // the checkpoint pass's own builder, read by no other thread, and a handed-out timeline refuses a trim.
        lock (_memoLock)
        {
            // Append only what is past what the memo holds now: equal values, whoever computed them first.
            for (int index = 0; changes is not null && index < changes.Count; index++)
            {
                if (changes[index].Frame > memo.Through)
                {
                    memo.Changes.Add(changes[index]);
                }
            }

            memo.Through = Math.Max(memo.Through, lastFrame);
        }

        return start;
    }

    /// <summary>
    /// The list's start before <paramref name="origin"/> ran: past what a trim's carry cut, and past what the frames before
    /// a seed's frame cut (<see cref="CutBefore"/>, B860 review 10).
    /// </summary>
    /// <remarks>
    /// Apart from <see cref="LinearStart"/> because its lambda captures (B920 port, part 3): the closure is made on entry
    /// to the method that declares it, and this one runs only when a key is first seen. An entry at or above the seed's
    /// cut was cut by no earlier frame; an entry below a carry's floor may have been, so the threshold is the higher.
    /// </remarks>
    private int OriginStart(int origin, int generation, PruneRule rule, TrimCarry? carried, FloorSeed? seed)
    {
        int lowest = carried?.Cut ?? int.MinValue;
        double threshold = seed is { } seeded
            ? Math.Max(seeded.Threshold, carried?.Floor ?? double.NegativeInfinity)
            : double.PositiveInfinity;

        return StartBefore(
            threshold,
            origin,
            generation,
            index => (carried is { } trim && _received[index] < trim.Cut && _changeTimes[index] < trim.Floor) ||
                (seed is not null && CutBefore(index, origin, rule, lowest)));
    }

    /// <summary>The start after each frame through <see cref="Through"/>, as the frames where it changed (B920 port, part 6).</summary>
    private sealed class FloorStarts(int through, int start)
    {
        /// <summary>The frame the memo's first start is after: its origin less one. Fixed, so it is read without the lock.</summary>
        public int Origin { get; } = through;

        public int Through { get; set; } = through;

        /// <summary>Ascending by frame; the first is the start before the origin, at the origin's frame less one.</summary>
        public List<(int Frame, int Start)> Changes { get; } = [(through, start)];

        /// <summary>The start after <paramref name="frame"/>, no later than <see cref="Through"/>.</summary>
        public int StartAfter(int frame)
        {
            int low = 0;
            int high = Changes.Count - 1;

            while (low < high)
            {
                int middle = (low + high + 1) / 2;

                if (Changes[middle].Frame <= frame)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return Changes[low].Start;
        }
    }

    /// <summary>
    /// What a trim answers for the frames before its cut (B920 round 12; exact since the port's part 2): the cut, the
    /// oldest entry the engine's list held then (negative infinity for none), and the changetimes of every entry the list
    /// held then that the trim drops, oldest first.
    /// </summary>
    /// <param name="Cut">The trim's cut.</param>
    /// <param name="Floor">The oldest entry held at the cut, after the cut's own latches pruned.</param>
    /// <param name="Held">The dropped entries still held at the cut, ascending; every live kept entry is newer.</param>
    internal readonly record struct TrimCarry(int Cut, double Floor, float[] Held);

    /// <summary>
    /// The oldest entry held where the engine's list still starts at an entry a trim dropped (the B920 port's part 2): the
    /// first of <see cref="TrimCarry.Held"/> every prune and flush since the cut left, or <paramref name="drawn"/> when
    /// none is left. A target below the oldest kept is then not below every entry (round 12's early rise), a pair at the
    /// oldest kept still has its third sample (the window sweep's seed 90), and a held value's exposed bracket is cut where
    /// the engine's was (seed 63, B927).
    /// </summary>
    /// <remarks>
    /// The kept entries' own floor needs nothing from the carry: the live list rises in changetime (<see cref="Truncated"/>),
    /// so every dropped entry still held is older than every live kept one, and `Truncate( i + 3 )` keeps the newest three
    /// below a cut whichever of them are dropped.
    /// </remarks>
    private int? WithHeldCarry(
        int? drawn, (object Schedule, int First, int Count) variable, int lastFrame, int arrivedBy, PruneRule rule,
        TrimCarry? carried)
    {
        if (carried is not { Held.Length: > 0 } trim)
        {
            return drawn;
        }

        (int low, int high) = HeldAfter(variable, trim, lastFrame, arrivedBy, rule);

        return low < high ? (int)trim.Held[low] : drawn;
    }

    /// <summary>
    /// The carried entries the engine's list still holds at <paramref name="arrivedBy"/>, for the next trim's carry: the
    /// stretch of <see cref="TrimCarry.Held"/> every prune and flush since its cut left.
    /// </summary>
    /// <param name="variable">As <see cref="PrunedFloor"/>.</param>
    /// <param name="lastFrame">As <see cref="PrunedFloor"/>.</param>
    /// <param name="arrivedBy">As <see cref="PrunedFloor"/>.</param>
    /// <param name="rule">As <see cref="PrunedFloor"/>.</param>
    /// <param name="carried">As <see cref="PrunedFloor"/>.</param>
    /// <returns>Those changetimes, oldest first; empty when none is left.</returns>
    internal float[] CarriedHeldAt(
        (object Schedule, int First, int Count) variable, int lastFrame, int arrivedBy, PruneRule rule, TrimCarry? carried)
    {
        if (carried is not { Held.Length: > 0 } trim)
        {
            return [];
        }

        (int low, int high) = HeldAfter(variable, trim, lastFrame, arrivedBy, rule);

        return trim.Held[low..high];
    }

    /// <summary>
    /// The entries a drop of everything received before <paramref name="cut"/> but <paramref name="tail"/> would remove
    /// that the engine's list still holds at the cut: from <paramref name="floor"/> on, not flushed before the cut, in the
    /// generation the cut's last arrival belongs to (a clear or a reset since empties the list).
    /// </summary>
    /// <param name="cut">As <see cref="DropReceivedBefore"/>.</param>
    /// <param name="tail">As <see cref="DropReceivedBefore"/>.</param>
    /// <param name="floor">The oldest entry the list holds at the cut.</param>
    /// <returns>Their changetimes, oldest first.</returns>
    internal float[] DroppedHeldAt(int cut, int tail, double floor)
    {
        int drop = DropCount(cut, tail);
        int last = LastReceivedAtOrBefore(cut);

        if (drop <= 0 || last < 0)
        {
            return [];
        }

        List<float> held = [];

        for (int index = 0; index < drop; index++)
        {
            if (_generationStarts[index] == _generationStarts[last] && _flushedAt[index] >= cut &&
                _changeTimes[index] >= floor)
            {
                held.Add(_changeTimes[index]);
            }
        }

        return [.. held];
    }

    /// <summary>
    /// Replays every frame from a trim's cut against the dropped entries it carries, as <see cref="Replay"/> does against
    /// the kept ones: each append flushes the carried entries at or after its changetime (`AddToHead`,
    /// <c>interpolatedvar.h:707-718</c>) and prunes at the latch cut (<c>:667</c>), then a listed frame prunes at its own
    /// (<c>:1057</c>); the drawn frame's latches prune before it interpolates (B920 round 14).
    /// </summary>
    /// <returns>The carried stretch still held: <c>[Low, High)</c>.</returns>
    /// <remarks>
    /// A prune removes the oldest live entries past the newest three below its cut (`Truncate( i + 3 )`, <c>:782-795</c>),
    /// so it removes from the carried entries first; an append flushes the newest first, so it removes from their end.
    /// **Memoized per frame** as the floor's replay is (B891 review 12): the stretch after a frame is a function of the
    /// history, the carry and the frame alone, so a later sample replays only the frames it adds; a resting prop keeps its
    /// dropped entries until its next arrivals, and would otherwise replay every frame since the trim on each sample.
    /// A clear or a reset since the cut empties the engine's list, carried entries included.
    /// </remarks>
    private (int Low, int High) HeldAfter(
        (object Schedule, int First, int Count) variable, TrimCarry trim, int lastFrame, int arrivedBy, PruneRule rule)
    {
        int last = LastReceivedAtOrBefore(arrivedBy);

        if (last >= 0 && _generationStarts[last] != 0)
        {
            return (0, 0);
        }

        (object, int, int, int) key = (variable.Schedule, variable.First, variable.Count, trim.Cut);

        // states[k] is the stretch after frames trim.Cut .. trim.Cut + k − 1. Wanted: k = lastFrame − trim.Cut + 1.
        int wanted = Math.Max(0, lastFrame - trim.Cut + 1);
        (int Low, int High) state;
        int known;
        Memos read;

        lock (_memoLock)
        {
            read = _memos ??= new Memos();

            if (!read.Held.TryGetValue(key, out List<(int Low, int High)>? states))
            {
                states = [(0, trim.Held.Length)];
                read.Held[key] = states;
            }

            known = Math.Min(states.Count, wanted + 1);
            state = states[known - 1];
        }

        List<(int Low, int High)> added = [];

        for (int frame = trim.Cut + known - 1; frame <= lastFrame; frame++)
        {
            state = HeldReplay(state, trim.Held, frame, rule, latchesOnly: false);
            added.Add(state);
        }

        if (added.Count > 0)
        {
            lock (_memoLock)
            {
                List<(int Low, int High)> states = read.Held[key];

                // Append only what is past what the list holds now: equal values, whoever computed them first.
                for (int index = states.Count - known; index >= 0 && index < added.Count; index++)
                {
                    states.Add(added[index]);
                }
            }
        }

        return lastFrame + 1 == arrivedBy ? HeldReplay(state, trim.Held, arrivedBy, rule, latchesOnly: true) : state;
    }

    /// <summary>One frame of <see cref="HeldAfter"/>: its appends' flushes and latch prunes, then its listed prune.</summary>
    private (int Low, int High) HeldReplay((int Low, int High) state, float[] held, int frame, PruneRule rule, bool latchesOnly)
    {
        (int low, int high) = state;

        if (low >= high)
        {
            return state;
        }

        (int first, int last) = AppendsOn(frame);

        if (first <= last)
        {
            double latchCut = rule.LatchCut(frame);

            for (int latch = first; latch <= last; latch++)
            {
                // `(m_VarHistory[0].changetime+0.0001f) > changeTime` flushes (`interpolatedvar.h:711`), as `Add` does.
                while (high > low && held[high - 1] + ChangeEpsilon > _changeTimes[latch])
                {
                    high--;
                }

                low = HeldPrune(low, high, held, latch, frame, latchCut);
            }
        }

        // As in `Replay`: whether the frame interpolated is asked only when its prune would remove something.
        if (!latchesOnly)
        {
            int pruned = HeldPrune(low, high, held, last, frame, rule.ListedCut(frame));

            if (pruned != low && rule.Listed(frame))
            {
                low = pruned;
            }
        }

        return (low, Math.Max(low, high));
    }

    /// <summary>
    /// One `RemoveEntriesPreviousTo` on a list that starts with carried entries: every live entry below the cut past the
    /// newest three is removed, oldest first (`Truncate( i + 3 )`, <c>interpolatedvar.h:782-795</c>).
    /// </summary>
    private int HeldPrune(int low, int high, float[] held, int through, int frame, double cut)
    {
        int keptBelow = 0;

        for (int index = 0; index <= through && keptBelow < ResetEntries; index++)
        {
            if (_changeTimes[index] < cut && LiveAfter(index, through, frame))
            {
                keptBelow++;
            }
        }

        int heldBelow = 0;

        while (low + heldBelow < high && held[low + heldBelow] < cut)
        {
            heldBelow++;
        }

        return low + Math.Clamp(heldBelow + keptBelow - ResetEntries, 0, heldBelow);
    }

    /// <summary>
    /// The oldest live entry after the drawn frame's own latches pruned (B920 round 14), from the start after
    /// <paramref name="lastFrame"/>.
    /// </summary>
    private int? DrawnFloor(int start, int lastFrame, int last, int arrivedBy, PruneRule rule) =>
        OldestLive(
            lastFrame + 1 == arrivedBy ? Replay(start, arrivedBy, rule, latchesOnly: true) : start, last, arrivedBy);

    /// <summary>
    /// **Test-only**: run between work done outside the memo lock and its merge back — the floor's replay and the anchored
    /// copy's build, not `SettleFrame`'s scan — for a test to land a second reader's work there deterministically (B891
    /// reviews 13-14); never set in production, where it is null.
    /// </summary>
    internal Action? BeforeMemoMerge { get; set; }

    /// <summary>How many times a pruned floor was asked for, across every history (B891 review 13).</summary>
    /// <remarks>
    /// **Carried from the code that ran it, for the cost probe** (B243): counted on entry, so a sample that asked for a floor
    /// is told apart from one that did not without restating the window's arithmetic. Static because the floor may be asked
    /// of the anchored copy, which no caller holds.
    /// </remarks>
    internal static long FloorsAsked => Interlocked.Read(ref s_floorsAsked);

    /// <summary>How many floor requests missed the memo and replayed frames, across every history (B891 review 13).</summary>
    /// <remarks>
    /// Counted after the memo lookup, on a miss only. Until review 13 this counter was taken before the lookup, so a memo
    /// hit read as a replay and every cost figure classed "replaying" was in fact "asked" (Haiku).
    /// </remarks>
    internal static long FloorsReplayed => Interlocked.Read(ref s_floorsReplayed);

    private static long s_floorsAsked;

    /// <summary>
    /// Whether the cost counters count: a probe or test that reads them turns it on (lead's review — a locked add on a
    /// shared static per replayed frame contended between samplers, for figures only the probes read). Off, nothing is
    /// counted. Read by <see cref="ScenePropTrack"/>'s settle-check counter too.
    /// </summary>
    internal static bool CountingCosts { get; set; }

    /// <summary>How many frames a pruned floor's replay walked, across every history: the replay's actual work.</summary>
    internal static long FramesReplayed => Interlocked.Read(ref s_framesReplayed);

    private static long s_floorsReplayed;

    private static long s_framesReplayed;

    /// <summary>The changetime of the oldest entry live at <paramref name="arrivedBy"/> from <paramref name="start"/> on.</summary>
    private int? OldestLive(int start, int last, int arrivedBy)
    {
        for (int index = start; index <= last; index++)
        {
            if (_flushedAt[index] > arrivedBy)
            {
                return (int)_changeTimes[index];
            }
        }

        return null;
    }

    /// <summary>The newest entry the client still holds — the engine's <c>m_VarHistory.Head()</c>.</summary>
    /// <param name="floor">The generation boundary, so this is the same head the walk can reach.</param>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>Its index, or −1 when the history holds nothing live.</returns>
    /// <remarks>
    /// **The newest LIVE entry, not merely the newest received.** A flushed entry is not in the engine's
    /// list at all, so it cannot be its head — and using the newest received would report an answer as
    /// settled while an entry beyond it was still waiting to be interpolated toward.
    /// </remarks>
    private int Head(int floor, int arrivedBy)
    {
        for (int index = LastReceivedAtOrBefore(arrivedBy); index >= floor; index--)
        {
            if (_flushedAt[index] > arrivedBy)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Whether two entries hold the same components — the engine's <c>COMPARE_HISTORY</c>.</summary>
    /// <param name="left">One entry.</param>
    /// <param name="right">The other.</param>
    /// <returns><c>true</c> when every component matches.</returns>
    /// <param name="first">The variable's first component.</param>
    /// <param name="count">Its component count; negative for the whole entry.</param>
    /// <remarks>
    /// **Entries of two widths are not the same; a span neither holds fails loudly** (B860 reviews 18-21 and merge review
    /// 2). Two entries of one generation share a width (`SetMaxCount` resets on a change), and the change memo never
    /// compares across a reset (`IsChange` skips its entries, B891 review 13), so a pair compared is always of one width. A
    /// walk now passes a reset into the older generation, as the engine's flag does, and asks the span there: a span that
    /// does not fit that generation's width is
    /// a caller asking the wrong history, and B386's slice exception is the right answer to that, not a silent "changed"
    /// on every entry (`LatestChange_AcrossAWidthChange_StopsAtTheReset`).
    ///
    /// **A history that stores a prefix compares the padded arrays** (B870): the engine's entries are all `m_nMaxCount`
    /// wide, and a stored entry shorter than its neighbour holds the slots the wire had not sent, which are +0 — so the
    /// span is cut from each stored prefix and the part either lacks must be +0 in the other.
    /// </remarks>
    private bool Same(int left, int right, int first, int count) => Same(ValuesAt(left), ValuesAt(right), first, count);

    /// <summary>
    /// <see cref="Same(int, int, int, int)"/> of two entries' values, either of them a dropped one's (B920).
    /// </summary>
    private bool Same(ReadOnlySpan<float> a, ReadOnlySpan<float> b, int first, int count)
    {
        if (!_storesPrefix)
        {
            return count < 0 || a.Length != b.Length
                ? SameBits(a, b)
                : SameBits(a.Slice(first, count), b.Slice(first, count));
        }

        int end = count < 0 ? Math.Max(a.Length, b.Length) : first + count;
        ReadOnlySpan<float> x = Within(a, first, end);
        ReadOnlySpan<float> y = Within(b, first, end);
        ReadOnlySpan<float> shorter = x.Length <= y.Length ? x : y;
        ReadOnlySpan<float> longer = x.Length <= y.Length ? y : x;

        return SameBits(shorter, longer[..shorter.Length]) && ZeroBits(longer[shorter.Length..]);
    }

    /// <summary>The stored part of components <paramref name="first"/> up to <paramref name="end"/>.</summary>
    private static ReadOnlySpan<float> Within(ReadOnlySpan<float> stored, int first, int end) =>
        stored[Math.Min(first, stored.Length)..Math.Min(end, stored.Length)];

    /// <summary>Whether every component is +0, bit for bit, which is what an unsent slot holds.</summary>
    private static bool ZeroBits(ReadOnlySpan<float> values) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(values).IndexOfAnyExcept((byte)0) < 0;

    /// <summary>
    /// Bit for bit, as the engine's <c>memcmp</c> is (<c>interpolatedvar.h:22-23</c>, <c>:636</c>): +0 and −0 differ, and
    /// a NaN matches only its own bits (B860 review 28, Fable).
    /// </summary>
    private static bool SameBits(ReadOnlySpan<float> a, ReadOnlySpan<float> b) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(a).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(b));

    /// <summary>The live entry before one, which is the engine's <c>oldestindex = i+1</c>.</summary>
    /// <param name="index">The older of the bracketing pair.</param>
    /// <param name="floor">The generation boundary the search may not cross.</param>
    /// <param name="arrivedBy">The tick being played, which decides what counts as flushed.</param>
    /// <returns>Its live predecessor, or <paramref name="index"/> itself when it has none.</returns>
    /// <remarks>
    /// **`i+1` in a newest-first list is the next entry the engine still HOLDS**, so a flushed one is not
    /// it. Returning `index` when there is no predecessor gives the spline a degenerate third sample,
    /// which is what `dt2 > 0.0001f` then rejects — the same outcome as the engine's
    /// `varHistory.IsIdxValid(oldestindex)` coming back false (<c>interpolatedvar.h:851</c>).
    /// </remarks>
    private int Older(int index, int floor, int arrivedBy)
    {
        for (int candidate = index - 1; candidate >= floor; candidate--)
        {
            if (_flushedAt[candidate] > arrivedBy)
            {
                return candidate;
            }
        }

        return index;
    }

    /// <summary>The third spline sample, respaced to match the interval the curve runs over.</summary>
    /// <param name="pair">The bracketing indices and the oldest, as <see cref="Bracket"/> returned them.</param>
    /// <param name="into">Where to write the components, which must be the history's width.</param>
    /// <returns><c>false</c> when the older interval is empty and the curve must be linear.</returns>
    /// <remarks>
    /// **`TimeFixup2_Hermite`, and it is not an optimisation — it is what makes the spline usable on
    /// real data** (<c>interpolatedvar.h:1372</c>):
    ///
    /// <code>
    /// float dt2 = start-&gt;changetime - prev-&gt;changetime;
    /// if ( fabs( dt1 - dt2 ) &gt; 0.0001f &amp;&amp; dt2 &gt; 0.0001f )
    /// {
    ///     float frac = dt1 / dt2;
    ///     fixup.changetime = start-&gt;changetime - dt1;
    ///     for ( int i = 0; i &lt; m_nMaxCount; i++ )
    ///         fixup.GetValue()[i] = m_bLooping[i]
    ///             ? LoopingLerp( 1-frac, prev-&gt;GetValue()[i], start-&gt;GetValue()[i] )
    ///             : Lerp( 1-frac, prev-&gt;GetValue()[i], start-&gt;GetValue()[i] );
    ///     prev = &amp;fixup;
    /// }
    /// </code>
    ///
    /// A hermite curve assumes its three samples are evenly spaced and a demo's are not: the server
    /// sends when it sends, and a packet arriving late leaves a gap of a different size from the one
    /// before it. Skipping this does not produce a slightly different curve; it produces one that
    /// overshoots whenever the packet spacing wobbles, which on a real recording is most of the time.
    /// Measured on a fixture before it existed: 74.22 units where the engine gives 77.5.
    ///
    /// **<c>dt1</c> is the bracketing interval and it comes from `TimeFixup_Hermite`'s one line** —
    /// `TimeFixup2_Hermite( fixup, prev, start, end->changetime - start->changetime )`
    /// (<c>interpolatedvar.h:1416</c>) — so it is measured between the SAME two entries the fraction
    /// was, on the same clock. That is B278: this arithmetic ran on arrival ticks while everything
    /// around it had moved to applied times, and two packets carrying one applied time gave a
    /// positive arrival gap over a zero-length interval.
    ///
    /// **False means linear rather than a held sample.** The engine reaches this only when
    /// `GetInterpolationInfo` already set `m_bHermite` on `dt2 &gt; 0.0001f`
    /// (<c>interpolatedvar.h:851</c>), so an empty older interval never splines at all — the guard
    /// inside the fixup is the second of two, and here it is the only one.
    /// </remarks>
    public bool TimeFixup(Bracketing pair, Span<float> into) => TimeFixup(pair, into, _looping);

    /// <summary><see cref="TimeFixup(Bracketing, Span{float})"/> with a third sample that may be an anchor.</summary>
    /// <param name="pair">The bracketing indices, any of which may be <see cref="AnchorSlot"/>.</param>
    /// <param name="into">Where to write the components, which must be the history's width.</param>
    /// <param name="anchor">The anchor <see cref="AnchorSlot"/> stands for.</param>
    /// <returns><c>false</c> when the older interval is empty and the curve must be linear.</returns>
    internal bool TimeFixup(Bracketing pair, Span<float> into, HistoryAnchor? anchor) =>
        TimeFixup(pair, into, _looping, anchor);

    /// <summary>The third spline sample, respaced, with the looping flags the caller holds for this moment.</summary>
    /// <param name="pair">The bracketing indices and the oldest, as <see cref="Bracket"/> returned them.</param>
    /// <param name="into">Where to write the components, which must be the history's width.</param>
    /// <param name="looping">Whether each component wraps, the history's width.</param>
    /// <returns><c>false</c> when the older interval is empty and the curve must be linear.</returns>
    /// <remarks>
    /// **For a flag the engine sets per FRAME rather than per model** (B726): `m_iv_flCycle.SetLooping( IsSequenceLooping(
    /// GetSequence() ) )` (<c>c_baseanimating.cpp:4471-4472</c>). This history answers every frame and every seek, so it
    /// cannot hold that flag; the caller passes it with the question.
    /// </remarks>
    public bool TimeFixup(Bracketing pair, Span<float> into, ReadOnlySpan<bool> looping) =>
        TimeFixup(pair, into, looping, null);

    /// <summary>The third spline sample of a <see cref="BracketAnchored"/> answer (B878).</summary>
    /// <param name="pair">The bracketing indices, any of which may be <see cref="AnchorSlot"/>.</param>
    /// <param name="into">Where to write the components, which must be the history's width.</param>
    /// <param name="looping">Whether each component wraps, the history's width.</param>
    /// <param name="anchor">The anchor the pair was asked with.</param>
    /// <returns><c>false</c> when the older interval is empty and the curve must be linear.</returns>
    public bool TimeFixup(Bracketing pair, Span<float> into, ReadOnlySpan<bool> looping, HistoryAnchor? anchor)
    {
        double longer = ChangeTimeAt(pair.Newer, anchor) - ChangeTimeAt(pair.Older, anchor);
        double older = ChangeTimeAt(pair.Older, anchor) - ChangeTimeAt(pair.Oldest, anchor);

        if (older <= ChangeEpsilon)
        {
            return false;
        }

        ReadOnlySpan<float> previous = ValuesAt(pair.Oldest, anchor);
        ReadOnlySpan<float> start = ValuesAt(pair.Older, anchor);

        // Over the pair's own width, `m_nMaxCount` when it was appended; a stored prefix reads zeros after it (B870).
        int width = pair.Newer == AnchorSlot && anchor is { } reset ? reset.Values.Length : WidthOf(pair.Newer);

        for (int component = 0; component < width; component++)
        {
            float before = component < previous.Length ? previous[component] : 0f;
            float after = component < start.Length ? start[component] : 0f;

            into[component] = Respace(before, after, longer, older, looping[component]);
        }

        return true;
    }

    /// <summary>One component of `TimeFixup2_Hermite`'s respaced third sample (<c>interpolatedvar.h:1379-1405</c>).</summary>
    /// <param name="before">The third sample's value, `prev`.</param>
    /// <param name="after">The older of the pair's, `start`.</param>
    /// <param name="longer">`dt1`, the bracketing interval in ticks.</param>
    /// <param name="older">`dt2`, the older interval in ticks; positive, as the caller has checked.</param>
    /// <param name="looping">Whether the component wraps, `m_bLooping[i]`.</param>
    /// <returns>The value the spline reads as its third sample.</returns>
    /// <remarks>
    /// **Shared with the layers' guard** (B876), whose third sample may be one `CheckForLayerChanges` rewrote and so is not
    /// a stored entry.
    /// </remarks>
    public static float Respace(float before, float after, double longer, double older, bool looping)
    {
        // `fabs( dt1 - dt2 ) > 0.0001f`: on whole ticks the same test as equality; on frame seconds the engine's own.
        // Already evenly spaced, the stored entry is the one the spline wants.
        if (Math.Abs(longer - older) <= ChangeEpsilon)
        {
            return before;
        }

        // `Lerp( 1-frac, prev, start )` with `frac = dt1 / dt2`, which places the sample exactly
        // `dt1` before `start` rather than wherever the packet happened to land.
        float toward = 1f - ((float)longer / (float)older);

        // `Lerp` is `A + (B - A) * flPercent` (`mathlib.h:629-635`); `float.Lerp` rounds differently.
        return looping
            ? ScenePropTrack.LoopingLerp(before, after, toward)
            : before + ((after - before) * toward);
    }

    /// <summary>When the next entry after a tick arrives, so a sampler can wake for it.</summary>
    /// <param name="tick">The moment being played.</param>
    /// <returns>The arrival tick of the first entry received after it, or <c>null</c> when there is none.</returns>
    /// <remarks>
    /// **A new entry changes what <see cref="Bracket"/> answers, so it is a wake.** A live client is
    /// told by <c>NoteChanged</c> at the moment the packet lands; a demo's arrivals are on disk, which
    /// is what lets the wake be scheduled rather than discovered.
    /// </remarks>
    public int? ArrivesAfter(int tick)
    {
        int available = LastReceivedAtOrBefore(tick);

        return available + 1 < _received.Count ? _received[available + 1] : null;
    }

    /// <summary>The newest entry the client would have received by a tick, or −1 when none had.</summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <returns>Its index, and everything above it is an entry from the future.</returns>
    /// <remarks>
    /// **Exact rather than a starting point, because arrival IS monotonic.** Entries are appended as
    /// packets are read, so the received tick ascends down the list where the changetime does not —
    /// which is why the reach bound is a binary search and the neighbour choice is a walk. Except after a view-time
    /// model reset, which appends out of arrival order: B870.
    /// </remarks>
    private int LastReceivedAtOrBefore(int arrivedBy)
    {
        if (_received.Count == 0 || _received[0] > arrivedBy)
        {
            return -1;
        }

        int low = 0;
        int high = _received.Count - 1;

        while (low < high)
        {
            int middle = low + ((high - low + 1) / 2);

            if (_received[middle] <= arrivedBy)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>The last entry at or before a changetime, by binary search.</summary>
    /// <remarks>
    /// **Only a starting point for <see cref="Bracket"/>'s walk, not the answer.** Changetimes are not
    /// monotonic — measured, 1,631 of one track's 27,478 updates apply earlier than the update before
    /// them — so a binary search over them can land one either side of the target, and the walk is what
    /// makes the result the engine's.
    /// </remarks>
    private int IndexAtOrBefore(double target)
    {
        int low = 0;
        int high = _changeTimes.Count - 1;

        while (low < high)
        {
            int middle = low + ((high - low + 1) / 2);

            if (_changeTimes[middle] <= target)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }
}

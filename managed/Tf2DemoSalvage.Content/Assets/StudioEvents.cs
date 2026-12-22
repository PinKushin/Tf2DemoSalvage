using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Reads a sequence's animation events out of a <c>.mdl</c> (<see cref="StudioEvent"/>).</summary>
public static class StudioEvents
{
    /// <summary>Every event one sequence declares, in the order the model lists them.</summary>
    /// <param name="model">The whole <c>.mdl</c> file.</param>
    /// <param name="sequence">Byte offset of the <c>mstudioseqdesc_t</c>.</param>
    /// <returns>The events, or empty when there are none or the file cannot hold them.</returns>
    /// <remarks>
    /// **Order is preserved because the engine depends on it.** `DoAnimationEvents` walks the array
    /// forwards and fires everything whose cycle falls in the span since the last check, so two
    /// events at the same cycle fire in file order.
    ///
    /// **`eventindex` is relative to the SEQUENCE**, not to the file — <c>pEvent</c> is
    /// <c>((byte *)this) + eventindex</c> — which is the convention every index in this format
    /// follows and the one that produces silently wrong reads when it is assumed to be absolute.
    ///
    /// **A new-system event is resolved by its name**, as the game does when the model loads
    /// (`SetEventIndexForSequence`, `shared/animation.cpp:60-100`; <see cref="AnimationEventList.Resolve"/>).
    ///
    /// **A count from the file is bounded before it is trusted.** `numevents` is untrusted input
    /// like any other number in a model, and a truncated or hostile file must produce nothing
    /// rather than a read past the end.
    /// </remarks>
    public static IReadOnlyList<StudioEvent> Read(ReadOnlySpan<byte> model, int sequence)
    {
        if (sequence < 0 ||
            sequence > model.Length - StudioLayout.SequenceEventIndexOffset - sizeof(int))
        {
            return [];
        }

        int count = BinaryPrimitives.ReadInt32LittleEndian(
            model[(sequence + StudioLayout.SequenceEventCountOffset)..]);

        int at = sequence + BinaryPrimitives.ReadInt32LittleEndian(
            model[(sequence + StudioLayout.SequenceEventIndexOffset)..]);

        if (count <= 0 || at < 0)
        {
            return [];
        }

        // Checked as a whole rather than per event, so a count that overruns cannot return the
        // prefix that happened to fit and call it the sequence's events.
        long end = (long)at + ((long)count * StudioLayout.EventStride);

        if (end > model.Length)
        {
            return [];
        }

        List<StudioEvent> events = new(count);

        for (int index = 0; index < count; index++)
        {
            int each = at + (index * StudioLayout.EventStride);
            int id = BinaryPrimitives.ReadInt32LittleEndian(model[(each + StudioLayout.EventIdOffset)..]);
            int type = BinaryPrimitives.ReadInt32LittleEndian(model[(each + StudioLayout.EventTypeOffset)..]);

            if ((type & StudioEvent.NewSystemType) != 0)
            {
                // `pszEventName()`: `szeventindex` from the event's own start.
                int name = BinaryPrimitives.ReadInt32LittleEndian(model[(each + StudioLayout.EventNameIndexOffset)..]);
                (id, type) = AnimationEventList.Resolve(StudioStrings.At(model, each + name), type);
            }

            events.Add(new StudioEvent(
                BinaryPrimitives.ReadSingleLittleEndian(model[(each + StudioLayout.EventCycleOffset)..]),
                id,
                type,
                OptionsAt(model[(each + StudioLayout.EventOptionsOffset)..])));
        }

        return events;
    }

    /// <summary>The options string, which is sixty-four bytes in place rather than a pointer.</summary>
    /// <remarks>
    /// **Terminated at the first NUL, not at sixty-four.** The field is a fixed buffer and the
    /// engine reads it as a C string (<c>pszOptions</c> returns <c>options</c> directly), so
    /// whatever follows the terminator is stale padding — and padding is not zero
    /// (`docs/memory/padding-is-not-zero.md`), so taking the whole field would append rubbish to
    /// every short option.
    /// </remarks>
    private static string OptionsAt(ReadOnlySpan<byte> options)
    {
        int length = 0;

        while (length < StudioLayout.EventOptionsLength && options[length] != 0)
        {
            length++;
        }

        return Encoding.ASCII.GetString(options[..length]);
    }
}

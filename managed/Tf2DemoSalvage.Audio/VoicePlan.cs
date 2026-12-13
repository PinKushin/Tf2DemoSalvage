using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio;

/// <summary>One voice packet, framed but not decoded, with who said it and when it arrived.</summary>
/// <param name="Tick">The tick it arrived.</param>
/// <param name="Entity">The speaker, <c>client + 1</c>.</param>
/// <param name="Proximity">Whether it is spatialised from the speaker.</param>
/// <param name="Framing">Its decoder, rate and sample count.</param>
/// <param name="Init">Which <c>svc_VoiceInit</c> it arrived under; a change between two packets is a <c>Voice_Init</c>.</param>
/// <param name="RingRate">
/// The ring's rate under that init (<see cref="VoiceChannels.RingRate"/>), each packet then counted as the engine's write
/// counts it; null for a layout at the codec's rate that keeps every sample.
/// </param>
/// <param name="RingSamples">The ring's length under that init (<see cref="VoiceChannels.RingSamples"/>).</param>
/// <param name="Pad">The jitter pad under that init (<see cref="VoiceChannels.PadOf"/>); null for <see cref="VoiceChannels.PadSeconds"/>.</param>
public sealed record VoiceArrival(
    int Tick,
    int Entity,
    bool Proximity,
    VoiceFraming Framing,
    int Init = 0,
    int? RingRate = null,
    int RingSamples = VoiceChannels.BufferSamples,
    float? Pad = null);

/// <summary>One packet inside a spurt.</summary>
/// <param name="Tick">The tick it arrived.</param>
/// <param name="Offset">Its first sample in the spurt.</param>
/// <param name="Samples">How many samples it holds.</param>
public sealed record VoiceSpurtPacket(int Tick, int Offset, int Samples);

/// <summary>A run of samples the channel's buffer overwrote before it was played (<c>FUN_180016fd0</c>).</summary>
/// <param name="Offset">The first lost sample.</param>
/// <param name="Count">How many.</param>
public readonly record struct VoiceCut(int Offset, int Count);

/// <summary>
/// One run of a voice channel, from <c>Voice_AssignChannel</c> to the starve or the <c>Voice_Init</c> that ends it — what
/// one start of the channel's sound plays.
/// </summary>
/// <param name="Entity">The speaker.</param>
/// <param name="Proximity">Whether it is spatialised from the speaker.</param>
/// <param name="Channel">The voice channel index, 0 to 4.</param>
/// <param name="StartTick">The tick its pad drains and its sound starts.</param>
/// <param name="Kind">Its decoder.</param>
/// <param name="SampleRate">Its rate.</param>
/// <param name="Packets">Its packets, in arrival order.</param>
/// <param name="Cuts">Samples the buffer overwrote, in order.</param>
/// <param name="EndTick">
/// The tick of the next <c>svc_VoiceInit</c> after the one it arrived under, whose <c>Voice_Deinit</c> ends it at once
/// wherever it is (B549 item 5); null when none follows.
/// </param>
public sealed record VoiceSpurt(
    int Entity,
    bool Proximity,
    int Channel,
    int StartTick,
    VoiceKind Kind,
    int SampleRate,
    IReadOnlyList<VoiceSpurtPacket> Packets,
    IReadOnlyList<VoiceCut> Cuts,
    int? EndTick = null)
{
    /// <summary>Samples in the whole spurt, cuts included.</summary>
    public int Length => Packets.Count == 0 ? 0 : Packets[^1].Offset + Packets[^1].Samples;
}

/// <summary>What <see cref="VoicePlan.From"/> made of a demo's voice.</summary>
/// <param name="Spurts">The spurts, in order of their first packet.</param>
/// <param name="Refusal">Why some or all voice cannot be played, or null.</param>
public sealed record VoicePlanResult(IReadOnlyList<VoiceSpurt> Spurts, string? Refusal);

/// <summary>
/// A demo's voice laid out at 1x from the framing alone: who speaks when. **Off the played path** (finding 118, "Group C,
/// voice: step 3, the ring"): the seek HUD's speaker replay reads it until group G moves that to the stepped records.
/// </summary>
/// <remarks>
/// **Read from TF2's x64 engine.dll** — citations per behaviour in <c>VoiceConformanceTests</c>; the choices that are
/// ours are listed in findings/31, "Demo voice". What plays is <see cref="VoiceChannels"/>.
/// </remarks>
public static class VoicePlan
{
    /// <summary>
    /// Ticks from a channel's assignment to its sound. <c>Voice_Idle</c> (<c>0x180058090</c>) runs after the frame's packets,
    /// so the assigning frame already counts the pad down once; the sound starts on the countdown that takes the pad to
    /// zero or below, one fewer tick after the assignment (finding 118, "Group C, voice: steps 1 and 2 landed"). Counted
    /// as the engine counts, <c>pad -= host_frametime</c> in floats, so a pad of a whole number of ticks agrees with
    /// <see cref="VoiceChannels.Idle"/> where a quotient's rounding would not.
    /// </summary>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="pad">The pad, <see cref="VoiceChannels.PadSeconds"/> when null.</param>
    /// <returns>The pad's countdowns less the assigning frame's own.</returns>
    public static int PadTicks(float interval, float? pad = null)
    {
        float left = pad ?? VoiceChannels.PadSeconds;
        int countdowns = 0;

        do
        {
            left -= interval;
            countdowns++;
        }
        while (left > 0f && interval > 0f);

        return countdowns - 1;
    }

    /// <summary>Frames a demo's voice and lays it out. Nothing is decoded.</summary>
    /// <param name="inits">The demo's <c>svc_VoiceInit</c>s.</param>
    /// <param name="voice">Its <c>svc_VoiceData</c>s.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="unavailable">Why a decoder cannot be made, or null when it can; <see cref="VoiceDecoding.Unavailable"/> by default.</param>
    /// <param name="cancel">Abandons a plan for a demo that is no longer open.</param>
    /// <param name="filter">
    /// `cl_voice_filter`: when not empty, a packet whose speaker's name does not contain it — `strstr`, case-sensitive
    /// (engine.dll FUN_18031b9dc), against `GetPlayerInfo`'s name — is dropped by `ProcessVoiceData` (FUN_1801fba10) before
    /// any channel is assigned, so it holds none.
    /// </param>
    /// <returns>The spurts, and why any voice cannot be played.</returns>
    public static VoicePlanResult From(
        IReadOnlyList<SceneVoiceInit> inits,
        IReadOnlyList<SceneVoice> voice,
        float interval,
        Func<VoiceKind, string?>? unavailable = null,
        string? filter = null,
        System.Threading.CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(inits);
        ArgumentNullException.ThrowIfNull(voice);

        unavailable ??= VoiceDecoding.Unavailable;

        List<VoiceArrival> arrivals = [];
        HashSet<string> refusals = [];

        // Only an init that takes effect is one: `Voice_Init` (`0x180058700`) refuses an unknown codec before its deinit, so
        // a packet after it is still under the last init that did, and no channel ends there.
        List<SceneVoiceInit> taken = [];
        int[] inForce = new int[inits.Count];
        for (int i = 0; i < inits.Count; i++)
        {
            SceneVoiceInit? before = taken.Count > 0 ? taken[^1] : null;

            if (VoiceChannels.TakesEffect(before, inits[i].Codec))
            {
                // A deinit, or a codec the 2011 client cannot load, leaves no codec in force (`VoiceChannels.After`).
                taken.Add(VoiceChannels.After(inits[i]) ?? inits[i] with { Codec = string.Empty });
            }

            inForce[i] = taken.Count - 1;
        }

        foreach (SceneVoice packet in voice)
        {
            cancel.ThrowIfCancellationRequested();

            if (VoiceChannels.Filtered(filter, packet.Speaker))
            {
                continue;
            }

            // The init in force when this packet arrived, by stream order, as `DemoTimeline.VoiceCodecOf` reads it.
            int ordinal = packet.Init >= 0 && packet.Init < inits.Count ? inForce[packet.Init] : -1;
            SceneVoiceInit? init = ordinal >= 0 ? taken[ordinal] : null;
            string? codec = init?.Codec;

            if (string.IsNullOrEmpty(codec))
            {
                // No init in force, or a deinit: `ProcessVoiceData` assigns no channel (`VoiceChannels.Add`).
                refusals.Add("no decoder for voice codec '" + (codec ?? "none declared") + "'");
                continue;
            }

            VoiceFraming framing = VoiceDecoding.Frame(codec, packet.Body.Span);

            // `Voice_AssignChannel` runs before the decode, so a packet that decodes nothing still takes a channel, which
            // starts on nothing at the init's rate and is starved by its first read (`VoiceChannels.Add`, `Idle`).
            if (framing.Kind == VoiceKind.None)
            {
                refusals.Add("a voice body under codec '" + codec + "' framed to nothing");
                framing = framing with { SampleRate = VoiceDecoding.Frame(codec, default).SampleRate };
            }
            else if (framing.Samples > 0 && unavailable(framing.Kind) is { } why)
            {
                // Asked once per decoder for the process, and reported once: the packet still takes its channel, with no
                // samples, as a decoder the engine could not make decodes nothing.
                refusals.Add(why);
                framing = framing with { Samples = 0 };
            }

            arrivals.Add(new VoiceArrival(
                packet.Tick,
                packet.Entity,
                packet.Proximity,
                framing,
                ordinal,
                VoiceChannels.RingRate(init, framing.SampleRate),
                VoiceChannels.RingSamples(init),
                VoiceChannels.PadOf(init)));
        }

        IReadOnlyList<VoiceSpurt> spurts = Build(arrivals, interval, [.. taken.Select(init => init.Tick)]);

        return new VoicePlanResult(spurts, refusals.Count == 0 ? null : string.Join("; ", refusals));
    }

    /// <summary>Lays framed packets out on channels as the engine would play them.</summary>
    /// <param name="packets">The packets, in arrival order.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="initTicks">
    /// Each <c>svc_VoiceInit</c>'s tick, in stream order, for <see cref="VoiceSpurt.EndTick"/>; null for none. Only an init
    /// AFTER a spurt's own is read, so the signon's, whose tick is not ordered against the game packets', never is.
    /// </param>
    /// <returns>The spurts, in order of their first packet.</returns>
    public static IReadOnlyList<VoiceSpurt> Build(IReadOnlyList<VoiceArrival> packets, float interval, IReadOnlyList<int>? initTicks = null)
    {
        ArgumentNullException.ThrowIfNull(packets);

        Open?[] slots = new Open?[VoiceChannels.Channels];
        List<Open> done = [];
        int? lastInit = null;

        foreach (VoiceArrival packet in packets)
        {
            float now = packet.Tick * interval;

            // A `Voice_Init` between the last packet and this one ends every channel: it calls `Voice_Deinit`
            // (FUN_180057510) first.
            if (lastInit is { } previous && previous != packet.Init)
            {
                Close(slots, done, _ => true);
            }

            lastInit = packet.Init;

            // `Voice_Idle` ends a channel once its pad has drained and the mixer has read everything buffered. Checked
            // for every channel at every arrival, so a slot freed since the last packet is free for this one. At a ring
            // rate of 0 every paint starves the channel (`VoicePresenter.Mix`) and each packet clears it, so it is freed
            // by the first frame after its start with no packet: one tick per frame, `RateZeroFreed`.
            Close(slots, done, open => open.SampleRate > 0
                ? open.PlayFrom <= now && open.PlayFrom + open.Remaining <= now
                : packet.Tick > RateZeroFreed(open.StartTick, open.Packets[^1].Tick));

            int slot = Array.FindIndex(slots, open => open?.Entity == packet.Entity);

            if (slot < 0)
            {
                slot = Array.IndexOf(slots, null);

                if (slot < 0)
                {
                    // `Voice_AssignChannel` failed: five speakers hold a channel. The packet is never decoded.
                    continue;
                }

                int padTicks = PadTicks(interval, packet.Pad);
                slots[slot] = new Open(packet, slot, packet.Tick + padTicks, now + (padTicks * interval), packet.RingSamples);
            }

            slots[slot]!.Add(packet, now);
        }

        done.AddRange(slots.OfType<Open>());

        return [.. done
            .OrderBy(open => open.StartTick)
            .ThenBy(open => open.Channel)
            .Select(open => new VoiceSpurt(
                open.Entity,
                open.Proximity,
                open.Channel,
                open.StartTick,
                open.Kind,
                open.SampleRate,
                open.Packets,
                open.Cuts,
                EndTickOf(open, initTicks)))];
    }

    /// <summary>
    /// The tick of the next init after the spurt's own, never before its last packet's: the init follows that packet in
    /// stream order, so a smaller tick is one not ordered against the game packets' (a signon's) and the deinit happened
    /// no earlier than the packet did.
    /// </summary>
    private static int? EndTickOf(Open open, IReadOnlyList<int>? initTicks) =>
        initTicks is not null && open.Init + 1 < initTicks.Count
            ? Math.Max(initTicks[open.Init + 1], open.Packets[^1].Tick)
            : null;

    /// <summary>
    /// The tick whose `Voice_Idle` frees a channel at a ring rate of 0, at one frame a tick: its start's read empties the
    /// ring, each later paint asks for nothing and starves it again, and each packet clears the starve but writes nothing
    /// (the write's carry is a NaN). So the first frame after both its start and its last packet frees it.
    /// </summary>
    /// <param name="startTick">The tick its sound starts.</param>
    /// <param name="lastPacketTick">Its last packet's tick.</param>
    /// <returns>The freeing tick.</returns>
    public static int RateZeroFreed(int startTick, int lastPacketTick) => Math.Max(startTick, lastPacketTick) + 1;

    /// <summary>Where a spurt sample lands once the runs the buffer overwrote are taken out.</summary>
    /// <param name="spurt">The spurt.</param>
    /// <param name="offset">A sample offset in the spurt.</param>
    /// <returns>How many kept samples precede it.</returns>
    public static int KeptOffset(VoiceSpurt spurt, int offset)
    {
        ArgumentNullException.ThrowIfNull(spurt);

        int kept = offset;

        foreach (VoiceCut cut in spurt.Cuts)
        {
            if (cut.Offset < offset)
            {
                kept -= Math.Min(cut.Count, offset - cut.Offset);
            }
        }

        return kept;
    }

    private static void Close(Open?[] slots, List<Open> done, Func<Open, bool> ends)
    {
        for (int i = 0; i < VoiceChannels.Channels; i++)
        {
            if (slots[i] is { } open && ends(open))
            {
                done.Add(open);
                slots[i] = null;
            }
        }
    }

    /// <summary>A channel while it is being filled.</summary>
    private sealed class Open(VoiceArrival first, int channel, int startTick, float playFrom, int capacity)
    {
        /// <summary>The channel's write, as <see cref="VoiceChannels"/> runs it, over silence: only its count is read.</summary>
        private readonly VoiceRingWrite? _write = first.RingRate is null ? null : new VoiceRingWrite();
        private short[] _silence = [];
        private int _total;
        private int _cut;

        public int Entity { get; } = first.Entity;

        public bool Proximity { get; } = first.Proximity;

        public VoiceKind Kind { get; } = first.Framing.Kind;

        /// <summary>The ring's rate: the init's, or with none given the codec's.</summary>
        public int SampleRate { get; } = first.RingRate ?? first.Framing.SampleRate;

        public int Channel { get; } = channel;

        /// <summary>The init its packets arrived under; one init's change closes every channel, so all share it.</summary>
        public int Init { get; } = first.Init;

        public int StartTick { get; } = startTick;

        public float PlayFrom { get; } = playFrom;

        public List<VoiceSpurtPacket> Packets { get; } = [];

        public List<VoiceCut> Cuts { get; } = [];

        /// <summary>Seconds of what is buffered, played or not, after the cuts: when the mixer would run dry; read at a rate above 0.</summary>
        public float Remaining => (float)(_total - _cut) / SampleRate;

        public void Add(VoiceArrival packet, float now)
        {
            int samples = _write is null
                ? packet.Framing.Samples
                : _write.Write(
                    VoiceChannels.Scratch(ref _silence, packet.Framing.Samples),
                    packet.Framing.SampleRate,
                    SampleRate,
                    packet.Framing.Kind is VoiceKind.Opus or VoiceKind.Silk).Length;

            // The buffer's write always lands, and on overflow the read point jumps to it, so the OLDEST unread samples are
            // lost (FUN_180016fd0: `param_1[1] = param_1[2]; *param_1 = param_1[3]`).
            int read = _cut + Math.Max(0, (int)((now - PlayFrom) * SampleRate));
            int unread = Math.Max(0, _total - read);
            int over = unread + samples - capacity;

            if (over > 0)
            {
                Cuts.Add(new VoiceCut(read, over));
                _cut += over;
            }

            Packets.Add(new VoiceSpurtPacket(packet.Tick, _total, samples));
            _total += samples;
        }
    }
}

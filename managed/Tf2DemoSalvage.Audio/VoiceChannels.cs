using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Audio;

/// <summary>What <see cref="VoiceChannels.Idle"/> did to one channel: started its sound, or freed it.</summary>
/// <param name="Channel">The voice channel, 0 to 4.</param>
/// <param name="Entity">Its speaker.</param>
/// <param name="Started">True for a start (the pad crossed zero), false for a free (the mixer starved it).</param>
public readonly record struct VoiceChannelChange(int Channel, int Entity, bool Started);

/// <summary>
/// The engine's five voice channel records, driven as packets arrive and frames pass (D283 group C, voice step 2).
/// </summary>
/// <remarks>
/// Read from TF2's x64 engine.dll (finding 118, "Group C, voice"). Per packet, `CClientState::ProcessVoiceData`
/// (`0x1801fa0d0`) runs `Voice_GetChannel` (`0x180057a60`), `Voice_AssignChannel` (`0x180057350`) when the speaker holds
/// none, and `Voice_AddIncomingData` (`0x180056eb0`): <see cref="Add"/>. Once a frame after the packets, `Voice_Idle`
/// (`0x180058090`): <see cref="Idle"/>. The mixer's read sets the starved flag when the ring empties
/// (`Voice_GetOutputData`, `0x180057dc0`): <see cref="Drain"/>, on the mixer's clock, per record. The decoder and the
/// gain are native and stay with the renderer; <see cref="Assignments"/> counts the resets `Voice_AssignChannel` makes.
/// </remarks>
public sealed class VoiceChannels
{
    private readonly Record[] _records = [new(), new(), new(), new(), new()];
    private readonly List<VoiceChannelChange> _changes = [];
    private bool _decoders;

    /// <summary>The channels assigned to a speaker.</summary>
    public int InUse
    {
        get
        {
            int count = 0;
            foreach (Record record in _records)
            {
                count += record.Entity >= 0 ? 1 : 0;
            }

            return count;
        }
    }

    /// <summary>`Voice_AssignChannel` calls so far, each a fresh ring, pad, gain and `ResetState` of the channel's decoder.</summary>
    public int Assignments { get; private set; }

    /// <summary>The speaker on a channel, or -1 when free.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The entity.</returns>
    public int EntityOf(int channel) => _records[channel].Entity;

    /// <summary>`Voice_GetChannel` (`0x180057a60`): the channel a speaker holds, or -1.</summary>
    /// <param name="entity">The speaker.</param>
    /// <returns>The channel.</returns>
    public int ChannelOf(int entity) => Array.FindIndex(_records, record => record.Entity == entity);

    /// <summary>Whether a channel's sound has started.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True once its pad crossed zero.</returns>
    public bool HasStarted(int channel) => _records[channel].Started;

    /// <summary>Whether a channel is held for a plan voice (<see cref="Hold"/>) rather than driven by its own packets.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True while held.</returns>
    public bool IsHeld(int channel) => _records[channel].Held;

    /// <summary>The pad left on a channel, seconds.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The pad.</returns>
    public float Pad(int channel) => _records[channel].Pad;

    /// <summary>Samples added to a channel's ring since it was assigned and kept, at the codec's rate: what the mixer will read.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The count.</returns>
    public int Arrived(int channel) => _records[channel].Arrived;

    /// <summary>Seconds of a started channel's ring the mixer has not read by <paramref name="now"/>; what arrived, before its start.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="now">The mixer's clock, seconds.</param>
    /// <returns>The seconds left; zero or below once the ring is empty.</returns>
    public double Left(int channel, double now)
    {
        Record record = _records[channel];
        double arrived = record.Rate > 0 ? (double)record.Arrived / record.Rate : 0d;
        return record.Started ? arrived - (now - record.StartedAt) : arrived;
    }

    /// <summary>
    /// `ProcessVoiceInit` (`0x1801fa2b0`): `Voice_Deinit` (`0x180057510`) alone for an empty codec, else `Voice_Init`
    /// (`0x180058700`), which deinits first and makes all five decoders afresh. `Voice_Init` refuses a codec other than
    /// `vaudio_speex`, `vaudio_celt`, `vaudio_celt_high` or `steam` before its deinit ("Voice_Init Failed: invalid voice
    /// codec"), so such an init changes nothing.
    /// </summary>
    /// <param name="codec">The codec name.</param>
    /// <returns>Whether the init took effect: false for a codec `Voice_Init` refuses.</returns>
    public bool Init(string codec)
    {
        if (!TakesEffect(codec))
        {
            return false;
        }

        Clear();
        _decoders = !string.IsNullOrEmpty(codec);
        return true;
    }

    /// <summary>
    /// Whether a `svc_VoiceInit` changes anything: an empty name deinits (`ProcessVoiceInit`, `0x1801fa2b0`), and
    /// `Voice_Init` (`0x180058700`) takes only the four names it compares (`FUN_180282b10`, case-insensitive), refusing any
    /// other before its deinit.
    /// </summary>
    /// <param name="codec">The codec name.</param>
    /// <returns>True for an empty name or one `Voice_Init` takes.</returns>
    public static bool TakesEffect(string? codec) =>
        string.IsNullOrEmpty(codec) ||
        codec.Equals("vaudio_speex", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_celt", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_celt_high", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("steam", StringComparison.OrdinalIgnoreCase);

    /// <summary>One packet, as `ProcessVoiceData` hands it on.</summary>
    /// <param name="entity">The speaker, `client + 1`.</param>
    /// <param name="samples">Its samples at the codec's rate.</param>
    /// <param name="sampleRate">The codec's rate.</param>
    /// <param name="outputRate">The output rate `Voice_Init` set, which sizes the ring (<see cref="VoicePlan.Capacity"/>).</param>
    /// <param name="now">The mixer's clock, seconds, for how much of the ring it has read.</param>
    /// <returns>Its channel, or -1 when dropped; and whether this packet assigned it.</returns>
    public (int Channel, bool Assigned) Add(int entity, int samples, int sampleRate, int outputRate, double now)
    {
        int channel = ChannelOf(entity);
        bool assigned = false;

        if (channel < 0)
        {
            // The first free record with a decoder; with none, the packet is dropped before any decode.
            channel = _decoders ? Array.FindIndex(_records, record => record.Entity < 0) : -1;

            if (channel < 0)
            {
                return (-1, false);
            }

            _records[channel].Reset(entity);
            Assignments++;
            assigned = true;
        }

        // `Voice_AddIncomingData`: into the ring, and the starved flag cleared. The ring's write always lands, and on
        // overflow the read point jumps to it, so the OLDEST unread samples are lost (`FUN_180016fd0`), as the plan cuts.
        Record record = _records[channel];
        record.Rate = sampleRate;

        // An empty read does not move the read point (`Voice_GetOutputData`, `0x180057dc0`, reads what the ring holds and
        // fills the rest): the time the ring sat empty is not charged to what arrives now.
        if (record.Started && sampleRate > 0 && (now - record.StartedAt) * sampleRate > record.Arrived)
        {
            record.StartedAt = now - ((double)record.Arrived / sampleRate);
        }

        int read = record.Started ? (int)Math.Clamp((now - record.StartedAt) * sampleRate, 0d, record.Arrived) : 0;
        int over = record.Arrived - read + samples - VoicePlan.Capacity(sampleRate, outputRate);
        record.Arrived += samples - Math.Max(0, over);
        record.Starved = false;

        return (channel, assigned);
    }

    /// <summary>The mixer read a started channel's ring empty: its starved flag, for the next <see cref="Idle"/>.</summary>
    /// <param name="channel">The channel.</param>
    public void Starve(int channel)
    {
        if (_records[channel] is { Entity: >= 0, Started: true })
        {
            _records[channel].Starved = true;
        }
    }

    /// <summary>
    /// The mixer's read since the last pass (`Voice_GetOutputData`, `0x180057dc0`): every started channel whose ring is
    /// empty by <paramref name="now"/> is starved, whether or not anything plays it. A held channel is its voice's own.
    /// </summary>
    /// <param name="now">The mixer's clock, seconds.</param>
    public void Drain(double now)
    {
        for (int channel = 0; channel < _records.Length; channel++)
        {
            if (!_records[channel].Held && Left(channel, now) <= 0d)
            {
                Starve(channel);
            }
        }
    }

    /// <summary>`Voice_Idle`, once a frame after the frame's packets: counts the pads, starts sounds, frees starved channels.</summary>
    /// <param name="frameTime">`host_frametime`, seconds.</param>
    /// <param name="now">The mixer's clock, seconds: a start's ring is read from here.</param>
    /// <returns>What changed, in channel order; one list, reused by the next call.</returns>
    public IReadOnlyList<VoiceChannelChange> Idle(float frameTime, double now)
    {
        _changes.Clear();

        for (int channel = 0; channel < _records.Length; channel++)
        {
            Record record = _records[channel];

            if (record.Entity < 0)
            {
                continue;
            }

            if (record.Starved)
            {
                _changes.Add(new VoiceChannelChange(channel, record.Entity, Started: false));
                record.Reset(-1);
                continue;
            }

            if (record.Pad > 0f)
            {
                record.Pad -= frameTime;

                if (record.Pad <= 0f)
                {
                    record.Started = true;
                    record.StartedAt = now;
                    _changes.Add(new VoiceChannelChange(channel, record.Entity, Started: true));
                }
            }
        }

        return _changes;
    }

    /// <summary>
    /// A channel held by a voice already sounding, as a resume finds it (group G's fallback): that voice frees it. A channel
    /// in use, or a speaker already on one, is left as it is: `Voice_GetChannel` finds one record per speaker.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="entity">The speaker.</param>
    /// <remarks>
    /// Its ring holds nothing and its read point is set by the speaker's first packet: <see cref="Add"/> holds an empty
    /// ring's read point at its end (`Voice_GetOutputData`), so the hold's own clock is never read.
    /// </remarks>
    public void Hold(int channel, int entity)
    {
        Record record = _records[channel];

        if (record.Entity >= 0 || ChannelOf(entity) >= 0)
        {
            return;
        }

        record.Reset(entity);
        record.Pad = 0f;
        record.Started = true;
        record.Held = true;
    }

    /// <summary>
    /// A new run's sound started at once on a channel still held (the presenter's `ponytail:` restart): the ring is read
    /// from <paramref name="now"/> and holds the one packet that opened it.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="samples">The opening packet's samples.</param>
    /// <param name="now">The mixer's clock, seconds.</param>
    public void Restart(int channel, int samples, double now)
    {
        Record record = _records[channel];
        record.Arrived = samples;
        record.StartedAt = now;
        record.Started = true;
        record.Pad = 0f;
        record.Held = false;
        record.Starved = false;
    }

    /// <summary>Frees one channel at once (the free, `0x1800578c0`).</summary>
    /// <param name="channel">The channel.</param>
    public void Free(int channel) => _records[channel].Reset(-1);

    /// <summary>Frees every channel; the decoders stay as the last init made them.</summary>
    public void Clear()
    {
        foreach (Record record in _records)
        {
            record.Reset(-1);
        }
    }

    private sealed class Record
    {
        public int Entity { get; private set; } = -1;

        public float Pad { get; set; }

        public bool Started { get; set; }

        public bool Starved { get; set; }

        public int Arrived { get; set; }

        public int Rate { get; set; }

        public double StartedAt { get; set; }

        /// <summary>Held for a voice the plan plays (a resume): freed by that voice, not by the records' own drain.</summary>
        public bool Held { get; set; }

        /// <summary>`Voice_AssignChannel`'s reset, or the free's with -1: a fresh ring, pad and flags.</summary>
        public void Reset(int entity)
        {
            Entity = entity;
            Pad = VoicePlan.PadSeconds;
            Started = false;
            Starved = false;
            Arrived = 0;
            Rate = 0;
            StartedAt = 0d;
            Held = false;
        }
    }
}

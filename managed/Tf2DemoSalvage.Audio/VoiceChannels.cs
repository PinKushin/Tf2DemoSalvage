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
/// (`Voice_GetOutputData`, `0x180057dc0`): <see cref="Starve"/>, called by whoever models the mixer. The decoder and the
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

    /// <summary>Whether a channel's sound has started.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True once its pad crossed zero.</returns>
    public bool HasStarted(int channel) => _records[channel].Started;

    /// <summary>The pad left on a channel, seconds.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The pad.</returns>
    public float Pad(int channel) => _records[channel].Pad;

    /// <summary>Samples added to a channel since it was assigned, at the codec's rate.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The count.</returns>
    public int Arrived(int channel) => _records[channel].Arrived;

    /// <summary>
    /// `ProcessVoiceInit` (`0x1801fa2b0`): `Voice_Deinit` (`0x180057510`) alone for an empty codec, else `Voice_Init`
    /// (`0x180058700`), which deinits first and makes all five decoders afresh. Either way every channel ends.
    /// </summary>
    /// <param name="codec">The codec name.</param>
    public void Init(string codec)
    {
        Clear();
        _decoders = !string.IsNullOrEmpty(codec);
    }

    /// <summary>One packet, as `ProcessVoiceData` hands it on.</summary>
    /// <param name="entity">The speaker, `client + 1`.</param>
    /// <param name="samples">Its samples at the codec's rate.</param>
    /// <returns>Its channel, or -1 when dropped; and whether this packet assigned it.</returns>
    public (int Channel, bool Assigned) Add(int entity, int samples)
    {
        int channel = Array.FindIndex(_records, record => record.Entity == entity);
        bool assigned = false;

        if (channel < 0)
        {
            // The first free record with a decoder; with none, the packet is dropped before any decode.
            channel = _decoders ? Array.FindIndex(_records, record => record.Entity < 0) : -1;

            if (channel < 0)
            {
                return (-1, false);
            }

            Record fresh = _records[channel];
            fresh.Entity = entity;
            fresh.Pad = VoicePlan.PadSeconds;
            fresh.Started = false;
            fresh.Arrived = 0;
            Assignments++;
            assigned = true;
        }

        // `Voice_AddIncomingData`: into the ring, and the starved flag cleared.
        Record record = _records[channel];
        record.Arrived += samples;
        record.Starved = false;

        return (channel, assigned);
    }

    /// <summary>The mixer read a started channel's ring empty: its starved flag, for the next <see cref="Idle"/>.</summary>
    /// <param name="channel">The channel.</param>
    public void Starve(int channel)
    {
        if (_records[channel].Entity >= 0)
        {
            _records[channel].Starved = true;
        }
    }

    /// <summary>`Voice_Idle`, once a frame after the frame's packets: counts the pads, starts sounds, frees starved channels.</summary>
    /// <param name="frameTime">`host_frametime`, seconds.</param>
    /// <returns>What changed, in channel order; one list, reused by the next call.</returns>
    public IReadOnlyList<VoiceChannelChange> Idle(float frameTime)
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
                record.Entity = -1;
                continue;
            }

            if (record.Pad > 0f)
            {
                record.Pad -= frameTime;

                if (record.Pad <= 0f)
                {
                    record.Started = true;
                    _changes.Add(new VoiceChannelChange(channel, record.Entity, Started: true));
                }
            }
        }

        return _changes;
    }

    /// <summary>A channel held by a voice already sounding, as a resume finds it (group G's fallback).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="entity">The speaker.</param>
    public void Hold(int channel, int entity)
    {
        Record record = _records[channel];
        record.Entity = entity;
        record.Pad = 0f;
        record.Started = true;
        record.Starved = false;
        record.Arrived = 0;
    }

    /// <summary>Frees one channel at once (the free, `0x1800578c0`).</summary>
    /// <param name="channel">The channel.</param>
    public void Free(int channel) => _records[channel].Entity = -1;

    /// <summary>Frees every channel; the decoders stay as the last init made them.</summary>
    public void Clear()
    {
        foreach (Record record in _records)
        {
            record.Entity = -1;
        }
    }

    private sealed class Record
    {
        public int Entity { get; set; } = -1;

        public float Pad { get; set; }

        public bool Started { get; set; }

        public bool Starved { get; set; }

        public int Arrived { get; set; }
    }
}

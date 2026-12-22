using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// The speakers as a playthrough at 1x has them, stepped tick by tick over what a host reads (D270, B928: one state
/// machine): <see cref="VoicePresenter"/>'s own passes into a device that takes every start. Who speaks depends only on
/// what each packet writes to the ring and what the mixer reads, never on the samples, so the decoders write silence
/// (<see cref="VoiceChannels.Counting"/>).
/// </summary>
/// <param name="decoders">The decoders; <see cref="VoiceChannels.Counting"/> by default, a test's own to compare a run.</param>
/// <remarks>
/// Everyone is heard: `cl_voice_filter` is the reader's to apply (<see cref="SpeakingAt"/>). *Limit*: with more than five
/// speaking at once, one the filter keeps can have found no channel here that a filtered playthrough would give.
/// </remarks>
[SuppressMessage("Design", "CA1001", Justification = "The silent decoders hold nothing native, and a checkpoint's copy of the walk has no owner to dispose it.")]
public sealed class VoiceSpeakerWalk(Func<VoiceKind, IVoiceStreamDecoder>? decoders = null)
{
    private readonly VoicePresenter _run = new() { Decoders = decoders ?? VoiceChannels.Counting, Enabled = true };
    private readonly VoicePresenter.Tape _device = new(paint: null);
    private readonly List<VoiceSpeech> _speech = [];

    /// <summary>The last tick stepped, or null before the first.</summary>
    public int? Tick { get; private set; }

    /// <summary>The demo's seconds per tick.</summary>
    public float Interval => _run.Interval;

    /// <summary>
    /// Each speaker's spans, in order of start: those going on at <see cref="Tick"/> (<see cref="VoiceSpeech.Open"/>), those
    /// that ended inside what the host still holds, and those before them back to the last tick nobody spoke. A list a HUD
    /// steps from empty over these is the one stepped from the demo's start.
    /// </summary>
    public IReadOnlyList<VoiceSpeech> Speech => _speech;

    /// <summary>Why the channels refused a packet, or null.</summary>
    public string? Refusal => _run.Failure;

    /// <summary>Steps every tick after the last to this one, each a pass: the paints, the packets, `Voice_Idle`.</summary>
    /// <param name="heard">What the host has read.</param>
    /// <param name="tick">The host's tick.</param>
    /// <param name="interval">The demo's seconds per tick.</param>
    public void Step(HudHeard heard, int tick, float interval)
    {
        ArgumentNullException.ThrowIfNull(heard);

        // A host's first frame reads up to its first snapshot, so a packet can be older than the tick it leaves.
        int first = heard.Voice.Count > 0 ? Math.Min(tick, heard.Voice[0].Tick) : tick;

        _run.Interval = interval;
        _run.FirstTick ??= first;
        _run.OldClient = VoicePresenter.IsOldClientsDemo(heard.VoiceInits.Count > 0 ? heard.VoiceInits[0].Protocol : 0, heard.VoiceInits);

        for (int at = Tick + 1 ?? first; at <= tick; at++)
        {
            // Its clock, `tick × interval` with the float widened, is exact below 2^29 ticks (24 bits times 29), so each
            // pass's difference is the interval a landing's replay passes.
            _run.Update(_device, at, jumped: false, default, default, at * (double)interval, 0, static _ => null, heard);
            Tick = at;
            Record(heard, at);
        }

        // A spurt going on where the host's hold begins keeps what came before it: who joined first is theirs to say.
        if (_speech.Count > 0 && _speech[0].EndTick <= heard.CoveredAfter && SpeakingAt(heard.CoveredAfter, string.Empty).Count == 0)
        {
            _speech.RemoveAll(speech => speech.EndTick <= heard.CoveredAfter);
        }
    }

    private void Record(HudHeard heard, int tick)
    {
        for (int index = 0; index < _speech.Count; index++)
        {
            if (_speech[index].EndTick == VoiceSpeech.Open && !_run.Speaking.Contains(_speech[index].Entity))
            {
                _speech[index] = _speech[index] with { EndTick = tick };
            }
        }

        if (_run.Speaking.Count == 0)
        {
            return;
        }

        foreach (int entity in _run.Speaking.Order())
        {
            if (!_speech.Exists(speech => speech.Entity == entity && speech.EndTick == VoiceSpeech.Open))
            {
                _speech.Add(new VoiceSpeech(entity, tick, VoiceSpeech.Open, heard.Voice.LastOrDefault(voice => voice.Entity == entity && voice.Tick <= tick)?.Speaker));
            }
        }
    }

    /// <summary>Who a playthrough hears speaking at a tick, for a watcher with this filter.</summary>
    /// <param name="tick">A tick no later than <see cref="Tick"/> and inside what <see cref="Speech"/> keeps.</param>
    /// <param name="filter">`cl_voice_filter` (<see cref="VoiceChannels.Filtered"/>).</param>
    /// <returns>The speakers.</returns>
    public IReadOnlySet<int> SpeakingAt(int tick, string filter) =>
        _speech.Where(speech => speech.StartTick <= tick && tick < speech.EndTick && !VoiceChannels.Filtered(filter, speech.Speaker))
            .Select(static speech => speech.Entity)
            .ToHashSet();
}

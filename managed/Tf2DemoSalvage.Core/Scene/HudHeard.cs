using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The game events, HUD user messages, voice and precache arrivals a host has read, in the order read, kept for the HUD's
/// reach (D283 group C). The demo's own sounds are the host's whole list (<see cref="DemoHost.Sounds"/>).
/// </summary>
/// <remarks>
/// `CClientState::ProcessGameEvent` (engine.dll x64 `0x1801f9510`) fires each event and `ProcessUserMessage`
/// (`0x1801fa010`) dispatches each message as it is read, so the HUD hears them frame by frame; this is what the host read
/// since the earliest tick it still covers. Each item is made as <see cref="DemoTimeline"/> records it, so either answers
/// the same window. Above Valve only in what it retains: the engine hands each item over and keeps nothing.
/// </remarks>
public sealed class HudHeard
{
    private readonly List<SceneGameEvent> _events = [];
    private readonly List<SceneUserMessage> _messages = [];
    private readonly List<PrecacheArrival> _precaches = [];

    /// <summary>The events read, in the order read.</summary>
    public IReadOnlyList<SceneGameEvent> Events => _events;

    /// <summary>The HUD's user messages read, in the order read.</summary>
    public IReadOnlyList<SceneUserMessage> Messages => _messages;

    /// <summary>
    /// The last tick no longer covered: every item read with a later tick is held. <see cref="int.MinValue"/> until the
    /// first prune, when everything read since the file's start is held.
    /// </summary>
    public int CoveredAfter { get; private set; } = int.MinValue;

    /// <summary>
    /// The voice packets read (`svc_VoiceData` with a body), in the order read, each as the timeline records it, compressed:
    /// decoding is the presenter's (D283 group C).
    /// </summary>
    public IReadOnlyList<SceneVoice> Voice => _voice;

    /// <summary>
    /// Every `svc_VoiceInit` read, in stream order, never forgotten: <see cref="SceneVoice.Init"/> is an ordinal into it, and
    /// a session carries one or two.
    /// </summary>
    public IReadOnlyList<SceneVoiceInit> VoiceInits => _voiceInits;

    private readonly List<SceneVoice> _voice = [];
    private readonly List<SceneVoiceInit> _voiceInits = [];

    /// <summary>
    /// What a host that covered the whole file has heard of its voice: every init and packet, never pruned, as the
    /// timeline records them.
    /// </summary>
    /// <param name="inits">The voice inits, in stream order.</param>
    /// <param name="voice">The voice packets, in stream order.</param>
    /// <returns>The heard set.</returns>
    public static HudHeard OfVoice(IEnumerable<SceneVoiceInit> inits, IEnumerable<SceneVoice> voice)
    {
        HudHeard heard = new();
        heard._voiceInits.AddRange(inits);
        heard._voice.AddRange(voice);
        return heard;
    }

    /// <summary>
    /// The precache entries the table callbacks fired on, in the order read (D283 group D, <see cref="PrecacheArrivals"/>),
    /// for the viewer to load in the frame that reads them (D286).
    /// </summary>
    public IReadOnlyList<PrecacheArrival> Precaches => _precaches;

    /// <summary>
    /// The server's replicated ConVars as an event read at a tick hears them (B843): every `net_SetConVar` read by then, by
    /// tick and not by stream position. Never forgotten: a server sends a handful, and one set long ago is still in force.
    /// </summary>
    /// <returns>The lookup at a tick, one delegate made once: the HUD asks for it every frame (B843 review 1).</returns>
    public Func<int, Func<string, string?>?> ServerLookupAt() => _serverLookupAt ??= tick => ConVarsAt(tick).Lookup();

    [StateCopy.NotCopied]
    private Func<int, Func<string, string?>?>? _serverLookupAt;

    private readonly List<(int Tick, ServerConVars ConVars)> _conVars = [];
    private readonly ServerConVars _defaultConVars = new();

    private ServerConVars ConVarsAt(int tick)
    {
        for (int index = _conVars.Count - 1; index >= 0; index--)
        {
            if (_conVars[index].Tick <= tick)
            {
                return _conVars[index].ConVars;
            }
        }

        return _defaultConVars;
    }

    /// <summary>A `net_SetConVar` read.</summary>
    /// <param name="tick">The tick it is read on (<see cref="ReadTicks.ReadAt"/>); taken as the last set's where it is earlier.</param>
    /// <param name="conVars">The values after it.</param>
    internal void Add(int tick, ServerConVars conVars) =>
        _conVars.Add((_conVars.Count > 0 ? Math.Max(tick, _conVars[^1].Tick) : tick, conVars));

    /// <summary>A voice packet read.</summary>
    /// <param name="voice">The packet.</param>
    internal void Add(SceneVoice voice) => _voice.Add(voice);

    /// <summary>A voice init read.</summary>
    /// <param name="init">The init.</param>
    internal void Add(SceneVoiceInit init) => _voiceInits.Add(init);

    /// <summary>Precache entries read.</summary>
    /// <param name="arrived">The entries.</param>
    internal void Add(IReadOnlyList<PrecacheArrival> arrived) => _precaches.AddRange(arrived);

    /// <summary>An event read.</summary>
    /// <param name="fired">The event.</param>
    internal void Add(SceneGameEvent fired) => _events.Add(fired);

    /// <summary>A HUD user message read.</summary>
    /// <param name="message">The message.</param>
    internal void Add(SceneUserMessage message) => _messages.Add(message);

    /// <summary>Drops every item at or before a tick, which is then no longer covered.</summary>
    /// <param name="through">The last tick to drop.</param>
    internal void Forget(int through)
    {
        if (through <= CoveredAfter)
        {
            return;
        }

        CoveredAfter = through;
        _events.RemoveAll(fired => fired.Tick <= through);
        _messages.RemoveAll(message => message.Tick <= through);
        _voice.RemoveAll(voice => voice.Tick <= through);
        _precaches.RemoveAll(arrival => arrival.Tick <= through);
    }
}

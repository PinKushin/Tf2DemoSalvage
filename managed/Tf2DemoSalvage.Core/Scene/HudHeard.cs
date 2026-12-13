using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The game events, HUD user messages and sounds a host has read, in the order read, kept for the HUD's reach (D283 group C).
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
    private readonly List<SceneSound> _sounds = [];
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
    /// The demo's own sounds read (`svc_Sounds`), in the order read, each as the timeline records it (D283 group C). The HUD's
    /// reach is far longer than a frame, so this also covers every frame the sound presenter takes them for.
    /// </summary>
    public IReadOnlyList<SceneSound> Sounds => _sounds;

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
    /// How many sounds were ever added, forgotten or not: the count a reader of <see cref="Sounds"/> frame by frame checks
    /// its takes against (the `static-sounds` probe's control, D283 group H).
    /// </summary>
    public long SoundsAdded { get; private set; }

    /// <summary>
    /// The held sounds in the half-open span (<paramref name="after"/>, <paramref name="through"/>], as the index range
    /// [Start, End) of <see cref="Sounds"/>: found from the end, since the sounds are in tick order and a frame's span is at
    /// its tail. The sound presenter's take of a played frame (`SoundPresenter.FromHost`).
    /// </summary>
    /// <param name="after">The last tick already taken.</param>
    /// <param name="through">The tick now played.</param>
    /// <returns>The range; Start equals End when the span holds nothing.</returns>
    public (int Start, int End) SoundSpan(int after, int through)
    {
        int start = _sounds.Count;
        while (start > 0 && _sounds[start - 1].Tick > after)
        {
            start--;
        }

        int end = start;
        while (end < _sounds.Count && _sounds[end].Tick <= through)
        {
            end++;
        }

        return (start, end);
    }

    /// <summary>
    /// The precache entries the table callbacks fired on, in the order read (D283 group D, <see cref="PrecacheArrivals"/>),
    /// for the viewer to load in the frame that reads them (D286).
    /// </summary>
    public IReadOnlyList<PrecacheArrival> Precaches => _precaches;

    /// <summary>A sound read.</summary>
    /// <param name="sound">The sound.</param>
    internal void Add(SceneSound sound)
    {
        _sounds.Add(sound);
        SoundsAdded++;
    }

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

    /// <summary>A sound placed after every held sound at or before its tick, where a stable sort by tick puts it.</summary>
    /// <param name="sound">The sound.</param>
    internal void AddInTickOrder(SceneSound sound)
    {
        int index = _sounds.Count;
        while (index > 0 && _sounds[index - 1].Tick > sound.Tick)
        {
            index--;
        }

        _sounds.Insert(index, sound);
        SoundsAdded++;
    }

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
        _sounds.RemoveAll(sound => sound.Tick <= through);
        _voice.RemoveAll(voice => voice.Tick <= through);
        _precaches.RemoveAll(arrival => arrival.Tick <= through);
    }
}

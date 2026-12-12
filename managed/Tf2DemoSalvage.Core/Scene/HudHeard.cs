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
    /// The precache entries the table callbacks fired on, in the order read (D283 group D, <see cref="PrecacheArrivals"/>),
    /// for the viewer to load in the frame that reads them (D286).
    /// </summary>
    public IReadOnlyList<PrecacheArrival> Precaches => _precaches;

    /// <summary>A sound read.</summary>
    /// <param name="sound">The sound.</param>
    internal void Add(SceneSound sound) => _sounds.Add(sound);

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
        _precaches.RemoveAll(arrival => arrival.Tick <= through);
    }
}

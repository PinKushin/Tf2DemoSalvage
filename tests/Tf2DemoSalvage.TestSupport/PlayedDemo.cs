using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A synthetic demo played on a <see cref="DemoHost"/>, one tick a frame, and asked by tick: what a frame at that tick
/// draws. It plays forward for as long as the asks do, and starts again for an earlier one.
/// </summary>
/// <remarks>
/// The interpolation window is the shortest the server allows, unless a test hands over another: one tick of the demo's where
/// it sends `sv_client_min_interp_ratio -1`, so a value stands where it was received, and an event fires, a tick after its
/// packet; otherwise `1 / sv_maxupdaterate`, 1/66 s, which at TF2's 0.015 s a tick reaches a hundredth into a second tick.
///
/// An entity-less packet twenty ticks past the demo's last lets everything the last one started finish. **With model facts
/// the demo is played through at once**, so facts that record what they are asked have heard every question.
/// </remarks>
public sealed class PlayedDemo
{
    private readonly List<DemoCommand> _commands;

    private readonly ClientInterp _client;

    private readonly IModelFacts? _models;

    private readonly SyntheticInstall _install = new();

    private readonly IClassAnimationScripts? _classes;

    private readonly Func<string, string?>? _conVars;

    private DemoHost? _host;

    private int? _recorder;

    private IReadOnlyList<HostFrame>? _frames;

    private PlayedDemo(
        byte[] demo, ClientInterp? client, IModelFacts? models, IClassAnimationScripts? classes, Func<string, string?>? conVars)
    {
        // Without a `dem_synctick` a host reads every packet in its first frame.
        _commands = [.. SyntheticDemo.Synced(demo).Where(static command => command.Type != DemoCommandType.Stop)];
        Protocol = (ushort)DemoHeader.Parse(demo).NetworkProtocol;
        PreRead = DemoPreRead.Read(demo);
        _client = client ?? new ClientInterp(Interp: PreRead.IntervalPerTick, Ratio: 0f, UpdateRate: 66f);
        _models = models;
        _classes = classes;
        _conVars = conVars;
        IEnumerable<int> packets = _commands.Where(static command => command.Type == DemoCommandType.Packet).Select(static command => command.Tick);
        LastTick = packets.DefaultIfEmpty(0).Max();
        _commands.Add(SyntheticDemo.Packet(Protocol, LastTick + 20));

        if (models is not null)
        {
            _ = AtTheEnd();
        }
    }

    /// <summary>The demo's network protocol.</summary>
    public ushort Protocol { get; }

    /// <summary>What the viewer knows of the file before it plays.</summary>
    public DemoPreRead PreRead { get; }

    /// <summary>The last packet's tick.</summary>
    public int LastTick { get; }

    /// <summary>The first packet's tick (<see cref="DemoPreRead.FirstTick"/>).</summary>
    public int FirstTick => PreRead.FirstTick;

    /// <summary>The model precache arrivals (<see cref="DemoPreRead.Precached"/>).</summary>
    public IReadOnlyList<PrecacheArrival> Precached => PreRead.Precached;

    /// <summary>The recording client's player, or null where its server info names none.</summary>
    public int? RecorderEntityIndex => _recorder ??= At(Math.Max(FirstTick, _host?.PlaybackTick ?? 0)).LocalPlayer;

    /// <summary>The state each frame read, from the first with an entity table through the demo's end.</summary>
    public IReadOnlyList<HostFrame> Frames => _frames ??= ReadFrames();

    /// <summary>A demo to play.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="client">The watcher's interpolation settings; null for the shortest window.</param>
    /// <param name="models">The installed game's model facts, or null for none.</param>
    /// <param name="classes">The installed game's class scripts, or null for none.</param>
    /// <param name="conVars">The watcher's console variables by name, or null for every default.</param>
    /// <returns>The demo.</returns>
    public static PlayedDemo Build(
        byte[] demo,
        ClientInterp? client = null,
        IModelFacts? models = null,
        IClassAnimationScripts? classes = null,
        Func<string, string?>? conVars = null) =>
        new(demo, client, models, classes, conVars);

    /// <summary>Makes the client's entity list, for a recording; null for a synthetic demo's own.</summary>
    private Func<ClientEntityList>? Entities { get; init; }

    /// <summary>A recording to play, its client's entity list made by the caller.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="client">The watcher's interpolation settings.</param>
    /// <param name="entities">Makes the client's entity list.</param>
    /// <returns>The demo.</returns>
    public static PlayedDemo Recorded(byte[] demo, ClientInterp client, Func<ClientEntityList> entities) =>
        new(demo, client, models: null, classes: null, conVars: null) { Entities = entities };

    /// <summary>The host once its frame at a tick has run, or its last frame where the demo ends first.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The host, which the next ask moves on.</returns>
    public DemoHost At(int tick)
    {
        if (_host is null || _host.PlaybackTick > tick)
        {
            _host = NewHost();
            Run(_host);
        }

        while (!_host.Stopped && _host.PlaybackTick < tick)
        {
            Run(_host);
        }

        return _host;
    }

    /// <summary>The host once it has played the demo and stopped.</summary>
    /// <returns>The host.</returns>
    public DemoHost AtTheEnd() => At(int.MaxValue);

    /// <summary>The players drawn across the recording, one entry every <paramref name="stride"/> ticks.</summary>
    /// <param name="stride">The ticks between two entries.</param>
    /// <returns>Each tick and its players.</returns>
    public IEnumerable<(int Tick, IReadOnlyList<ScenePlayer> Players)> PlayersAcross(int stride = 1)
    {
        for (int tick = FirstTick; tick <= LastTick; tick += stride)
        {
            yield return (tick, PlayersAt(tick));
        }
    }

    /// <summary>The players the frame at a tick draws.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The players.</returns>
    public IReadOnlyList<ScenePlayer> PlayersAt(int tick)
    {
        List<ScenePlayer> players = [];
        At(tick).PlayersInto(players);
        return players;
    }

    /// <summary>The players the frame at a tick draws, into a list of the caller's.</summary>
    /// <param name="tick">The playback tick, whole.</param>
    /// <param name="into">The list, replaced.</param>
    public void PlayersAt(double tick, IList<ScenePlayer> into) => Replace(into, PlayersAt((int)tick));

    /// <summary>A player's anim state as the frame at a tick left it.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <param name="entity">The player's entity.</param>
    /// <returns>The state.</returns>
    public PlayerAnimState AnimStateAt(int tick, int entity = 1) =>
        At(tick).Entities?.Get(entity)?.AnimState ?? throw new InvalidOperationException($"entity {entity} has no anim state at {tick}");

    /// <summary>The activity a player's gesture slot plays at a tick, by the synthetic install's name for its sequence.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="entity">The player's entity.</param>
    /// <returns>The activity, or null for a slot that plays nothing.</returns>
    public string? GestureAt(int tick, GestureSlot slot, int entity = 1)
    {
        GestureSlots slots = AnimStateAt(tick, entity).Slots;
        return slots.IsActive(slot) ? _install.ActivityOf(slots.Layers[(int)slot].Sequence) : null;
    }

    /// <summary>A player's `move_x` and `move_y` at a tick, in the model's −1..1.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <param name="entity">The player's entity.</param>
    /// <returns>The two.</returns>
    public (float X, float Y) MoveAt(int tick, int entity = 1)
    {
        float[] raw = At(tick).Entities?.Get(entity)?.PoseParameters ?? [0.5f, 0.5f];
        return ((raw[0] * 2f) - 1f, (raw[1] * 2f) - 1f);
    }

    /// <summary>The players out of the PVS at a tick.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The players.</returns>
    public IReadOnlyList<SceneDormantPlayer> DormantPlayersAt(int tick)
    {
        List<SceneDormantPlayer> dormant = [];
        At(tick).DormantPlayersInto(dormant);
        return dormant;
    }

    /// <summary>The props the frame at a tick draws.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The props.</returns>
    public IReadOnlyList<SceneProp> PropsAt(int tick)
    {
        List<SceneProp> props = [];
        At(tick).PropsInto(props);
        return props;
    }

    /// <summary>The props the frame at a tick draws, into a list of the caller's.</summary>
    /// <param name="tick">The playback tick, whole.</param>
    /// <param name="into">The list, replaced.</param>
    public void PropsAt(double tick, IList<SceneProp> into) => Replace(into, PropsAt((int)tick));

    /// <summary>One entity as a prop at a tick, drawn or not: a holstered weapon, or one whose model no install names.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>The prop, or null for an entity that is not there.</returns>
    public SceneProp? PropAt(int tick, int entity) =>
        PropsAt(tick).FirstOrDefault(prop => prop.EntityIndex == entity) ?? At(tick).HiddenProp(entity);

    /// <summary>The state the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The state, or null before an entity table.</returns>
    public HostFrame? FrameAt(int tick) => At(tick).Frame;

    /// <summary>The game rules the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The rules, or the unsent ones before an entity table.</returns>
    public SceneGameRules RulesAt(int tick) => FrameAt(tick)?.Rules ?? SceneGameRules.Unsent;

    /// <summary>The seconds in one tick, as the demo's server stated them, or TF2's own.</summary>
    /// <remarks>
    /// The pre-read's, never the played host's: asked in a loop over ticks, playing to the end for it replayed the whole
    /// demo an ask, and `CorpusModelLightAverageTests` ran past two hours.
    /// </remarks>
    public float IntervalPerTick =>
        PreRead.IntervalPerTick > 0f ? PreRead.IntervalPerTick : (float)SceneMath.Tf2TickInterval;

    /// <summary>The server's console variables at the demo's end.</summary>
    public ServerConVars ServerConVars => AtTheEnd().ConVars;

    /// <summary>The corpses there at the demo's end.</summary>
    public IReadOnlyList<SceneRagdoll> Corpses => AtTheEnd().Corpses.All;

    /// <summary>The server's console variables the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The variables.</returns>
    public ServerConVars ServerConVarsAt(int tick) => At(tick).ConVars;

    /// <summary>The server's stated tick at a playback tick.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The tick, or null before one is stated.</returns>
    public int? ServerTickAt(int tick) => FrameAt(tick)?.ServerTick;

    /// <summary>The teams the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The teams.</returns>
    public IReadOnlyList<SceneTeam> TeamsAt(int tick) => FrameAt(tick)?.Teams ?? [];

    /// <summary>The buildings the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The buildings.</returns>
    public IReadOnlyList<SceneBuilding> BuildingsAt(int tick) => FrameAt(tick)?.Buildings ?? [];

    /// <summary>The scoreboard's rows the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The rows.</returns>
    public IReadOnlyList<SceneScoreboardPlayer> ScoreboardPlayersAt(int tick) => FrameAt(tick)?.ScoreboardPlayers ?? [];

    /// <summary>The round timers the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The timers.</returns>
    public IReadOnlyList<SceneRoundTimer> RoundTimersAt(int tick) => FrameAt(tick)?.RoundTimers ?? [];

    /// <summary>The entities the target id names that the frame at a tick read.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The entities.</returns>
    public IReadOnlyList<SceneIdEntity> IdEntitiesAt(int tick) => FrameAt(tick)?.IdEntities ?? [];

    /// <summary>The view the frame at a tick draws from.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The view, or null where the demo states none.</returns>
    public RecordedView? RecordedViewAt(int tick) => At(tick).Viewpoint;

    /// <summary>The weapon in a player's main hand at a tick.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <param name="player">The player's entity.</param>
    /// <returns>The view model, or null when none is shown.</returns>
    public SceneViewmodel? ViewmodelAt(int tick, int player) => At(tick).Viewmodel(player, mainHand: true);

    /// <summary>What a player's off hand shows at a tick.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <param name="player">The player's entity.</param>
    /// <returns>The view model, or null when none is shown.</returns>
    public SceneViewmodel? OffHandViewmodelAt(int tick, int player) => At(tick).Viewmodel(player, mainHand: false);

    /// <summary>The recorder's soundscape at a tick.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>The soundscape, or null before one is handed over.</returns>
    public SceneSoundscape? SoundscapeAt(int tick) => At(tick).Soundscape;

    /// <summary>What `snd_soundmixer` was left at by a tick.</summary>
    /// <param name="tick">The playback tick.</param>
    /// <returns>Who set it.</returns>
    public SoundMixerChoice? SoundMixerAt(int tick) => At(tick).Entities?.SoundMixer;

    /// <summary>The game events the whole demo fired.</summary>
    public IReadOnlyList<SceneGameEvent> GameEvents => AtTheEnd().HudHeard.Events;

    /// <summary>The user messages the whole demo carried.</summary>
    public IReadOnlyList<SceneUserMessage> UserMessages => AtTheEnd().HudHeard.Messages;

    /// <summary>The voice packets the whole demo carried.</summary>
    public IReadOnlyList<SceneVoice> Voice => AtTheEnd().HudHeard.Voice;

    /// <summary>The voice codecs the whole demo named.</summary>
    public IReadOnlyList<SceneVoiceInit> VoiceInits => AtTheEnd().HudHeard.VoiceInits;

    /// <summary>The sounds the whole demo started.</summary>
    public IReadOnlyList<SceneSound> Sounds => AtTheEnd().Sounds;

    /// <summary>The names the demo's players joined with, by entity.</summary>
    public IReadOnlyDictionary<int, PlayerInfo> Roster => AtTheEnd().Roster;

    /// <summary>The watcher's interpolation amount over the demo.</summary>
    public InterpolationSchedule Interpolation => PreRead.Interpolation(_client);

    private static void Replace<T>(IList<T> into, IReadOnlyList<T> with)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Clear();

        foreach (T one in with)
        {
            into.Add(one);
        }
    }

    /// <summary>One frame, a tick long, run and rendered whole.</summary>
    private static void Run(DemoHost host)
    {
        host.RunFrame(host.IntervalPerTick);
        host.RenderView(ViewGates.Drawn);
    }

    private DemoHost NewHost() => new(
        _commands,
        Protocol,
        _client,
        _ => Entities?.Invoke() ?? new ClientEntityList(_ => false, (_models ?? _install).FactsOf)
        {
            // The synthetic install answers for class models alone, so nothing else changes with one.
            Install = () => _models,
            ClassModel = _models is null ? SyntheticInstall.ClassModel : null,
            ClassScripts = () => _classes,
            ClientConVars = _conVars,
        },
        new DemoPlayer(PreRead, Interpolation))
    {
        // Every message, event and voice packet stays heard, so a test may ask for them at the end.
        HudReach = new WindowSettings(SayTextSeconds: 1e6),
    };

    private List<HostFrame> ReadFrames()
    {
        List<HostFrame> frames = [];
        DemoHost host = NewHost();

        while (!host.Stopped)
        {
            Run(host);

            if (host.Frame is { } frame && (frames.Count == 0 || frames[^1].Tick != frame.Tick))
            {
                frames.Add(frame);
            }
        }

        return frames;
    }
}

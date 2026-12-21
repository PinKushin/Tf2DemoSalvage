using System;
using System.Collections.Generic;
using System.Globalization;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// `C_SceneEntity` with its `CChoreoScene`, for the events that reach a player's body: the gestures, sequences and loops a
/// taunt stages into `GESTURE_SLOT_VCD` (D283). The client runs the scene on its own clock — `OnResetClientTime` is
/// `#ifndef TF_CLIENT_DLL` (`c_sceneentity.cpp:70-76`) — so the host steps it a frame at a time, as the engine does.
/// </summary>
/// <remarks>
/// **Not run here:** the flex and expression events, which the drawn face applies from <see cref="Plan"/> at
/// <see cref="Time"/> (`C_BaseFlex::ProcessSceneEvents` runs in a draw); the speak events, whose sounds the server sends; the scene's
/// pause conditions and sections, which `RemoveEventsExceptTypes` drops for a multiplayer scene (`c_sceneentity.cpp:290-301`);
/// `m_flTauntDuration`, `m_nTauntSequence` and `m_flTauntStartTime`, which nothing ported reads. A non-player actor (a taunt
/// prop) starts no gesture or sequence: `C_BaseFlex::StartSceneEvent` answers false for both when not client-only
/// (`c_baseflex.cpp:1519-1549`).
/// </remarks>
public sealed class ClientScene
{
    /// <summary>`IN_RANGE` and its neighbours (`IsTimeInRange`, `choreoscene.cpp:2403-2415`).</summary>
    private enum Where
    {
        Before,
        In,
        After,
    }

    /// <summary>`PROCESSING_TYPE` (`choreoscene.h`), without the resume conditions no body event is.</summary>
    private enum Disposition
    {
        Ignore,
        Start,
        Continue,
        Stop,
    }

    private readonly List<(float StartTime, int Event)> _queued = [];
    private readonly List<(int Event, Disposition Type)> _pending = [];
    private readonly List<(float StartTime, int Event)> _retry = [];

    private SceneTaunt? _scene;
    private bool _containsLoop;
    private bool _wasPlaying;

    /// <summary>`C_SceneEntity::m_flCurrentTime`: zeroed by `operator new`, set only by `DoThink` and a loop.</summary>
    private float _entityTime;

    /// <summary>`CChoreoScene::m_flCurrentTime`.</summary>
    private float _sceneTime;

    /// <summary>What the scene file holds, or null when it cannot be read.</summary>
    public SceneTaunt? Plan => _scene;

    /// <summary>`CChoreoScene::GetTime()`: the time the last think ran to.</summary>
    public float Time => _sceneTime;

    /// <summary>
    /// The time the last think tested each event at (`EventThink`'s `frame_start_time`, `choreoscene.cpp:2417`): an event
    /// that starts inside a frame is processed from the next one.
    /// </summary>
    public float ThoughtFrom { get; private set; }

    /// <summary>`gpGlobals->curtime` when it last began to play back: the order an actor's scenes are added in.</summary>
    public float StartedAt { get; private set; }

    /// <summary>Each event's `m_bProcessing`.</summary>
    private bool[] _processing = [];

    /// <summary>
    /// Each event's `m_flPrevTime`, which `CChoreoEvent::Init` leaves unset; read only after `StartEvent` wrote it, except for
    /// an event whose start returned early, whose process returns early too.
    /// </summary>
    private float[] _prevTime = [];

    /// <summary>Each loop's `m_nLoopsRemaining`.</summary>
    private int[] _loopsRemaining = [];

    /// <summary>`GetSceneFileName()` at creation: the `Scenes` table's name for `m_nSceneStringIndex`.</summary>
    public string? FileName { get; set; }

    /// <summary>`m_bIsPlayingBack`.</summary>
    public bool IsPlayingBack { get; set; }

    /// <summary>`m_bPaused`.</summary>
    public bool Paused { get; set; }

    /// <summary>`m_hActorList`, as entity indices.</summary>
    /// <remarks>ponytail: an index, not a handle — a stale handle whose slot holds a new entity resolves to it.</remarks>
    public IReadOnlyList<int> Actors { get; set; } = [];

    /// <summary>`C_SceneEntity::PreDataUpdate` (`c_sceneentity.cpp:364-369`).</summary>
    public void PreDataUpdate() => _wasPlaying = IsPlayingBack;

    /// <summary>`C_SceneEntity::PostDataUpdate` after the base (`c_sceneentity.cpp:260-361`).</summary>
    /// <param name="list">The client entities, whose actors it reaches.</param>
    /// <param name="created">Whether this is `DATA_UPDATE_CREATED`.</param>
    /// <param name="plans">What each scene file holds, or null when the scenes cannot be read.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    public void PostDataUpdate(ClientEntityList list, bool created, Func<string, SceneTaunt?>? plans, float curtime)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (created)
        {
            if (FileName is { Length: > 0 } file)
            {
                Load(plans?.Invoke(file));
            }

            // "force it to be changed"
            _wasPlaying = !IsPlayingBack;
        }

        if (_wasPlaying == IsPlayingBack)
        {
            return;
        }

        StartedAt = curtime;

        foreach (int index in Actors)
        {
            if (list.Get(index) is null || _scene is null)
            {
                continue;
            }

            // `StartChoreoScene` and `RemoveChoreoScene` keep the actor's list of scenes, which no body event reads.
            ClearSceneEvents(list);
            ResetSimulation();
        }
    }

    /// <summary>`UnloadScene` on the entity's removal (`c_sceneentity.cpp:834-851`).</summary>
    /// <param name="list">The client entities.</param>
    public void Unload(ClientEntityList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        _queued.Clear();
        if (_scene is not null)
        {
            ClearSceneEvents(list);
        }

        _scene = null;
    }

    /// <summary>`C_SceneEntity::DoThink` (`c_sceneentity.cpp:969-993`), from `ClientThink`.</summary>
    /// <param name="list">The client entities.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    public void DoThink(ClientEntityList list, float frameTime)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (_scene is null)
        {
            return;
        }

        if (!IsPlayingBack)
        {
            _queued.Clear();
            return;
        }

        CheckQueuedEvents(list);

        if (Paused)
        {
            return;
        }

        Think(list, _entityTime);
        _entityTime += frameTime;
    }

    /// <summary>`LoadSceneFromFile`, with `RemoveEventsExceptTypes` (`c_sceneentity.cpp:283-310`).</summary>
    private void Load(SceneTaunt? scene)
    {
        _scene = scene;
        int count = scene?.Events.Count ?? 0;
        _processing = new bool[count];
        _prevTime = new float[count];
        _loopsRemaining = new int[count];
        _containsLoop = false;
        for (int index = 0; index < count; index++)
        {
            _containsLoop |= scene!.Events[index].Type == SceneChoreoEvent.Loop;
        }
    }

    /// <summary>`CChoreoScene::ResetSimulation( forward )` (`choreoscene.cpp:2284-2325`), for the body events.</summary>
    private void ResetSimulation()
    {
        IReadOnlyList<SceneChoreoEvent> events = _scene!.Events;
        for (int index = 0; index < events.Count; index++)
        {
            // `ResetProcessing` (`choreoevent.cpp:2793-2802`), the count clamped as `SetLoopCount` clamps it.
            _processing[index] = false;
            if (events[index].Type == SceneChoreoEvent.Loop)
            {
                _loopsRemaining[index] = Math.Max(events[index].LoopCount, -1);
            }
        }

        _sceneTime = _scene.EarliestTime;
    }

    /// <summary>`CChoreoScene::Think` (`choreoscene.cpp:2645-2729`).</summary>
    private void Think(ClientEntityList list, float curtime)
    {
        IReadOnlyList<SceneChoreoEvent> events = _scene!.Events;
        float oldt = _sceneTime;

        LoopThink(list, curtime);
#pragma warning disable S1244 // the engine's own exact compares: a loop or a process "slams" the time
        if (_sceneTime != oldt)
        {
            curtime = _sceneTime;
        }

        float dt = curtime - oldt;
        oldt = _sceneTime;
        ThoughtFrom = _sceneTime;
        bool forward = dt >= 0f;

        // The pending tree sorts by `EventLess`; an equal key goes right, so equals keep their `m_Events` order.
        _pending.Clear();
        for (int index = 0; index < events.Count; index++)
        {
            Disposition type = EventThink(index, _sceneTime, curtime, forward);
            if (type == Disposition.Ignore)
            {
                continue;
            }

            int at = _pending.Count;
            while (at > 0 && EventLess(events[index], events[_pending[at - 1].Event]))
            {
                at--;
            }

            _pending.Insert(at, (index, type));
        }

        foreach ((int index, Disposition type) in _pending)
        {
            Process(list, index, type);
        }

        // "If a Process call slams this time, don't override it!!!"
        if (oldt == _sceneTime)
        {
            _sceneTime = curtime;
        }
#pragma warning restore S1244
    }

    /// <summary>`CChoreoScene::LoopThink` (`choreoscene.cpp:2735-2770`): the first loop to fire, processed at once.</summary>
    private void LoopThink(ClientEntityList list, float curtime)
    {
        IReadOnlyList<SceneChoreoEvent> events = _scene!.Events;
        bool forward = curtime - _sceneTime >= 0f;
        for (int index = 0; index < events.Count; index++)
        {
            if (events[index].Type != SceneChoreoEvent.Loop)
            {
                continue;
            }

            Disposition type = EventThink(index, _sceneTime, curtime, forward);
            if (type != Disposition.Ignore)
            {
                Process(list, index, type);
                return;
            }
        }
    }

    /// <summary>`CChoreoScene::EventThink` (`choreoscene.cpp:2417-2557`) for an event that is neither a speak nor a subscene.</summary>
    private Disposition EventThink(int index, float frameStart, float frameEnd, bool forward)
    {
        SceneChoreoEvent e = _scene!.Events[index];
        float start = e.Start;
        float end = e.HasEndTime ? e.End : e.Start;
        if (!forward)
        {
            (frameStart, frameEnd) = (frameEnd, frameStart);
        }

        if (_processing[index])
        {
            return IsTimeInRange(frameStart, start, end) == Where.In ? Disposition.Continue : Disposition.Stop;
        }

        if (IsTimeInRange(frameStart, start, end) == Where.In)
        {
            return Disposition.Start;
        }

        // "See if it's a single fire event which should occur during this frame"
        return !e.HasEndTime && IsTimeInRange(start, frameStart, frameEnd) == Where.In ? Disposition.Start : Disposition.Ignore;
    }

    private static Where IsTimeInRange(float t, float start, float end)
    {
        if (t > end)
        {
            return Where.After;
        }

        return t < start ? Where.Before : Where.In;
    }

    /// <summary>
    /// `CChoreoScene::EventLess` (`choreoscene.cpp:2565-2608`): start time, then the later end first, then by name unless
    /// both share an actor and a channel, whose slot in that channel is the same and so ties.
    /// </summary>
    private static bool EventLess(SceneChoreoEvent a, SceneChoreoEvent b)
    {
        if (a.Start < b.Start)
        {
            return true;
        }

        if (a.Start > b.Start)
        {
            return false;
        }

        if (a.HasEndTime && b.HasEndTime)
        {
            if (a.End > b.End)
            {
                return true;
            }

            if (a.End < b.End)
            {
                return false;
            }
        }

        // `strcmp( … ) == -1`: MSVC's strcmp answers -1, 0 or 1.
        return (a.Actor < 0 || b.Actor < 0 || a.Actor != b.Actor || a.Channel != b.Channel) &&
            string.CompareOrdinal(a.Name, b.Name) < 0;
    }

    /// <summary>`ProcessActiveListEntry` (`choreoscene.cpp:2776-2825`), with `Start`/`Continue`/`StopProcessing`.</summary>
    private void Process(ClientEntityList list, int index, Disposition type)
    {
        switch (type)
        {
            case Disposition.Start:
                _processing[index] = true;
                StartEvent(list, _sceneTime, index);
                break;
            case Disposition.Continue:
                ProcessEvent(list, _sceneTime, index);
                break;
            case Disposition.Stop:
                EndEvent(list, index);
                _processing[index] = false;
                break;
            default:
                break;
        }
    }

    /// <summary>`FindNamedActor` (`c_sceneentity.cpp:436-451`) with no owner.</summary>
    private ClientEntity? FindNamedActor(ClientEntityList list, int actor) =>
        actor >= 0 && actor < Actors.Count ? list.Get(Actors[actor]) : null;

    /// <summary>`C_SceneEntity::StartEvent` (`c_sceneentity.cpp:457-563`) for the body events.</summary>
    private void StartEvent(ClientEntityList list, float currentTime, int index)
    {
        SceneChoreoEvent e = _scene!.Events[index];
        if (e.IsNull)
        {
            return;
        }

        ClientEntity? actor = null;
        if (e.Actor >= 0)
        {
            actor = FindNamedActor(list, e.Actor);
            if (actor is null)
            {
                QueueStartEvent(currentTime, index);
                return;
            }
        }

        switch (e.Type)
        {
            // `DispatchStartGesture` and `DispatchStartSequence` (`:900-947`): `AddSceneEvent`.
            case SceneChoreoEvent.Gesture or SceneChoreoEvent.Sequence when actor is not null:
                AddSceneEvent(actor, index);
                break;
            case SceneChoreoEvent.Loop:
                DispatchProcessLoop(index);
                break;
            default:
                break;
        }

        _prevTime[index] = currentTime;
    }

    /// <summary>`C_SceneEntity::ProcessEvent` (`c_sceneentity.cpp:369-425`): only on going back in time.</summary>
    private void ProcessEvent(ClientEntityList list, float currentTime, int index)
    {
        SceneChoreoEvent e = _scene!.Events[index];
        if (currentTime < _prevTime[index])
        {
            ClientEntity? actor = null;
            if (e.Actor >= 0)
            {
                actor = FindNamedActor(list, e.Actor);
                if (actor is null)
                {
                    return;
                }
            }

            // `DispatchProcessGesture` ignores a NULL gesture; `DispatchProcessSequence` does not ask (`:914-956`).
            if (actor is not null &&
                (e.Type == SceneChoreoEvent.Sequence || (e.Type == SceneChoreoEvent.Gesture && !e.IsNull)))
            {
                RemoveSceneEvent(actor, index);
                AddSceneEvent(actor, index);
            }
        }

        _prevTime[index] = currentTime;
    }

    /// <summary>`C_SceneEntity::EndEvent` (`c_sceneentity.cpp:673-736`): `DispatchEndGesture`/`Sequence`'s remove.</summary>
    private void EndEvent(ClientEntityList list, int index)
    {
        SceneChoreoEvent e = _scene!.Events[index];
        if (e.IsNull || e.Type == SceneChoreoEvent.Loop || FindNamedActor(list, e.Actor) is not { } actor)
        {
            return;
        }

        RemoveSceneEvent(actor, index);
    }

    /// <summary>`DispatchProcessLoop` (`c_sceneentity.cpp:571-596`), then `LoopToTime` and `SetCurrentTime`.</summary>
    private void DispatchProcessLoop(int index)
    {
        SceneChoreoEvent e = _scene!.Events[index];

        // ponytail: `atof` reads a leading number and ignores what follows; a whole-string parse answers 0 for "2.5s".
        float backTime = float.TryParse(e.Parameters, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
            ? parsed
            : 0f;

        if (Math.Max(e.LoopCount, -1) != -1)
        {
            if (_loopsRemaining[index] <= 0)
            {
                return;
            }

            _loopsRemaining[index]--;
        }

        _sceneTime = backTime;
        _entityTime = backTime;
    }

    /// <summary>`CheckQueuedEvents` (`c_sceneentity.cpp:1000-1015`): each queued start retried at its own time.</summary>
    private void CheckQueuedEvents(ClientEntityList list)
    {
        _retry.Clear();
        _retry.AddRange(_queued);
        _queued.Clear();
        foreach ((float startTime, int index) in _retry)
        {
            StartEvent(list, startTime, index);
        }
    }

    /// <summary>`QueueStartEvent` (`c_sceneentity.cpp:1022-1038`), without duplicates.</summary>
    private void QueueStartEvent(float startTime, int index)
    {
        foreach ((float _, int queued) in _queued)
        {
            if (queued == index)
            {
                return;
            }
        }

        _queued.Add((startTime, index));
    }

    /// <summary>`C_SceneEntity::ClearSceneEvents` (`c_sceneentity.cpp:810-826`): every actor's events of this scene.</summary>
    /// <remarks>
    /// The engine walks the scene's own actors; an actor past them holds none of this scene's events, so walking the whole
    /// list answers the same.
    /// </remarks>
    private void ClearSceneEvents(ClientEntityList list)
    {
        for (int actor = 0; actor < Actors.Count; actor++)
        {
            if (list.Get(Actors[actor]) is not { } flex)
            {
                continue;
            }

            // `C_BaseFlex::ClearSceneEvents( scene )` (`c_baseflex.cpp:1425-1457`), from the back.
            for (int at = flex.SceneEvents.Count - 1; at >= 0; at--)
            {
                (ClientScene scene, int index) = flex.SceneEvents[at];
                if (scene != this)
                {
                    continue;
                }

                ClearSceneEvent(flex, index);
                flex.SceneEvents.RemoveAt(at);
            }
        }

        _queued.Clear();
    }

    /// <summary>
    /// `C_BaseFlex::AddSceneEvent` (`c_baseflex.cpp:1479-1514`): kept only when `StartSceneEvent` succeeds, which for a
    /// gesture or sequence is `C_TFPlayer::StartGestureSceneEvent` (`c_tf_player.cpp:9426-9477`).
    /// </summary>
    private void AddSceneEvent(ClientEntity actor, int index)
    {
        if (StartGestureSceneEvent(actor, index))
        {
            actor.SceneEvents.Add((this, index));
        }
    }

    /// <summary>
    /// `C_BaseFlex::RemoveSceneEvent` (`c_baseflex.cpp:1571-1600`), its index stepping past the slot it just removed as the
    /// engine's does.
    /// </summary>
    private void RemoveSceneEvent(ClientEntity actor, int index)
    {
        for (int at = 0; at < actor.SceneEvents.Count; at++)
        {
            if (actor.SceneEvents[at].Scene != this || actor.SceneEvents[at].Event != index)
            {
                continue;
            }

            ClearSceneEvent(actor, index);
            actor.SceneEvents.RemoveAt(at);
        }
    }

    /// <summary>
    /// `C_TFPlayer::StartGestureSceneEvent` (`c_tf_player.cpp:9459-9490`): the sequence by its label, its cycle at the scene's
    /// time into the event, into `GESTURE_SLOT_VCD` with auto-kill. A player only: a flex's `StartSceneEvent` answers false.
    /// </summary>
    private bool StartGestureSceneEvent(ClientEntity actor, int index)
    {
        if (actor.AnimState is not { } animState || actor.Model is not { LookupSequence: { } lookup } model)
        {
            return false;
        }

        SceneChoreoEvent e = _scene!.Events[index];
        int sequence = lookup(e.Parameters);
        if (sequence < 0)
        {
            return false;
        }

        float cycle = 0f;
        if (!(model.SequenceLooping?.Invoke(sequence) ?? false))
        {
            float dt = _sceneTime - e.Start;
            float duration = model.SequenceDuration?.Invoke(sequence, actor.PoseParameters) ?? 0f;

            // `clamp( flCycle, 0.f, 1.0f )` (`mathlib.h`): `val < min ? min : val > max ? max : val`.
            cycle = dt / duration;
            if (cycle < 0f)
            {
                cycle = 0f;
            }
            else if (cycle > 1f)
            {
                cycle = 1f;
            }
        }

        animState.Slots.Reset(GestureSlot.Vcd);
        animState.Slots.AddVcd(GestureSlot.Vcd, sequence, cycle, autoKill: true);
        return true;
    }

    /// <summary>
    /// `C_TFPlayer::ClearSceneEvent` → `StopGestureSceneEvent` (`c_tf_player.cpp:9439-9508`): the VCD slot reset only when
    /// the scene holds a loop, "so let's only reset the gesture slot if the scene contains a loop".
    /// </summary>
    private void ClearSceneEvent(ClientEntity actor, int index)
    {
        if (_containsLoop && _scene!.Events[index].Type is SceneChoreoEvent.Gesture or SceneChoreoEvent.Sequence)
        {
            actor.AnimState?.Slots.Reset(GestureSlot.Vcd);
        }
    }
}

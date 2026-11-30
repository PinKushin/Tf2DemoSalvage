using System;
using System.Collections.Generic;
using System.Numerics;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>What an entity's event walk remembers, and the parity it last saw.</summary>
    private readonly Dictionary<int, (AnimationEventState State, int Parity)> _eventStates = [];

    /// <summary>Scratch for one entity's events, so the walk allocates nothing per frame.</summary>
    private readonly List<StudioEvent> _firedScratch = [];

    /// <summary>Every client animation event that fired this frame, with where it fired.</summary>
    private readonly List<FiredAnimationEvent> _fired = [];

    /// <summary>
    /// The entities whose events this frame has walked: `C_BaseAnimating::Simulate` calls `DoAnimationEvents` once per
    /// entity per frame, and this frame's passes can each hold one entity — walked again under a different sequence, the
    /// walk restarts and fires every event up to the cycle once more (B172).
    /// </summary>
    private readonly HashSet<int> _walked = [];

    /// <summary>
    /// Each player's cycle, the curtime it was advanced to — `m_flCycle` as the client keeps it — and the run time then, which
    /// tells a seek (B880 review 15, item 10).
    /// </summary>
    private readonly Dictionary<int, (double Seconds, double Cycle, double Ran)> _clientCycles = [];

    /// <summary>
    /// `gpGlobals->frametime` of a skip's frame — one of its read loops or its landing — the viewer's own (D267); null for a
    /// played frame, or a caller with no wall clock, whose gestures run on the run clock.
    /// </summary>
    public float? SkipFrameSeconds { get; set; }

    /// <summary>
    /// For a reload's frame: how many of the skip frames before it read a gesture that started at a run time, so each new
    /// anim state is run over them (B876 part 2); null for a caller with no recording.
    /// </summary>
    public Func<double, int>? SkipFramesSince { get; set; }

    /// <summary>
    /// Each player's gesture in each slot: its start (bits), how far its frame-time clock has fallen behind the run clock, the
    /// run time and the bone frame it was last advanced in.
    /// </summary>
    private readonly Dictionary<(int Entity, GestureSlot Slot), (long Started, double Behind, double Run, long Frame)> _gestureClocks = [];

    /// <summary>
    /// How far a gesture's `UpdateGestureLayer` clock is behind the run clock: its cycle is `(run − started − behind) × rate`.
    /// </summary>
    /// <remarks>
    /// **`flCycle += rate × gpGlobals->frametime` every frame the anim state updates** (`multiplayer_animstate.cpp:1287-1289`).
    /// A played frame's frame time is its run step, so the closed form on the run clock stands; a skip's frame — a read loop
    /// or its landing — takes its own, <see cref="SkipFrameSeconds"/> (D267), so a gesture playing through a skip, or started
    /// in one, falls behind the run clock by each such frame's run step less its frame time (B876 part 2). A gesture first
    /// seen on a skip frame started in its read loop: one frame's time in. **A reload's frame** (<see cref="FrameReadFrom"/>
    /// negative infinity) has new anim states: each gesture is run over the skip frames before it that read it
    /// (<see cref="SkipFramesSince"/>), each by this frame's time, as the feet's replay is. **Ahead of the run clock where a
    /// frame took longer than its step** (B876 review 5, B4): the add is the frame time, bounded by nothing else. Once per
    /// bone frame, whichever pass asks first.
    /// </remarks>
    private double GestureBehind(int entity, SceneGesture gesture, double run)
    {
        long started = BitConverter.DoubleToInt64Bits(gesture.StartedSeconds);
        long frame = _boneFrames.Frame;
        bool reload = FrameReadFrom is { } from && double.IsNegativeInfinity(from);
        bool known = _gestureClocks.TryGetValue((entity, gesture.Slot), out (long Started, double Behind, double Run, long Frame) clock) &&
            clock.Started == started && (clock.Frame == frame || !reload);

        if (known && clock.Frame == frame)
        {
            return clock.Behind;
        }

        double behind = (known, SkipFrameSeconds) switch
        {
            (true, { } step) => clock.Behind + (run - clock.Run) - step,
            (true, null) => clock.Behind,
            (false, { } step) => run - gesture.StartedSeconds - ((1 + (reload ? SkipFramesSince?.Invoke(gesture.StartedSeconds) ?? 0 : 0)) * (double)step),
            (false, null) => 0d,
        };

        _gestureClocks[(entity, gesture.Slot)] = (started, behind, run, frame);
        return behind;
    }

    /// <summary>`ComputeGestureSequence`'s step of every slot this frame (and a taunt's scene, `DoThink`): the holder of the
    /// attack-and-reload slot and each other gesture.</summary>
    private void StepGestureClocks(SceneProp prop, PropModels.SkinnedModel skinned, IReadOnlyList<SceneGesture> gestures, double seconds)
    {
        foreach (SceneGesture gesture in gestures)
        {
            if (gesture.Slot != GestureSlot.AttackAndReload)
            {
                GestureBehind(prop.EntityIndex, gesture, seconds);
            }
        }

        if (Holder(prop, skinned, gestures, seconds) is { } holder)
        {
            GestureBehind(prop.EntityIndex, holder.Gesture, seconds);
        }
    }

    /// <summary>The longest step <see cref="Advance"/> integrates; past it, a seek, the cycle is recomputed.</summary>
    private const double LongestCycleStep = 1d;

    /// <summary>`C_BaseAnimating::FrameAdvance`: a client-animated cycle, advanced by this frame's rate.</summary>
    /// <remarks>
    /// **Integrated for a player, because a player's rate moves** (B172). `addcycle = flInterval * cyclerate *
    /// m_flPlaybackRate` each frame (`c_baseanimating.cpp:5493`), and a run's `Studio_CPS` follows the pose parameters.
    /// `start + elapsed × rate now` jumps the phase whenever the rate changes, which crossed footstep cycles that the
    /// engine's feet never reach. Everything else keeps the closed form: a viewmodel restarts from its own
    /// <c>AnimationStartSeconds</c>, and a prop's closed form takes its track's integrated rate (B876 review 3, item 8(b)).
    /// A seek, or the first frame, starts from the closed form. **A client-side prop with a track clock integrates too**
    /// (B876 session 5e): <see cref="AdvanceProp"/>. A viewmodel keeps `C_BaseViewModel::Interpolate`'s closed form.
    /// </remarks>
    private double Advance(SceneProp prop, double closed, double seconds, double rate, bool loops)
    {
        if (prop.Pose.Speed is null)
        {
            return prop.FirstPerson || prop.Pose.PlayedSeconds is null ? closed : AdvanceProp(prop, closed, seconds, rate, loops);
        }

        // A seek is told by the run clock: a slam's fall of curtime over a second is no seek, and `FrameAdvance` adds its
        // interval at the current rate (B880 review 15, item 10).
        double ran = RunSeconds ?? seconds;

        if (_restartCycles.Remove(prop.EntityIndex))
        {
            _clientCycles[prop.EntityIndex] = (seconds, 0d, ran);
            return 0d;
        }

        if (!_clientCycles.TryGetValue(prop.EntityIndex, out (double Seconds, double Cycle, double Ran) last) ||
            Math.Abs(ran - last.Ran) > LongestCycleStep)
        {
            _clientCycles[prop.EntityIndex] = (seconds, closed, ran);
            return closed;
        }

        // A frame a hair behind the last holds the cycle: the engine's never runs backwards, and restarting from the closed
        // form here jumped the phase across a footstep and back, over and over within one tick.
        if (seconds <= last.Seconds)
        {
            return last.Cycle;
        }

        double cycle = last.Cycle + ((seconds - last.Seconds) * rate);

        _clientCycles[prop.EntityIndex] = (seconds, cycle, ran);
        return cycle;
    }

    /// <summary>Each entity whose out-of-range networked sequence a bone setup reset to 0, and the frame it did (B876 session 5g).</summary>
    private readonly Dictionary<int, (int Networked, double Seconds)> _sequenceResets = [];

    /// <summary>`GetSequence()` as `FrameAdvance` reads it: the networked number, or 0 once a bone setup reset it.</summary>
    /// <remarks>
    /// `StandardBlendingRules` does `SetSequence( 0 )` for a sequence the model lacks (`c_baseanimating.cpp:1967-1970`), so
    /// only the frames up to the first `SetupBones` advance at `SequenceDuration`'s 10 cycles a second (`:5604-5608`); the
    /// client keeps 0 until the wire sends a different number. A frame at or before the reset (a seek back) reads the wire.
    /// </remarks>
    private int NetworkedSequence(SceneProp prop, double seconds) =>
        _sequenceResets.TryGetValue(prop.EntityIndex, out (int Networked, double Seconds) reset) &&
        reset.Networked == prop.Pose.Sequence && seconds > reset.Seconds
            ? 0
            : prop.Pose.Sequence;

    /// <summary>Each client-side prop's `m_flCycle` and `m_flAnimTime` as `FrameAdvance` left them, and its clock's start.</summary>
    private readonly Dictionary<int, (double Seconds, float Cycle, double Start)> _propClocks = [];

    /// <summary>`FrameAdvance`'s floor: an interval at or below it advances nothing and stamps nothing (`:5480-5484`).</summary>
    private const double ShortestFrameAdvance = 0.001d;

    /// <summary>`C_BaseAnimating::FrameAdvance( 0.0f )` on the viewer's own frames, for a client-side-animated prop.</summary>
    /// <remarks>
    /// **The engine's per-frame rule** (`c_baseanimating.cpp:5476-5546`, run each frame from `UpdateClientSideAnimation`,
    /// `:5134-5146`): `flInterval = curtime − m_flAnimTime`, nothing at or below 0.001 s; zero while `m_flAnimTime` is 0;
    /// `addcycle = flInterval × cyclerate × m_flPlaybackRate` at THIS frame's sequence, pose and rate, so a change applies
    /// to the whole interval of the first frame that reads it (items 5(d), 5(f)); then `m_flAnimTime = curtime` and the
    /// loop or clamp (`:5533-5544`). Its starts:
    /// - **creation**: the server never sends `m_flAnimTime` for a client-side entity (`baseentity.cpp:148-157`), so the
    ///   first frame at or after the creating update advances nothing and stamps (`:5487-5490`);
    /// - **frame reset**: `SetCycle( 0 )` alone (`c_baseanimating.h:348`), so the next frame integrates from the frame
    ///   before the reset;
    /// - **flip**, a seek or a first frame: the track's cold value, <paramref name="closed"/> — the flip's first frame
    ///   spans back to the server's last `m_flAnimTime` (item 5(a)).
    /// A sequence change continues the cycle. A frame further than <see cref="LongestCycleStep"/> from the last, or
    /// behind it, is a seek.
    /// </remarks>
    private double AdvanceProp(SceneProp prop, double closed, double seconds, double rate, bool loops)
    {
        // `_previousFrameSeconds` is the frame before this one: `SimulatePass` takes it at the frame's first pass.
        ScenePose pose = prop.Pose;
        double start = pose.ClockStartSeconds;

        if (_propClocks.TryGetValue(prop.EntityIndex, out (double Seconds, float Cycle, double Start) last) &&
            seconds - last.Seconds is >= 0d and <= LongestCycleStep)
        {
            double interval = seconds - last.Seconds;

            if (BitConverter.DoubleToInt64Bits(last.Start) == BitConverter.DoubleToInt64Bits(start))
            {
                return interval <= ShortestFrameAdvance
                    ? last.Cycle
                    : Stamp(prop.EntityIndex, seconds, last.Cycle + (interval * rate), start, loops);
            }

            if (pose.ClockStart == ClientClockStart.FrameReset && start > last.Seconds)
            {
                return interval <= ShortestFrameAdvance
                    ? Stamp(prop.EntityIndex, last.Seconds, 0d, start, loops)
                    : Stamp(prop.EntityIndex, seconds, interval * rate, start, loops);
            }
        }

        // **A flip seeds `m_flCycle` as this frame's read loop found it** (B876 session 5m, open part (a)): `PreDataUpdate`
        // saves `GetCycle()` (`c_baseanimating.cpp:4648`), which between frames only the entity's updates write — restored,
        // then unpacked (`c_baseentity.cpp:2164-2167`). So the update before the flip when this frame read it, else the cycle
        // the frame before drew: read before this frame's first pass rewrote it (`DrawnBefore`). A B878 reset the view had
        // not seen is already in that drawn value (item 8). **The flip's frame is one `FrameAdvance`** (item 5(a); session
        // 5m): `curtime − m_flAnimTime`, back to the server's last time, at THIS frame's sequence and rate (`:5480-5493`) —
        // not the track's split of that span by the sequences its updates stated. At or below 0.001 s it neither advances
        // nor restamps (`:5480-5485`).
        if (pose.ClockStart == ClientClockStart.Flip && _barrelSeconds - _previousFrameSeconds is >= 0d and <= LongestCycleStep &&
            DrawnBefore(prop.EntityIndex) is { } drawn)
        {
            float seed = pose.FlipPrior is { } prior && prior.Tick * (double)IntervalPerTick > _previousFrameSeconds ? prior.Cycle : drawn;
            double span = seconds - pose.FlipAnimTimeSeconds;

            return span <= ShortestFrameAdvance
                ? Stamp(prop.EntityIndex, pose.FlipAnimTimeSeconds, seed, start, loops)
                : Stamp(prop.EntityIndex, seconds, seed + (span * rate), start, loops);
        }

        // Whether a packet this frame read created it: on the DEMO's clock (`_barrelSeconds` is this frame's), since `start`
        // is the creation's curtime stamp (item 5(e)) and the creating update's tick is its join.
        double created = pose.AnimationJoinTick * (double)IntervalPerTick;
        bool createdSinceLastFrame = pose.ClockStart == ClientClockStart.Creation &&
            _previousFrameSeconds < created && created <= _barrelSeconds && _barrelSeconds - _previousFrameSeconds <= LongestCycleStep;

        return Stamp(prop.EntityIndex, seconds, createdSinceLastFrame ? pose.Cycle : closed, start, loops);
    }

    /// <summary>Stores a prop's advanced cycle with `FrameAdvance`'s loop or clamp, and returns it.</summary>
    private float Stamp(int entity, double seconds, double cycle, double start, bool loops)
    {
        float stored = StudioSequences.FrameAdvanceCycle((float)cycle, loops);
        _propClocks[entity] = (seconds, stored, start);
        return stored;
    }

    /// <summary>Each client-side-animated entity's `m_iv_flPoseParameter`, latched every frame, with the wire value last seen.</summary>
    private readonly Dictionary<int, PoseLatch> _poseLatches = [];

    /// <summary>One entity's per-frame pose-parameter latch: the history, `m_flPoseParameter`, the wire's last value, the frame.</summary>
    private sealed record PoseLatch(FrameLatchedArray History, float[] Live, bool[] Looping, IReadOnlyList<float> Stated, double Seconds);

    /// <summary>The entities latched this frame, the engine's interpolation list for `LATCH_ANIMATION_VAR` (B879 reads it).</summary>
    private readonly HashSet<int> _latchListed = [];

    /// <summary>Whether a client-side-animated entity's pose parameters are on the interpolation list after this frame's latch.</summary>
    /// <param name="entity">The entity index.</param>
    /// <returns>`m_bNeedsToInterpolate` for `m_iv_flPoseParameter`; false for an entity that does not latch per frame.</returns>
    /// <remarks>
    /// `OnLatchInterpolatedVariables` arms a variable whose latched value differs from the head, and `AddToInterpolationList`
    /// when `ShouldInterpolate()` (`c_baseentity.cpp:2828-2835`); an interpolation answering `noMoreChanges` disarms it.
    /// </remarks>
    public bool PoseParametersListed(int entity) => _latchListed.Contains(entity);

    /// <summary>
    /// `InterpolateServerEntities` then `UpdateClientSideAnimation`'s `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )`, for the
    /// pose parameters of each client-side-animated prop (B876 session 5h, item 4).
    /// </summary>
    /// <param name="props">The entities, updated in place where the drawn pose parameters differ from the wire's.</param>
    /// <param name="seconds">The frame's `curtime`.</param>
    /// <remarks>
    /// **Who latches** (`c_baseanimating.cpp:5134-5146`): an entity with `m_bClientSideAnimation` and a sequence other than −1,
    /// except a `C_DynamicProp` whose sequence has no cycle rate (`c_props.cpp:104-117`: its list flags are 0, so
    /// `UpdateClientSideAnimations` skips it). A player's pose parameters are its anim state's, not the wire's, and take
    /// <see cref="LatchPlayerPose"/>. **The wire's value reaches the variable only when it changes**: a packet writes `m_flPoseParameter`,
    /// and an armed variable's interpolation then overwrites it before the latch reads it (<see cref="FrameLatchedArray"/>).
    /// A seek (<see cref="LatchFrameIsASeek"/>) replays the skip frames before it, or starts from the wire's value with none.
    /// </remarks>
    public void LatchAnimationVariables(IList<SceneProp> props, double seconds)
    {
        ArgumentNullException.ThrowIfNull(props);

        InterpolationSchedule schedule = Faces?.Interpolation ?? InterpolationSchedule.Constant(IntervalPerTick);
        (bool seek, bool readsOn) = LatchFrameIsASeek(seconds);

        for (int index = 0; index < props.Count; index++)
        {
            SceneProp prop = props[index];

            if (prop.Pose.Speed is not null)
            {
                LatchPlayerPose(props, index, seconds, schedule, readsOn);
                continue;
            }

            // **A seek replays the latch over the frames a backwards skip renders** (B876 session 5m, (b)): a client-side
            // entity latches after `InterpolateServerEntities` (`c_baseanimating.cpp:5134-5146`), so a variable the wire
            // changed in two consecutive read loops is interpolated back to the first value before the latch reads the
            // second, which is never drawn. Starting from the wire draws it.
            bool replayed = seek && SkipLatchFrames?.Invoke(prop.EntityIndex) is { Count: > 0 } frames &&
                ReplaySkipLatch(prop, frames, schedule);

            LatchProp(props, index, seconds, schedule, continuing: replayed || readsOn);
        }
    }

    /// <summary>
    /// The frames a backwards skip to this moment renders for an entity, before it: each frame's curtime, the wire's pose
    /// its read loop left and the model it held then (<c>DemoTimeline.SkipLatchFrames</c>); null for a caller with no recording.
    /// </summary>
    public Func<int, IReadOnlyList<SkipLatchFrame>>? SkipLatchFrames { get; set; }

    /// <summary>
    /// The tick this frame's reading began at (<see cref="MomentInfo.ReadFrom"/>): negative infinity a reload, else the
    /// position it read on from; null for a caller that does not say, which tells a seek by the gap alone.
    /// </summary>
    public double? FrameReadFrom { get; set; }

    /// <summary>The bits of the last frame <see cref="LatchAnimationVariables"/> ran and its answer; NaN before the first.</summary>
    private (long Seconds, bool Seek, bool ReadsOn) _latchFrame = (BitConverter.DoubleToInt64Bits(double.NaN), false, false);

    /// <summary>The last frame's curtime the latch ran at, NaN before the first.</summary>
    private double _latchPrevious = double.NaN;

    /// <summary>
    /// Whether this frame is a seek for the latch, and whether it reads on from the frame before however far it is — each pass
    /// of one frame answers alike.
    /// </summary>
    /// <remarks>
    /// A seek is the first frame, a step back, or a reload: `SkipToTick` reloads only for a target behind the current tick
    /// (engine.dll `0x180074e10`, B876 session 5c Part A), as a demo opened part-way skips from the file's start. **A forward
    /// skip does not reload** (item 3): its read loops run on from where playback is, and this viewer draws each of them
    /// (`FramePresenter`'s skip walk), so a frame reading on from a position continues the histories across the 99-command
    /// gap rather than replaying from the file's start. A caller that does not say where the frame read from takes a step
    /// past <see cref="LongestCycleStep"/> for a seek, as before.
    /// </remarks>
    private (bool Seek, bool ReadsOn) LatchFrameIsASeek(double seconds)
    {
        long bits = BitConverter.DoubleToInt64Bits(seconds);

        if (bits == _latchFrame.Seconds)
        {
            return (_latchFrame.Seek, _latchFrame.ReadsOn);
        }

        bool seek = double.IsNaN(_latchPrevious) || seconds < _latchPrevious || FrameReadFrom switch
        {
            null => seconds - _latchPrevious > LongestCycleStep,
            { } from => double.IsNegativeInfinity(from),
        };
        bool readsOn = !seek && FrameReadFrom is not null;
        _latchPrevious = seconds;
        _latchFrame = (bits, seek, readsOn);
        return (seek, readsOn);
    }

    /// <summary>The per-frame latch run over a seek's skip frames, so this frame continues their histories.</summary>
    /// <returns>True: this frame continues them.</returns>
    /// <remarks>
    /// **Each frame as the entity was then** (B876 session 5m, item 4): its wire pose and the model `ValidateModelIndex` had
    /// set, which `LatchesEveryFrame` and the pose parameters' looping read. Its class is the entity's own throughout: a
    /// track is one entity, and a new class is a new entity.
    /// </remarks>
    private bool ReplaySkipLatch(SceneProp prop, IReadOnlyList<SkipLatchFrame> frames, InterpolationSchedule schedule)
    {
        _poseLatches.Remove(prop.EntityIndex);
        _controllerLatches.Remove(prop.EntityIndex);
        _layerLatches.Remove(prop.EntityIndex);

        List<SceneProp> one = [prop];

        for (int frame = 0; frame < frames.Count; frame++)
        {
            one[0] = prop with { Pose = frames[frame].Stated, ModelPath = frames[frame].ModelPath ?? prop.ModelPath };
            LatchProp(one, 0, frames[frame].Seconds, schedule, continuing: true);
        }

        return true;
    }

    /// <summary>
    /// One prop's per-frame latch, its layers, controllers and pose parameters; <paramref name="continuing"/> keeps a
    /// history from an earlier frame however far back it is (a seek's replay).
    /// </summary>
    private void LatchProp(IList<SceneProp> props, int index, double seconds, InterpolationSchedule schedule, bool continuing)
    {
        SceneProp prop = props[index];
        IReadOnlyList<float> stated = prop.Pose.PoseParameters;
        bool latches = LatchesEveryFrame(prop, seconds);

        if (latches)
        {
            LatchLayers(props, index, seconds, schedule, continuing);
            prop = props[index];
            stated = prop.Pose.PoseParameters;
        }
        else
        {
            _layerLatches.Remove(prop.EntityIndex);
        }

        // `m_iv_flEncodedController`: the same latch, spline, never looping (`c_baseanimating.cpp:889`).
        if (Latch(_controllerLatches, prop, latches, prop.Pose.BoneControllers, loopsFrom: null, seconds, schedule, continuing) is { } controllers)
        {
            ReplaceProp(props, index, prop with { Pose = prop.Pose with { BoneControllers = controllers } });
            prop = props[index];
        }

        if (Latch(_poseLatches, prop, latches, stated, loopsFrom: prop, seconds, schedule, continuing) is { } poses)
        {
            ReplaceProp(props, index, prop with { Pose = prop.Pose with { PoseParameters = poses } });
        }

        if (_poseLatches.TryGetValue(prop.EntityIndex, out PoseLatch? latched) && latched.History.NeedsToInterpolate)
        {
            _latchListed.Add(prop.EntityIndex);
        }
        else
        {
            _latchListed.Remove(prop.EntityIndex);
        }
    }

    /// <summary>
    /// A TF2 player's pose parameters through `C_TFPlayer::UpdateClientSideAnimation` (`c_tf_player.cpp:4275-4303`): the
    /// frame-start interpolation, then `m_PlayerAnimState->Update` writing the parameters its branch computes, then
    /// `C_BaseAnimating`'s per-frame latch (B876 session 5j).
    /// </summary>
    /// <remarks>
    /// The anim state writes `move_x`, `move_y`, `body_pitch` and `body_yaw` unless <see cref="ScenePose.AnimStateWritesPose"/>
    /// is false (dead, or control-stunned outside a taunt and a kart) or the player is NODRAW (`ShouldUpdateAnimState`,
    /// `multiplayer_animstate.cpp:1381-1395`); then they echo the interpolation. The weapon's `m_PlayerPoseParams` are
    /// written on every update, stunned or not, and echo only where <see cref="ScenePose.AnimStateUpdates"/> is false or
    /// the player is NODRAW. The anim state never writes the model's other parameters, which echo their history.
    /// </remarks>
    private void LatchPlayerPose(IList<SceneProp> props, int index, double seconds, InterpolationSchedule schedule, bool continuing)
    {
        SceneProp prop = props[index];
        int entity = prop.EntityIndex;
        _latchListed.Remove(entity);

        if (!prop.ClientSideAnimated || prop.FirstPerson || prop.Pose.Sequence == -1 ||
            !_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) || frames.Skinned is not { } skinned)
        {
            _poseLatches.Remove(entity);
            return;
        }

        float[] written = PoseValues(skinned, prop.Pose, prop.Pose.Sequence);

        if (written.Length == 0)
        {
            _poseLatches.Remove(entity);
            return;
        }

        if (!_poseLatches.TryGetValue(entity, out PoseLatch? latch) || latch.Live.Length != written.Length ||
            (!continuing && (seconds < latch.Seconds || seconds - latch.Seconds > LongestCycleStep)))
        {
            float[] seed = [.. written];
            latch = new PoseLatch(new FrameLatchedArray(seed, seconds), seed, PoseLoops(prop, written.Length), written, seconds);
        }

        double frameRead = latch.Seconds < seconds ? latch.Seconds : seconds;
        double amount = schedule.SecondsAtTime(frameRead);
        latch.History.InterpolateIfArmed(seconds, amount, latch.Live, latch.Looping, []);

        if (prop.Pose.AnimStateUpdates && !prop.Pose.Hidden)
        {
            IReadOnlyList<StudioPoseParameter> parameters = skinned.PoseParameters;

            for (int i = 0; i < written.Length; i++)
            {
                string name = parameters[i].Name;

                // The weapon's `m_PlayerPoseParams` whatever the stun (`tf_playeranimstate.cpp:414-417`), then the
                // movement and the aim where the branch computes them.
                if ((prop.Pose.AnimStateWritesPose && name is "move_x" or "move_y" or "body_pitch" or "body_yaw") ||
                    WeaponWrites(prop.Pose.WeaponPoseParameters, name))
                {
                    latch.Live[i] = written[i];
                }
            }
        }

        latch.History.Latch(seconds, amount, latch.Live);
        _poseLatches[entity] = latch with { Stated = written, Seconds = seconds };

        if (latch.History.NeedsToInterpolate)
        {
            _latchListed.Add(entity);
        }

        if (!SameValues(written, latch.Live))
        {
            ReplaceProp(props, index, prop with { Pose = prop.Pose with { PoseParameters = [.. latch.Live] } });
        }
    }

    /// <summary>Whether the weapon's list names a parameter, matched as `Studio_LookupPoseParameter` does, without case.</summary>
    private static bool WeaponWrites(IReadOnlyList<(string Name, float Value)> weapon, string name)
    {
        foreach ((string Name, float Value) entry in weapon)
        {
            if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Each client-side-animated entity's `m_iv_flEncodedController`, latched every frame (B876 session 5i).</summary>
    private readonly Dictionary<int, PoseLatch> _controllerLatches = [];

    /// <summary>One float array's per-frame latch for one entity.</summary>
    /// <param name="store">The variable's latches.</param>
    /// <param name="prop">The entity.</param>
    /// <param name="latches">Whether the entity latches this frame.</param>
    /// <param name="stated">The wire's value.</param>
    /// <param name="loopsFrom">The entity whose model's pose parameters say which components wrap; null for none.</param>
    /// <param name="seconds">The frame's `curtime`.</param>
    /// <param name="schedule">The interpolation schedule.</param>
    /// <param name="continuing">Whether a kept history continues however far back its last frame is (a seek's replay).</param>
    /// <returns>The drawn values when they differ from the wire's; null otherwise.</returns>
    private float[]? Latch(
        Dictionary<int, PoseLatch> store, SceneProp prop, bool latches, IReadOnlyList<float> stated, SceneProp? loopsFrom,
        double seconds, InterpolationSchedule schedule, bool continuing)
    {
        int entity = prop.EntityIndex;

        if (!latches || stated.Count == 0)
        {
            store.Remove(entity);
            return null;
        }

        if (!store.TryGetValue(entity, out PoseLatch? latch) || latch.Live.Length != stated.Count ||
            (!continuing && (seconds < latch.Seconds || seconds - latch.Seconds > LongestCycleStep)))
        {
            float[] seed = [.. stated];
            bool[] loops = loopsFrom is null ? [] : PoseLoops(loopsFrom, stated.Count);
            latch = new PoseLatch(new FrameLatchedArray(seed, seconds), seed, loops, stated, seconds);
        }
        else if (!SameValues(stated, latch.Stated))
        {
            // A packet wrote the variable since the last frame: only the elements it sent (`RecvProxy` per element).
            for (int i = 0; i < stated.Count; i++)
            {
                if (BitConverter.SingleToInt32Bits(stated[i]) != BitConverter.SingleToInt32Bits(latch.Stated[i]))
                {
                    latch.Live[i] = stated[i];
                }
            }
        }

        // `FRAME_START` hands the variable its amount before the frame's packets are read (B860).
        double frameRead = latch.Seconds < seconds ? latch.Seconds : seconds;
        latch.History.InterpolateAndLatch(seconds, schedule.SecondsAtTime(frameRead), latch.Live, latch.Looping);
        store[entity] = latch with { Stated = stated, Seconds = seconds };

        return SameValues(stated, latch.Live) ? null : [.. latch.Live];
    }

    /// <summary>Each client-side-animated entity's `m_iv_AnimOverlay` elements, latched every frame (B876 session 5i).</summary>
    private readonly Dictionary<int, LayerLatch> _layerLatches = [];

    /// <summary>One entity's per-frame overlay latch: a history per element, the live elements, their `SetLooping` flags.</summary>
    private sealed record LayerLatch(
        FrameLatchedArray[] Histories, float[][] Live, bool[] Looping, IReadOnlyList<SceneAnimationLayer> Stated, double Seconds);

    /// <summary>
    /// The overlays' share of the per-frame latch: each element's watcher interpolated if armed and latched
    /// (`c_baseanimatingoverlay.cpp:107`, `LATCH_ANIMATION_VAR`), then `CheckForLayerChanges` at the frame's `curtime`
    /// (`DoAnimationEvents`, `:441`; the setup's call at `:325` then finds nothing left to rewrite).
    /// </summary>
    /// <remarks>
    /// A packet writes only the fields it sent, here the fields whose wire value changed, as the pose parameters' elements
    /// are. No frame tells this from writing the element whole while an echo runs (its interpolation overwrites every
    /// field before the latch, and a 3000-frame echo never settled, session 5j), but it is the engine's shape. A change in
    /// the element count, a seek or a first frame starts every element from the wire.
    /// </remarks>
    private void LatchLayers(IList<SceneProp> props, int index, double seconds, InterpolationSchedule schedule, bool continuing)
    {
        SceneProp prop = props[index];
        IReadOnlyList<SceneAnimationLayer> stated = prop.Pose.LayerElements;

        if (stated.Count == 0)
        {
            _layerLatches.Remove(prop.EntityIndex);
            return;
        }

        if (!_layerLatches.TryGetValue(prop.EntityIndex, out LayerLatch? latch) ||
            (!continuing && (seconds < latch.Seconds || seconds - latch.Seconds > LongestCycleStep)))
        {
            FrameLatchedArray[] histories = new FrameLatchedArray[stated.Count];
            float[][] seeded = new float[stated.Count][];

            for (int element = 0; element < stated.Count; element++)
            {
                seeded[element] = Components(stated[element]);
                histories[element] = new FrameLatchedArray(seeded[element], seconds);
            }

            latch = new LayerLatch(histories, seeded, new bool[stated.Count], stated, seconds);
        }
        else
        {
            if (latch.Live.Length != stated.Count)
            {
                latch = Resized(latch, stated);
            }

            for (int element = 0; element < stated.Count; element++)
            {
                float[] sent = Components(stated[element]);
                float[] before = Components(latch.Stated[element]);

                // A packet writes only the fields it sent.
                for (int field = 0; field < sent.Length; field++)
                {
                    if (BitConverter.SingleToInt32Bits(sent[field]) != BitConverter.SingleToInt32Bits(before[field]))
                    {
                        latch.Live[element][field] = sent[field];
                    }
                }
            }
        }

        PropModels.SkinnedModel? skinned = _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) ? frames.Skinned : null;
        Func<int, bool> sequenceLoops = sequence => skinned is not null && sequence >= 0 && sequence < skinned.Sequences.Count &&
            skinned.Loops(sequence);
        double frameRead = latch.Seconds < seconds ? latch.Seconds : seconds;
        double amount = schedule.SecondsAtTime(frameRead);
        bool changed = false;
        SceneAnimationLayer[] drawn = new SceneAnimationLayer[stated.Count];

        for (int element = 0; element < stated.Count; element++)
        {
            float[] live = latch.Live[element];

            latch.Histories[element].InterpolateAndLatch(
                seconds, amount, live, [false, latch.Looping[element], false, false, false], FrameLatchedArray.LayerKinds);
            latch.Histories[element].CheckForLayerChanges(seconds, amount, live, ref latch.Looping[element], sequenceLoops);

            drawn[element] = new SceneAnimationLayer(
                (int)live[FrameLatchedArray.LayerOrder], (int)live[FrameLatchedArray.LayerSequence], live[FrameLatchedArray.LayerCycle],
                live[FrameLatchedArray.LayerWeight], stated[element].Element, live[FrameLatchedArray.LayerPrevCycle]);
            changed |= drawn[element] != stated[element];
        }

        _layerLatches[prop.EntityIndex] = latch with { Stated = stated, Seconds = seconds };

        if (changed)
        {
            ReplaceProp(props, index, prop with { Pose = prop.Pose with { Layers = SceneAnimationLayers.Accumulated(drawn) } });
        }
    }

    /// <summary>
    /// `ResizeAnimationLayerCallback` (`c_baseanimatingoverlay.cpp:67-111`): the surviving elements keep their histories,
    /// live values and looping flags and are re-added armed; an added element starts with no history, armed, at the wire's
    /// value; a removed one is dropped.
    /// </summary>
    private static LayerLatch Resized(LayerLatch latch, IReadOnlyList<SceneAnimationLayer> stated)
    {
        int count = stated.Count;
        FrameLatchedArray[] histories = new FrameLatchedArray[count];
        float[][] live = new float[count][];
        bool[] looping = new bool[count];
        SceneAnimationLayer[] before = new SceneAnimationLayer[count];
        double animTime = latch.Histories[0].AnimTime;

        for (int element = 0; element < count; element++)
        {
            if (element < latch.Live.Length)
            {
                histories[element] = latch.Histories[element];
                histories[element].Readd();
                live[element] = latch.Live[element];
                looping[element] = latch.Looping[element];
                before[element] = latch.Stated[element];
            }
            else
            {
                histories[element] = new FrameLatchedArray(animTime);
                live[element] = Components(stated[element]);
                before[element] = stated[element];
            }
        }

        return latch with { Histories = histories, Live = live, Looping = looping, Stated = before };
    }

    /// <summary>An overlay element as <see cref="FrameLatchedArray.LayerComponents"/> floats.</summary>
    private static float[] Components(SceneAnimationLayer layer) =>
        [layer.Sequence, layer.Cycle, layer.Weight, layer.Order, layer.PrevCycle];

    /// <summary>Whether `UpdateClientSideAnimation` latches this entity this frame.</summary>
    private bool LatchesEveryFrame(SceneProp prop, double seconds)
    {
        if (!prop.ClientSideAnimated || prop.FirstPerson || prop.Pose.Speed is not null || prop.Pose.Sequence == -1)
        {
            _animationFlags.Remove(prop.EntityIndex);
            return false;
        }

        if (prop.ClassName is not ("CDynamicProp" or "CBasePropDoor" or "CPropVehicleChoreoGeneric"))
        {
            return true;
        }

        int sequence = NetworkedSequence(prop, seconds);

        // `ClientSideAnimationChanged` (`c_baseanimating.cpp:5110-5127`) recomputes the list flags only at
        // `AddToClientSideAnimationList` (`:6324`), at `PostDataUpdate` when the wire changed the sequence, the pose
        // parameters or the controllers (`:4721-4734`), and at `SetSequence` to a different number (`:5306-5311`).
        if (_animationFlags.TryGetValue(prop.EntityIndex, out AnimationFlags? flags) && flags.Sequence == sequence &&
            flags.WireSequence == prop.Pose.Sequence && SameValues(flags.Pose, prop.Pose.PoseParameters) &&
            SameValues(flags.Controllers, prop.Pose.BoneControllers))
        {
            return flags.Animates;
        }

        // `C_DynamicProp::ComputeClientSideAnimationFlags` (`c_props.cpp:104-117`), on the live pose parameters: the
        // latched values, with the elements the wire changed written over them.
        IReadOnlyList<float> stated = prop.Pose.PoseParameters;
        float[] live = [.. stated];

        if (_poseLatches.TryGetValue(prop.EntityIndex, out PoseLatch? latch) && latch.Live.Length == stated.Count)
        {
            for (int i = 0; i < live.Length; i++)
            {
                if (BitConverter.SingleToInt32Bits(stated[i]) == BitConverter.SingleToInt32Bits(latch.Stated[i]))
                {
                    live[i] = latch.Live[i];
                }
            }
        }

        bool animates = !_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) || frames.Skinned is not { } skinned ||
            skinned.SequenceCycleRate(sequence, PoseValues(skinned, prop.Pose with { PoseParameters = live }, sequence)) != 0f;

        _animationFlags[prop.EntityIndex] = new AnimationFlags(animates, sequence, prop.Pose.Sequence, stated, prop.Pose.BoneControllers);
        return animates;
    }

    /// <summary>Each `C_DynamicProp`'s client-side animation list flags, as last computed (B876 session 5j).</summary>
    private readonly Dictionary<int, AnimationFlags> _animationFlags = [];

    /// <summary>Whether the flags are non-zero, and the sequence, wire sequence, pose and controllers they were computed at.</summary>
    private sealed record AnimationFlags(
        bool Animates, int Sequence, int WireSequence, IReadOnlyList<float> Pose, IReadOnlyList<float> Controllers);

    /// <summary>Which of the model's pose parameters wrap (`m_iv_flPoseParameter.SetLooping`, `c_baseanimating.cpp:1124-1130`).</summary>
    private bool[] PoseLoops(SceneProp prop, int count)
    {
        bool[] loops = new bool[count];

        if (_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames))
        {
            IReadOnlyList<bool> known = frames.PoseParameterLoops;

            for (int i = 0; i < count && i < known.Count; i++)
            {
                loops[i] = known[i];
            }
        }

        return loops;
    }

    /// <summary>Bit-for-bit equality of two pose-parameter lists.</summary>
    private static bool SameValues(IReadOnlyList<float> first, IReadOnlyList<float> second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }

        if (first.Count != second.Count)
        {
            return false;
        }

        for (int i = 0; i < first.Count; i++)
        {
            if (BitConverter.SingleToInt32Bits(first[i]) != BitConverter.SingleToInt32Bits(second[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The bits of the demo time <see cref="_fired"/> belongs to; NaN's before the first frame.</summary>
    private long _firedFrame = BitConverter.DoubleToInt64Bits(double.NaN);

    /// <summary>Moves every client animation event crossed since the last take into <paramref name="into"/>.</summary>
    /// <param name="into">Receives the events, in the order the engine fires them.</param>
    /// <remarks>
    /// **Taken, not read: `DoAnimationEvents` fires an event ONCE**, on the frame its cycle is crossed
    /// (<c>c_baseanimating.cpp:3550</c>). This was a property read every frame, and the list was only cleared when the
    /// demo time moved, so a paused demo handed the sound pass the same footsteps on every frame — 27,882 starts at one
    /// tick in a UI session's log. Order is the engine's, which on a loop is the old lap's tail before the new head.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
    public void TakeFiredEvents(ICollection<FiredAnimationEvent> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        foreach (FiredAnimationEvent fired in _fired)
        {
            into.Add(fired);
        }

        _fired.Clear();
    }

    /// <summary>Resolves an entity's gestures into layers this model can actually play.</summary>
    /// <param name="prop">The entity.</param>
    /// <param name="skinned">Its model.</param>
    /// <param name="seconds">Demo time now.</param>
    /// <param name="values">The pose parameters in force, for a pose-windowed autolayer.</param>
    /// <param name="layers">Appended with the layers, in slot order, each followed by its autolayers.</param>
    /// <remarks>
    /// **This is <c>AddToGestureSlot</c> and <c>UpdateGestureLayer</c> together**
    /// (<c>multiplayer_animstate.cpp:616</c> and <c>:1275</c>), which is where the engine turns an
    /// activity into a sequence and advances the layer's cycle:
    ///
    /// <code>
    ///   int iGestureSequence = pPlayer-&gt;SelectWeightedSequence( iGestureActivity );
    ///   if ( iGestureSequence &lt;= 0 ) return;                       // abandoned, not drawn
    ///   ...
    ///   flCycle += GetSequenceCycleRate( … ) * gpGlobals-&gt;frametime * …;
    ///   if ( flCycle &gt; 1.0f ) { if ( bAutoKill ) ResetGestureSlot(…); else flCycle = 1.0f; }
    /// </code>
    ///
    /// **Resolved here rather than in the timeline because only this layer has the model**, and a
    /// gesture that resolves to nothing is dropped exactly as the engine drops it — a class whose
    /// model has no such activity plays no gesture rather than a wrong one.
    ///
    /// **The weight is one, always**, because <c>AddToGestureSlot</c> sets
    /// <c>m_pAnimLayer-&gt;m_flWeight = 1.0f</c> and nothing on a networked gesture lowers it:
    /// <c>BlendWeight</c> returns immediately unless <c>m_bClientBlend</c>
    /// (<c>animationlayer.h:183</c>), which is client-only state a demo never carries. The per-bone
    /// list does all the shaping.
    ///
    /// **Not reproduced:** <c>GetGesturePlaybackRate()</c>, which scales the advance for a taunt,
    /// and the layer's own <c>m_flPlaybackRate</c>, which the engine keeps per layer and a gesture
    /// leaves at one. Named rather than silently omitted.
    /// </remarks>
    /// <remarks>
    /// **An instance method because it COUNTS its own substitutions** (B350). It was static, and a
    /// counter kept anywhere else would measure this method's intent rather than its work — the
    /// fault B347 shipped and a sabotage caught.
    /// </remarks>
    /// <remarks>
    /// **Each layer is an `AccumulatePose`, so it brings its own autolayers** (B624): appended straight after it and nested
    /// in its bracket, by the same builder the main sequence's go through.
    /// </remarks>
    private void LayersFor(
        SceneProp prop, PropModels.SkinnedModel skinned, double seconds, IReadOnlyList<float> values, List<PoseLayer> layers)
    {

        // **The layers the entity itself sends, walked in `m_nOrder`** (B285). A player has none —
        // `tf_player.cpp:774` excludes the array — so this loop is empty for them and the gesture
        // loop below is empty for everything else. `AccumulateLayers` draws both the same way.
        //
        // **No activity resolution and no lifetime**, unlike a gesture: the server chose the
        // sequence, states the cycle and states the weight, so every question this layer needs is
        // already answered on the wire.
        foreach (SceneAnimationLayer sent in prop.Pose.Layers)
        {
            // `if (m_AnimOverlay[i].m_nSequence >= nSequences) continue;` — a sequence the model
            // does not have is skipped rather than clamped (`c_baseanimatingoverlay.cpp:341`).
            if (sent.Sequence < 0 || sent.Sequence >= skinned.Sequences.Count || sent.Weight <= 0f)
            {
                continue;
            }

            // `fCycle = ClampCycle( fCycle, IsSequenceLooping( … ) )`, the same wrap the main
            // sequence takes — and the same `STUDIO_REALTIME` override before it (B309).
            //
            // **The override belongs to every sequence, not to the main one.** Valve applies it
            // inside `CalcPoseSingle` (`bone_setup.cpp:1955`), which `AccumulatePose` runs for the
            // main sequence, for each layer and for each autolayer alike. Putting it only on the
            // main sequence would be half a mechanism — a realtime sequence would take the clock
            // when played and the wire's cycle when layered.
            float clamped = StudioSequences.ClampCycle(sent.Cycle, skinned.Loops(sent.Sequence));

            // `if (fWeight > 1) fWeight = 1; boneSetup.AccumulatePose( pos, q, m_nSequence, fCycle, fWeight, … )`
            // (`c_baseanimatingoverlay.cpp:366-369`), with `fCycle` the clamped cycle its autolayers window on, and the
            // realtime clock substituted inside it (`SampledCycle`).
            AccumulatePose(skinned, sent.Sequence, clamped, sent.Weight, values, LayerDepth, seconds, layers);
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'gestures'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (prop.Pose.Gestures is not { Count: > 0 } gestures)
        {
            return;
        }

        // **The attack-and-reload slot's holder, decided before it is drawn** (B437, <see cref="Holder"/>). Drawn when the
        // walk moves past the slot, so the layer keeps its place in slot order.
        (SceneGesture Gesture, int Sequence)? holder = Holder(prop, skinned, gestures, seconds);

        foreach (SceneGesture gesture in gestures)
        {
            if (gesture.Slot == GestureSlot.AttackAndReload)
            {
                continue;
            }

            if (holder is { } playing)
            {
                Layer(layers, skinned, playing.Sequence, playing.Gesture, seconds, values, GestureBehind(prop.EntityIndex, playing.Gesture, seconds));
                holder = null;
            }

            // **A VCD gesture names a SEQUENCE, not an activity**, and so takes neither the weapon
            // rewrite nor the activity search below (B351). `C_TFPlayer::StartGestureSceneEvent` does
            // `info->m_nSequence = LookupSequence( event->GetParameters() )`
            // (`c_tf_player.cpp:9456`) — `LookupSequence` matches a sequence LABEL, which is what
            // `Find` does, where `SelectWeightedSequence` matches an activity. Putting a taunt
            // through the activity path resolves nothing, because no sequence is labelled with an
            // activity name.
            if (gesture.Taunt is { } taunt)
            {
                // **The scene's own clock, folded by its LOOP, decides which gesture is playing and
                // how far into it we are.** `DispatchProcessLoop` sets the scene's time back to the
                // loop's parameter (`c_sceneentity.cpp:594`), so a press-and-hold taunt crosses its
                // gesture event again and `StartGestureSceneEvent` restarts the layer — which in
                // closed form is folding the elapsed time into the loop's window. **On frame time, as every gesture is**
                // (B876 part 2): `DoThink` adds `gpGlobals->frametime` to the scene's clock (`c_sceneentity.cpp:986-992`)
                // and `UpdateGestureLayer` the same to the layer started from it, so both fall behind the run clock alike.
                float scene = taunt.TimeAt((float)(seconds - GestureBehind(prop.EntityIndex, gesture, seconds) - gesture.StartedSeconds));

                if (taunt.At(scene) is { } staged)
                {
                    Layer(
                        layers,
                        skinned,
                        skinned.Find(staged.Gesture.Sequence),
                        gesture with { StartedSeconds = seconds - staged.Elapsed },
                        seconds,
                        values,
                        behind: 0d);
                }

                continue;
            }

            // `SelectWeightedSequence( iGestureActivity )`, and its `<= 0` abandonment. An activity
            // number rather than a name is the two custom-gesture events, which carry the activity
            // on the wire; nothing resolves those yet, so they are skipped rather than guessed at.
            // Stryker disable once : a mutant that empties the guard body leaves 'named'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (gesture.ActivityName is not { Length: > 0 } named)
            {
                continue;
            }

            // **The weapon rewrites the activity, and it is a TABLE rather than a suffix** (B284).
            // `CTFPlayerAnimState::TranslateActivity` (`tf_playeranimstate.cpp:124`) calls
            // `pWeapon->ActivityOverride( … )`, which walks that weapon role's own `acttable_t` —
            // twelve of them in `tf_weaponbase.cpp:3660` onward. A model declares only the
            // rewritten names, so an activity that is not put through this resolves to −1 and draws
            // nothing.
            //
            // **Here rather than in Core, because only this layer knows the role.** It comes from
            // the installed game's own scripts through `Appearance.WeaponSuffix`, the same source
            // the main sequence uses.
            //
            // The first attempt at this appended the role as a string, which is right for reloads
            // and landings and wrong for every attack: `ACT_MP_ATTACK_STAND_PRIMARYFIRE` maps to
            // `ACT_MP_ATTACK_STAND_PRIMARY`, a rename rather than a suffix, and
            // `ACT_MP_CROUCH_DEPLOYED` maps to `ACT_MP_CROUCHWALK_DEPLOYED`.
            //
            // **The player's own table comes first** (B437): `TranslateActivity` asks `ActivityOverride` before the
            // weapon, so a humiliated loser's landing is `ACT_MP_JUMP_LAND_LOSERSTATE` and a carrying engineer's
            // voice gestures are the `_BUILDING` ones.
            string activity = TranslateGesture(prop, skinned, named, gesture.Translation);

            // **The activity's weighted roll (`GestureSequence`), not `Find`, and the difference is the whole mechanism.** `Find`
            // matches a sequence LABEL the way `Studio_LookupSequence` does; the engine resolves a
            // gesture through `SelectWeightedSequence( iGestureActivity )`, which matches the
            // ACTIVITY and picks among ties by `actweight`. A gesture names an activity —
            // `ACT_MP_GESTURE_FLINCH_CHEST` — and no sequence is labelled that, so asking `Find`
            // returns −1 for every gesture on every model. Measured: a flinch half a second old,
            // three gestures reaching the drawn prop, and zero layers.
            int sequence = GestureSequence(prop, skinned, activity, gesture);

            // **A FLINCH is the one gesture the engine substitutes rather than abandoning** (B350),
            // and it does so before `AddToGestureSlot` is ever reached
            // (`multiplayer_animstate.cpp:376`):
            //
            //     if ( iActivity != ACT_MP_GESTURE_FLINCH_CHEST &&
            //          GetBasePlayer()->SelectWeightedSequence( iActivity ) == -1 )
            //         RestartGesture( GESTURE_SLOT_FLINCH, ACT_MP_GESTURE_FLINCH_CHEST );
            //
            // **Measured, and it is most of them.** TF2's class models declare only
            // `ACT_MP_GESTURE_FLINCH_CHEST` in the merged table — no HEAD, LEFTARM, RIGHTARM,
            // LEFTLEG or RIGHTLEG. `tf2-2026-pub-pov-cheater` fires 55 chest flinches and 69
            // non-chest ones, every one of which this dropped.
            //
            // **Resolved here rather than at event time, which is where the engine decides.** The
            // substitution needs the model, and only this layer has it; the layer produced is the
            // same either way because nothing between the two moments can change which sequences a
            // model declares.
            //
            // **`== -1`, not "no answer"** (B460): a flinch found at sequence ZERO is not substituted — the engine restarts
            // it as asked and `AddToGestureSlot`'s `<= 0` below abandons it.
            if (sequence == -1 &&
                gesture.Slot == GestureSlot.Flinch &&
                !string.Equals(activity, FlinchChestActivity, StringComparison.Ordinal))
            {
                sequence = GestureSequence(prop, skinned, FlinchChestActivity, gesture);

                if (sequence > 0)
                {
                    SubstitutedFlinches++;
                }
            }

            // `if ( iGestureSequence <= 0 ) return;` — the engine abandons a gesture whose activity
            // this model does not have, rather than substituting one. That still holds for every
            // other slot, and for a flinch on a model carrying no flinch at all: the substitution
            // above reaches this same check with the chest activity and is abandoned on it.
            Layer(layers, skinned, sequence, gesture, seconds, values, GestureBehind(prop.EntityIndex, gesture, seconds));
        }

        if (holder is { } last)
        {
            Layer(layers, skinned, last.Sequence, last.Gesture, seconds, values, GestureBehind(prop.EntityIndex, last.Gesture, seconds));
        }
    }

    /// <summary>`AddToGestureSlot`'s `SelectWeightedSequence( iGestureActivity )`: one roll, when the gesture starts (D233).</summary>
    /// <returns>A merged sequence number, or −1 when no sequence answers to the activity.</returns>
    /// <remarks>
    /// The engine rolls once at `multiplayer_animstate.cpp:633` and stores the answer in the layer, so the roll is seeded
    /// on what the gesture carries — the player, the activity, the moment it started — and every frame of the gesture,
    /// and a seek into it, lands on the same variant with nothing held. A `RestartGesture` of an activity the slot is
    /// already playing only resets the cycle (`:581-611`) and keeps the variant; ours re-rolls on the restart's new
    /// start (RISKS B584).
    /// </remarks>
    private static int GestureSequence(SceneProp prop, PropModels.SkinnedModel skinned, string activity, SceneGesture gesture) =>
        skinned.SelectWeightedSequence(
            activity, -1, ActivityPickSeed(prop.EntityIndex, activity, BitConverter.DoubleToInt64Bits(gesture.StartedSeconds)));

    /// <summary>`TranslateActivity` for a gesture of this player: their own table, the weapon's, the item's, the winner's (B437).</summary>
    /// <remarks>
    /// **With the state the gesture STARTED under** (B619): `RestartGesture` translates once
    /// (`multiplayer_animstate.cpp:603`), so a weapon switch mid-gesture does not change it. The pose's own state is the
    /// fallback for a gesture the timeline never stamped, which only a hand-built one is.
    /// </remarks>
    private static string TranslateGesture(
        SceneProp prop, PropModels.SkinnedModel skinned, string activity, GestureTranslation? atStart) =>
        PlayerActivityTable.Translate(
            activity,
            (atStart is { } a ? a.Slot : prop.Pose.Slot) ?? "PRIMARY",
            atStart?.ActivityOverride ?? prop.Pose.ActivityOverride,
            atStart is { } b ? b.CompetitiveWinnerClass : prop.Pose.CompetitiveWinnerClass,
            atStart is { } c ? c.ItemActivities : prop.Pose.ItemActivities,
            name => skinned.ForActivity(name) >= 0);

    /// <summary>The attack-and-reload slot's holder: a voice command waiting behind it takes the slot only if the holder is
    /// no longer active when the command arrives (B437).</summary>
    private (SceneGesture Gesture, int Sequence)? Holder(
        SceneProp prop, PropModels.SkinnedModel skinned, IReadOnlyList<SceneGesture> gestures, double seconds)
    {
        (SceneGesture Gesture, int Sequence)? holder = null;

        foreach (SceneGesture gesture in gestures)
        {
            if (gesture.Slot != GestureSlot.AttackAndReload)
            {
                continue;
            }

            int resolved = gesture.ActivityName is { Length: > 0 } asked
                ? GestureSequence(prop, skinned, TranslateGesture(prop, skinned, asked, gesture.Translation), gesture)
                : 0;

            if (!gesture.OnlyIfSlotIdle || holder is not { } held || !SlotActive(prop.EntityIndex, skinned, held, gesture, seconds))
            {
                holder = (gesture, resolved);
            }
        }

        return holder;
    }

    /// <summary>Each waiting voice command's `IsGestureSlotActive` answer, by player and command start: asked once.</summary>
    private readonly Dictionary<int, List<(long Command, bool Active)>> _slotChecks = [];

    /// <summary>How many answers a player keeps: the feed keeps 8 commands waiting (`PlayerGestureFeed`), so twice that.</summary>
    private const int SlotChecksKept = 16;

    /// <summary>The bone frame of the reload whose new anim states last emptied <see cref="_slotChecks"/>.</summary>
    private long _slotChecksReload = -1;

    /// <summary>`IsGestureSlotActive( GESTURE_SLOT_ATTACK_AND_RELOAD )` as a voice command's `DoAnimationEvent` asks it.</summary>
    /// <remarks>
    /// **Asked once, on the first frame that sees the command** (`tf_playeranimstate.cpp:1053-1060`: a busy slot drops it),
    /// and the answer kept; a reload's new anim states ask again. `m_bActive` is set when `AddToGestureSlot` finds a sequence
    /// and cleared only when an auto-kill gesture's cycle passes one in `UpdateGestureLayer`
    /// (`multiplayer_animstate.cpp:1287-1301`); one that does not auto-kill holds until replaced, and one whose activity
    /// resolved to nothing never became active. **The cycle is the gesture's frame-time clock** (<see cref="GestureBehind"/>,
    /// B876 part 2) as the last frame's update left it; a holder with no clock from an earlier frame — first seen with the
    /// command, or on a reload's frame — is read on this frame's clock at the command's arrival.
    /// </remarks>
    private bool SlotActive(
        int entity, PropModels.SkinnedModel skinned, (SceneGesture Gesture, int Sequence) held, SceneGesture command, double seconds)
    {
        long frame = _boneFrames.Frame;
        bool reload = FrameReadFrom is { } from && double.IsNegativeInfinity(from);

        if (reload && _slotChecksReload != frame)
        {
            _slotChecks.Clear();
            _slotChecksReload = frame;
        }

        long asked = BitConverter.DoubleToInt64Bits(command.StartedSeconds);

        // **One answer per command, every command still waiting** (review 5, B6): the feed offers each waiting command every
        // frame, so one answer per player (Fable 10's eviction) re-asked an older dropped command once a newer one was asked —
        // moving the slot's clock to the holder's and dropping a command already playing. Bounded per player: the oldest
        // answer goes first, and an answer older than the feed's queue is never offered again.
        if (!_slotChecks.TryGetValue(entity, out List<(long Command, bool Active)>? kept))
        {
            kept = [];
            _slotChecks[entity] = kept;
        }

        foreach ((long Command, bool Active) answer in kept)
        {
            if (answer.Command == asked)
            {
                return answer.Active;
            }
        }

        float rate = held.Sequence > 0 ? skinned.CyclesPerSecond(held.Sequence) : 0f;
        double started = held.Gesture.StartedSeconds;
        double elapsed = !reload &&
            _gestureClocks.TryGetValue((entity, GestureSlot.AttackAndReload), out (long Started, double Behind, double Run, long Frame) clock) &&
            clock.Started == BitConverter.DoubleToInt64Bits(started) && clock.Frame != frame
                ? clock.Run - started - clock.Behind
                : command.StartedSeconds - started - GestureBehind(entity, held.Gesture, seconds);

        bool active = held.Sequence > 0 && (!held.Gesture.AutoKill || (rate > 0f ? elapsed * rate : 0d) <= 1d);
        if (kept.Count == SlotChecksKept)
        {
            kept.RemoveAt(0);
        }

        kept.Add((asked, active));
        return active;
    }

    /// <summary>Turns one resolved gesture sequence into a pose layer, or into nothing.</summary>
    /// <param name="layers">Where the layer is appended, in place.</param>
    /// <param name="skinned">The model the sequence belongs to.</param>
    /// <param name="sequence">What the activity or the label resolved to; zero or below is abandoned.</param>
    /// <param name="gesture">The gesture, for its start and its auto-kill.</param>
    /// <param name="seconds">Demo time now.</param>
    /// <param name="values">The pose parameters in force, for the gesture's own autolayers (B624).</param>
    /// <param name="behind">How far the gesture's frame-time clock is behind <paramref name="seconds"/> (<see cref="GestureBehind"/>).</param>
    /// <remarks>
    /// **Shared by the activity path and the VCD path because everything after the lookup is
    /// identical.** The engine's own split is the same shape: `AddToGestureSlot` and
    /// `AddVCDSequenceToGestureSlot` differ only in how they arrive at `m_nSequence`, and then set
    /// the same `m_flWeight = 1.0f`, `m_flPlaybackRate = 1.0f` and `m_nOrder = iGestureSlot`
    /// (<c>multiplayer_animstate.cpp:718</c>). Two copies of the cycle arithmetic would be two
    /// chances for a taunt and a reload to age differently.
    /// </remarks>
    private static void Layer(
        List<PoseLayer> layers,
        PropModels.SkinnedModel skinned,
        int sequence,
        SceneGesture gesture,
        double seconds,
        IReadOnlyList<float> values,
        double behind)
    {
        // `if ( iGestureSequence <= 0 ) return;` — the engine abandons a gesture the model does not
        // have rather than substituting one.
        if (sequence <= 0)
        {
            return;
        }

        float rate = skinned.CyclesPerSecond(sequence);

        // A sequence with no rate has one frame and nothing to advance through; the engine's
        // cycle would stay at zero, which is that single frame.
        double cycle = rate > 0f ? (seconds - behind - gesture.StartedSeconds) * rate : 0d;

        if (cycle < 0d)
        {
            return;
        }

        if (cycle > 1d)
        {
            // `if ( pGesture->m_bAutoKill ) ResetGestureSlot(…)` — the slot is gone, so the
            // layer is not drawn at all. Otherwise it holds on its last frame, for ever, which
            // is what a `_BEGIN` gesture is for.
            if (gesture.AutoKill)
            {
                return;
            }

            cycle = 1d;
        }

        // **Every TF2 player gesture is a DELTA**, measured: `PRIMARY_reload_start` and `jumpland_primary` both carry the
        // bit, and `AccumulatePose` reads it off the sequence (B284). Weight 1, `m_flWeight = 1.0f`. The overlay's
        // `fCycle = ClampCycle( fCycle, looping )` (`c_baseanimatingoverlay.cpp:364`) is what it is sampled at and what its
        // autolayers window on, so a reload gesture's arms layer comes with it (B624). It was sampled at the unclamped
        // cycle until B742's review: a one-shot gesture held at its end drew frame 30 of 31 where the engine draws 29.97.
        AccumulatePose(
            skinned,
            sequence,
            StudioSequences.ClampCycle((float)cycle, skinned.Loops(sequence)),
            1f,
            values,
            LayerDepth,
            seconds,
            layers);
    }

    /// <summary>How deep an autolayer chain may go before it is abandoned.</summary>
    /// <remarks>
    /// **A bound on data from a file, not a guess at content.** Valve reaches a layered sequence's
    /// own layers through `AccumulatePose` → `AddSequenceLayers` → `AccumulatePose`
    /// (<c>bone_setup.cpp:2449</c>, <c>:2209</c>), which has no depth limit at all and would not terminate on a model
    /// whose layers cycle. **The bound is the same for every root** (the B624 review asked): the main sequence's
    /// `AutoLayersFor(…, LayerDepth, …)` and every other root's `AccumulatePose(…, LayerDepth, …)` both reach
    /// <c>LayerDepth</c> levels of autolayer BELOW the sequence they start from — held by
    /// `AccumulatePoseConformanceTests.BuildBlend_ACyclicAutolayer_StopsFourLevelsBelowEveryRoot`. Four is past anything
    /// measured — the deepest real chain is two levels (`MELEE_swing` → `layer_melee_swing` → its own autolayer) — so the
    /// bound only ever cuts a model whose layers cycle, which in Valve would recurse until the stack ran out.
    /// </remarks>
    private const int LayerDepth = 4;

    /// <summary>`AddDependencies`' ceiling for a one-shot's cycle, <c>min( flCycle, 0.9999f )</c> (`bone_setup.cpp:3285`).</summary>
    private const float IkCycleCeiling = 0.9999f;

    /// <summary>Where each of a sequence's IK rules wants its chain, at this cycle.</summary>
    /// <param name="skinned">The model.</param>
    /// <param name="sequence">The merged sequence being played.</param>
    /// <param name="cycle">Where its cycle stands, wrapped.</param>
    /// <param name="influenceOfSequence">
    /// How much this sequence itself counts — one for the main sequence, a layer's own weight for a
    /// layer. `AddDependencies` takes exactly this as `flWeight`.
    /// </param>
    /// <param name="values">The pose parameters in force, which choose the blend corners.</param>
    /// <param name="errors">Where the rules that asked for something are added, in place.</param>
    /// <remarks>
    /// **<c>Studio_IKSequenceError</c> then <c>Studio_IKAnimationError</c>**
    /// (<c>bone_setup.cpp:3043</c> and <c>:2994</c>), which between them do two accumulations across
    /// the same up-to-four animations the sequence blends.
    ///
    /// **The ENVELOPE is accumulated first, weighted**, because the four animations may not agree
    /// about when the rule runs:
    ///
    /// <code>
    ///   ikRule.start += (pRule->start + dt) * weight[i];   // and peak, tail, end
    ///   if (ikRule.start > 1.0) { ikRule.start -= 1.0; … }
    /// </code>
    ///
    /// **The <c>dt</c> is the part that would be missed.** When one animation's rule starts near
    /// zero and another's near one, they are the same footstep either side of a loop — so Valve
    /// shifts a rule more than half a cycle from the first by a whole cycle before averaging, which
    /// is what stops the mean landing in the middle of the animation instead of at its edge.
    ///
    /// **Then the ERROR is accumulated, weighted, over the same animations**, each read at the
    /// frame the shared envelope picks.
    ///
    /// **Only the rules of the FIRST animation are enumerated**, which is Valve's own constraint:
    /// `if (iRule >= panim[i]->numikrules || panim[i]->numikrules != panim[0]->numikrules) return
    /// false;`. Blended animations are expected to declare matching rule lists, and one that does
    /// not is abandoned rather than reconciled.
    /// </remarks>

    internal static void IkFor(
        PropModels.SkinnedModel skinned,
        int sequence,
        float cycle,
        float influenceOfSequence,
        IReadOnlyList<float> values,
        List<(StudioIkRule, Vector3, Quaternion, float)> errors)
    {
        if (skinned.IkChains.Count == 0 || influenceOfSequence <= 0f)
        {
            return;
        }

        // **`AddDependencies` brings the cycle into range itself** (`bone_setup.cpp:3276-3287`, B726): a looping one keeps
        // its fraction, plus one below zero; any other is clamped to [0, 0.9999]. A received cycle reaches here raw.
        if (cycle is < 0f or >= 1f)
        {
            cycle = skinned.Loops(sequence) ? StudioSequences.ClampCycle(cycle, loops: true) : Math.Clamp(cycle, 0f, IkCycleCeiling);
        }

        // `panim[4]` and `weight[4]` on the stack, as `Studio_IKSequenceError` holds them (B589).
        Span<int> animations = stackalloc int[PropModels.SkinnedModel.BlendCorners];
        Span<float> weights = stackalloc float[PropModels.SkinnedModel.BlendCorners];
        (int group, int corners) = skinned.BlendedAnimationsInto(sequence, values, animations, weights);

        if (corners == 0 || group >= skinned.Models.Count)
        {
            return;
        }

        ReadOnlyMemory<byte> model = skinned.Models[group];

        IReadOnlyList<StudioIkRule> rules = skinned.IkRules(group, animations[0]);

        if (rules.Count == 0)
        {
            return;
        }

        for (int rule = 0; rule < rules.Count; rule++)
        {
            // The envelope, averaged across the corners, with Valve's loop-shift.
            float start = 0f;
            float peak = 0f;
            float tail = 0f;
            float end = 0f;
            float first = float.NaN;
            bool matched = true;

            for (int corner = 0; corner < corners; corner++)
            {
                (int animation, float weight) = (animations[corner], weights[corner]);

                IReadOnlyList<StudioIkRule> theirs = skinned.IkRules(group, animation);

                if (rule >= theirs.Count || theirs.Count != rules.Count)
                {
                    matched = false;
                    break;
                }

                StudioIkRule other = theirs[rule];

                float shift = 0f;

                if (!float.IsNaN(first))
                {
                    if (other.Start - first > 0.5f)
                    {
                        shift = -1f;
                    }
                    else if (other.Start - first < -0.5f)
                    {
                        shift = 1f;
                    }
                }
                else
                {
                    first = other.Start;
                }

                start += (other.Start + shift) * weight;
                peak += (other.Peak + shift) * weight;
                tail += (other.Tail + shift) * weight;
                end += (other.End + shift) * weight;
            }

            if (!matched)
            {
                continue;
            }

            if (start > 1f)
            {
                start -= 1f;
                peak -= 1f;
                tail -= 1f;
                end -= 1f;
            }
            else if (start < 0f)
            {
                start += 1f;
                peak += 1f;
                tail += 1f;
                end += 1f;
            }

            StudioIkRule shared = rules[rule] with
            {
                Start = start, Peak = peak, Tail = tail, End = end,
            };

            bool carriesAnError =
                shared.Type is StudioIkRuleType.Self or StudioIkRuleType.World
                    or StudioIkRuleType.Ground or StudioIkRuleType.Attachment;

            // The error, accumulated over the same corners at the frame the shared envelope picks.
            Vector3 position = default;
            Quaternion rotation = default;
            float total = 0f;

            // The ENVELOPE weight, which every corner of one grid computes from the same shared
            // envelope and the same cycle — so it is one value, not a sum, exactly as Valve takes
            // it once before the corner loop.
            float envelope = 0f;

            for (int blended = 0; blended < corners; blended++)
            {
                (int animation, float weight) = (animations[blended], weights[blended]);

                float influence = StudioIkRules.Weight(
                    shared,
                    skinned.FramesOfAnimation(group, animation),
                    cycle,
                    out int frame,
                    out float fraction);

                // `if (pRule->type != IK_GROUND && flWeight < 0.0001) return false;` — a rule with
                // no influence is skipped, except a ground rule, which has to keep tracking where
                // its foot was planted. TF2 declares no ground rules at all.
                if (influence < 0.0001f)
                {
                    continue;
                }

                // **Only four of the six types carry an error track, and Valve says so in a
                // comment** — `// only check rules with error values`, over the switch at
                // `bone_setup.cpp:3157`. `IK_SELF`, `IK_WORLD`, `IK_GROUND` and `IK_ATTACHMENT`
                // read one; `IK_RELEASE` and `IK_UNLATCH` fall to `default: total += weight[i];`,
                // which counts the corner's weight WITHOUT reading anything.
                //
                // **Requiring an error dropped every release**, and a release is the type TF2
                // declares most: 13359 against 1674 selves over every animation `z1800` draws. So
                // the corrections a release exists to give back were never given back, and every
                // self ran at full strength (B299).
                if (carriesAnError)
                {
                    if (!StudioIkRules.Error(
                        model,
                        animation,
                        rule,
                        frame,
                        fraction,
                        out (float X, float Y, float Z) at,
                        out (float X, float Y, float Z, float W) turn))
                    {
                        continue;
                    }

                    position += new Vector3(at.X, at.Y, at.Z) * weight;

                    // `QuaternionAccumulate( ikRule.q, weight[i], q1, ikRule.q )` — an aligned add
                    // rather than a slerp, which is what lets several corners sum.
                    Quaternion corner = new(turn.X, turn.Y, turn.Z, turn.W);

                    rotation += corner * (Quaternion.Dot(rotation, corner) < 0f ? -weight : weight);
                }

                // **`total += weight[i]`, the corner's blend weight ALONE** — `default:` and the
                // success arm of the switch both add exactly that (`bone_setup.cpp:3175`). It was
                // `weight * influence` here, which conflated the two quantities below.
                total += weight;

                envelope = influence;
            }

            // **`total` is a NORMALISER, and `flWeight` is the envelope. They are not the same
            // number and using one as the other is a divergence that hides in the common case.**
            // `Studio_IKSequenceError` computes the envelope once, up front, and returns false when
            // it is nothing:
            //
            //     ikRule.flWeight = Studio_IKRuleWeight( ikRule, flCycle );
            //     if (ikRule.flWeight <= 0.001f) { ...IK_GROUND looping special case... return false; }
            //
            // then uses `total` for one thing only, at `:3188`:
            //
            //     if (total <= 0.0001f) return false;
            //     if (total < 0.999f)
            //     {
            //         VectorScale( ikRule.pos, 1.0f / total, ikRule.pos );
            //         QuaternionScale( ikRule.q, 1.0f / total, ikRule.q );
            //     }
            //
            // and the weight the solver applies is `pRule->flWeight * pRule->flRuleWeight` — the
            // envelope times the sequence's influence, with `total` nowhere in it.
            //
            // **The two agree whenever every corner reports**, because the corner weights sum to
            // one; they part company when one corner's error read fails. Valve keeps the full
            // envelope weight and rescales the error by the share that DID report. Ours reduced the
            // weight instead, which asks for less correction rather than for the same correction
            // derived from less data.
            if (total <= 0.0001f || envelope <= 0.001f ||
                (carriesAnError && rotation.LengthSquared() <= 0f))
            {
                continue;
            }

            if (total < 0.999f)
            {
                position /= total;

                // **`QuaternionScale`, which scales the ANGLE rather than the components**
                // (`mathlib_base.cpp:1757`, `sinsom = sin( asin( sinom ) * t )`, carrying the sign
                // of `w` across under Valve's own note *"keep sign of rotation"*). A component
                // divide would be a different rotation, and `Quaternion.Normalize` — which this
                // used unconditionally — is a third thing again.
                (float qx, float qy, float qz, float qw) = StudioBones.Scale(
                    (rotation.X, rotation.Y, rotation.Z, rotation.W), 1f / total);

                rotation = new Quaternion(qx, qy, qz, qw);
            }

            // **Scaled by the SEQUENCE's own influence**, which is what `AddDependencies` receives
            // as `flWeight` — an autolayer at half weight asks for half the correction, exactly as
            // its pose contributes half.
            // `flWeight * flRuleWeight` — the envelope times the sequence's influence, which is
            // what `SolveDependencies` multiplies (`bone_setup.cpp:4103`). `total` is not in it.
            float asked = Math.Clamp(envelope * influenceOfSequence, 0f, 1f);

            // **A rule at full strength clears every rule already on its chain, and a RELEASE at
            // full strength is then not added at all** — `AddDependencies`, `bone_setup.cpp:3319`:
            //
            //     if (ikrule.flRuleWeight * ikrule.flWeight > 0.999)
            //     {
            //         if ( ikrule.type != IK_UNLATCH)
            //         {
            //             m_ikChainRule.Element( ikrule.chain ).RemoveAll( );
            //             if ( ikrule.type == IK_RELEASE) continue;
            //         }
            //     }
            //
            // So a chain whose release is fully in force reaches the solver EMPTY rather than
            // carrying a correction and its cancellation — which is both faster and, for the
            // rotation, not the same answer as blending the two.
            if (asked > 0.999f && shared.Type != StudioIkRuleType.Unlatch)
            {
                // In place, as the engine's `RemoveAll` on its own vector: a lambda capturing `shared` made a closure at
                // the top of every rule's iteration, the largest allocation on f12 (finding 86).
                int kept = 0;

                for (int held = 0; held < errors.Count; held++)
                {
                    if (errors[held].Item1.Chain != shared.Chain)
                    {
                        errors[kept++] = errors[held];
                    }
                }

                errors.RemoveRange(kept, errors.Count - kept);
                if (shared.Type == StudioIkRuleType.Release)
                {
                    continue;
                }
            }

            errors.Add((
                shared,
                position,
                carriesAnError ? Quaternion.Normalize(rotation) : Quaternion.Identity,
                asked));
        }
    }
}

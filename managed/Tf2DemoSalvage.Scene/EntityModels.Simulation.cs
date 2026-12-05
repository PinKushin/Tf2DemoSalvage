using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.Extensions.Logging;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary><c>C_BaseAnimating::IsModelScaled</c>: whether the entity runs without its IK rule context.</summary>
    /// <param name="scale"><c>m_flModelScale</c>.</param>
    /// <returns>True when it differs from one by more than <c>FLT_EPSILON</c>.</returns>
    /// <remarks>
    /// **A scaled model opts out of the IK RULES, and the engine says why** (`c_baseanimating.cpp:2946-2963`):
    /// <c>// NOTE: For model scaling, we need to opt out of IK because it will mark the bones as already being
    /// calculated</c>, then <c>if ( !IsModelScaled() ) { …allocate m_pIk… } else { delete m_pIk; m_pIk = NULL; }</c>. That
    /// context is the rules': <c>UpdateIKLocks</c>, <c>CalculateIKLocks</c> and <c>AddDependencies</c>. **The sequence lock
    /// brackets are not it** (B623): <c>AccumulatePose</c>'s <c>seq_ik</c> is its own local, built off the model's chains.
    ///
    /// **Against <c>FLT_EPSILON</c>, not exact** — <c>m_flModelScale &gt; 1.0f+FLT_EPSILON || m_flModelScale &lt;
    /// 1.0f-FLT_EPSILON</c> (`c_baseanimating.h:780`) — so a scale a float's last bit off one is not scaled.
    /// <c>FLT_EPSILON</c> is 2⁻²³, the gap above one; .NET's <c>float.Epsilon</c> is the smallest subnormal, 2⁻¹⁴⁹, and
    /// <c>1f + float.Epsilon</c> is one, which is what this compared against before B623's review of it.
    /// </remarks>
    internal static bool IsModelScaled(float scale) =>
        scale > 1f + Core.ValveFloat.FltEpsilon || scale < 1f - Core.ValveFloat.FltEpsilon;

    /// <summary>The skeleton's own IK error list, emptied for this simulate: made once, then reused.</summary>
    /// <param name="posed">The skeleton the errors are gathered for.</param>
    /// <returns>The list <paramref name="posed"/> holds as its <c>IkErrors</c>, empty.</returns>
    /// <remarks>
    /// **The engine's IK context owns its rule lists** (<c>m_ikChainRule</c>, emptied each setup by
    /// <c>CIKContext::Init</c>, <c>bone_setup.cpp:3229</c>; one chain is cleared by a full-strength rule in
    /// <c>AddDependencies</c>, <c>:3319</c>) and allocates nothing per frame. A new list for every prop on
    /// every simulate was 448 MB per 20 s of f12, most of it on the corpse worker (finding 88, B567). Nothing reads
    /// <c>IkErrors</c> past the build that follows its simulate, so reusing it changes no answer.
    /// </remarks>
    internal static List<(StudioIkRule, Vector3, Quaternion, float)> ReusedIkErrors(SkeletonPose posed)
    {
        if (posed.IkErrors is not List<(StudioIkRule, Vector3, Quaternion, float)> held)
        {
            held = [];
            posed.IkErrors = held;
        }

        held.Clear();

        return held;
    }

    /// <summary>Whether a pose walks animation events — false for a pass the engine never makes, such as a decal replay.</summary>
    /// <remarks>
    /// The walk's state is the previous frame's cycle (`m_flPrevEventCycle`), so a pass of our own that walked would move
    /// it to a moment the engine's client never rendered, and the next real frame would cross the wrong span (B504).
    /// </remarks>
    public bool WalksEvents { get; set; } = true;

    /// <summary>Whether this frame covers no demo time — `gpGlobals->frametime == 0`, a paused demo — so no event is walked (B541).</summary>
    /// <remarks>
    /// `C_BaseAnimating::Simulate` calls `DoAnimationEvents` only `if ( gpGlobals->frametime != 0.0f )`
    /// (`c_baseanimating.cpp:5162`), and the client's frametime is zero while `demoplayer->IsPlaybackPaused()`
    /// (`CClientState::GetFrameTime`, engine.dll FUN_1800a2d40). **Not while it skips**: `IsPlaybackPaused` answers
    /// false for the length of a skip whatever the pause flag says (FUN_1800729f0), so a skip's frames walk. The walk's
    /// state is untouched by a paused frame, so the first frame time moves again walks from the last one it did.
    /// </remarks>
    public bool Paused { get; set; }

    /// <summary>Whether a pose only advances cycles and walks events — a skip's frame, which draws nothing (B504).</summary>
    public bool SimulatesOnly { get; set; }

    /// <summary>
    /// Whether a pose runs only what advances a checkpoint's state (<see cref="SavedEntityState"/>): a pre-roll's light step,
    /// before the ticks its target's own window rebuilds (D271, above Valve). The world pass simulates and stops: no faces,
    /// no collation against a view that sees nothing. Every other pass runs whole.
    /// </summary>
    public bool LightStep { get; set; }

    /// <summary>Brings every entity's animation state up to date, before any bones are built.</summary>
    /// <param name="props">What exists at this tick.</param>
    /// <param name="seconds">Demo time, for advancing cycles.</param>
    /// <param name="fireEvents">Whether these entities are visible, so `DoAnimationEvents` walks them.</param>
    /// <remarks>
    /// **A separate pass, and it is NOT an ordering pass.** This is the engine's own phase split:
    /// <c>SimulateEntities()</c> runs, then <c>ThreadedBoneSetup()</c>, then rendering
    /// (<c>cdll_client_int.cpp:2206-2210</c>). Updating what an entity is DOING is a different job
    /// from deciding when its bones get built, and separating them is what lets the second job be
    /// demand-driven.
    ///
    /// It matters here for a concrete reason: with no ordering, a prop can be reached through a
    /// merge before the loop gets to it, so its sequence and placement must already be right when
    /// that happens. The old code guaranteed that with a sort. This guarantees it by doing all the
    /// state first, which is both simpler and what the engine does.
    /// </remarks>
    private void Simulate(IReadOnlyList<SceneProp> props, double seconds, bool fireEvents = true)
    {
        // **Nothing composed while the pass's entities are brought up to date is kept** (B551) — a parent's bones may
        // not be posed yet. Set and cleared here, around the whole of it, so no return or throw can leave it set.
        _simulating = true;

        try
        {
            SimulatePass(props, seconds, fireEvents);
        }
        finally
        {
            _simulating = false;
        }
    }

    /// <summary><see cref="Simulate"/>'s body.</summary>
    private void SimulatePass(IReadOnlyList<SceneProp> props, double seconds, bool fireEvents)
    {
        _simulatedSeconds = seconds;

        // **One `gpGlobals->frametime` for every pass of the frame** (B347): every barrel differences against the SAME
        // previous frame, taken at the frame's first pass.
        BarrelFrame(seconds);

        // `if ( gpGlobals->frametime != 0.0f ) DoAnimationEvents(...)` (`c_baseanimating.cpp:5162`) — see `Paused`.
        bool walks = fireEvents && WalksEvents && !Paused;

        // **Indexed first, because a placement follows its parent chain up** and the chain can
        // point anywhere in the list. This is what CalcAbsolutePosition walks (c_baseentity.cpp:4387).
        _propsByEntity.Clear();
        _unplaced.Clear();

        // Resolved attachments belong to this pass's camera, not to the entity — see the field.
        _attachments.Clear();
        _absolute.Clear();

        // Events are a per-FRAME answer; the WALK's state is per entity and survives. **Cleared when the time moves, not
        // per pass**: a frame runs this three times (drawn, undrawn, viewmodel), and clearing per pass left only the
        // viewmodel's events, so no player's footstep ever reached a listener (B172).
        // By bits: the question is "the very value this frame handed every pass", not nearness.
        long frame = BitConverter.DoubleToInt64Bits(seconds);

        if (frame != _firedFrame)
        {
            _fired.Clear();
            _walked.Clear();
            _firedFrame = frame;
        }

        foreach (SceneProp prop in props)
        {
            // **Every slot's occupant settled before any entity is simulated** (B727): a child listed before its parent asks
            // for the parent's bones from inside `SimulateEach`, so a parent forgotten only when the loop reached it lent a
            // child the previous occupant's skeleton first. The map's static props never pass here; they are no slot.
            Occupy(prop);
            _propsByEntity[prop.EntityIndex] = prop;
        }

        BringHiddenWearerAhead(props);

        SimulateEach(props, seconds, walks);

        // **Move children placed after every entity's state is this frame's** (B729): the engine interpolates every entity
        // before any bone is asked for (`cdll_client_int.cpp:2154-2205`) and composes a child's transform on demand
        // (`CalcAbsolutePosition`), so list order decides nothing. A parent that is itself a child is placed when its own
        // child asks first (`PosedAttachmentMatrix`), as `GetRenderOrigin` recurses in its `SetupBones`.
        foreach (SceneProp prop in props)
        {
            PlaceChain(prop);
        }

        // Parent links second, so every entity exists before anything points at one.
        _drawnPlacements.Clear();
        _parentPlacements.Clear();

        SettleEach(props, seconds);
    }

    /// <summary>The per-entity half of <see cref="SimulatePass"/>, for whichever props reach it.</summary>
    /// <remarks>
    /// **Split out so the map's static props can reach it from the in-view gather alone** (finding 83 item 1): a
    /// <c>CStaticProp</c> is never on the client entity list, so <c>SimulateEntities</c> never visits one, and it is
    /// reached only by <c>BuildRenderablesList</c>. <see cref="Simulated"/> is counted here, in the loop itself (B243).
    /// </remarks>
    /// <param name="props">The props.</param>
    /// <param name="seconds">The moment's time.</param>
    /// <param name="walks">Whether animation events are walked.</param>
    /// <param name="still">A static prop's: posed at cycle 0 of its sequence, no advance and no realtime clock (B560).</param>
    /// <param name="counted">False for an entity brought up to date ahead of its own pass, which that pass counts (B729).</param>
    private void SimulateEach(IReadOnlyList<SceneProp> props, double seconds, bool walks, bool still = false, bool counted = true)
    {
        foreach (SceneProp prop in props)
        {
            if (counted)
            {
                Simulated++;
            }

            // Stryker disable all : a mutant that empties the guard body, or that short-circuits
            // past the TryGetValue, leaves 'skinned' unassigned below (CS0165), and Safe Mode then
            // drops every mutation in this method — B410.
            if (ResolvedFor(prop).Frames is not { } entry)
            {
                continue;
            }

            // **Told before the skinned gate**, so a baked model's entity hears from its model too (B726).
            Resolved(prop, entry);

            if (entry.Skinned is not { } skinned)
            {
                continue;
            }

            // Stryker restore all

            AnimatingEntity animating = EntityFor(prop, skinned);

            // Stryker disable once : a mutant that empties the guard body leaves 'posed'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (animating.Pose is not SkeletonPose posed)
            {
                continue;
            }

            // **Once a frame** (B729): `SimulateEntities` brings every entity up to date once, before any bones
            // (`cdll_client_int.cpp:2154-2205`). An entity a child's attachment query brought up to date ahead of its own,
            // later pass (`SimulateAhead`) keeps that state; its pass only walks its events, which that query did not.
            long secondsBits = BitConverter.DoubleToInt64Bits(seconds);

            if (!still && _stateFor.TryGetValue(prop.EntityIndex, out (long Frame, long Seconds, int Sequence, float Phase) current) &&
                current.Frame == _boneFrames.Frame && current.Seconds == secondsBits)
            {
                if (walks && _walked.Add(prop.EntityIndex))
                {
                    AnimationEvents(prop, skinned, current.Sequence, current.Phase);
                }

                continue;
            }

            // **The engine's list membership, applied as a test** (B259).
            // `UpdateClientSideAnimations` walks `g_ClientSideAnimationList`, and
            // `C_BaseAnimating::PostDataUpdate` puts an entity on that list only when
            // `m_bClientSideAnimation` is set, taking it off again when it is not
            // (`c_baseanimating.cpp:4689`). An entity that did not ask takes its cycle off the wire
            // as an ordinary interpolated value and the client advances nothing for it.
            //
            // **BELOW `EntityFor`, and the first attempt put it above.** This loop does two jobs:
            // it creates the animating entity that the pose step later looks up, and it advances
            // the cycle. Only the second is `UpdateClientSideAnimation` — gating both stopped every
            // prop being posed at all, which four tests said immediately.
            //
            // **A test rather than a maintained list, and the difference is honest.** The engine
            // keeps a list because it streams; this project holds the whole demo and can seek, so a
            // list mutated across frames would be wrong the moment somebody scrubs backwards. The
            // membership RULE is the same and is what decides the work.
            ScenePose where = prop.Pose;
            // The sequence the engine PLAYS (B726): one it does not have is 0, the same mapping the interpolator's flag asks.
            int sequence = skinned.Played(where.Sequence);

            // **Advanced from demo time, because nothing networks a player's cycle.** The client
            // runs its own in C_BaseAnimating::FrameAdvance and treats any sent cycle as a
            // correction; a player's is never sent at all, so replaying it holds one frame of a
            // real animation — a convincing statue.
            // **A viewmodel measures its cycle from when its animation STARTED, not from demo time.**
            // `C_BaseViewModel::UpdateAnimationParity` (`c_baseviewmodel.cpp:467`) sets
            // `SetCycle( 0 )` and `m_flAnimTime = curtime` on a parity change, so a restarted
            // animation begins at frame zero rather than wherever a free-running clock happens to
            // be. Everything else leaves `AnimationStartSeconds` at zero and is unaffected.
            // On the entity's restamped clock for `FrameAdvance`, on curtime for a viewmodel (B880 review 14 item 5, review 15
            // item 4; `CycleSecondsFrom`).
            double cycleClock = prop.FirstPerson ? seconds : CycleSecondsFrom?.Invoke(where.AnimationJoinTick) ?? seconds;
            double elapsed = cycleClock - where.AnimationStartSeconds;

            // **A viewmodel's negative elapsed time is zero** (B726): `if ( elapsed_time < 0 ) elapsed_time = 0;`, Valve's
            // "Prediction errors?" guard (`C_BaseViewModel::Interpolate`, `c_baseviewmodel.cpp:191-195`). `FirstPerson` is
            // set only on `ViewmodelScene`'s viewmodels; a viewmodel wearable drawn in that pass is a `C_BaseAnimating`
            // and keeps it false (B771). **A client-animated entity's too** (B880 review 17, item 5): `FrameAdvance` returns
            // on `curtime − m_flAnimTime <= 0.001` without restamping (`c_baseanimating.cpp:5480-5485`), so a networked
            // `m_flAnimTime` ahead of curtime at the takeover holds the cycle until curtime passes it.
            if (elapsed < 0d && (prop.FirstPerson || prop.ClientSideAnimated))
            {
                elapsed = 0d;
            }

            // **Advanced only for an entity that asked the CLIENT to run its cycle** (B259).
            // `UpdateClientSideAnimations` walks `g_ClientSideAnimationList`, which
            // `C_BaseAnimating::PostDataUpdate` joins only when `m_bClientSideAnimation` is set and
            // leaves when it is not (`c_baseanimating.cpp:4689`). Everything else takes `m_flCycle`
            // off the wire as an ordinary interpolated value, so advancing it here runs a
            // server-animated entity at demo time on top of the cycle the server already stated.
            //
            // **The gate is here and not around the loop, which the first attempt tried.** This
            // body also creates the animating entity the pose step looks up and sets
            // `EntityTransform`, the placement — both of which the engine does for every entity
            // regardless. Skipping them stopped every prop being posed, and four tests said so.
            // **Times `m_flPlaybackRate`, which is the third factor in the engine's own line and
            // was missing here** (B281). `C_BaseAnimating::FrameAdvance`, `c_baseanimating.cpp:5493`:
            //
            //     float cyclerate = GetSequenceCycleRate( hdr, GetSequence() );
            //     float addcycle = flInterval * cyclerate * m_flPlaybackRate;
            //
            // The same product appears in `Interpolate` (`c_baseanimating.cpp:5351`) and in the
            // viewmodel's advance (`c_baseviewmodel.cpp:197`), so it is the engine's definition of
            // an advance rather than one function's detail. The field has been decoded since B237
            // and reaches here on the pose; only the BAKED vertex path multiplied by it, so every
            // skinned entity played at rate 1 whatever the demo said.
            float[] poseValues = PoseValues(skinned, where, sequence);
            double cyclesPerSecond = skinned.BlendedCyclesPerSecond(sequence, poseValues);

            // **A prop's track integrates its rate** (B876 review 3, item 8(b)): `PlayedSeconds` is the rate-weighted clock,
            // so a rate change mid-sequence bends the cycle where the engine's per-frame `addcycle` does (`:5492-5493`).
            // Extended to THIS frame's time (review 4, item 1): the track measures it to a moment fixed until the next update,
            // so a settled pose served unchanged still plays, as `FrameAdvance` does every frame (`:5134-5146`).
            // **Nothing before the clock's first frame** (B876, the grid step): a cold seek landing in the loop that created
            // the prop draws its first `FrameAdvance`, which stamps only (`c_baseanimating.cpp:5487-5490`); the track says so
            // by measuring to that loop's end, or to infinity where the file ends first. **On the entity's restamped curtime**
            // (item 5(e)), the axis the track measured to: `FrameAdvance`'s `curtime − m_flAnimTime` (`:5480-5481`).
            double played = where.PlayedSeconds is { } integral
                ? integral + (Math.Max(0d, cycleClock - where.PlayedAtSeconds) * where.PlaybackRate)
                : elapsed * where.PlaybackRate;
            // **A client-side entity's per-frame rate is `GetSequenceCycleRate( hdr, GetSequence() )`** (B876 sessions 5f and
            // 5g, `c_baseanimating.cpp:5492`) — a prop's and a player's alike, since both run `FrameAdvance`: the networked
            // sequence unmapped, so one the model lacks plays at 10 cycles a second (`SequenceDuration`'s 0.1 s,
            // `:5604-5608`) — not the played sequence's `Studio_CPS`.
            double advanced = prop.ClientSideAnimated && !still
                ? Advance(
                    prop,
                    where.Cycle + (played * cyclesPerSecond),
                    cycleClock,
                    skinned.SequenceCycleRate(NetworkedSequence(prop, seconds), poseValues) * where.PlaybackRate,
                    skinned.Loops(sequence))
                : where.Cycle;

            // **Wrapped only if the sequence LOOPS** (first ported as `C_BaseAnimating::ClampCycle`; B726 replaced that
            // with the two advances' own rules below). This was `advanced - Math.Floor(advanced)`, which is the
            // looping branch applied to everything — so a one-shot sequence that finished started
            // again, for ever. The owner's report: *"the health cab is in a animation loop, it
            // doesnt stop"*; `resupply_locker.mdl`'s `idle`, `open` and `close` are all flags 0x0.
            //
            // The frame choice held a finished one-shot on its last frame and took the loop flag to
            // do it, and could never run that branch, because the wrap here had already erased the
            // evidence that the cycle went past one.
            // **`STUDIO_REALTIME` discards all of that** (B309). It is `CalcPoseSingle`'s FIRST
            // branch, before anything else the function does with a cycle
            // (`bone_setup.cpp:1955`):
            //
            //     if (seqdesc.flags & STUDIO_REALTIME)
            //     {
            //         float cps = Studio_CPS( pStudioHdr, seqdesc, sequence, poseParameter );
            //         cycle = flTime * cps;
            //         cycle = cycle - (int)cycle;
            //     }
            //
            // The flag's own words are *"cycle index is taken from a real-time clock, not the
            // animations cycle index"* — so the entity's cycle is not corrected, it is ignored,
            // and a SERVER-animated entity still animates when its sequence carries this.
            //
            // **The wrap is a truncation and not `ClampCycle`**, which is why this is its own
            // branch: `cycle - (int)cycle` ignores `STUDIO_LOOPING`, so a non-looping realtime
            // sequence wraps where an ordinary one would be held on its last frame.
            //
            // **A SERVER-animated entity's cycle is `m_flCycle` as received, never `ClampCycle`'d** (B726). The recv prop
            // has no proxy (`c_baseanimating.cpp:152`), the interpolator writes it unclamped (`lerp_functions.h:82-84`), and
            // the shadow's `ANIMATION_CHANGED` compares it raw (`:4721`, `:4485`). The bones take `CalcPoseSingle`'s own
            // range rule (`bone_setup.cpp:1977-1988`), which `FrameAt` applies: a one-shot clamps to ONE there, where
            // `ClampCycle` stopped at 0.999 — below TF2's highest wire cycle, 1023/1024 (10 bits, `SPROP_ROUNDDOWN`).
            float cycle = where.Cycle;

            if (still)
            {
                cycle = 0f;
            }
            else if (prop.ClientSideAnimated)
            {
                // **The client's two advances end a cycle differently, and neither is `ClampCycle`** (B726): a viewmodel
                // by `C_BaseViewModel::Interpolate` (a one-shot at 0.999, a loop by `fmod`, `c_baseviewmodel.cpp:197-210`),
                // anything else by `FrameAdvance` (a one-shot at ONE, a loop truncated toward zero, `c_baseanimating.cpp:5533-5544`).
                cycle = prop.FirstPerson
                    ? StudioSequences.ViewmodelCycle((float)advanced, skinned.Loops(sequence))
                    : ScenePropTrack.FrameAdvanceCycle((float)advanced, skinned.Loops(sequence));
            }

            float phase = still ? cycle : SampledCycle(skinned, sequence, cycle, seconds, poseValues);

            posed.Sequence = sequence;

            // `gpGlobals->realtime`, which the springs step on (B615, `c_baseanimating.cpp:1586`): set before the skip below,
            // so a bone built on demand before the next full frame reads this frame's clock.
            posed.RealTime = RealTime;
            posed.HoldsJiggle = HoldsJiggle;
            posed.JiggleJumps = JiggleJumps;
            posed.JigglePause = JigglePauses;
            _stateFor[prop.EntityIndex] = (_boneFrames.Frame, secondsBits, sequence, phase);

            // **`m_flCycle` as `SetCycle` stores it, every simulated entity, drawn or culled** (B723): what its
            // render-to-texture shadow's `ANIMATION_CHANGED` compares (`c_baseanimating.cpp:5282-5289`). **The cycle, not the
            // phase**: `STUDIO_REALTIME`'s clock reaches only the bones (`bone_setup.cpp:1955-1960`), so a server-animated
            // entity on such a sequence keys on its wire cycle and keeps its cell while its pose turns; a client-animated one
            // is dirtied by `FrameAdvance`'s advance (`:5546`) all the same.
            NoteCycle(prop.EntityIndex, prop.ModelPath, sequence, cycle);

            // **The cycle, which each animation turns into its own frame and fraction** (B279, B742): `CalcPoseSingle`
            // hands it to every blend-grid corner's `CalcAnimation` (`bone_setup.cpp:1993-2010`, `:913-917`).
            posed.Cycle = phase;

            // **Every animated player's gesture clocks, stepped whether or not his bones are built** (B876 part 2): the anim
            // state's `ComputeGestureSequence` runs for every entity on the client-side animation list each frame, drawn,
            // culled or on a skip's frame alike (`c_baseanimating.cpp:6368-6381`, `c_tf_player.cpp:4275-4288`,
            // `multiplayer_animstate.cpp:1257-1270`). The layers built on demand later read the same clocks.
            if (prop.Pose.Speed is not null && prop.Pose.Gestures is { Count: > 0 } stepped)
            {
                StepGestureClocks(prop, skinned, stepped, seconds);
            }

            // **A frame that draws nothing stops here** (B504): what follows — layers, transitions, IK, the barrel, the duck
            // jump — is `SetupBones`' input, and the engine builds bones only for what it draws. `C_BaseAnimating::Simulate`
            // advances the cycle and walks the events, which is all a skip's frame needs.
            if (SimulatesOnly)
            {
                if (walks && _walked.Add(prop.EntityIndex))
                {
                    AnimationEvents(prop, skinned, sequence, phase);
                }

                continue;
            }

            // **`MaintainSequenceTransitions` first, then `AccumulateLayers`**, which is the order
            // `StandardBlendingRules` runs them in (`c_baseanimating.cpp:1957`) — and the order
            // matters, because each accumulates onto the result of the last. The sequence being
            // faded out is part of the BODY; a gesture goes over the top of whatever the body
            // settled on (B286).

            // **`AddLocalLayers` FIRST, at weight one, because it composes into the sequence's own
            // pose before that pose is blended in** (`bone_setup.cpp:2439`, called with a literal
            // 1.0 under a comment admitting the weight is wrong for IK). For the main sequence that
            // pose IS the base here, so a local layer at full weight over it is exact — see B294
            // for the case this does not reproduce.
            //
            // **Into the skeleton's own list, emptied and refilled** (B574): the engine accumulates into the bone
            // setup's arrays, and a new list here each frame was the corpse worker's `PoseLayer[]` churn. Every reader
            // of `Layers` reads it within the frame.
            // **The layers, IK rules and transitions are built when the bones are** (finding 102, B880):
            // `StandardBlendingRules` runs inside `SetupBones` (`c_baseanimating.cpp:1953`, `:2796`), and
            // `MaintainSequenceTransitions` with it (`:1990`), so an entity nobody draws or asks for builds none this frame
            // and its transition queue stands as its last setup left it.
            PendingBlend pending = PendingFor(prop.EntityIndex, animating);
            pending.Set(prop, skinned, sequence, phase, poseValues, seconds, still);


            // **`DoAnimationEvents`, and it has to be HERE** (B275). The walk asks what the cycle
            // crossed since last frame, and for a player the cycle is not on the wire at all — the
            // client advances it, which is the `phase` computed a few lines up. A probe reading
            // `m_flCycle` off the pose instead reported zero events on a demo full of them, because
            // for every player that value is a constant.
            //
            // The engine's own call site is the same place: `C_BaseAnimating::FrameAdvance` runs
            // the cycle forward and then dispatches, so an event is noticed on the frame the
            // animation reached it rather than on the packet that mentioned the sequence.
            if (walks && _walked.Add(prop.EntityIndex))
            {
                AnimationEvents(prop, skinned, sequence, phase);
            }

            // Computed once above for the autolayer envelopes and reused here rather than asked
            // twice: the two-pass move_x rescale inside it opens the model.
            posed.PoseValues = poseValues;

            // **`CalcBoneAdj`'s two halves, which come from different places** (B288). The model
            // says which bone each input drives and over what range; the demo says what the input
            // is, networked as eleven bits over nought to one. Neither alone bends anything, and
            // both have been read and dropped until now.
            posed.Controllers = skinned.Controllers;
            posed.BoneControllers = where.BoneControllers;

            // **The grenade launcher's chamber, the other weapon in this override family** (B348).
            // A different mechanism from the minigun's — a fixed-length keyframed animation rather
            // than an integrated velocity — and it runs after, because only one of the two can
            // apply to any model and the second call finds no bone.
            TurnChamber(prop, skinned, posed, seconds);

            // **The ROOT model's bytes, for the jiggle bones' own parameters** (B293).
            // `mstudiobone_t::pProcedure()` is an offset from the BONE, and the bones being posed
            // are `Models[0]`'s — reading it against an included animation model's bytes would land
            // on arbitrary floats and produce springs with nonsense constants rather than an error.
            // The same index-space rule the bone controllers follow.
            // **The null arm is spelled out, and it has to be** (B333). `Models[0]` is a `byte[]`,
            // so a conditional against a bare `null` takes `byte[]` as its own type and lifts the
            // RESULT into the property — turning the absent case into `ReadOnlyMemory.Empty`, which
            // is PRESENT. Both of `SkeletonPose`'s `JiggleSource is not { }` guards were dead for
            // that reason.
            posed.JiggleSource = skinned.Models.Count > 0
                ? skinned.Models[0]
                : (ReadOnlyMemory<byte>?)null;

            // **The model's chains, scaled or not** (B623): the sequence lock brackets solve on them, and those run in every
            // `AccumulatePose` from a local `seq_ik` built off the model's own chains (`bone_setup.cpp:2424-2429`, `:2451`),
            // which no scale reaches. Only the entity's rule context goes for a scaled model: see `IsModelScaled`.
            posed.IkChains = skinned.IkChains;

            // **The MAIN sequence's locks** (B311). A layer carries its own; this is the first
            // `AccumulatePose`'s bracket, whose "before" is the bind pose. Kept for a scaled model too (B623).
            posed.Locks = skinned.LocksOf(sequence);

            // **The three per-BONE scales, carried from the wire** (B312). Unlike the IK rules, these are NOT
            // dropped for a scaled model: `m_flModelScale` and `m_flHeadScale` are
            // different mechanisms that TF2 applies together — a mini-sentry at 0.75 with a
            // Halloween head is both.
            // **The duck-jump correction** (B314). Ducking in mid-air shrinks the player's hull
            // from 82 units to 62, which moves their ORIGIN — so the engine draws the skeleton the
            // difference lower at that instant and eases it to zero over 0.15 seconds. Without it
            // the model pops twenty units up on every crouch jump, and roughly a fifth of the
            // player states in a real demo are airborne and ducking.
            //
            // **State per entity, because the answer depends on when the duck began** and when it
            // last held rather than on this frame — none of which the demo carries, since the
            // client derives all three from the flags over time.
            if (!_duckJumps.TryGetValue(prop.EntityIndex, out DuckJump? duck))
            {
                duck = new DuckJump();
                _duckJumps[prop.EntityIndex] = duck;
            }

            // `VEC_HULL_MAX_SCALED( this )` — the hulls scale with the model, so a mini-sentry's
            // rider or a resized player gets a proportional correction rather than a fixed one.
            // **`GetGroundEntity() == NULL`, the handle the client holds, not `FL_ONGROUND`** (B768): a remote player's is
            // whatever the wire left, which the two disagree about — see `ScenePose.GroundEntity`.
            posed.DuckJumpOffset = duck.Update(
                prop.Pose.Flags is { } flags && (flags & PlayerActivityState.Ducking) != 0,
                prop.Pose.GroundEntity is null,
                seconds) * DuckHullDifference * prop.Pose.Scale;

            posed.HeadScale = prop.Pose.HeadScale;
            posed.TorsoScale = prop.Pose.TorsoScale;
            posed.HandScale = prop.Pose.HandScale;
            posed.Decapitated = prop.Pose.Decapitated;
            posed.HeadSmashClass = prop.Pose.HeadSmashClass;

            // **Every accumulated sequence contributes its rules, not just the main one** (B297).
            // `AccumulatePose` calls `AddDependencies` for each sequence it accumulates and
            // `AddSequenceLayers` then recurses, so a layer's rules count at the layer's own
            // weight. This is not a detail: TF2's aim matrices are AUTOLAYERS of the movement
            // sequences — `stand_PRIMARY` layers `PRIMARY_aimmatrix_idle`, `run_PRIMARY` layers
            // `PRIMARY_aimmatrix_run` — and every solving IK rule in the game lives on them. Read
            // from the main sequence alone, IK finds nothing but releases for ever.
            // **The placement, which is what makes the built bones WORLD space.** A merged item
            // takes its wearer's bones and those already carry the wearer's placement, so nothing
            // downstream has to know where a wearer stands — see D88 and finding 35 section 7a.
            // **A move child's waits for every entity's state** (B729, `PlaceMoveChild`): composing it here asked a parent
            // later in the list for bones built from last frame's state. A static prop is placed here whatever it names:
            // its caller (`SimulateStaticsInView`) runs no placement loop, and a `CStaticProp` has no move parent.
            if (prop.AttachedTo is null || still)
            {
                posed.EntityTransform = PlacementOf(prop);
            }
            else
            {
                _unplaced.Add(prop.EntityIndex);
            }

            // **B515: a left-handed viewmodel's mirror, on its ROOT bones** — `C_BaseViewModel::ApplyBoneMatrixTransform`
            // through the player's view. Not on a bone-merged `c_` weapon: its merged bones arrive mirrored, and
            // `C_ViewmodelAttachmentModel` inherits the base body, which mirrors nothing. Its jiggle still takes the
            // flag, through `C_BaseAnimating::ShouldFlipViewModel`'s parent walk (`c_baseanimating.cpp:2097`).
            posed.RootReflection = prop.FlipViewModel && prop.AttachedTo is null && ViewmodelProjection is { } view
                ? ViewmodelFlip.Reflection(view.Eye, view.Right)
                : null;
            posed.Flipped = prop.FlipViewModel;

            // **IsEnabled first, because the KEY allocates.** `path + "#skin"` builds a string per
            // prop per frame before the set is even consulted, and this sits in Simulate, which
            // walks every prop (B191).
            if (_render.IsEnabled(LogLevel.Debug) && _reportedFrames.Add(prop.ModelPath + "#skin"))
            {
                _render.LogDebug(
                    "{Message}",
                    $"skinned {prop.ModelPath}: sequence {sequence}" +
                    $"{(skinned.IsDelta(sequence) ? " DELTA" : string.Empty)}" +
                    $"{skinned.UnimplementedFor(sequence)}, " +
                    $"{skinned.Frames(sequence)} frames at " +
                    $"{skinned.CyclesPerSecond(sequence):0.###} cycles a second, " +
                    $"phase {phase:0.###}");
            }
        }
    }

    /// <summary>Move children simulated this pass whose placement is not yet composed (B729); empty outside a pass.</summary>
    private readonly HashSet<int> _unplaced = [];

    /// <summary>
    /// Each entity's last state update: the bone frame and demo time (bits) it was for, and the sequence and phase it took,
    /// which a later pass of the same frame walks its events with (B729).
    /// </summary>
    private readonly Dictionary<int, (long Frame, long Seconds, int Sequence, float Phase)> _stateFor = [];

    /// <summary>The one-entity list <see cref="SimulateAhead"/> hands <see cref="SimulateEach"/>, reused.</summary>
    private readonly List<SceneProp> _ahead = [];

    /// <summary>
    /// Brings an entity of a LATER pass up to date for an attachment query of this one (B729): the engine's
    /// `SimulateEntities` has run for every entity before any bones, so a child in the world pass stands on its parent's
    /// state of this frame wherever the parent is posed. Events are not walked here; the entity's own pass walks them.
    /// </summary>
    /// <remarks>
    /// **Top of its chain first** (review, Fable): a bone-merged entity's `SetupBones` calls its follow's directly
    /// (`bone_merge_cache.cpp:122-170`), and a moved one asks its parent, so every pending entity above it is brought up to
    /// date before it, bounded by <see cref="MaxChainDepth"/>; and its follow is set as <see cref="SettleEach"/> sets it,
    /// since its own pass settles it only after its bones were built here.
    /// </remarks>
    private void SimulateAhead(SceneProp later, int depth = 0)
    {
        if (depth < MaxChainDepth && later.AttachedTo is { } above && !_propsByEntity.ContainsKey(above) &&
            _frameProps.TryGetValue(above, out SceneProp? parent) && !StateIsCurrent(above))
        {
            SimulateAhead(parent, depth + 1);
        }

        Occupy(later);
        _ahead.Clear();
        _ahead.Add(later);
        SimulateEach(_ahead, _simulatedSeconds, walks: false, counted: false);
        _ahead.Clear();

        if (_entities.TryGetValue(later.EntityIndex, out AnimatingEntity? animating))
        {
            animating.Follows = FollowOf(later);
        }

        PlaceChain(later);
    }

    /// <summary>
    /// The one entity the hidden pass poses whose cosmetics are drawn in this one, or null: the recorder a custom model hides
    /// from himself (B765). `C_BaseAnimating::DrawModel` draws a bone-merged item when its follow's `DrawModel( 0 )` sets
    /// up bones (`c_baseanimating.cpp:3236-3247`), and neither that nor `C_TFPlayer::DrawModel` asks the follow's
    /// `ShouldDraw` (`c_tf_player.cpp:6929-6994`).
    /// </summary>
    /// <remarks>
    /// **One entity, not every hidden one**: the zoom's hide removes the cosmetics with the body
    /// (`tf_item_wearable.cpp:338-340`), and another filter that drops a parent (a holstered weapon) relies on its children
    /// going with it, so only the case whose children stay is named. <see cref="MomentScene"/> sets it each frame.
    /// </remarks>
    internal int? HiddenWearer { get; set; }

    /// <summary>Brings <see cref="HiddenWearer"/> up to date ahead of his pass when an item of this one is merged onto him.</summary>
    private void BringHiddenWearerAhead(IReadOnlyList<SceneProp> props)
    {
        if (HiddenWearer is not { } hidden || _propsByEntity.ContainsKey(hidden) ||
            !_frameProps.TryGetValue(hidden, out SceneProp? wearer))
        {
            return;
        }

        foreach (SceneProp prop in props)
        {
            if (prop is { BoneMerged: true, AttachedTo: { } on } && on == hidden)
            {
                if (!StateIsCurrent(hidden))
                {
                    SimulateAhead(wearer);
                }

                // **Lit at his point of this frame** (review): a merged item's light point is its wearer's, which his own
                // pass writes only after this one has drawn.
                _lightPoints[hidden] = IlluminationPoint(wearer, wearer.Pose);

                return;
            }
        }
    }

    /// <summary>Where <see cref="HiddenWearer"/> stands for an item merged onto him, as `follow-&gt;DrawModel( 0 )` answers.</summary>
    private bool HiddenWearerPlacement(int wearer, out PropTransform stands)
    {
        if (wearer == HiddenWearer && _frameProps.TryGetValue(wearer, out SceneProp? hidden))
        {
            ScenePose at = hidden.Pose;
            stands = new PropTransform(at.X, at.Y, at.Z, at.Pitch, at.Yaw, at.Roll, at.Scale);

            return true;
        }

        stands = default;

        return false;
    }

    /// <summary>
    /// The entity whose bones a prop takes, or null — <c>IsFollowingEntity</c> is <c>EF_BONEMERGE &amp;&amp; MOVETYPE_NONE &amp;&amp;
    /// GetMoveParent()</c>, so only a bone-merged one follows (B551).
    /// </summary>
    private AnimatingEntity? FollowOf(SceneProp prop) =>
        prop is { AttachedTo: { } wearer, BoneMerged: true } ? _entities.GetValueOrDefault(wearer) : null;

    /// <summary>Whether an entity's state was brought up to date in this bone frame at <see cref="_simulatedSeconds"/>.</summary>
    private bool StateIsCurrent(int entity) =>
        _stateFor.TryGetValue(entity, out (long Frame, long Seconds, int Sequence, float Phase) current) &&
        current.Frame == _boneFrames.Frame && current.Seconds == BitConverter.DoubleToInt64Bits(_simulatedSeconds);

    /// <summary>The deepest move-parent chain <see cref="PlaceChain"/> walks: far past any TF2 hierarchy, and a cycle's end.</summary>
    private const int MaxChainDepth = 32;

    /// <summary>Places every still-pending entity above <paramref name="prop"/>, top first, then <paramref name="prop"/>.</summary>
    /// <remarks>Bounded by <see cref="MaxChainDepth"/>, so a malformed parent cycle ends without recursing for ever.</remarks>
    private void PlaceChain(SceneProp prop, int depth = 0)
    {
        // Only through pending entities: one already placed had everything above it placed first.
        if (depth < MaxChainDepth && prop.AttachedTo is { } parent && _unplaced.Contains(parent) &&
            _propsByEntity.TryGetValue(parent, out SceneProp? above))
        {
            PlaceChain(above, depth + 1);
        }

        PlaceMoveChild(prop);
    }

    /// <summary>Composes a simulated move child's placement once a pass — at its turn, or when its own child asks first.</summary>
    /// <remarks>Taken off the set before composing, so a malformed cycle ends at the chain's own budget.</remarks>
    private void PlaceMoveChild(SceneProp prop)
    {
        if (_unplaced.Remove(prop.EntityIndex) &&
            _entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? animating) &&
            animating.Pose is SkeletonPose posed)
        {
            posed.EntityTransform = PlacementOf(prop);
        }
    }

    /// <summary>The placement half of <see cref="SimulatePass"/>: light points, parent and drawn placements, attachment.</summary>
    private void SettleEach(IReadOnlyList<SceneProp> props, double seconds)
    {
        foreach (SceneProp prop in props)
        {
            _lightPoints[prop.EntityIndex] = IlluminationPoint(prop, prop.Pose);

            ScenePose at = prop.Pose;

            PropTransform placed =
                new(at.X, at.Y, at.Z, at.Pitch, at.Yaw, at.Roll, at.Scale);

            // **Every entity, drawn or not, because a TRANSFORM is not a question about drawing**
            // (B231). `CalcAbsolutePosition` composes a child onto its parent's transform with no
            // reference to whether the parent is rendered — and on `cp_fulgur` the parent of every
            // gate is an invisible `func_door`, so the one map that matters here is the one that
            // includes entities nobody draws.
            _parentPlacements[prop.EntityIndex] = placed;

            // Recorded only for props that will actually be drawn, so "the wearer is not being
            // drawn" is answerable without depending on the draw loop's order — which is the whole
            // point of there no longer being one.
            //
            // **Kept SEPARATE from the map above, and the difference is Valve's.** A bone-merged
            // item follows `if ( baseDrawn )` — no wearer on screen, no hat — while a parented
            // entity follows its parent's transform regardless. Merging the two would either draw
            // hats on invisible players or delete props hung on invisible movers, and this project
            // has now done the second one for real.
            // The object's own resolution, so no path is hashed (finding 82); `Batches`' clamp, from the batches it holds.
            ResolvedModel model = ResolvedFor(prop);

            if (IsDrawable(prop.Kind) && model.Batches is { Count: > 0 } baked &&
                baked[Math.Clamp(
                    SelectWith(model.Frames, prop, CycleSecondsFrom?.Invoke(prop.Pose.AnimationJoinTick) ?? seconds).Frame,
                    0,
                    baked.Count - 1)].Count > 0)
            {
                _drawnPlacements[prop.EntityIndex] = placed;
            }

            if (!_entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? animating))
            {
                continue;
            }

            // **Followed only when bone-merged** — `IsFollowingEntity` is `EF_BONEMERGE && MOVETYPE_NONE && GetMoveParent()`
            // (the `IsFollowingEntity` note further down this file). A plain move child following its parent merged any bone it
            // shared by name and stood at the parent's attachment, not attachment × local (B551).
            // **No attachment step for a merged entity** (B69): `CalcAbsolutePosition` returns through `MoveToAimEnt`
            // (`c_baseentity.cpp:4387-4391`) before `GetParentToWorldTransform` (`:4330-4342`), the only reader of
            // `m_iParentAttachment`, so its placement is `ParentChain`'s aim-ent origin and nothing else.
            animating.Follows = FollowOf(prop);

            // A merge without fast-cull aligns its first merged bone at its own bone setup (B69); the provider answers null
            // for every other entity, so it is attached once per entity and asks the frame's prop each time.
            int entity = prop.EntityIndex;
            animating.MergeWithoutFastCull = prop is { BoneMerged: true, BoneMergeFastCull: false };
            animating.MergedBoneLocal ??= bone => MergedBoneLocal(entity, bone);
        }
    }

    /// <summary>What each entity's next build blends, as this frame's simulate left it (finding 102).</summary>
    private readonly Dictionary<int, PendingBlend> _pendingBlends = [];

    /// <summary>The entity's pending blend, made once with the hook that builds it on the entity's next bone setup.</summary>
    private PendingBlend PendingFor(int entityIndex, AnimatingEntity animating)
    {
        if (!_pendingBlends.TryGetValue(entityIndex, out PendingBlend? pending) || pending.Entity != animating)
        {
            // A replaced entity lets go of its hook, so it does not hold the old frame's prop, model and pending alive.
            if (pending is not null)
            {
                pending.Entity.BeforeBuild = null;
            }

            pending = new PendingBlend(animating);
            PendingBlend made = pending;
            animating.BeforeBuild = () => BuildBlend(made);
            _pendingBlends[entityIndex] = pending;
        }

        return pending;
    }

    /// <summary>`StandardBlendingRules`' inputs for one entity, in its order (`c_baseanimating.cpp:1986-1996`), once a frame.</summary>
    private void BuildBlend(PendingBlend pending)
    {
        if (!pending.Ready || pending.Entity.Pose is not SkeletonPose posed)
        {
            return;
        }

        // Stryker disable once Boolean : an equivalent mutant for the picture — a second build in the frame rebuilds the same
        // inputs into the same list; the flag saves the work (only `LayersFor`'s B350 substitution counter would count twice).
        pending.Ready = false;

        (SceneProp prop, PropModels.SkinnedModel skinned, int sequence, float phase, float[] poseValues, double seconds) =
            (pending.Prop!, pending.Skinned!, pending.Sequence, pending.Phase, pending.Parameters!, pending.Seconds);

        // **`AddLocalLayers` FIRST, at weight one** (`bone_setup.cpp:2439`), into the skeleton's own list (B574).
        List<PoseLayer> composed = posed.Layers as List<PoseLayer> ?? [];
        composed.Clear();

        // **A static prop runs none of this** (B560, D255): its draw (`engine.dll` `0x1800f1bd0`) has no `AccumulatePose`,
        // so no autolayer, transition, wire layer, autoplay sequence or IK rule moves it with the clock.
        // A static prop's draw composes no `SlerpBones` either, so its sequence is the sample as it stands (D255, B740).
        posed.SequenceBlend = pending.Still ? null : skinned.SequenceBlendOf;

        if (pending.Still)
        {
            posed.BaseNested = 0;
            posed.BaseLocal = 0;
            posed.Layers = composed;
            List<(StudioIkRule, Vector3, Quaternion, float)> none = ReusedIkErrors(posed);
            none.Clear();
            posed.IkErrors = none;
            return;
        }

        // **`StandardBlendingRules` has run `SetSequence( 0 )` on a sequence the model lacks** (`c_baseanimating.cpp:1967-1970`),
        // here inside `SetupBones`: the client's `m_nSequence` is 0 from now until the wire sends another (B876 session 5g).
        if (sequence != prop.Pose.Sequence)
        {
            _sequenceResets[prop.EntityIndex] = (prop.Pose.Sequence, seconds);
        }

        // **`MaintainSequenceTransitions`, here and only here** (B880): `StandardBlendingRules` calls it inside `SetupBones`
        // (`c_baseanimating.cpp:1990`, after the `SetSequence( 0 )` above at `:1967-1970`), so the queue is compared and
        // stamped at each setup, not each simulated frame.
        TransitionsFor(prop, skinned, sequence, phase, seconds, pending.Transitions);

        AutoLayersFor(skinned, sequence, phase, 1f, poseValues, local: true, LayerDepth, seconds, composed);

        // Those are the main sequence's `pos2` pass, which its own blend weighs when it is not a copy (B740).
        posed.BaseLocal = composed.Count;

        // **Then `AddSequenceLayers` for the main sequence, before the transitions** (`:2449`).
        AutoLayersFor(skinned, sequence, phase, 1f, poseValues, local: false, LayerDepth, seconds, composed);

        // **The main sequence's bracket closes here, after its own autolayers** (B625): `SolveSequenceLocks` is
        // `AccumulatePose`'s last step (`:2451-2454`), after both passes above.
        posed.BaseNested = composed.Count;

        // **Each fading sequence is an `AccumulatePose` of its own** (`c_baseanimating.cpp:1863`), so its autolayers — a
        // run's aim matrices — fade out with it (B624).
        foreach (FadingRoot fading in pending.Transitions)
        {
            AccumulatePose(
                skinned, fading.Sequence, fading.Cycle, fading.Weight, poseValues, LayerDepth, seconds, composed);
        }

        // Gesture and scene layers step `frametime`: the run clock (B880 review 14, item 5; `RunSeconds`).
        LayersFor(prop, skinned, RunSeconds ?? seconds, poseValues, composed);

        // **`CalcAutoplaySequences` LAST of the three** (`c_baseanimating.cpp:1996`), B291.
        AutoplayFor(skinned, seconds, poseValues, composed);

        posed.Layers = composed;

        // **Every accumulated sequence contributes its IK rules, not just the main one** (B297).
        List<(StudioIkRule, Vector3, Quaternion, float)> asked = ReusedIkErrors(posed);

        // **The rules need the entity's `m_pIk`, which a scaled model does not have** (B623, `c_baseanimating.cpp:2946-2963`),
        // **and nor does a NextBot** (B739, `SchemaClasses.UsesNoIk`).
        // A ragdoll still gathers them (`AddDependencies` runs inside `StandardBlendingRules`); it is the SOLVE the engine
        // skips on one, which `SkeletonPose.IsRagdoll` holds (B616).
        if (!IsModelScaled(prop.Pose.Scale) && !prop.NoIk)
        {
            IkFor(skinned, sequence, phase, 1f, poseValues, asked);

            foreach (PoseLayer layer in composed)
            {
                // The layer's cycle as it is, as the main sequence's `phase` is: `IkFor` takes `AddDependencies`' own
                // range rule (`bone_setup.cpp:3276-3287`). Until B742 a layer held a frame, divided back out here.
                IkFor(skinned, layer.Sequence, layer.Cycle, layer.Weight, poseValues, asked);
            }
        }

        posed.IkErrors = asked;

        // **`CTFMinigun::StandardBlendingRules`, which overwrites one bone after everything else** (B347): the barrel's angle
        // is not on the wire — the client integrates it from `m_iWeaponState` alone. **Here, at the setup, and only for an
        // entity whose bones are set up** (B876 review 7 A): `UpdateBarrelMovement` runs from `StandardBlendingRules`
        // (`tf_weapon_minigun.cpp:1068-1074`), inside `SetupBones`, so a culled minigun's barrel neither winds nor turns.
        SpinBarrel(prop, skinned, posed);
    }

    /// <summary>
    /// Whether this frame's setup of the entity can write what a checkpoint keeps of the draw (D272): <see cref="BuildBlend"/>'s
    /// own guards — a sequence reset where the sequence posed is not the wire's, a barrel's spin where <see cref="SpinBarrel"/>
    /// finds a minigun state and a `barrel` bone. A light tick under the demo's camera sets up only these (B876 fix 8c item 1).
    /// </summary>
    private bool WritesDrawnState(PendingBlend pending) =>
        pending is { Ready: true, Still: false, Prop: { } prop, Skinned: { } skinned } &&
        (pending.Sequence != prop.Pose.Sequence ||
            (prop.Pose.MinigunState is not null && BoneNamed(skinned, prop.ModelPath, "barrel") >= 0));
}

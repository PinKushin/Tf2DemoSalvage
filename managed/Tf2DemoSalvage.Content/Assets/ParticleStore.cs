using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// The live particles of one system, in the attributes Valve's own header names (B373).
/// </summary>
/// <remarks>
/// **The attribute set is READ FROM SOURCE, not invented**
/// (<c>src/public/particles/particles.h:62</c>). Only the ones the operators this project
/// implements actually touch are stored; the header declares thirty-two, and carrying all of them
/// would be inventing state nothing writes.
///
/// <code>
/// DEFPARTICLE_ATTRIBUTE( XYZ, 0 );            // required
/// DEFPARTICLE_ATTRIBUTE( LIFE_DURATION, 1 );  // particle lifetime (duration) of particle
/// DEFPARTICLE_ATTRIBUTE( PREV_XYZ, 2 );       // prev coordinates for verlet integration
/// DEFPARTICLE_ATTRIBUTE( RADIUS, 3 );
/// DEFPARTICLE_ATTRIBUTE( ROTATION, 4 );
/// DEFPARTICLE_ATTRIBUTE( TINT_RGB, 6 );
/// DEFPARTICLE_ATTRIBUTE( ALPHA, 7 );
/// DEFPARTICLE_ATTRIBUTE( CREATION_TIME, 8 );  // relative to particle system creation
/// DEFPARTICLE_ATTRIBUTE( SEQUENCE_NUMBER, 9 );// which animation sequence this particle uses
/// DEFPARTICLE_ATTRIBUTE( PARTICLE_ID, 11 );   // unique particle identifier
/// </code>
///
/// **`PREV_XYZ` existing at all is what fixes the integrator**: the header says it is there "for
/// verlet integration", so a particle carries where it WAS rather than how fast it is going, and an
/// Euler integrator would be a different simulation wearing the same parameters.
///
/// **Parallel arrays rather than a particle struct**, which is the engine's own shape — it keeps
/// attributes in SIMD-aligned streams and an operator declares which it reads and writes
/// (<c>GetReadAttributes</c>, <c>GetWrittenAttributes</c>). An operator here touches one attribute
/// across every particle, for the same reason.
///
/// **The streams are internal rather than public**, so an operator in this assembly writes them
/// directly and nothing outside can resize one out from under the others — parallel arrays have one
/// invariant and it is that they are the same length, so <see cref="Grow"/>, <see cref="Add"/> and
/// <see cref="Reap"/> must each touch every one. A stream added to two of the three is the failure
/// this shape invites, and it shows up as one particle wearing another's attribute.
/// </remarks>
public sealed class ParticleStore
{
    /// <summary><c>m_MinBounds</c> and <c>m_MaxBounds</c>, as the collection's last simulation left them (`ParticleEffect.KeepBounds`); 0 to 0 before one.</summary>
    public (Vector3 Min, Vector3 Max) Bounds { get; internal set; }

    /// <summary>Where each particle is — <c>XYZ</c>.</summary>
    internal Vector3[] Position = new Vector3[Initial];

    /// <summary>Where each was last step — <c>PREV_XYZ</c>, for Verlet integration.</summary>
    internal Vector3[] Previous = new Vector3[Initial];

    /// <summary>How long each lives, in seconds — <c>LIFE_DURATION</c>.</summary>
    internal float[] Lifetime = new float[Initial];

    /// <summary>When each was born, relative to the system — <c>CREATION_TIME</c>.</summary>
    internal float[] Born = new float[Initial];

    /// <summary>Each particle's radius — <c>RADIUS</c>.</summary>
    internal float[] Radius = new float[Initial];

    /// <summary>Each particle's radius AT SPAWN, which is a separate attribute the engine reads.</summary>
    /// <remarks>
    /// **`GetReadInitialAttributes` is why this exists** — `particles.h:602`, *"Used when an
    /// operator needs to read the attributes of a particle at spawn time"*. An operator that scales
    /// a radius across a life must read the spawn value and WRITE the current one; reading the
    /// current one and writing it back compounds every step.
    ///
    /// **Measured, and it is why this field was added rather than assumed**: running the real
    /// `rockettrail` definition for twenty steps took a particle's radius to **265** because
    /// `Radius Scale` multiplied its own output. A one-step unit test cannot see that, and the
    /// end-to-end run over Valve's own file did
    /// (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
    /// </remarks>
    internal float[] RadiusAtBirth = new float[Initial];

    /// <summary>Each particle's tint, 0..255 per channel — <c>TINT_RGB</c>.</summary>
    internal Vector3[] Tint = new Vector3[Initial];

    /// <summary>Each particle's tint at spawn, for the same reason as <see cref="RadiusAtBirth"/>.</summary>
    internal Vector3[] TintAtBirth = new Vector3[Initial];

    /// <summary>Each particle's alpha, 0..1 — <c>ALPHA</c>.</summary>
    internal float[] Alpha = new float[Initial];

    /// <summary>Each particle's alpha at spawn, for the same reason as <see cref="RadiusAtBirth"/>.</summary>
    /// <remarks>
    /// **`Alpha Fade and Decay` SCALES this rather than replacing it**, and the file is what settles
    /// that: `rockettrail` declares `Alpha Random` with `alpha_min 96` and `alpha_max 128` (of 255)
    /// and the operator declares `start_alpha 1`. Read as an absolute, the operator overwrites the
    /// initializer on the first frame and `Alpha Random` could never do anything at all — a
    /// parameter TF2 ships on this effect and every other. Read as a scale, both mean something and
    /// a trail peaks near 0.44 rather than at 1.0.
    ///
    /// **What it looked like while this was missing:** the trail drew at full opacity, so
    /// `smokelit`'s own saturated texture came through at full strength as coloured noise instead of
    /// a faint wash. Alpha was the reason, not the sheet (B373).
    /// </remarks>
    internal float[] AlphaAtBirth = new float[Initial];

    /// <summary>What the renderers multiply <see cref="Alpha"/> by, 1 unless written — <c>ALPHA2</c>, attribute 16 (B1040); and what it was at spawn.</summary>
    internal float[] SecondAlpha = new float[Initial], SecondAlphaAtBirth = new float[Initial];

    /// <summary>Each particle's rotation, in radians — <c>ROTATION</c>.</summary>
    internal float[] Rotation = new float[Initial];

    /// <summary>Which sheet sequence each particle plays — <c>SEQUENCE_NUMBER</c>.</summary>
    /// <remarks>
    /// **Per particle and not per system**, which is the whole reason the attribute exists
    /// (`particles.h:90`). `rockettrail` carries a `Sequence Random` initializer with
    /// `sequence_min = 0` and `sequence_max = 3`, and `smokelit`'s sheet declares four sequences
    /// that are DIFFERENT PERMUTATIONS of the same five tiles — so neighbouring puffs of one trail
    /// animate out of step. Holding this on the system instead would put every particle on the same
    /// frame and make a trail pulse in unison. **A float, as the engine keeps it**: a remap writes it (B984).
    /// </remarks>
    internal float[] Sequence = new float[Initial];

    /// <summary>The second sequence a `$dualsequence` card plays over the first — <c>SEQUENCE_NUMBER1</c>, attribute 13 (B984).</summary>
    internal int[] SecondSequence = new int[Initial];

    /// <summary>Which second sequence a particle plays.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its number.</returns>
    public int SecondSequenceOf(int index) => SecondSequence[index];

    /// <summary>Each particle's own id — <c>PARTICLE_ID</c>.</summary>
    /// <remarks>
    /// **Not the index, because the index is reused.** <see cref="Reap"/> swaps the last particle
    /// into a dead one's slot, so an index identifies a SLOT and not a particle. Every draw an
    /// initializer makes is keyed on this id (<see cref="ParticleRandom"/>), so keying them on the
    /// index would hand a new particle the dead one's lifetime and sequence — and the trail would
    /// visibly repeat itself as it churned.
    /// </remarks>
    internal int[] Id = new int[Initial];

    /// <summary>How long each particle's trail is, in seconds of travel — <c>TRAIL_LENGTH</c>, attribute 10.</summary>
    /// <remarks>
    /// **Read by `render_sprite_trail` and nothing else**: its length is speed × this, clamped (B415). Its default is
    /// <see cref="DefaultTrailLength"/>.
    /// </remarks>
    internal float[] TrailLength = new float[Initial];

    /// <summary>Attribute 21, the control point each was given by `Assign target CP`; 0 for a system without it (B1023).</summary>
    internal int[] Target = new int[Initial];

    /// <summary>What <c>TRAIL_LENGTH</c> is when no initializer writes it.</summary>
    /// <remarks>
    /// **Read out of the collection's own init in `client.dll`, not assumed.** `FUN_107a0870` fills the per-attribute
    /// constant block, 0x30 bytes an attribute, and writes four lanes of <c>0x3dcccccd</c> — 0.1f — at
    /// <c>+0x1e0</c>, which is <c>10 × 0x30</c>. Its neighbours check the layout: <c>9 × 0x30</c> takes the definition's
    /// constant sequence number and <c>11 × 0x30</c> (<c>PARTICLE_ID</c>) takes zero.
    ///
    /// **It matters for every rocket**: `rockettrail_burst` draws with `render_sprite_trail` and declares no
    /// `Trail Length Random`, so its length is this and nothing else.
    /// </remarks>
    public const float DefaultTrailLength = 0.1f;

    /// <summary>`HITBOX_INDEX` (14): which of its control point's entity's hitboxes a particle was born on (B538).</summary>
    internal int[] HitboxIndex = new int[Initial];

    /// <summary>`HITBOX_RELATIVE_XYZ` (15): where in that box, each axis 0 at its least corner and 1 at its greatest.</summary>
    internal Vector3[] HitboxRelative = new Vector3[Initial];

    /// <summary>How many particles the streams start with.</summary>
    private const int Initial = 64;

    /// <summary>What the next particle's id will be, which never goes backwards.</summary>
    private int _next;

    /// <summary>How many particles are alive.</summary>
    public int Count { get; private set; }

    /// <summary>The collection's <c>m_nRandomSeed</c>, which every draw's index starts from (B469).</summary>
    public int Seed { get; init; }

    /// <summary>How many draws the collection has made — `m_nRandomQueryCount` (+0x2740), 0 from the constructor (B495).</summary>
    public int Queries { get; private set; }

    /// <summary>`m_nRandomQueryCount++`: the next draw's sample id, which <see cref="ParticleRandom"/> adds the seed to.</summary>
    /// <returns>The count before it advances.</returns>
    /// <remarks>
    /// **Per collection and part of its state**, so a collection replayed from its start, as a seek does, draws the same
    /// numbers in the same order.
    /// </remarks>
    public int Query() => Queries++;

    /// <summary>How long the system has been running, in seconds.</summary>
    public float Age { get; private set; }

    /// <summary>Each particle's turn, in radians a second — <c>ROTATION_SPEED</c>, attribute 5 (B984).</summary>
    internal float[] RotationSpeed = new float[Initial];

    /// <summary>Each particle's card turned about its own upright, in radians — <c>YAW</c>, attribute 12 (B984).</summary>
    internal float[] Yaw = new float[Initial];

    /// <summary>Which control point `Color Random` last asked the light at (+0x6c), −1 for none, and what it was, 0..255 (+0x70) (B984).</summary>
    internal int LitPoint { get; set; } = -1;

    /// <summary>The light <see cref="LitPoint"/> was asked for; a child asking at the same point takes its parent's.</summary>
    internal Vector3 LitColor { get; set; }

    /// <summary>The planes `Collision via traces` keeps for a collection and its children, by mode (+0x2290) (B984).</summary>
    internal Dictionary<int, CollisionPlanes> CollisionCache { get; } = [];

    /// <summary>The life, turning speed and trail length each had at spawn, for a remap that scales them (B984).</summary>
    internal float[] LifetimeAtBirth = new float[Initial], RotationSpeedAtBirth = new float[Initial], TrailLengthAtBirth = new float[Initial];

    /// <summary>What the definition's forces add to each particle this step, for `Movement Basic` (<see cref="ParticleForces"/>); no attribute.</summary>
    internal Vector3[] Force = [];

    /// <summary>Whether <see cref="Force"/> holds this step's forces.</summary>
    internal bool Forced { get; private set; }

    /// <summary>Zeroes the forces, before they are summed.</summary>
    /// <param name="any">Whether the definition has any.</param>
    internal void ClearForces(bool any)
    {
        Forced = any;

        if (!any)
        {
            return;
        }

        if (Force.Length < Count)
        {
            Force = new Vector3[Position.Length];
        }

        Array.Clear(Force, 0, Count);
    }

    /// <summary>`m_nOperatorRandomSampleOffset` (+0x2748): 17 on for each operator a step has run, so two draw apart (B971).</summary>
    internal int OperatorDraws { get; set; }

    /// <summary>The strength the running operator is given: how far into or out of its own window the collection is (B971).</summary>
    internal float Strength { get; set; } = 1f;

    /// <summary>A particle's own draw for the running operator, the same on every step.</summary>
    internal float OperatorDraw(int index, int entry = 0) => ParticleRandom.Sample(Seed, Id[index], OperatorDraws + entry);

    /// <summary>How long the last step was, in seconds — the collection's <c>m_flDt</c>.</summary>
    /// <remarks>
    /// **A trail's length is a SPEED times a time, and under Verlet the speed is <c>(XYZ − PREV_XYZ) / dt</c>.**
    /// `render_sprite_trail` reads <c>m_flDt</c> at <c>+0x2c</c> on the collection and takes <c>1 / dt</c>, or 1 when
    /// it is zero — so the last step's length has to be carried, not recomputed from anything.
    /// </remarks>
    public float LastStep { get; private set; }

    /// <summary>Where one particle is.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its position.</returns>
    public Vector3 PositionOf(int index) => Position[index];

    /// <summary>Where one particle was a step ago — <c>PREV_XYZ</c>.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its previous position.</returns>
    public Vector3 PreviousOf(int index) => Previous[index];

    /// <summary>How long one particle's trail is, in seconds of travel.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its <c>TRAIL_LENGTH</c>.</returns>
    public float TrailLengthOf(int index) => TrailLength[index];

    /// <summary>Places one particle, and where it was a step ago.</summary>
    /// <param name="index">Which particle.</param>
    /// <param name="position">Where it is.</param>
    /// <param name="previous">Where it was — which, under Verlet, is how its velocity is stated.</param>
    /// <remarks>A writer for the reason <see cref="Fade"/> is one: the streams are internal to this assembly.</remarks>
    public void Move(int index, Vector3 position, Vector3 previous)
    {
        Position[index] = position;
        Previous[index] = previous;
    }

    /// <summary>Sets one particle's trail length.</summary>
    /// <param name="index">Which particle.</param>
    /// <param name="seconds">Its <c>TRAIL_LENGTH</c>, in seconds of travel.</param>
    public void Stretch(int index, float seconds) => TrailLength[index] = seconds;

    /// <summary>How large one particle is.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its radius.</returns>
    public float RadiusOf(int index) => Radius[index];

    /// <summary>One particle's tint, 0..255 per channel.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its colour.</returns>
    public Vector3 TintOf(int index) => Tint[index];

    /// <summary>How opaque one particle is.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its alpha, 0..1.</returns>
    public float AlphaOf(int index) => Alpha[index];

    /// <summary>
    /// `ParticleRenderData_t::m_nAlpha`, what a card or a trail is drawn at: `ALPHA` times `ALPHA2` as a byte (`particles.h:944`, B1040).
    /// </summary>
    /// <param name="index">Which particle.</param>
    /// <returns>It, 0..1 in steps of a 255th.</returns>
    /// <remarks>
    /// `s_GenerateData` (`particle_sort.obj`) multiplies by 255, adds 2²³ and keeps the lowest byte. So it rounds, and **past 1 it starts again
    /// from 0**: nothing clamps an `ALPHA2` that an oscillation takes there, and it flickers.
    /// </remarks>
    public float DrawnAlphaOf(int index) =>
        (BitConverter.SingleToInt32Bits((Alpha[index] * SecondAlpha[index] * 255f) + 8388608f) & 0xFF) / 255f;

    /// <summary>How long one particle lives.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its duration in seconds.</returns>
    public float LifetimeOf(int index) => Lifetime[index];

    /// <summary>Sets one particle's radius, and the spawn radius operators scale from.</summary>
    /// <param name="index">Which particle.</param>
    /// <param name="radius">Its radius.</param>
    /// <remarks>
    /// **Both, because a spawn value that disagrees with the current one is the compounding bug in
    /// waiting.** `Radius Scale` reads <c>RadiusAtBirth</c>; setting only the current radius would
    /// have it scale from a stale 1 and undo this on the first step.
    /// </remarks>
    public void Resize(int index, float radius)
    {
        Radius[index] = radius;
        RadiusAtBirth[index] = radius;
    }

    /// <summary>Sets one particle's opacity.</summary>
    /// <param name="index">Which particle.</param>
    /// <param name="alpha">Its alpha, 0..1.</param>
    /// <remarks>
    /// **A writer, because the streams are internal and a caller outside this assembly cannot
    /// reach them.** An operator writes `Alpha` directly; anything else — a test placing a state,
    /// a renderer fading a system out — goes through here, so the streams keep their one invariant
    /// of being the same length.
    /// </remarks>
    public void Fade(int index, float alpha) => Alpha[index] = alpha;

    /// <summary>Sets one particle's tint, and the spawn tint operators fade from — a writer as <see cref="Fade"/> is.</summary>
    /// <param name="index">Which particle.</param>
    /// <param name="tint">Its colour, 0..255 a channel.</param>
    public void Colour(int index, Vector3 tint)
    {
        Tint[index] = tint;
        TintAtBirth[index] = tint;
    }

    /// <summary>Puts one particle on a sheet sequence.</summary>
    /// <param name="index">Which particle.</param>
    /// <param name="sequence">Which sequence it plays.</param>
    /// <remarks>
    /// **A writer for the same reason <see cref="Fade"/> is one** — the streams are internal, so a
    /// caller outside this assembly cannot set an attribute without one. `Sequence Random` writes it
    /// through <c>ParticleSystems.Spawn</c>, which is in here and touches the array directly.
    /// </remarks>
    public void PlaySequence(int index, int sequence) => Sequence[index] = sequence;

    /// <summary>Adds one particle, with defaults an initializer then overwrites.</summary>
    /// <param name="at">Where it is born.</param>
    /// <param name="lives">How long it lives, in seconds.</param>
    /// <param name="born">
    /// Its <c>CREATION_TIME</c>, which the EMITTER decides (B470), or null for now. A continuous emitter spreads its
    /// particles across the step and a burst dates them all to its start time, so "now" is right only for the last.
    /// </param>
    /// <returns>Its index.</returns>
    /// <remarks>
    /// **Born with <c>Previous</c> equal to <c>Position</c>, which is zero velocity under Verlet.**
    /// An initializer that gives a particle speed does it by moving <c>Previous</c> backwards,
    /// which is the only way to express a velocity in a scheme that stores none.
    /// </remarks>
    public int Add(Vector3 at, float lives, float? born = null)
    {
        if (Count == Position.Length)
        {
            Grow();
        }

        Position[Count] = at;
        Previous[Count] = at;
        Lifetime[Count] = lives;
        Born[Count] = born ?? Age;
        Radius[Count] = 1f;
        Tint[Count] = new Vector3(255f, 255f, 255f);
        Alpha[Count] = 1f;
        SecondAlpha[Count] = 1f;
        Rotation[Count] = 0f;
        RotationSpeed[Count] = 0f;
        Yaw[Count] = 0f;
        Sequence[Count] = 0;
        SecondSequence[Count] = 0;
        TrailLength[Count] = DefaultTrailLength;
        Target[Count] = 0;
        HitboxIndex[Count] = 0;
        HitboxRelative[Count] = Vector3.Zero;
        Id[Count] = _next++;
        KeepBirth(Count);

        return Count++;
    }

    /// <summary>Which sheet sequence a particle plays.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its sequence number.</returns>
    public int SequenceOf(int index) => (int)Sequence[index];

    /// <summary>How far one particle's card is turned, in radians.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its rotation.</returns>
    public float RotationOf(int index) => Rotation[index];

    /// <summary>`C_OP_RenderScreenVelocityRotate::Render`: sets every rotation to the way the particle crossed the screen this step (B984).</summary>
    /// <param name="right">The view's right.</param>
    /// <param name="up">The view's up.</param>
    /// <param name="offset">"forward_angle", in radians, added to `atan2` of the two.</param>
    public void TurnAcrossTheScreen(Vector3 right, Vector3 up, float offset)
    {
        for (int index = 0; index < Count; index++)
        {
            Vector3 moved = Position[index] - Previous[index];

            Rotation[index] = MathF.Atan2(Vector3.Dot(moved, up), Vector3.Dot(moved, right)) + offset;
        }
    }

    /// <summary>How far one particle's card is turned about its own upright, in radians.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its yaw.</returns>
    public float YawOf(int index) => Yaw[index];

    /// <summary>A particle's own id, which no later particle reuses.</summary>
    /// <param name="index">Which slot it is in.</param>
    /// <returns>Its id.</returns>
    public int IdOf(int index) => Id[index];

    /// <summary>How long a particle has been alive, in seconds.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>Its age.</returns>
    /// <remarks>
    /// **Seconds, not a fraction, because the sheet animation is clocked in seconds.**
    /// `render_animated_sprites` on `rockettrail` sets `use animation rate as FPS`, so the frame is
    /// `age × rate` and <see cref="Through"/> cannot answer it — a fraction has no idea how long the
    /// life it is a fraction OF was.
    /// </remarks>
    public float AgeOf(int index) => Age - Born[index];

    /// <summary>How far through its life a particle is, 0 at birth and 1 at death.</summary>
    /// <param name="index">Which particle.</param>
    /// <returns>The fraction, which may exceed 1 for one due to be removed.</returns>
    /// <remarks>
    /// **Every fade operator is written against this fraction rather than against seconds**, which
    /// is why a fade parameter is a 0..1 number rather than a duration.
    /// </remarks>
    public float Through(int index) =>
        index < 0 || index >= Count || Lifetime[index] <= 0f
            ? 1f
            : (Age - Born[index]) / Lifetime[index];

    /// <summary>Advances the clock without moving anything.</summary>
    /// <param name="seconds">How long a step is.</param>
    public void Tick(float seconds)
    {
        Age += seconds;
        LastStep = seconds;
        Steps++;
    }

    /// <summary>Sets the clock back, as `C_OP_ContinuousEmitter::SkipToTime` sets `m_flCurTime` before re-simulating.</summary>
    /// <param name="age">The time to set it to.</param>
    public void RewindTo(float age) => Age = age;

    /// <summary>The collection's `m_flPreviousDt`, which the integrator and the velocity initializers scale by (B494).</summary>
    /// <remarks>
    /// **Not the sub-step before this one.** The constructor and `SimulateFirstFrame` store 0.05 (`0x3d4ccccd` at +0x40),
    /// and `Simulate` stores the call's WHOLE `dt` once its sub-steps and children are done (`particles.obj`). So every
    /// sub-step of a call reads the previous call's length, and the first call reads a twentieth.
    /// </remarks>
    public float PreviousStep { get; private set; } = FirstPreviousStep;

    /// <summary>`m_flPreviousDt` before any call, `0x3d4ccccd`.</summary>
    public const float FirstPreviousStep = 0.05f;

    /// <summary>Records a finished `Simulate` call's whole length as `m_flPreviousDt`.</summary>
    /// <param name="seconds">The call's `dt`.</param>
    public void EndCall(float seconds) => PreviousStep = seconds;

    /// <summary>How many steps the clock has taken, which keys a draw the engine makes afresh every frame.</summary>
    public int Steps { get; private set; }

    /// <summary>Removes every particle that has outlived its duration.</summary>
    /// <returns>How many were removed.</returns>
    public int Reap()
    {
        for (int index = 0; index < Count; index++)
        {
            if (Age - Born[index] >= Lifetime[index])
            {
                Kill(index);
            }
        }

        return ApplyKills();
    }

    /// <summary>`m_nNumParticlesToKill`'s list: the particles this operator ends, in rising order.</summary>
    private readonly List<int> _kills = [];

    /// <summary>
    /// Whether removing keeps the others in the order they were born, which a rope is strung in —
    /// `C_OP_RenderRope::RequiresOrderInvariance`, the collection's +0x6a.
    /// </summary>
    internal bool KeepsOrder { get; init; }

    /// <summary>Puts one particle on the kill list; call in rising order, then <see cref="ApplyKills"/>.</summary>
    /// <param name="index">Which particle.</param>
    internal void Kill(int index) => _kills.Add(index);

    /// <summary>`CParticleCollection::ApplyKillList` (`particles.obj`, B984).</summary>
    /// <returns>How many were removed.</returns>
    /// <remarks>
    /// Ordered, the living close up. Otherwise each dead one, from the first, takes the last LIVING particle: the dead at the
    /// end are dropped before one is moved.
    /// </remarks>
    internal int ApplyKills()
    {
        int removed = _kills.Count;

        if (removed == 0)
        {
            return 0;
        }

        if (KeepsOrder)
        {
            int next = 0;
            int to = 0;

            for (int from = 0; from < Count; from++)
            {
                if (next < removed && _kills[next] == from)
                {
                    next++;
                }
                else
                {
                    Copy(from, to++);
                }
            }

            Count = to;
        }
        else
        {
            int left = removed;

            for (int at = 0; at < left; at++)
            {
                while (left - 1 > at && _kills[left - 1] == Count - 1)
                {
                    left--;
                    Count--;
                }

                Count--;
                Copy(Count, _kills[at]);
            }
        }

        _kills.Clear();

        return removed;
    }

    /// <summary>`MoveParticle`: one particle's every attribute, over another's.</summary>
    private void Copy(int from, int to)
    {
        if (from == to)
        {
            return;
        }

        Position[to] = Position[from];
        Previous[to] = Previous[from];
        Lifetime[to] = Lifetime[from];
        LifetimeAtBirth[to] = LifetimeAtBirth[from];
        Born[to] = Born[from];
        Radius[to] = Radius[from];
        RadiusAtBirth[to] = RadiusAtBirth[from];
        Tint[to] = Tint[from];
        TintAtBirth[to] = TintAtBirth[from];
        Alpha[to] = Alpha[from];
        AlphaAtBirth[to] = AlphaAtBirth[from];
        SecondAlpha[to] = SecondAlpha[from];
        SecondAlphaAtBirth[to] = SecondAlphaAtBirth[from];
        Rotation[to] = Rotation[from];
        RotationSpeed[to] = RotationSpeed[from];
        RotationSpeedAtBirth[to] = RotationSpeedAtBirth[from];
        Yaw[to] = Yaw[from];
        Sequence[to] = Sequence[from];
        SecondSequence[to] = SecondSequence[from];
        TrailLength[to] = TrailLength[from];
        Target[to] = Target[from];
        TrailLengthAtBirth[to] = TrailLengthAtBirth[from];
        HitboxIndex[to] = HitboxIndex[from];
        HitboxRelative[to] = HitboxRelative[from];
        Id[to] = Id[from];
    }

    /// <summary>`CopyInitialAttributeValues`: the values an operator scales from, once every initializer has run (`particles.h:1265`).</summary>
    /// <param name="index">Which particle.</param>
    internal void KeepBirth(int index)
    {
        LifetimeAtBirth[index] = Lifetime[index];
        RadiusAtBirth[index] = Radius[index];
        TintAtBirth[index] = Tint[index];
        AlphaAtBirth[index] = Alpha[index];
        SecondAlphaAtBirth[index] = SecondAlpha[index];
        RotationSpeedAtBirth[index] = RotationSpeed[index];
        TrailLengthAtBirth[index] = TrailLength[index];
    }

    /// <summary>Doubles every stream, keeping them the same length.</summary>
    private void Grow()
    {
        int size = Position.Length * 2;

        Array.Resize(ref Position, size);
        Array.Resize(ref Previous, size);
        Array.Resize(ref Lifetime, size);
        Array.Resize(ref LifetimeAtBirth, size);
        Array.Resize(ref RotationSpeedAtBirth, size);
        Array.Resize(ref TrailLengthAtBirth, size);
        Array.Resize(ref Born, size);
        Array.Resize(ref Radius, size);
        Array.Resize(ref RadiusAtBirth, size);
        Array.Resize(ref Tint, size);
        Array.Resize(ref TintAtBirth, size);
        Array.Resize(ref Alpha, size);
        Array.Resize(ref AlphaAtBirth, size);
        Array.Resize(ref SecondAlpha, size);
        Array.Resize(ref SecondAlphaAtBirth, size);
        Array.Resize(ref Rotation, size);
        Array.Resize(ref RotationSpeed, size);
        Array.Resize(ref Yaw, size);
        Array.Resize(ref Sequence, size);
        Array.Resize(ref SecondSequence, size);
        Array.Resize(ref TrailLength, size);
        Array.Resize(ref Target, size);
        Array.Resize(ref HitboxIndex, size);
        Array.Resize(ref HitboxRelative, size);
        Array.Resize(ref Id, size);
    }
}

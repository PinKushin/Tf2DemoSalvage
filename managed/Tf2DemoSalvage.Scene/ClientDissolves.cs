using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a `C_EntityDissolve` drew itself from in one frame: the boxes of what it dissolves, as they stood.</summary>
/// <param name="Tick">The frame.</param>
/// <param name="Entity">The index of what dissolves.</param>
/// <param name="Age">`gpGlobals->curtime - m_flStartTime`.</param>
/// <param name="Color">`m_vEffectColor`, 0 to 255.</param>
/// <param name="Origin">Where it stood.</param>
/// <param name="Boxes">Its hitbox set, on its bones.</param>
public sealed record DissolveDraw(int Tick, int Entity, float Age, Vector3 Color, Vector3 Origin, IReadOnlyList<ModelHitbox> Boxes);

/// <summary>
/// The dead a plasma weapon killed, who glow, blacken, float up and are gone, and those who burn to ash: the end of `C_TFRagdoll::ClientThink`
/// (`c_tf_player.cpp:1402-1507`) and `C_EntityDissolve` (`c_entitydissolve.cpp`), B1303.
/// </summary>
/// <remarks>
/// <code>
/// OnRenderStart (cdll_client_int.cpp:2194-2218)   ProcessOnDataChangedEvents makes the corpse; the thinks; PhysicsSimulate; then what is seen is drawn
/// C_TFRagdoll::ClientThink      whole and dissolving → at its first think DissolveEntity( this ) and everything it wears, and its sound
///                               whole and to be ash  → m_flTimeToDissolve, 0.5, runs out: EF_NODRAW, on what it wears too, and every effect of its
///                                                      but `drg_fiery_death` stopped at once
///                               in pieces, dissolving → 0.3 runs out: DissolveEntity( each piece ), its own effects stopped
/// C_EntityDissolve::ClientThink from the frame after, since a think asked for by a think waits (client_thinklist.cpp:107-114): the motion controller
///                               on each body; the color down to black in a second; the alpha out from 1.9 to 2; past 2, EF_NODRAW and StopEmission
/// DrawModel                     sparks and glows in each hitbox (<see cref="DissolveEffects"/>)
/// </code>
/// One who wears the Bombinomicon blows up in the middle of it and neither turns to ash nor leaves pieces that dissolve: the corpse feed's to time
/// (<see cref="CorpseFeed"/>, B1305).
/// </remarks>
public sealed class ClientDissolves
{
    /// <summary>`m_flTimeToDissolve` as it is made, for one in pieces (`c_tf_player.cpp:575`).</summary>
    private const float UntilPiecesDissolve = 0.3f;

    /// <summary>And of one to be ash (`:944`).</summary>
    private const float UntilAsh = 0.5f;

    /// <summary>How long what was drawn is kept: longer than any spark lives.</summary>
    private const float Kept = 1.1f;

    /// <summary>`TF_PARTICLE_WEAPON_BLUE_1` of 255 (`tf_weaponbase.h:256`).</summary>
    private static readonly Vector3 _blue = new Vector3(0.345f, 0.52f, 0.635f) * 255f;

    /// <summary>`TF_PARTICLE_WEAPON_RED_1` (`:258`).</summary>
    private static readonly Vector3 _red = new Vector3(0.72f, 0.22f, 0.23f) * 255f;

    private readonly List<Dissolve> _dissolving = [];
    private readonly List<(int Corpse, float Left)> _waiting = [];
    private readonly Dictionary<int, Look> _looks = [];
    private readonly List<DissolveDraw> _draws = [];
    private readonly List<int> _begun = [];
    private int _met;

    /// <summary>What was drawn of late, by frame.</summary>
    public IReadOnlyList<DissolveDraw> Draws => _draws;

    /// <summary>How many were drawn before the first of those, so that each has a number of its own.</summary>
    public int Dropped { get; private set; }

    /// <summary>The corpses that began to dissolve this frame, whole, by their place in the host's list: `EmitSound( "TFPlayer.Dissolve" )`.</summary>
    public IReadOnlyList<int> Begun => _begun;

    /// <summary>The pieces that began to this frame, whose own effects stop (`StopParticlesInvolving`, `c_tf_player.cpp:1501`).</summary>
    internal IReadOnlyList<int> Pieces => _pieces;

    private readonly List<int> _pieces = [];

    /// <summary>How many things dissolve now, a corpse and each thing it wears apart.</summary>
    public int Count => _dissolving.Count;

    /// <summary>`GetFadeInPercentage`: 1 at the very start, which only what is drawn in that frame sees (`c_entitydissolve.cpp:431-450`).</summary>
    internal static float FadeIn(float age) => age switch
    {
        < 0f => 0f,
        > 0f and < 1f => age,
        _ => 1f,
    };

    /// <summary>`GetModelFadeOutPercentage`, from 1.9 seconds to 2 (`:481-501`).</summary>
    internal static float ModelFadeOut(float age)
    {
        const float From = 1.9f, Length = 2f - From;
        float past = age - From;

        if (past <= 0f)
        {
            return 1f;
        }

        return past > Length ? 0f : 1f - (past / Length);
    }

    /// <summary>`GetFadeOutPercentage` at nothing: past two seconds, for its length is none (`:456-475`).</summary>
    internal static bool Over(float age) => age > 2f;

    /// <summary>When an entity was hidden, for good, and whether as ash, whose own effects go at once but for the ash; null for one that was not.</summary>
    /// <param name="entity">The index it is drawn under.</param>
    /// <returns>It.</returns>
    public (int Tick, bool Ash)? HiddenAt(int entity) =>
        _looks.TryGetValue(entity, out Look look) && look.Since is { } since ? (since, look.Ash) : null;

    /// <summary>Gives a frame's props the color and the alpha their dissolve left them at, and hides those that are gone.</summary>
    /// <param name="props">The props.</param>
    public void Dress(IList<SceneProp> props)
    {
        ArgumentNullException.ThrowIfNull(props);

        for (int at = _looks.Count > 0 ? props.Count - 1 : -1; at >= 0; at--)
        {
            SceneProp prop = props[at];

            // One hidden already stays so: the recorder's own head before his death cam (`RagdollProps`).
            if (!_looks.TryGetValue(prop.EntityIndex, out Look look) || prop.Pose.RenderMode == RenderModes.None)
            {
                continue;
            }

            // Hidden and not taken out: `EF_NODRAW` leaves the entity, and the ash follows it. It casts none either (`c_baseanimating.cpp:826`).
            props[at] = prop with
            {
                Pose = look.Since is null
                    ? prop.Pose with { RenderMode = RenderModes.TransColor, RenderColor = look.Color, RenderAlpha = look.Alpha }
                    : prop.Pose with { RenderMode = RenderModes.None, NoShadow = true },
            };
        }
    }

    /// <summary>Forgets all, for a new environment.</summary>
    internal void Clear()
    {
        _dissolving.Clear();
        _waiting.Clear();
        _looks.Clear();
        Dropped += _draws.Count;
        _draws.Clear();
        _met = 0;
    }

    /// <summary>A new frame: none has begun.</summary>
    internal void Begin()
    {
        _begun.Clear();
        _pieces.Clear();
    }

    /// <summary>What every controller asks: they differ in nothing, and the pull is asked at every step.</summary>
    private readonly DissolveMotion _motion = new();

    /// <summary>The thinks.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="corpses">The host's dead.</param>
    /// <param name="bodies">Their bodies.</param>
    /// <param name="gravity">`GetCurrentGravity()`.</param>
    internal void Think(PhysicsFrame frame, IReadOnlyList<SceneRagdoll> corpses, ClientCorpses bodies, float gravity)
    {
        _motion.Gravity = gravity;

        for (int index = _dissolving.Count - 1; index >= 0; index--)
        {
            if (!Think(frame, _dissolving[index], corpses, bodies))
            {
                _dissolving.RemoveAt(index);
            }
        }

        for (; _met < bodies.Outfits.Count; _met++)
        {
            SceneRagdoll corpse = corpses[_met];

            // As the bodies' own rule: one released before its event ran, or before a level's first frame, was never made (`ClientCorpses.Arrive`).
            if (corpse.LastTick < Math.Max(corpse.FirstTick, frame.Tick))
            {
                continue;
            }

            if (corpse.Dissolves && !corpse.Gib)
            {
                _begun.Add(_met);

                foreach (int entity in Whole(_met, bodies))
                {
                    Begin(frame, corpses, _met, entity);
                }
            }
            else if (!corpse.Bombinomicon && (corpse.Dissolves || (corpse.Ash && !corpse.Gib)))
            {
                _waiting.Add((_met, corpse.Gib ? UntilPiecesDissolve : UntilAsh));
            }
        }

        for (int index = _waiting.Count - 1; index >= 0; index--)
        {
            (int at, float left) = _waiting[index];
            left -= frame.FrameTime;
            _waiting[index] = (at, left);

            if (left > 0f && corpses[at].LastTick >= frame.Tick)
            {
                continue;
            }

            _waiting.RemoveAt(index);

            if (left > 0f)
            {
                continue;
            }

            if (!corpses[at].Gib)
            {
                foreach (int entity in Whole(at, bodies))
                {
                    _looks[entity] = new Look(default, 0, frame.Tick, Ash: true);
                }

                continue;
            }

            // `m_hSpawnedGibs`: the pieces, and no hat among them (`c_tf_player.cpp:7488`, `:7506`).
            foreach (CorpseBody piece in bodies.Bodies.Values)
            {
                if (piece is { Gib: true, Wearable: false } && piece.Corpse == at)
                {
                    Begin(frame, corpses, at, piece.Entity);
                    _pieces.Add(piece.Entity);
                }
            }
        }
    }

    /// <summary>`DrawModel` of each, after the frame's step; none while the clock stands (`c_entitydissolve.cpp:586-588`).</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="bodies">The bodies.</param>
    /// <param name="posers">What poses them; null before the install, when nothing dissolves.</param>
    internal void Draw(PhysicsFrame frame, ClientCorpses bodies, CorpseBodies? posers)
    {
        int old = 0;

        while (old < _draws.Count && (frame.Tick - _draws[old].Tick) * frame.Interval > Kept)
        {
            old++;
        }

        _draws.RemoveRange(0, old);
        Dropped += old;

        if (posers is null || frame.FrameTime == 0f)
        {
            return;
        }

        foreach (Dissolve one in _dissolving)
        {
            // What a corpse wears is posed with it.
            if (!bodies.Bodies.TryGetValue(one.Entity, out CorpseBody? body))
            {
                continue;
            }

            foreach ((int entity, Vector3 origin, IReadOnlyList<ModelHitbox> boxes) in posers.Boxes(
                         body, body.Gib ? [] : bodies.Outfits[one.Corpse].Worn, frame))
            {
                _draws.Add(new DissolveDraw(frame.Tick, entity, frame.CurTime - one.Start, one.Color, origin, boxes));
            }
        }
    }

    /// <summary>`C_EntityDissolve::ClientThink`; false once it is over.</summary>
    private bool Think(PhysicsFrame frame, Dissolve one, IReadOnlyList<SceneRagdoll> corpses, ClientCorpses bodies)
    {
        CorpseBody? body = bodies.Bodies.GetValueOrDefault(one.Entity);

        // What it was on is gone: a piece by its own time, a corpse and what it wears with its entity.
        if (corpses[one.Corpse].Gib ? body is null : corpses[one.Corpse].LastTick < frame.Tick)
        {
            return false;
        }

        // `VPhysicsGetObjectList` finds none while its death animation plays, and it is asked again.
        if (!one.Held && body?.Ragdoll is { } ragdoll)
        {
            ragdoll.Move(_motion);
            one.Held = true;
        }

        float age = frame.CurTime - one.Start;
        Vector3 color = one.Color * (1f - FadeIn(age));

        if (Over(age))
        {
            _looks[one.Entity] = new Look(default, 0, frame.Tick, Ash: false);
            body?.Ragdoll?.Move(null);
            return false;
        }

        _looks[one.Entity] = new Look(((byte)color.X, (byte)color.Y, (byte)color.Z), (byte)(ModelFadeOut(age) * 255f), null, Ash: false);
        return true;
    }

    /// <summary>`C_TFRagdoll::DissolveEntity`: what a BLU man leaves is red (`c_tf_player.cpp:1590-1624`).</summary>
    private void Begin(PhysicsFrame frame, IReadOnlyList<SceneRagdoll> corpses, int corpse, int entity) => _dissolving.Add(new Dissolve
    {
        Entity = entity, Corpse = corpse, Start = frame.CurTime, Color = corpses[corpse].Team == SceneTeams.Blu ? _red : _blue,
    });

    /// <summary>A whole corpse and everything that follows it.</summary>
    private static IEnumerable<int> Whole(int corpse, ClientCorpses bodies) => bodies.Outfits[corpse] is { Body: { } body } outfit
        ? outfit.Worn.Select(static worn => worn.EntityIndex).Prepend(body.EntityIndex)
        : [];

    /// <summary>One dissolve, and what it is on.</summary>
    private sealed class Dissolve
    {
        public required int Entity { get; init; }

        public required int Corpse { get; init; }

        /// <summary>`m_flStartTime`.</summary>
        public required float Start { get; init; }

        public required Vector3 Color { get; init; }

        /// <summary>Whether there is an `m_pController`.</summary>
        public bool Held { get; set; }
    }

    /// <summary>What an entity's render color, alpha and effects were left at.</summary>
    /// <param name="Color">Its color.</param>
    /// <param name="Alpha">Its alpha.</param>
    /// <param name="Since">The tick it was hidden at; null for one in sight.</param>
    /// <param name="Ash">Whether it went as ash.</param>
    private readonly record struct Look((byte, byte, byte) Color, byte Alpha, int? Since, bool Ash);
}

/// <summary>`C_EntityDissolve::Simulate` (`c_entitydissolve.cpp:108-150`): a little more than gravity upward, and a speed over 50 taken down by 40 a step.</summary>
internal sealed class DissolveMotion : IPhysicsMotionEvent
{
    /// <summary>`GetCurrentGravity()`.</summary>
    public float Gravity { get; set; }

    /// <summary>`flLinearLimit`.</summary>
    private const float Limit = 50f;

    /// <summary>`flLinearLimitDelta`.</summary>
    private const float LimitDelta = 40f;

    /// <inheritdoc/>
    public Vector3 Simulate(Vector3 velocity, float deltaTime)
    {
        Vector3 linear = new(0f, 0f, (float)(1.02 * Gravity));
        Vector3 moving = velocity + (linear * deltaTime);
        float speed = moving.Length();

        return speed > Limit ? linear + (moving / speed * MathF.Max((Limit - speed) / deltaTime, -LimitDelta / deltaTime)) : linear;
    }
}

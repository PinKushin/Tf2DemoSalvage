using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A host frame as its physics takes it.</summary>
/// <param name="Tick">The playback tick.</param>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="FrameTime">`gpGlobals->frametime`, 0 while paused.</param>
/// <param name="Interval">`gpGlobals->interval_per_tick`.</param>
/// <param name="Clock">The client's clock at each tick.</param>
internal readonly record struct PhysicsFrame(int Tick, float CurTime, float FrameTime, float Interval, ClientClock Clock)
{
    /// <summary>A host's, now.</summary>
    public static PhysicsFrame Of(DemoHost host) =>
        new(host.PlaybackTick, host.CurTime, host.FrameTime, host.IntervalPerTick, host.Table?.Clock ?? ClientClock.None);
}

/// <summary>One of the dead, a piece of one, or a prop an animation threw, in the client's physics.</summary>
public sealed class CorpseBody
{
    /// <summary>The index it is drawn under.</summary>
    public required int Entity { get; init; }

    /// <summary>The tick it was made at.</summary>
    public required int Died { get; init; }

    /// <summary>Its corpse's place in the host's list; −1 for a prop an animation threw.</summary>
    public required int Corpse { get; init; }

    /// <summary>A piece's `fadetime`, seconds; 0 for one that stays, and for a corpse.</summary>
    public required float FadeTime { get; init; }

    /// <summary>What it will be, until it is.</summary>
    internal SceneProp? Waiting { get; set; }

    /// <summary>How long its death animation lasts, for one that waits for it.</summary>
    internal float? DeathSeconds { get; set; }

    /// <summary>Itself, as it began.</summary>
    internal SceneProp? Prop { get; set; }

    /// <summary>The frame its ragdoll was made in (`NoteRagdollCreationTick`).</summary>
    internal int Made { get; set; }

    /// <summary>
    /// `VPhysicsGetObject()`: the body it answers with. Its first, until a trace finds another, whose it stays (`TestHitboxes`,
    /// `c_baseanimating.cpp:5236-5246`).
    /// </summary>
    internal int Element { get; set; }

    /// <summary>A piece as it is now: its physics object's place.</summary>
    internal SceneProp? Standing()
    {
        if (Prop is not { } prop || Ragdoll is not { } ragdoll)
        {
            return null;
        }

        (Vector3 at, Quaternion turn) = ragdoll.State()[0];
        (float pitch, float yaw, float roll) = ValveMatrix.MatrixAngles(StudioBones.FromQuaternion((turn.X, turn.Y, turn.Z, turn.W), (at.X, at.Y, at.Z)));
        return prop with { Pose = prop.Pose with { X = at.X, Y = at.Y, Z = at.Z, Pitch = pitch, Yaw = yaw, Roll = roll } };
    }

    /// <summary>Its bodies; null while its death animation plays.</summary>
    public IvpRagdoll? Ragdoll { get; internal set; }

    /// <summary>What they are.</summary>
    public RagdollBody? Shape { get; internal set; }

    /// <summary>Its `TOUCHLINK` list, null for the map; only one that bleeds keeps it. *A list and no set*: a copied host's objects hash anew.</summary>
    private readonly List<object?> _touches = [];

    /// <summary>`m_flTouchDelta`: it bleeds again when curtime is past this.</summary>
    private float _touchDelta;

    /// <summary>`PROPINTER_WORLD_BLOODSPLAT`; null until its model was asked.</summary>
    internal bool? Bleeds { get; set; }

    /// <summary>One contact point of it begun or ended (B1230).</summary>
    /// <remarks>
    /// <code>
    /// TOUCH_START   PhysicsMarkEntityAsTouched (physics_main_shared.cpp:944-1040): a link there already → nothing; a new one → StartTouch
    /// TOUCH_END     PhysicsNotifyOtherOfUntouch: the link goes, though other contact points of the two are left
    /// StartTouch    (physpropclientside.cpp:149-178)   m_flTouchDelta &lt; curtime → HitSurface; m_flTouchDelta = curtime + 0.1
    /// </code>
    /// </remarks>
    /// <param name="touch">Which.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <returns>Whether it is `HitSurface`.</returns>
    internal bool Touch(PhysicsTouch touch, float curTime)
    {
        int link = _touches.FindIndex(other => ReferenceEquals(other, touch.Other));

        if (!touch.Began)
        {
            if (link >= 0)
            {
                _touches.RemoveAt(link);
            }

            return false;
        }

        if (link >= 0)
        {
            return false;
        }

        _touches.Add(touch.Other);

        if (_touchDelta >= curTime)
        {
            return false;
        }

        _touchDelta = curTime + 0.1f;
        return true;
    }

    /// <summary>Whether it is a physics prop and no ragdoll.</summary>
    public bool Gib { get; internal set; }

    /// <summary>Whether it is a hat that fell off, a `C_EconWearableGib` and no `C_PhysPropClientside` (B1008).</summary>
    public bool Wearable => Prop?.ClassName == RagdollProps.WearableGibClassName;

    /// <summary>The tick its physics began: its death, or the end of its death animation.</summary>
    public int Born { get; internal set; }

    /// <summary>Where its root was put.</summary>
    public Vector3 Seeded { get; internal set; }

    /// <summary>The blow that killed it, as it was given.</summary>
    public (float X, float Y, float Z)? Blow { get; internal set; }

    /// <summary>Its last `CRagdoll::VPhysicsUpdate`; null before its first, and for a piece.</summary>
    public CorpseUpdate? Update { get; internal set; }

    /// <summary>How many frames have found it awake: its pose has not changed while this has not.</summary>
    public int Moves { get; internal set; }

    /// <summary>The highest place it has touched.</summary>
    internal Vector3? Touched { get; set; }

    internal bool WasAwake { get; set; }

    /// <summary>
    /// Its entity's `GetAbsOrigin()` during a step: where the last one left its root (`RagdollMoved`), and before its first where the player was drawn
    /// (`c_tf_player.cpp:772`). Kept only where there is water to fall into.
    /// </summary>
    internal Vector3 Stood { get; set; }

    /// <summary>And its `GetAbsAngles()`' yaw: the player's before its first step, none after.</summary>
    internal float StoodYaw { get; set; }
}

/// <summary>
/// The dead in the client's physics (B1037): `C_TFRagdoll`'s ragdolls, the gibs of a gibbed one and what an animation throws, from the pose each man
/// died in (B58, D146, D172).
/// </summary>
/// <remarks>
/// <code>
/// C_TFRagdoll::CreateTFRagdoll (c_tf_player.cpp:719-1027)   from OnDataChanged, before the frame's PhysicsSimulate; the bones are the player's
/// FrameAdvance (:1035-1058)                                 one with a death animation is a ragdoll when it is over, from its last frame, at rest
/// CreateGibsFromList, BreakModelCreateSingle (physpropclientside.cpp:707-805)   each piece thrown with AddVelocity
/// C_TFPlayer::DropWearable (c_tf_player.cpp:7542-7621)      each hat that falls off, the same (B1008)
/// CRagdoll::VPhysicsUpdate (ragdoll.cpp:189-225)            the bounds, then CheckSettleStationaryRagdoll, for one the active list has
/// </code>
/// *Interpolated*: one leaves the environment when its entity does. TF2 takes it out as it finishes fading, which depends on where the watcher looks
/// (`c_tf_player.cpp:1350`), so another watcher of the demo would have other corpses to stumble on.
/// </remarks>
public sealed class ClientCorpses
{
    private readonly Dictionary<int, CorpseBody> _bodies = [];
    private readonly List<int> _leaving = [];
    private int _corpses;
    private int _thrown;

    /// <summary>
    /// How far below the highest place it touched a corpse's root must be to have left the world, in Source units: relative to what it stood on, not a
    /// height of the map's (B306). A body sixty-four units below the highest surface it touched has passed through it and is not coming back.
    /// </summary>
    private const float FallenThrough = -64f;

    /// <summary>Those that left the world: when, with how many contacts, and the highest place each touched.</summary>
    public IReadOnlyDictionary<int, (int Tick, int Contacts, Vector3 At)> Fell => _fell;

    private readonly Dictionary<int, (int Tick, int Contacts, Vector3 At)> _fell = [];

    /// <summary>
    /// Each corpse as it was made, by its place in the host's list (B1217): dressed once, in the frame whose `OnDataChanged` makes it, and never again
    /// (`c_tf_player.cpp:1157-1264`). Kept as long as the host keeps the corpse itself; none of those still waiting for the install.
    /// </summary>
    public IReadOnlyList<CorpseOutfit> Outfits => _outfits;

    private readonly List<CorpseOutfit> _outfits = [];

    /// <summary>Where the Bombinomicon's blast of each corpse in pieces went off, by its place in the host's list (`c_tf_player.cpp:1097-1099`, B1305).</summary>
    public IReadOnlyDictionary<int, Vector3> Blasts => _blasts;

    private readonly Dictionary<int, Vector3> _blasts = [];

    private static Vector3 At((float X, float Y, float Z) place) => new(place.X, place.Y, place.Z);

    /// <summary>Counts each one put in the environment and each taken out.</summary>
    internal int Changes { get; private set; }

    /// <summary>How many are there, those still in their death animation too.</summary>
    public int Count => _bodies.Count;

    /// <summary>Each, by the index it is drawn under.</summary>
    public IReadOnlyDictionary<int, CorpseBody> Bodies => _bodies;

    /// <summary>Forgets all, for a new environment: those there now are made again.</summary>
    internal void Clear()
    {
        Changes++;
        _bodies.Clear();
        _fell.Clear();
        _refused.Clear();
        _outfits.Clear();
        _blasts.Clear();
        _corpses = 0;
        _thrown = 0;
        _wearables = 0;
    }

    /// <summary>Makes what the frame's packets killed and the last frame's animations threw, and those whose death animation is over.</summary>
    /// <param name="host">The host.</param>
    /// <param name="bodies">What they are made of.</param>
    /// <param name="world">The environment.</param>
    /// <param name="physics">Whose they are, which counts what it makes.</param>
    internal void Arrive(DemoHost host, CorpseBodies? bodies, IvpRagdollWorld world, ClientPhysics physics)
    {
        if (bodies is null)
        {
            return;
        }

        PhysicsFrame frame = PhysicsFrame.Of(host);
        IReadOnlyList<SceneRagdoll> dead = host.Corpses.All;
        IReadOnlyList<ThrownProp> thrown = ClientShells.Of(host)?.Props ?? [];

        // Counted only for a frame that brings something, and before `Leave`: `ProcessOnDataChangedEvents`, where a man is blown to pieces, comes before
        // `SimulateEntities`, where a piece whose time is up goes (`cdll_client_int.cpp:2194-2207`), so one that goes this frame still takes up room.
        CorpseWardrobe? wardrobe = _corpses < dead.Count ? bodies.Wardrobe(host) : null;
        int room = wardrobe is not null || _thrown < thrown.Count ? physics.RoomFor(host) : 0;

        // The last frame's `FireEvents` threw these, so they were there first.
        for (; _thrown < thrown.Count; _thrown++)
        {
            SceneProp body = ClientShells.BodyOf(thrown[_thrown]);
            if (room-- <= 0)
            {
                Refuse(body.EntityIndex);
                continue;
            }

            Join(frame, bodies, body, -1, thrown[_thrown].FadeTime);
        }

        // Until there is something to dress them from they wait, and are made when it comes.
        for (; wardrobe is { } from && _corpses < dead.Count; _corpses++)
        {
            CorpseOutfit outfit = RagdollProps.Dress(dead, _corpses, from);
            _outfits.Add(outfit);

            // One released before its event ran was never built, and one gone before a level's first frame has no part in it.
            if (dead[_corpses].LastTick < Math.Max(dead[_corpses].FirstTick, host.PlaybackTick))
            {
                continue;
            }

            if (dead[_corpses] is { Bombinomicon: true, Gib: true } blown)
            {
                // `bCurrentPosition ? GetAbsOrigin() : m_vecRagdollOrigin` (`c_tf_player.cpp:1097-1098`): where the whole one lies yet, before `Leave`.
                // One that was in pieces has stood nowhere, for only `CreateTFRagdoll` puts it anywhere (`:772`, `:798`), so its second is at the map's origin.
                _blasts[_corpses] = blown.BlownFrom switch
                {
                    null => At((blown.X, blown.Y, blown.Z)),
                    { } first when dead[first].Gib => Vector3.Zero,
                    { } whole => Place(RagdollProps.FirstCorpseEntityIndex + whole) ?? At(dead[whole].Start),
                };
            }

            ClientPhysics.PieceCount pieces = physics.Breaks(host);
            foreach ((SceneProp body, float fade) in RagdollProps.BodiesOf(outfit))
            {
                if (RagdollProps.IsGib(body.ClassName) && (!pieces.Next() || room-- <= 0))
                {
                    Refuse(body.EntityIndex);
                    continue;
                }

                Join(frame, bodies, body, _corpses, fade);
            }

            // "Drop wearables (hats, etc)", last of all (`c_tf_player.cpp:1262-1264`), and past every limit on pieces: those are
            // `C_PhysPropClientside::CreateNew`'s and `CreateGibsFromList`'s, and a hat is neither's (B1008).
            IReadOnlyList<SceneProp> hats = bodies.Thrown(host, dead[_corpses], _wearables, frame.Clock);
            _wearables += hats.Count;
            foreach (SceneProp hat in hats)
            {
                Join(frame, bodies, hat, _corpses, RagdollProps.WearableFadeTime);
            }
        }

        Begin(frame, bodies, world);
    }

    /// <summary>Where the indices of fallen hats start, past the map's loose props (B1008).</summary>
    public const int FirstWearableEntityIndex = ClientProps.FirstEntityIndex + ClientShells.Slots;

    /// <summary>How many hats have fallen, which each is numbered by.</summary>
    private int _wearables;

    /// <summary>`kRenderTransTexture`.</summary>
    private const int TransTexture = 2;

    /// <summary>
    /// Adds the fallen hats to a frame's props, each where its body is, through its last second fading (`C_EconWearableGib::ClientThink`,
    /// `econ_wearable.cpp:714-734`). A piece is the corpse list's to draw (<see cref="RagdollProps.Fill"/>); a hat is nobody's but this one's.
    /// </summary>
    /// <param name="into">The props.</param>
    /// <param name="host">The host, for its clock.</param>
    public void Fill(ICollection<SceneProp> into, DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(host);
        Fill(into, PhysicsFrame.Of(host));
    }

    /// <summary>The same, at a frame.</summary>
    internal void Fill(ICollection<SceneProp> into, PhysicsFrame frame)
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            if (!body.Wearable || body.Standing() is not { } hat)
            {
                continue;
            }

            float left = RagdollProps.Fading(body.FadeTime, (frame.Clock.CurTickAt(frame.Tick) - frame.Clock.CurTickAt(body.Died)) * (double)frame.Interval);
            into.Add(left >= 1f
                ? hat
                : hat with { Pose = hat.Pose with { RenderMode = TransTexture, RenderAlpha = (byte)Math.Clamp(left * 256f, 0f, 255f) } });
        }
    }

    /// <summary>The pieces and thrown props `CreateNew` had no room for, which there are none of and nothing draws.</summary>
    private readonly HashSet<int> _refused = [];

    private void Refuse(int entity)
    {
        Remove(entity);
        _refused.Add(entity);
    }

    /// <summary>Takes out of a frame's props the pieces that were never made, for there were too many.</summary>
    /// <param name="props">The props.</param>
    public void LeaveOutRefused(IList<SceneProp> props)
    {
        ArgumentNullException.ThrowIfNull(props);

        for (int at = _refused.Count > 0 ? props.Count - 1 : -1; at >= 0; at--)
        {
            if (_refused.Contains(props[at].EntityIndex))
            {
                props.RemoveAt(at);
            }
        }
    }

    /// <summary>How many of them are a `C_PhysPropClientside`: the pieces and what an animation threw.</summary>
    internal int Pieces => _bodies.Values.Count(static body => body.Gib && !body.Wearable);

    /// <summary>Takes one in, to be put in the environment by <see cref="Begin(PhysicsFrame, CorpseBodies, IvpRagdollWorld)"/>.</summary>
    internal void Join(PhysicsFrame frame, CorpseBodies bodies, SceneProp body, int corpse, float fade)
    {
        Remove(body.EntityIndex);
        _refused.Remove(body.EntityIndex);
        _bodies[body.EntityIndex] = new CorpseBody
        {
            Entity = body.EntityIndex,
            Died = body.FirstTick ?? frame.Tick,
            Corpse = corpse,
            FadeTime = fade,
            Waiting = body,
            DeathSeconds = bodies.DeathSeconds(body),
        };
    }

    /// <summary>Puts each that waits in the environment, but those whose death animation still plays.</summary>
    internal void Begin(PhysicsFrame frame, CorpseBodies bodies, IvpRagdollWorld world)
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            if (body.Waiting is { } waiting)
            {
                Begin(frame, bodies, world, body, waiting);

                // One whose death animation still plays waits on, and is no change.
                Changes += body.Waiting is null ? 1 : 0;
            }
        }
    }

    private static void Begin(PhysicsFrame frame, CorpseBodies bodies, IvpRagdollWorld world, CorpseBody body, SceneProp waiting)
    {
        int begins = body.Died;
        if (body.DeathSeconds is { } lasts)
        {
            if (RagdollDeath.EndsAt(body.Died, lasts, frame.Interval, frame.Clock, frame.Tick) is not { } ends)
            {
                return;
            }

            begins = ends;
        }

        body.Waiting = null;
        if (bodies.Seed(waiting, begins, frame.Interval, frame.Clock) is not { } seed)
        {
            return;
        }

        body.Prop = waiting;
        (body.Stood, body.StoodYaw) = (new Vector3(waiting.Pose.X, waiting.Pose.Y, waiting.Pose.Z), waiting.Pose.Yaw);
        body.Made = frame.Tick;
        body.Shape = seed.Shape;
        body.Gib = seed.Gib;
        body.Born = begins;
        body.Seeded = seed.Start.Length > 0 ? seed.Start[0].Position : Vector3.Zero;
        body.Ragdoll = seed.Gib ? Thrown(world, seed) : Fallen(world, seed, body);

        // `CRagdoll::Init`: "It's moving now..." — the clock at creation (`ragdoll.cpp:124-125`).
        body.Ragdoll.LastOriginChange = frame.CurTime;
    }

    /// <summary>
    /// A physics prop, thrown with `AddVelocity( rndVel, angVelocity )` (`BreakModelCreateSingle`, `physpropclientside.cpp:787-796`, B409): no ragdoll,
    /// and no killing blow.
    /// </summary>
    private static IvpRagdoll Thrown(IvpRagdollWorld world, CorpseSeed seed)
    {
        IvpRagdoll made = IvpRagdoll.CreateProp(world, seed.Shape, seed.Start);
        made.AddVelocity(Vector(seed.Velocity), Vector(seed.Spin));

        // A decapitated head's "rotational damping so it doesn't roll so much" (`CreatePlayerGibs`, :7492-7499), B746.
        if (seed.RotationDampingScale.CompareTo(1f) != 0)
        {
            made.ScaleRotationDamping(seed.RotationDampingScale);
        }

        return made;
    }

    /// <summary>
    /// A ragdoll, and the killing blow applied at creation as `RagdollCreate` does (B58), staged so it lands on the first step — and before the inherited
    /// velocity, `CRagdoll::Init`'s order (`ragdoll.cpp:115`, `:121`): each push ends in a limit.
    /// </summary>
    internal static IvpRagdoll Fallen(IvpRagdollWorld world, CorpseSeed seed, CorpseBody body)
    {
        IvpRagdoll made = IvpRagdoll.Create(world, seed.Shape, seed.Start);
        body.Blow = seed.Force;
        if (seed.Force is not null)
        {
            made.Kill(Vector(seed.Force), seed.ForceBone ?? -1);
        }

        if (seed.Velocity is not null || seed.Limbs is not null)
        {
            made.Inherit(Vector(seed.Velocity), seed.Limbs);
        }

        return made;
    }

    private static Vector3 Vector((float X, float Y, float Z)? of) => of is { } at ? new Vector3(at.X, at.Y, at.Z) : Vector3.Zero;

    /// <summary>Takes out a corpse whose entity is gone, and a piece the first frame curtime reaches its death (`physpropclientside.cpp:412-415`).</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="corpses">The host's.</param>
    internal void Leave(PhysicsFrame frame, IReadOnlyList<SceneRagdoll> corpses)
    {
        _leaving.Clear();

        foreach (CorpseBody body in _bodies.Values)
        {
            // A piece is its own client entity and outlives its corpse (B746).
            bool gone = body.FadeTime > 0f
                ? RagdollProps.Fading(
                    body.FadeTime,
                    (frame.Clock.HighestCurTickBetween(body.Died, frame.Tick) - frame.Clock.CurTickAt(body.Died)) * (double)frame.Interval) <= 0f
                : body.Corpse >= 0 && corpses[body.Corpse].LastTick < frame.Tick;
            if (gone)
            {
                _leaving.Add(body.Entity);
            }
        }

        foreach (int entity in _leaving)
        {
            Remove(entity);
        }
    }

    /// <summary>
    /// Those a shot or a blast may move, `PARTITION_CLIENT_RESPONSIVE_EDICTS`: a ragdoll (`C_BaseAnimating::GetCollideType`,
    /// `c_baseanimating.cpp:1804-1809`), so none in its death animation, and a piece (`physpropclientside.h:32`). "If the ragdoll was created on this
    /// tick, then the forces were already applied on the server" (`fx_impact.cpp:49-51`), which is noted of a ragdoll and not of a piece.
    /// </summary>
    /// <param name="tick">The frame's.</param>
    internal IEnumerable<CorpseBody> Responsive(int tick)
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            if (body.Ragdoll is not null && (body.Gib || body.Made != tick))
            {
                yield return body;
            }
        }
    }

    /// <summary>
    /// A shot that struck one: `C_TFRagdoll::ImpactTrace` (`c_tf_player.cpp:646-676`), 4000 along its line where it struck, on the body the trace
    /// found, and it is moving now; a piece's is `C_PhysPropClientside`'s (`physpropclientside.cpp:537-601`), the same push.
    /// </summary>
    /// <param name="body">Which.</param>
    /// <param name="start">`pTrace->startpos`.</param>
    /// <param name="end">`pTrace->endpos`.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <remarks>*Not here:* the damage a piece takes, which only one whose own model gives it health would, and the mark on it.</remarks>
    internal static void Struck(CorpseBody body, Vector3 start, Vector3 end, float curTime)
    {
        if (body.Ragdoll is { } ragdoll && end != start)
        {
            ragdoll.ApplyForceOffset(Vector3.Normalize(end - start) * 4000f, end, body.Element);
            StillMoving(body, ragdoll, curTime);
        }
    }

    /// <summary>A blast's: through the middle, 4000 times its trace for a ragdoll and 500 for a piece.</summary>
    /// <param name="body">Which.</param>
    /// <param name="thrown">`endpos − startpos`.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    internal static void Blown(CorpseBody body, Vector3 thrown, float curTime)
    {
        if (body.Ragdoll is { } ragdoll)
        {
            ragdoll.ApplyForceCenter(thrown * (body.Gib ? 500f : 4000f), body.Element);
            StillMoving(body, ragdoll, curTime);
        }
    }

    /// <summary>`ResetRagdollSleepAfterTime` (`ragdoll.cpp:300-303`), a ragdoll's.</summary>
    private static void StillMoving(CorpseBody body, IvpRagdoll ragdoll, float curTime)
    {
        if (!body.Gib)
        {
            ragdoll.LastOriginChange = curTime;
        }
    }

    /// <summary>Takes one out of the environment.</summary>
    internal void Remove(int entity)
    {
        if (_bodies.Remove(entity, out CorpseBody? gone))
        {
            Changes++;
            gone.Ragdoll?.Destroy();
        }
    }

    /// <summary>Before `Simulate( frametime )`: who is on the active list.</summary>
    internal void BeforeStep()
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            body.WasAwake = body.Ragdoll is { AnyAwake: true };
        }
    }

    /// <summary>`RagdollMoved` (`c_baseanimating.cpp:4606-4609`), once what the step's touches ask of where each stood is answered.</summary>
    internal void Moved()
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            if (body is { Gib: false, Ragdoll: { } ragdoll } && (body.WasAwake || ragdoll.AnyAwake))
            {
                (body.Stood, body.StoodYaw) = (ragdoll.State()[0].Position, 0f);
            }
        }
    }

    /// <summary>After it: each one's `VPhysicsUpdate`.</summary>
    internal void AfterStep(PhysicsFrame frame)
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            if (body.Ragdoll is not { } ragdoll || !(body.WasAwake || ragdoll.AnyAwake))
            {
                continue;
            }

            body.Moves++;

            // `CRagdoll::VPhysicsUpdate` is a corpse's (a gib is a prop, and IVP's own rest check sleeps it), for a corpse the client's active-list
            // walk reaches (`physics.cpp:449-466`): its bounds first (`ragdoll.cpp:194-215`), then the settle check (`:218`), on curtime.
            if (!body.Gib)
            {
                body.Update = new CorpseUpdate((body.Update?.Count ?? 0) + 1, ragdoll.AllAsleep ? ragdoll.ExactBounds() : null);
                ragdoll.CheckSettle(frame.CurTime);
            }

            WatchForAFall(frame.Tick, body, ragdoll);
        }
    }

    /// <summary>
    /// Keeps the tick a corpse first drops out of the world (B58, B306). By the highest place it touched and not the last: a body sinking through a
    /// surface keeps finding contacts the whole way down, so the last would follow it and the gap never grow.
    /// </summary>
    private void WatchForAFall(int tick, CorpseBody body, IvpRagdoll ragdoll)
    {
        Vector3 root = ragdoll.State()[0].Position;
        if (ragdoll.Contacts > 0 && (body.Touched is not { } highest || root.Z > highest.Z))
        {
            body.Touched = root;
        }

        if (body.Touched is { } touched && root.Z - touched.Z < FallenThrough)
        {
            _fell.TryAdd(body.Entity, (tick, ragdoll.Contacts, touched));
        }
    }

    /// <summary>The index a ragdoll is drawn under: the game data `Friction` reaches the entity through.</summary>
    internal int? EntityOf(IvpRagdoll ragdoll)
    {
        foreach (CorpseBody body in _bodies.Values)
        {
            if (ReferenceEquals(body.Ragdoll, ragdoll))
            {
                return body.Entity;
            }
        }

        return null;
    }

    /// <summary>The same, and of one that plays its death animation yet, where he died.</summary>
    /// <param name="entity">The index it is drawn under.</param>
    /// <returns>It; null for one that is not here.</returns>
    public Vector3? Place(int entity) => Root(entity) ??
        (_bodies.GetValueOrDefault(entity)?.Waiting is { Pose: { } stood } ? new Vector3(stood.X, stood.Y, stood.Z) : null);

    /// <summary>Where one's root body is; null for one that has none.</summary>
    /// <param name="entity">The index it is drawn under.</param>
    /// <returns>It.</returns>
    public Vector3? Root(int entity) => _bodies.GetValueOrDefault(entity)?.Ragdoll?.State()[0].Position;
}

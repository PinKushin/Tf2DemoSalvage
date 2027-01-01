using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>Where a building that is being placed stands (`baseobject_shared.cpp:509-750`, `c_baseobject.cpp:390-418`, B1370).</summary>
public sealed class BlueprintConformanceTests
{
    private static readonly Vector3 Mins = new(-24f, -24f, 0f), Maxs = new(24f, 24f, 66f), Player = new(24f, 24f, 41f);

    /// <summary>`vecObjectRadius.Length() + vecPlayerRadius.Length() + 4`: twice the diagonal of 24, and 4.</summary>
    private static readonly float Distance = (2f * MathF.Sqrt(2f * 24f * 24f)) + 4f;

    /// <summary>A level floor at a height under everything, sloped as much as its normal says.</summary>
    private static BlueprintTrace Floor(float height, float normal = 1f) => (from, to, _, _, _) =>
    {
        if (from.Z < height)
        {
            return new BlueprintHit(0f, StartSolid: true);
        }

        return to.Z > height || from.Z <= to.Z
            ? new BlueprintHit(1f)
            : new BlueprintHit((from.Z - height) / (from.Z - to.Z), NormalZ: normal);
    };

    [TestCase(0f, 1f, 0f)]
    [TestCase(90f, 0f, 1f)]
    [TestCase(180f, -1f, 0f)]
    public void Place_OnLevelGround_StandsBeforeHimOnIt(float yaw, float x, float y)
    {
        (Vector3 origin, bool stands) = Blueprint.Place(new Vector3(100f, 200f, 41f), Player, yaw, Mins, Maxs, Floor(0f));

        stands.ShouldBeTrue();
        origin.X.ShouldBe(100f + (x * Distance), 0.01f);
        origin.Y.ShouldBe(200f + (y * Distance), 0.01f);
        origin.Z.ShouldBe(0f, 0.01f);
    }

    /// <summary>With no ground in reach it hangs where its box would be about his middle, and may not stand: `vErrorOrigin`.</summary>
    [Test]
    public void Place_OverADrop_HangsBeforeHim()
    {
        (Vector3 origin, bool stands) = Blueprint.Place(new Vector3(0f, 0f, 41f), Player, 0f, Mins, Maxs, Floor(-500f));

        stands.ShouldBeFalse();
        origin.X.ShouldBe(Distance - 24f + 24f, 0.01f);
        origin.Z.ShouldBe(41f - 33f, 0.01f);
    }

    /// <summary>A slope steeper than 0.65 holds no corner (:663), and a train nothing (:612).</summary>
    [TestCase(0.66f, false, true)]
    [TestCase(0.64f, false, false)]
    [TestCase(1f, true, false)]
    public void Place_OnASlopeOrATrain_StandsAsItMay(float normal, bool train, bool stands) =>
        Blueprint.Place(new Vector3(0f, 0f, 41f), Player, 0f, Mins, Maxs, (from, to, mins, maxs, others) =>
            Floor(0f, normal)(from, to, mins, maxs, others) with { Train = train }).Stands.ShouldBe(stands);

    /// <summary>Under a ceiling the sweep begins again lower, until the box fits under it (:566-590).</summary>
    [Test]
    public void Place_UnderACeiling_BeginsAgainLower()
    {
        int sweeps = 0;

        (Vector3 origin, bool stands) = Blueprint.Place(new Vector3(0f, 0f, 41f), Player, 0f, Mins, Maxs, (from, to, mins, maxs, others) =>
        {
            sweeps += mins == Vector3.Zero ? 0 : 1;
            return from.Z > 120f ? new BlueprintHit(0f, StartSolid: true) : Floor(0f)(from, to, mins, maxs, others);
        });

        (stands, sweeps).ShouldBe((true, 2));
        origin.Z.ShouldBe(0f, 0.01f);
    }

    /// <summary>A quarter turn for each alt-fire, at 250 degrees a second, by the shorter way (:744).</summary>
    [TestCase(0f, 1, 0.1f, 25f)]
    [TestCase(80f, 1, 0.1f, 90f)]
    [TestCase(270f, 4, 0.1f, 295f)]
    [TestCase(0f, 3, 0.1f, 335f)]
    public void Turn_ToTheTurnsAsked_IsAtItsSpeed(float from, int turns, float seconds, float turn) =>
        ((Blueprint.Turn(from, turns, seconds) + 360f) % 360f).ShouldBe(turn, 0.01f);

    /// <summary>
    /// The list puts it there each frame whatever the packet said, turned as he looks, with the sequence of one that may stand or may not, the ring of a
    /// sentry that may, and no way of sliding from where it was.
    /// </summary>
    /// <remarks>
    /// `near` is how far off another building stands, 40 wide: nearer than 24 and 20 it may not stand (:705-735). `wall` is what stands where it would
    /// fit (:698), or between it and his eyes, 68 up (:704).
    /// </remarks>
    [TestCase(true, true, 7, 1, 0f, "")]
    [TestCase(false, true, 3, 0, 0f, "")]
    [TestCase(true, false, 0, 0, 0f, "")]
    [TestCase(true, true, 3, 0, 43f, "")]
    [TestCase(true, true, 7, 1, 45f, "")]
    [TestCase(true, true, 3, 0, 0f, "there")]
    [TestCase(true, true, 3, 0, 0f, "eyes")]
    public void Simulate_ABuildingHeldByAPlayer_IsPutBeforeHim(bool allowed, bool placing, int sequence, int ring, float near, string wall)
    {
        const int Man = 1, Thing = 50, Another = 51;
        ClientEntityList list = new(static _ => true, static _ => new ModelFacts([], StaticProp: false, SequenceLoops: null)
        {
            SequenceCount = 9,
            SelectWeightedSequence = static (activity, _, _) => activity switch { "ACT_OBJ_PLACING" => 7, "ACT_OBJ_IDLE" => 3, _ => -1 },
        })
        {
            BlueprintWorld = (_, _) => (from, to, mins, maxs, others) =>
                (wall == "there" && others) || (wall == "eyes" && mins == new Vector3(-2f) && from.Z is > 67.9f and < 68.1f)
                    ? new BlueprintHit(0f)
                    : Floor(0f)(from, to, mins, maxs, others),
        };
        ClientEntity man = list.Create(Man, animating: true);
        (man.IsPlayer, man.PlayerClass) = (true, 9);
        man.Collision = new SceneCollision(2, 0, 0) { Mins = (-24f, -24f, 0f), Maxs = (24f, 24f, 82f) };
        (man.Origin[0], man.EyeAngles[1]) = (100f, 90f);
        ClientEntity thing = list.Create(Thing, animating: true);
        ClientFrameClock clock = new(1f, 0.1f, 1f);
        ClientEntityList.PreDataUpdate(thing, created: true);
        (thing.ClassName, thing.Builder) = ("CObjectSentrygun", Man);
        thing.Collision = new SceneCollision(2, 4, 21) { Mins = (-20f, -20f, 0f), Maxs = (20f, 20f, 66f) };
        thing.ModelPath = "models/blueprint.mdl";
        thing.Building = new ClientBuilding { Sent = new BuildingSent(0, 150, 1, false, false) { Placing = placing, Allowed = allowed, Box = (Mins, Maxs) } };
        list.PostDataUpdate(thing, created: true, clock);
        ClientEntityList.NotifyShouldTransmit(man, transmit: true);
        ClientEntityList.NotifyShouldTransmit(thing, transmit: true);

        if (near > 0f)
        {
            ClientEntity another = list.Create(Another, animating: true);
            another.Collision = new SceneCollision(2, 0, 21) { Mins = (-20f, -20f, 0f), Maxs = (20f, 20f, 66f) };
            another.Building = new ClientBuilding { Sent = new BuildingSent(0, 150, 1, false, false) };
            (another.Origin[0], another.Origin[1]) = (100f + near, Distance);
            ClientEntityList.NotifyShouldTransmit(another, transmit: true);
        }

        list.Simulate(clock, 0.01f);

        thing.Sequence.ShouldBe(sequence);
        thing.BodyEdits.ShouldBe(placing ? [("sentry1_range", ring), ("sentry1_range_mini", 0)] : []);
        thing.Origin[0].ShouldBe(placing ? 100f : 0f, 0.01f);
        thing.Origin[1].ShouldBe(placing ? Distance : 0f, 0.01f);
        thing.Angles[1].ShouldBe(placing ? 90f : 0f, 0.01f);
    }
}

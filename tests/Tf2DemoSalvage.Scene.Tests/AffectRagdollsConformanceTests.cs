using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Animation.Tests;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What only the client has in a shot's way (B1061): the dead, their pieces and the map's loose props.</summary>
/// <remarks>
/// <code>
/// engine.dll 0x180192780    CEngineTrace::TraceRay asks its own mask alone, PARTITION_CLIENT_SOLID_EDICTS for the client (0x1800185b0): none of these stops a trace
/// fx_impact.cpp:122-130     Impact: "Attempt to hit ragdolls", from the shot's start to its end; :181-184 one hit, the surface throws off nothing
/// fx_impact.cpp:36-69       the first hit takes ImpactTrace, and no other; one made on this tick takes none
/// c_tf_player.cpp:646-676   C_TFRagdoll::ImpactTrace: a blast's trace times 4000 through the body's middle; else 4000 along the shot where it struck
/// c_baseanimating.cpp:5236-5246   the body is the one whose hitbox was struck, and stays the one asked
/// </code>
/// </remarks>
public sealed class AffectRagdollsConformanceTests
{
    private const int First = RagdollProps.FirstCorpseEntityIndex, Later = 400;

    /// <summary>A shot into the wall past a corpse that lies still, through one end of it: that end goes, along the shot, and the corpse lives on.</summary>
    [TestCase(1)]
    [TestCase(2)]
    public void Impact_PastACorpse_PushesTheBodyStruck(int element)
    {
        Vector3[] before = [];
        Vector3[] after = [];
        ShotImpact[] impacts = [];
        using DemoHost host = Played(DemoOfADeath(6f, 0f), now =>
        {
            if (now.PlaybackTick == Later)
            {
                CorpseBody body = Corpse(now);
                Moved(now).ShouldBeFalse("the control: it lies still");
                before = Places(body);
                impacts = Shoot(now, before[element]);
                body.Element.ShouldBe(element);
                Moved(now).ShouldBeTrue();
            }

            if (now.PlaybackTick == Later + 1)
            {
                after = Places(Corpse(now));
            }
        });

        impacts.ShouldHaveSingleItem().MetRagdoll.ShouldBeTrue();
        float[] went = [.. after.Zip(before, static (now, was) => now.X - was.X)];
        string all = string.Join(' ', went);
        went[element].ShouldBeGreaterThan(2f, all);
        went.Where((_, other) => other != element).Max().ShouldBeLessThan(went[element] / 2f, all);
    }

    /// <summary>
    /// `C_BaseAnimating::TestHitboxes` sets up the corpse's bones, which a ragdoll has from its bodies (`c_baseanimating.cpp:5206-5251`), each turned as
    /// its body is and pinned to its parent (`RagdollGetBoneMatrix`, `ragdoll_shared.cpp:562-585`): the end of a long limb that is bent is struck where
    /// it is, on a line the straight one would not touch.
    /// </summary>
    [Test]
    public void Impact_AtACorpseThatIsBent_StrikesTheLimbWhereItIs()
    {
        const float End = 26f;
        PropModels.ModelFrames frames = JointedBodies().Geometry(string.Empty)!;
        StudioHitbox[] boxes = [.. frames.Hitboxes![0]];
        boxes[1] = boxes[1] with { Max = new Vector3(boxes[1].Max.X, boxes[1].Max.Y, End + 4f) };
        PropModels.ModelFrames limbs = frames with { Hitboxes = [boxes], RagdollRadius = 60f };
        CorpseBodies limbed = new() { Geometry = _ => limbs, ClassModels = JointedBodies().ClassModels };
        float bent = 0f;
        int struck = -1;
        ShotImpact[] impacts = [];
        using DemoHost host = Played(DemoOfADeath(60f, 0f), limbed, now =>
        {
            if (now.PlaybackTick == Death + 2)
            {
                Corpse(now).Ragdoll!.ApplyForceCenter(new Vector3(0f, 8000f, 0f), 1);
                Corpse(now).Ragdoll!.ApplyForceCenter(new Vector3(0f, -8000f, 0f), 0);
            }

            if (now.PlaybackTick > Death + 2 && struck < 0)
            {
                CorpseBody body = Corpse(now);
                (Vector3 Position, Quaternion Orientation)[] at = body.Ragdoll!.State();
                Vector3 joint = at[0].Position + Vector3.Transform(new Vector3(0f, 0f, 10f), at[0].Orientation);
                Vector3 end = joint + Vector3.Transform(new Vector3(0f, 0f, End), at[1].Orientation);
                float off = Vector3.Distance(end, joint + Vector3.Transform(new Vector3(0f, 0f, End), at[0].Orientation));
                bent = MathF.Max(bent, off);
                if (off > 5f)
                {
                    impacts = Shoot(now, end);
                    struck = body.Element;
                }
            }
        });

        bent.ShouldBeGreaterThan(5f, "the control: outside the straight limb, 3.9 to a side");
        impacts.ShouldHaveSingleItem().MetRagdoll.ShouldBeTrue();
        struck.ShouldBe(1);
    }

    /// <summary>"If the ragdoll was created on this tick, then the forces were already applied on the server": the next tick's shot moves it.</summary>
    [TestCase(Death, false)]
    [TestCase(Death + 1, true)]
    public void Impact_AtACorpseMadeThisTick_LeavesIt(int at, bool struck)
    {
        ShotImpact[] impacts = [];
        using DemoHost host = Played(DemoOfADeath(60f, 0f), now =>
        {
            if (now.PlaybackTick == at)
            {
                impacts = Shoot(now, Places(Corpse(now))[0]);
            }
        });

        impacts.ShouldHaveSingleItem().MetRagdoll.ShouldBe(struck);
    }

    /// <summary>Of a corpse and a can on the shot's line the first is struck and the other is not, whichever it is.</summary>
    [TestCase(-20f, false)]
    [TestCase(20f, true)]
    public void Impact_PastACorpseAndAProp_StrikesTheFirstAlone(float can, bool corpseFirst)
    {
        ShotImpact[] impacts = [];
        bool corpseMoved = false, canWoke = false;
        using DemoHost host = Played(
            DemoOfADeath(6f, 0f),
            now =>
            {
                if (now.PlaybackTick == Later)
                {
                    impacts = Shoot(now, Places(Corpse(now))[0]);
                    corpseMoved = Moved(now);
                }

                if (now.PlaybackTick == Later + 1)
                {
                    canWoke = ClientProps.Of(now)!.Moving;
                }
            },
            Spawn(can, 10f));

        (corpseMoved, canWoke).ShouldBe((corpseFirst, !corpseFirst));
        impacts.Length.ShouldBe(corpseFirst ? 1 : 2, "a prop's own mark, and the wall's");
        impacts[^1].MetRagdoll.ShouldBeTrue();
    }

    /// <summary>
    /// Two of the dead on the shot's line, the farther first in the list: the nearer takes it, and the farther answers a later blow with the body it did
    /// before (review 2, item 1).
    /// </summary>
    [Test]
    public void Impact_ThroughTwoCorpses_LeavesTheFarthersBodyAsItWas()
    {
        const int Nearer = First + 500, Limb = 1;
        CorpseBodies jointed = JointedBodies();
        (int Farther, int Nearer) before = default;
        (int Farther, int Nearer) after = default;
        bool alone = false;
        using DemoHost host = Played(DemoOfADeath(6f, 0f), jointed, now =>
        {
            ClientCorpses dead = ClientPhysics.Of(now)!.Corpses;
            if (now.PlaybackTick == Death + 1)
            {
                SceneProp prop = Corpse(now).Prop!;
                dead.Join(PhysicsFrame.Of(now), jointed, prop with { EntityIndex = Nearer, Pose = prop.Pose with { X = prop.Pose.X - 30f } }, -1, 0f);
            }

            if (now.PlaybackTick == Later)
            {
                dead.Bodies.Keys.ShouldBe([First, Nearer], "the control: the farther is asked first");
                before = (dead.Bodies[First].Element, dead.Bodies[Nearer].Element);
                Shoot(now, Places(Corpse(now))[Limb]);
                after = (dead.Bodies[First].Element, dead.Bodies[Nearer].Element);
                alone = !Moved(now);
            }
        });

        before.ShouldBe((0, 0));
        after.ShouldBe((0, Limb));
        alone.ShouldBeTrue();
    }

    /// <summary>A shot that is nowhere near one leaves the surface to throw off what it does.</summary>
    [Test]
    public void Impact_WideOfACorpse_MeetsNothing()
    {
        ShotImpact[] impacts = [];
        using DemoHost host = Played(DemoOfADeath(6f, 0f), now =>
        {
            if (now.PlaybackTick == Later)
            {
                impacts = Shoot(now, Places(Corpse(now))[0] + new Vector3(0f, 12f, 12f));
                Moved(now).ShouldBeFalse();
            }
        });

        impacts.ShouldHaveSingleItem().MetRagdoll.ShouldBeFalse();
    }

    /// <summary>
    /// `CRagdollExplosionEnumerator` (`c_te_explosion.cpp:36-90`): an `env_explosion` throws a corpse as it throws a prop, by 4000 times its trace where a
    /// prop takes 500. Near the edge that is 2.5 away from it and 32 up, for ten kilograms 12,800 a second, which the environment's 2,000 stops; 500 times
    /// it would be 1,600.
    /// </summary>
    [Test]
    public void Receive_AnExplosionBesideACorpse_ThrowsIt()
    {
        Vector3 before = default;
        Vector3 after = default;
        int fired = 0;
        SyntheticEffects.Effect explosion = new(Later, "CTEExplosion", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_vecOrigin[0]"] = PropertyValue.FromFloat(-195f),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(LoosePropFixture.Half),
            ["m_nRadius"] = PropertyValue.FromInt(200),
            ["m_nMagnitude"] = PropertyValue.FromInt(100),
        });
        using DemoHost host = Played(
            DemoOfADeath(6f, 0f, explosion), Bodies(),
            now =>
            {
                before = now.PlaybackTick == Later - 1 ? Places(Corpse(now))[0] : before;
                if (fired == 0 && now.Fired > 0)
                {
                    fired = now.PlaybackTick;
                    Moved(now).ShouldBeTrue();
                }

                after = fired > 0 && now.PlaybackTick == fired + 1 ? Places(Corpse(now))[0] : after;
            });

        fired.ShouldBeGreaterThanOrEqualTo(Later);
        (after - before).Z.ShouldBe(2000f * SyntheticEffects.Interval, 1f);
    }

    /// <summary>`ResetRagdollSleepAfterTime`: whether a shot of this frame has told the corpse it is moving.</summary>
    private static bool Moved(DemoHost host) => Corpse(host).Ragdoll!.LastOriginChange.CompareTo(host.CurTime) == 0;

    private static CorpseBody Corpse(DemoHost host) => ClientPhysics.Of(host)!.Corpses.Bodies[First];

    private static Vector3[] Places(CorpseBody body) => [.. body.Ragdoll!.State().Select(static at => at.Position)];

    /// <summary>A trace of this client's along x through a place, from 50 short of it into a wall 50 past; what it left on the list.</summary>
    private static ShotImpact[] Shoot(DemoHost host, Vector3 through)
    {
        ClientShots shots = host.Entities!.TempEntities.ShouldBeOfType<ClientShots>();
        int before = shots.Impacts.Count;
        Vector3 end = through + new Vector3(50f, 0f, 0f);
        shots.Strike(host, 1, 0, 0, through - new Vector3(50f, 0f, 0f), new MeleeHit(end, end, null, null, new BspTrace(1f, -1, default, false), -Vector3.UnitX));
        return [.. shots.Impacts.Skip(before)];
    }

    private static DemoHost Played(byte[] demo, Action<DemoHost> eachFrame, params ClientPropSpawn[] spawns) => Played(demo, JointedBodies(), eachFrame, spawns);

    private static DemoHost Played(byte[] demo, CorpseBodies corpses, Action<DemoHost> eachFrame, params ClientPropSpawn[] spawns)
    {
        ClientPhysicsLevel level = World(Silent(), spawns) with { Corpses = corpses };
        ShotWorld shots = new(
            new MapLevel(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], [])),
            new HitscanTracers(static _ => null), [])
        {
            Collide = static _ => new IvpStaticPropCollide(IvpTestSurface.Boxes((Vector3.Zero, new Vector3(0.1f))), "default"),
            Bodies = new HostBodies(path => path == Can ? null : corpses.Geometry(path)),
        };

        return SyntheticEffects.Played(
            demo,
            host =>
            {
                if (ClientPhysics.Of(host)?.World is not null)
                {
                    eachFrame(host);
                }
            },
            () => new ClientEntityList(static _ => false)
            {
                TempEntities = new ClientShots(() => shots, static () => DemoAppearance.None),
                Physics = new ClientPhysics(() => level),
            });
    }
}

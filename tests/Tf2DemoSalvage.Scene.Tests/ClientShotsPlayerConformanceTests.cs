using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A client bullet a player stops, judged on the host as the shot fires (D283 group G): `CTFPlayer::FireBullet`
/// (`tf_player_shared.cpp:10276-10299`) through `UTIL_PlayerBulletTrace`, whose hitbox trace sets the struck player's bones
/// up on demand (`C_BaseAnimating::TestHitboxes`, `c_baseanimating.cpp`).
/// </summary>
/// <remarks>
/// A shooter at the origin fires along +x at height 40 through a map with nothing in it, over a range of 1000. The one model
/// has one bone at its owner's origin and one hitbox, 10 units about it in x, so a man at 300 is struck at 290 by his
/// hitbox and would be at 276 by his collision box.
/// </remarks>
public sealed class ClientShotsPlayerConformanceTests
{
    private const int Red = 2;
    private const int Blue = 3;
    private const int Shooter = 1;
    private const int Scout = 2;
    private const int Other = 3;
    private const int Rules = 40;

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly HitscanTracers Tracing = new(static path =>
        string.Equals(path, "scripts/" + TfWeaponAliases.Of(0) + ".txt", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"BulletsPerShot\"\t\"1\"\n\"Range\"\t\"1000\"\n}\n")
            : null);

    private static SyntheticEffects.Placed Standing(int entity, float x, int team, int life = 0) =>
        new(
            entity,
            SyntheticEffects.PlayerClass,
            new Dictionary<string, PropertyValue>(SyntheticEffects.Standing(x, 0f, 0f, team), StringComparer.Ordinal)
            {
                ["m_lifeState"] = PropertyValue.FromInt(life),
            });

    /// <summary>The player resource: every man is a scout.</summary>
    private static readonly SyntheticEffects.Placed Scouts = new(
        41,
        SyntheticEffects.ResourceClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["001"] = PropertyValue.FromInt(1),
            ["002"] = PropertyValue.FromInt(1),
            ["003"] = PropertyValue.FromInt(1),
        });

    private static SyntheticEffects.Effect Shot(int tick, int shooter = Shooter) =>
        new(
            tick,
            "CTEFireBullets",
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_vecOrigin"] = PropertyValue.FromVector(0f, 0f, 40f),
                ["m_iPlayer"] = PropertyValue.FromInt(shooter - 1),
            });

    /// <summary>One bone, and one hitbox about it at a bullet's height.</summary>
    private static PropModels.ModelFrames Model() =>
        new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-10f, -10f, 30f), new Vector3(10f, 10f, 50f), 0x40000000)]]);

    /// <summary>What one shot at tick 100 left, over these entities.</summary>
    private static IReadOnlyList<ShotImpact> Fired(bool bodies, params SyntheticEffects.Placed[] entities) =>
        Fired(bodies, [Shot(100)], [], entities);

    private static IReadOnlyList<ShotImpact> Fired(
        bool bodies, SyntheticEffects.Effect[] shots, SyntheticEffects.Change[] changes, params SyntheticEffects.Placed[] entities)
    {
        ShotWorld world = new(Empty, Tracing, []) { Bodies = bodies ? new HostBodies(static _ => Model()) : null };
        StubAppearance appearance = new();
        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([.. entities, Scouts], [], [], changes, shots),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });

        return TimelineMoments.ShotsOf(host).ShouldNotBeNull().Impacts;
    }

    [Test]
    public void Receive_AShotAtAMansHitboxes_StopsOnThemAndNamesHim()
    {
        ShotImpact impact = Fired(bodies: true, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue)).ShouldHaveSingleItem();

        impact.Struck.ShouldBe(Scout);
        impact.End.X.ShouldBe(290f, 0.01f);
        impact.End.Z.ShouldBe(40f, 0.01f);
        impact.Texinfo.ShouldBe(-1, "nothing of the world's surface");
    }

    /// <remarks>`CTraceFilterSimple( this, … )`: a teammate stops a bullet outside Mann vs. Machine.</remarks>
    [Test]
    public void Receive_AShotAtATeammate_StopsOnHim() =>
        Fired(bodies: true, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Red)).ShouldHaveSingleItem().Struck.ShouldBe(Scout);

    /// <remarks>
    /// `GameModeUsesUpgrades()`: `CTraceFilterIgnoreFriendlyCombatItems` passes the teammate over, and the robot behind him
    /// is struck.
    /// </remarks>
    [Test]
    public void Receive_AShotPastATeammateInMannVsMachine_StopsOnTheEnemyBehindHim() =>
        Fired(
            bodies: true,
            Standing(Shooter, 0f, Red),
            Standing(Scout, 300f, Red),
            Standing(Other, 500f, Blue),
            new SyntheticEffects.Placed(
                Rules,
                SyntheticEffects.RulesClass,
                new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_bPlayingMannVsMachine"] = PropertyValue.FromInt(1) }))
            .ShouldHaveSingleItem().Struck.ShouldBe(Other);

    /// <remarks>A dead player is not solid; the living one behind him is the control.</remarks>
    [Test]
    public void Receive_AShotThroughADeadMan_StopsOnTheLivingOneBehind() =>
        Fired(bodies: true, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue, life: 2), Standing(Other, 500f, Blue))
            .ShouldHaveSingleItem().Struck.ShouldBe(Other);

    /// <remarks>With no model to pose, his collision box, `VEC_HULL_MIN` 24 units before his origin, stands in.</remarks>
    [Test]
    public void Receive_AShotAtAManWithNoModel_StopsOnHisCollisionBox()
    {
        ShotImpact impact = Fired(bodies: false, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue)).ShouldHaveSingleItem();

        impact.Struck.ShouldBe(Scout);
        impact.End.X.ShouldBe(276f, 0.01f);
    }

    /// <remarks>
    /// The one model set serves every shot of a map, so the second shot must meet the man's bones posed again for it. Half
    /// a second lies between his move and the shot: longer than the interpolation window.
    /// </remarks>
    [Test]
    public void Receive_AShotAtAManWhoMovedSinceTheLast_StopsWhereHeStandsNow()
    {
        IReadOnlyList<ShotImpact> impacts = Fired(
            bodies: true,
            [Shot(100), Shot(150)],
            [new(110, Scout, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_vecOrigin"] = PropertyValue.FromVectorXY(400f, 0f) })],
            Standing(Shooter, 0f, Red),
            Standing(Scout, 300f, Blue));

        impacts.Select(static impact => impact.Struck).ShouldBe([Scout, Scout]);
        impacts.Select(static impact => MathF.Round(impact.End.X)).ShouldBe([290f, 390f]);
    }
}

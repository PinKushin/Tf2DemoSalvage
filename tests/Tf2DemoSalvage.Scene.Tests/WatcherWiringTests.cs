using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>That a brush entity whose material asks for the local player is given his distance and team (`proxyplayer.cpp:46-108`, B1099).</summary>
public sealed class WatcherWiringTests
{
    private const int Recorder = 3;

    /// <summary>
    /// From the middle of the sign's box to the middle of his hull, 41 above his feet or 31 ducked: 300 along x and 0 up. SourceTV's own
    /// player is drawn by nobody and is asked for his received place.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_ASign_IsGivenTheLocalPlayersDistance(bool drawn)
    {
        ScenePlayer local = new(Recorder, 100f, 0f, 0f, Team: 3, Health: 125, PlayerClass: 1);
        MomentInfo info = Info(Recorder) with { LastReceived = entity => entity == Recorder ? local : null };

        Instance(Sign(), drawn ? [local] : [], info, asks: true).Conditions
            .ShouldBe(new ConditionProxies(WatcherDistance: 300f, OnWatchersTeam: false));
    }

    [Test]
    public void Build_ASignOfHisTeam_SaysSo() =>
        Instance(Sign() with { OfRecordersTeam = true }, [new(Recorder, 100f, 0f, 0f, Team: 3, Health: 125, PlayerClass: 1)], Info(Recorder), asks: true)
            .Conditions.ShouldNotBeNull().OnWatchersTeam.ShouldBeTrue();

    /// <summary>The controls: no local player, and a model whose materials do not ask.</summary>
    [TestCase(null, true)]
    [TestCase(Recorder, false)]
    public void Build_WithNobodyOrNothingAsking_GivesNothing(int? recorder, bool asks) =>
        Instance(Sign(), [new(Recorder, 100f, 0f, 0f, Team: 3, Health: 125, PlayerClass: 1)], Info(recorder), asks).Conditions.ShouldBeNull();

    /// <summary>The two proxies' names and no other's; an index outside the table is none.</summary>
    [TestCase("PlayerProximity", true)]
    [TestCase("playerteammatch", true)]
    [TestCase("Sine", false)]
    public void WearsAWatchersMaterial_AProxy_IsByItsName(string proxy, bool asks)
    {
        MaterialTable table = new();
        int plain = table.Add(new("plain", (0f, 0f, 0f), 1, 1), new ResolvedMaterial(null, null, null, null));
        int asked = table.Add(new("asked", (0f, 0f, 0f), 1, 1), new ResolvedMaterial(null, null, null, null, [new MaterialProxy(proxy)]));

        PropModels.WearsAWatchersMaterial([-1, plain, asked, 99], table).ShouldBe(asks);
        PropModels.WearsAWatchersMaterial([-1, plain, 99], table).ShouldBeFalse();
    }

    private static MomentInfo Info(int? recorder) => new(0d, 0, FirstPerson: false, null, null, 0.015f, 54f, Recorder: recorder);

    /// <summary>A sign 16 deep whose box's middle is at (400, 0, 41).</summary>
    private static SceneProp Sign() =>
        new(20, "*1", SceneModelKind.Brush, new ScenePose { X = 392f, Z = 1f, Scale = 1f }, ClassName: "CFuncRespawnRoomVisualizer")
        {
            Collision = new(1, 0, 0) { Mins = (0f, -64f, 0f), Maxs = (16f, 64f, 80f) },
        };

    private static ModelInstance Instance(SceneProp prop, List<ScenePlayer> players, MomentInfo info, bool asks)
    {
        EntityModelSet models = new() { Geometry = _ => Frames(asks) };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        List<ModelInstance> instances = [];

        scene.Build(players, [], info);
        models.Add([prop], _ => Frames(asks));
        models.Instances([prop], instances);

        return instances.ShouldHaveSingleItem();
    }

    private static PropModels.ModelFrames Frames(bool asks) =>
        new(
            [[
                new PropVertex(0f, 0f, 0f, 0f, 0f, 0),
                new PropVertex(1f, 0f, 0f, 1f, 0f, 0),
                new PropVertex(1f, 1f, 0f, 1f, 1f, 0),
            ]],
            new Dictionary<int, (int, int, float)>(),
            [],
            [])
        {
            AsksTheWatcher = asks,
        };
}

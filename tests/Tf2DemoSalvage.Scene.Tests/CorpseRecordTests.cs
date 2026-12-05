using System.Collections.Generic;
using System.Numerics;
using System.Threading;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Every corpse simulated once, straight through, and a seek reading the record (D181).
/// </summary>
/// <remarks>
/// **The control is straight-through live play.** The record's whole claim is that it holds what the viewer would have computed
/// playing forward tick by tick, so each test puts the same corpses through the live path and compares, rather than asserting a
/// number derived a second way.
/// </remarks>
public sealed class CorpseRecordTests
{
    private const int Death = 66;

    private const int End = 132;

    /// <remarks>
    /// **The record equals straight-through play, tick for tick and to the bit** — the same corpse drawn every tick from its death
    /// through the live <see cref="EntityModelSet"/>, against the record's pass over the same prop.
    /// </remarks>
    [Test]
    public void Run_OneCorpse_RecordsWhatStraightThroughPlayComputes()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };
        CorpseRecord record = Recorded(corpse);

        EntityModelSet live = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        List<SceneProp> drawn = [corpse];
        live.Add(drawn, _ => CorpsePhysicsWiringTests.Frames());

        for (int tick = Death; tick <= End; tick++)
        {
            live.CurrentTick = tick;
            live.UpdateClientSideAnimations(drawn);
            live.Instances(drawn, [], seconds: tick * (double)live.IntervalPerTick);

            record.TryGet(corpse.EntityIndex, Death, tick, out (Vector3 Position, Quaternion Orientation)[]? state)
                .ShouldBeTrue($"the record covers tick {tick}");
            state![0].Position.ShouldBe(live.Corpses.Roots[corpse.EntityIndex], $"tick {tick}");
        }

        live.Corpses.Roots[corpse.EntityIndex].Z.ShouldBeLessThan(-1f, "the control: the corpse fell, so the ticks differ");
    }

    /// <remarks>
    /// **The demo's own camera finds the corpse the window's death cam finds** (D272; B876 fix 8c item 3): read from the record
    /// alone, through a reader of its own, at every tick out of order, it is what `ObserverRagdolls.Of` reads over the live
    /// corpses straight-through play simulated. The controls: the corpse moves, and a record not yet run gives none.
    /// </remarks>
    [Test]
    public void Of_RecordedCorpses_AreWhatTheWindowsDeathCamReads()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { EntityIndex = RagdollProps.FirstCorpseEntityIndex, FirstTick = Death };
        SceneRagdoll[] corpses = [new(100, 0, 3, SceneTeams.Red, 0f, 0f, 0f, false, false, false, false, Death, End, PlayerIndex: 7)];
        CorpseRecord record = Recorded(corpse);
        RecordedObserverRagdolls reader = new(record, corpses, _ => CorpsePhysicsWiringTests.Frames());

        EntityModelSet live = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        List<SceneProp> drawn = [corpse];
        Dictionary<int, ObserverRagdoll?> expected = [];
        live.Add(drawn, _ => CorpsePhysicsWiringTests.Frames());

        for (int tick = Death; tick <= End; tick++)
        {
            live.CurrentTick = tick;
            live.UpdateClientSideAnimations(drawn);
            live.Instances(drawn, [], seconds: tick * (double)live.IntervalPerTick);
            expected[tick] = ObserverRagdolls.Of(corpses, live.Corpses.Roots, 7, tick, live.Corpses.MassCentres, live.Corpses.Placements);
        }

        foreach (int tick in new[] { End, Death, 100, Death + 1, 101 })
        {
            reader.Of(7, tick).ShouldBe(expected[tick], $"tick {tick}");
        }

        expected[End].ShouldNotBe(expected[Death], "the control: the corpse fell");
        new RecordedObserverRagdolls(new CorpseRecord([new RecordedCorpse(corpse, End)]), corpses, _ => CorpsePhysicsWiringTests.Frames())
            .Of(7, Death).ShouldBeNull("the control: a record that has reached nothing gives no corpse");
    }

    /// <remarks>
    /// **The pass ahead of the record waits for it** (B876 fix 8d item 4): the checkpoint pass's reader asks for a tick the
    /// window's record has not reached, so without a wait its death cam found no corpse there and aimed elsewhere. Made
    /// deterministic by the record's own count of waiters: the reader is asked first, on a thread of its own, and the record
    /// runs only once that reader is waiting on it — so the answer is the recorded corpse, never the "not reached yet" null.
    /// The controls: the corpse the reader of a finished record finds there; a cancelled wait ends with none; a record whose
    /// run ended early (cancelled) ends the wait too.
    /// </remarks>
    [Test]
    public void Of_APassAheadOfTheRecord_WaitsForItsTick()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { EntityIndex = RagdollProps.FirstCorpseEntityIndex, FirstTick = Death };
        SceneRagdoll[] corpses = [new(100, 0, 3, SceneTeams.Red, 0f, 0f, 0f, false, false, false, false, Death, End, PlayerIndex: 7)];
        ObserverRagdoll? expected = new RecordedObserverRagdolls(Recorded(corpse), corpses, _ => CorpsePhysicsWiringTests.Frames()).Of(7, 100);
        CorpseRecord record = new([new RecordedCorpse(corpse, End)]);
        RecordedObserverRagdolls reader = new(record, corpses, _ => CorpsePhysicsWiringTests.Frames(), CancellationToken.None);
        ObserverRagdoll? found = null;
        Thread asking = new(() => found = reader.Of(7, 100));

        asking.Start();
        SpinWait.SpinUntil(() => record.Waiters > 0 || !asking.IsAlive);
        record.Waiters.ShouldBe(1, "the reader waits for a tick the record has not reached");
        record.Run(_ => CorpsePhysicsWiringTests.Frames(), createWorld: null, surfaces: new([]), intervalPerTick: 1f / 66f, CancellationToken.None);
        asking.Join();

        expected.ShouldNotBeNull("the control: the record holds a corpse at 100");
        found.ShouldBe(expected);

        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        new RecordedObserverRagdolls(new CorpseRecord([new RecordedCorpse(corpse, End)]), corpses, _ => CorpsePhysicsWiringTests.Frames(), cancelled.Token)
            .Of(7, 100).ShouldBeNull("the control: a cancelled wait ends with no corpse");

        CorpseRecord stopped = new([new RecordedCorpse(corpse, End)]);
        Should.Throw<System.OperationCanceledException>(() =>
            stopped.Run(_ => CorpsePhysicsWiringTests.Frames(), createWorld: null, surfaces: new([]), intervalPerTick: 1f / 66f, cancelled.Token));
        new RecordedObserverRagdolls(stopped, corpses, _ => CorpsePhysicsWiringTests.Frames(), CancellationToken.None)
            .Of(7, 100).ShouldBeNull("the control: a record whose run ended early ends the wait");
    }

    /// <remarks>
    /// **A record started already cancelled still ends** (B876 review 9, Sonnet 2): a task cancelled before its body ran never
    /// ran it, so <see cref="CorpseRecord.Ended"/> stayed false and a reader with no cancellation of its own waited forever.
    /// Started with a cancelled token: the start completes having run nothing, the record has ended, and a reader asking for a
    /// tick it never reached is let go with no corpse. The control: nothing was recorded.
    /// </remarks>
    [Test]
    public void Start_WithATokenCancelledBeforeItRuns_EndsTheRecordAndLetsItsReadersGo()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { EntityIndex = RagdollProps.FirstCorpseEntityIndex, FirstTick = Death };
        SceneRagdoll[] corpses = [new(100, 0, 3, SceneTeams.Red, 0f, 0f, 0f, false, false, false, false, Death, End, PlayerIndex: 7)];
        CorpseRecord record = new([new RecordedCorpse(corpse, End)]);
        using CancellationTokenSource cancelled = new();

        cancelled.Cancel();

        System.Threading.Tasks.Task started = record.Start(_ => CorpsePhysicsWiringTests.Frames(), createWorld: null, surfaces: new([]), intervalPerTick: 1f / 66f, cancelled.Token);

        ((System.IAsyncResult)started).AsyncWaitHandle.WaitOne(System.TimeSpan.FromMinutes(1)).ShouldBeTrue("the start completed");
        record.Ended.ShouldBeTrue();
        record.Reached.ShouldBe(int.MinValue, "the control: it recorded nothing");
        new RecordedObserverRagdolls(record, corpses, _ => CorpsePhysicsWiringTests.Frames(), CancellationToken.None)
            .Of(7, 100).ShouldBeNull("a reader with no cancellation of its own is let go");
    }

    /// <remarks>
    /// **The record's set forgets what it resolved, tick by tick** (finding 82): it has no world collation, and every
    /// tick hands it a new corpse object, so a resolution kept until a collation swept it was kept for the whole demo —
    /// 0.7 GB of heap on f12 and a GC pause about 1 ms a frame higher. Three hundred ticks hold the last two.
    /// </remarks>
    [Test]
    public void AdvanceCorpsesAlone_ThreeHundredTicksOfNewObjects_HoldsOnlyTheLastTwo()
    {
        EntityModelSet models = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        SceneProp first = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };
        models.Add([first], _ => CorpsePhysicsWiringTests.Frames());

        for (int tick = Death; tick < Death + 300; tick++)
        {
            models.CurrentTick = tick;
            models.AdvanceCorpsesAlone([first with { }], tick * (double)models.IntervalPerTick);
        }

        models.ResolutionsHeld.ShouldBeLessThanOrEqualTo(2);
    }

    /// <remarks>
    /// **A seek anywhere the record has reached reads it: no world is built and nothing is stepped**, and the corpse stands where
    /// the record says.
    /// </remarks>
    [Test]
    public void Advance_WithARecordThatHasReachedTheTick_ReadsItAndStepsNothing()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };
        CorpseRecord record = Recorded(corpse);

        EntityModelSet models = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        models.Corpses.Record = record;
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => CorpsePhysicsWiringTests.Frames());

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 * (double)models.IntervalPerTick);

        models.Corpses.Rebuilds.ShouldBe(0, "no world was built");
        models.Corpses.Steps.ShouldBe(0, "nothing was stepped");
        record.TryGet(corpse.EntityIndex, Death, 100, out (Vector3 Position, Quaternion Orientation)[]? state).ShouldBeTrue();
        models.Corpses.Roots[corpse.EntityIndex].ShouldBe(state![0].Position, "the corpse stands where the record says");
    }

    /// <remarks>
    /// **A seek into the record carries the physics updates too** (B702, finding 107): a falling corpse is awake every step, so at
    /// tick 100 it has had 34 since its death at 66, and the record hands the seek that same update.
    /// </remarks>
    [Test]
    public void Advance_WithARecordThatHasReachedTheTick_PublishesItsPhysicsUpdate()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };
        CorpseRecord record = Recorded(corpse);

        EntityModelSet models = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        models.Corpses.Record = record;
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => CorpsePhysicsWiringTests.Frames());

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 * (double)models.IntervalPerTick);

        models.Corpses.Steps.ShouldBe(0, "the control: nothing was stepped, so the update came from the record");
        record.UpdateAt(corpse.EntityIndex, Death, 100)!.Count.ShouldBe(100 - Death);
        models.Corpses.Updates[corpse.EntityIndex].ShouldBeSameAs(record.UpdateAt(corpse.EntityIndex, Death, 100));
    }

    /// <remarks>
    /// **A seek back to the death tick through the record leaves no update** (B702): the corpse there is a new <c>CRagdoll</c>
    /// with none yet, its bounds the radius cube. The update the seek to tick 100 published, with its count of 34, must not
    /// stay behind for the death pose: its box and count would cull and shade the standing body by the fallen one's.
    /// </remarks>
    [Test]
    public void Advance_BackToTheDeathTickThroughTheRecord_LeavesNoUpdate()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };
        CorpseRecord record = Recorded(corpse);

        EntityModelSet models = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        models.Corpses.Record = record;
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => CorpsePhysicsWiringTests.Frames());

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 * (double)models.IntervalPerTick);
        models.Corpses.Updates.ContainsKey(corpse.EntityIndex).ShouldBeTrue("the control: tick 100 published an update");

        models.CurrentTick = Death;
        models.Instances(drawn, [], seconds: Death * (double)models.IntervalPerTick);

        models.Corpses.Steps.ShouldBe(0, "the record answered both seeks");
        models.Corpses.Updates.ContainsKey(corpse.EntityIndex).ShouldBeFalse();
    }

    /// <remarks>**Past what the record has reached, the live path runs as before** — D179's replay is the fallback.</remarks>
    [Test]
    public void Advance_PastWhatTheRecordHasReached_FallsBackToTheLiveWorld()
    {
        SceneProp corpse = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };

        EntityModelSet models = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        models.Corpses.Record = new CorpseRecord([new RecordedCorpse(corpse, End)]);
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => CorpsePhysicsWiringTests.Frames());

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 * (double)models.IntervalPerTick);

        models.Corpses.Rebuilds.ShouldBe(1, "the unrun record left the live world to do it");
        models.Corpses.Steps.ShouldBe(100 - Death);
    }

    /// <remarks>
    /// **Each corpse carries its own resolved prop to its next tick** (B574, finding 91): the record hands a corpse back as
    /// the last tick resolved it, so its sequence is not copied whole every tick. Two corpses far apart, the second
    /// listed first and dying later, so the alive list's order and its indices into the record differ for five ticks:
    /// a write-back to the wrong corpse moves one onto the other's prop. The record must equal straight-through play of
    /// the same two, whose drawn list keeps what each tick resolved, as the live frame's does.
    /// </remarks>
    [Test]
    public void Run_TwoCorpsesDyingApart_RecordsWhatStraightThroughPlayComputes()
    {
        SceneProp early = CorpsePhysicsWiringTests.Corpse() with { FirstTick = Death };
        SceneProp late = early with
        {
            EntityIndex = early.EntityIndex + 1,
            FirstTick = Death + 5,
            Pose = early.Pose with { X = early.Pose.X + 2000f },
        };

        CorpseRecord record = new([new RecordedCorpse(late, End), new RecordedCorpse(early, End)]);
        record.Run(_ => CorpsePhysicsWiringTests.Frames(), createWorld: null, surfaces: new([]), intervalPerTick: 1f / 66f, CancellationToken.None);

        EntityModelSet live = new() { Geometry = _ => CorpsePhysicsWiringTests.Frames() };
        live.Add([early, late], _ => CorpsePhysicsWiringTests.Frames());
        List<SceneProp> drawn = [early];

        for (int tick = Death; tick <= End; tick++)
        {
            if (tick == late.FirstTick)
            {
                drawn.Insert(0, late);
            }

            live.CurrentTick = tick;
            live.UpdateClientSideAnimations(drawn);
            live.Instances(drawn, [], seconds: tick * (double)live.IntervalPerTick);

            foreach (SceneProp corpse in drawn)
            {
                record.TryGet(corpse.EntityIndex, corpse.FirstTick!.Value, tick, out (Vector3 Position, Quaternion Orientation)[]? state)
                    .ShouldBeTrue($"the record covers entity {corpse.EntityIndex} at tick {tick}");
                state![0].Position.ShouldBe(live.Corpses.Roots[corpse.EntityIndex], $"entity {corpse.EntityIndex} at tick {tick}");
            }
        }
    }

    /// <summary>A record run to completion over one corpse, living from its death to <see cref="End"/>.</summary>
    private static CorpseRecord Recorded(SceneProp corpse)
    {
        CorpseRecord record = new([new RecordedCorpse(corpse, End)]);
        record.Run(_ => CorpsePhysicsWiringTests.Frames(), createWorld: null, surfaces: new([]), intervalPerTick: 1f / 66f, CancellationToken.None);
        record.Reached.ShouldBe(End, "the control: the pass ran to the corpse's end");
        return record;
    }
}

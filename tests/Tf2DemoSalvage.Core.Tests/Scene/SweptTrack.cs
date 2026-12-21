using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The swept track's generator (B920 round 9, D269): sparse and dense histories
/// side by side, the client clock stepping back or forward, re-sends stamped below the entry before them (flushes),
/// delay rises early and late, a bone controller, and an overlay whose life begins and ends. Extended seeds add round
/// 10's shapes: a second clock step, a re-send stamped 40 to 110 ticks back, a server pause (`svc_SetPause`), and the
/// prop leaving and entering the PVS.
/// </summary>
/// <remarks>
/// The sweep it was written for compared checkpoint windows with the whole timeline, both gone (D283,
/// `docs/findings/118`). The generator stays because the playback suites draw their tracks from it.
/// </remarks>
internal static class SweptTrack
{
    /// <summary>The last base frame's tick: every server tick stays well inside the timestamps' 8 bits.</summary>
    private const int LastTick = 200;

    internal static readonly FixedFacts Facts = new(
        new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
        {
            [SyntheticAnimatingProp.SweptModel] = new([], StaticProp: false, SequenceLoops: null)
            {
                BoneControllers = [new ModelBoneController(0x0001, 0f, 1f, 0)],
            },
        });

    /// <summary>
    /// A seeded track: frames every tick to 10 and every second tick to <see cref="LastTick"/>, each a packet so a
    /// checkpoint can fall anywhere, listing the prop every 2, 4 or 12 ticks from 20 with some listings skipped.
    /// </summary>
    /// <param name="random">The seeded source.</param>
    /// <param name="extended">
    /// Whether to add round 10's shapes, drawn from a second source so the round-9 shape of a seed is unchanged.
    /// </param>
    /// <param name="last">The last frame's tick.</param>
    /// <param name="secondDeep">
    /// Whether an extended seed that steps twice may re-stamp deep a second time, before the second step (round 12).
    /// </param>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] Generate(Random random, bool extended, out int last, bool secondDeep = false) =>
        Generate(random, extended, out last, out _, secondDeep);

    /// <summary>
    /// <see cref="Generate(Random, bool, out int, bool)"/>, and each packet's `net_Tick` by its demo tick, which the
    /// engine model prunes a latch at (round 14, item 4).
    /// </summary>
    /// <param name="random">The seeded source.</param>
    /// <param name="extended">Whether to add round 10's shapes.</param>
    /// <param name="last">The last frame's tick.</param>
    /// <param name="packets">Each packet's demo tick and `net_Tick`.</param>
    /// <param name="secondDeep">Whether a second deep re-stamp may come.</param>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] Generate(
        Random random, bool extended, out int last, out Dictionary<int, int> packets, bool secondDeep = false)
    {
        int every = Pick(random, 2, 4, 12);
        bool resent = random.Next(3) == 0;

        // The clock: none, or a step of the lag at an even tick (positive is back, below 10 a drift, not a slam).
        int lagStep = random.Next(3) == 0 ? 0 : Pick(random, -20, -6, 6, 15, 40, 60);
        int stepAt = 2 * random.Next(Math.Max(7, (lagStep / 2) + 5), 60);

        // Each variable: absent, sparse (a change at about one listing in eight) or dense until a random tick.
        Shape origin = Shape.Draw(random, mayBeAbsent: false);
        Shape cycle = Shape.Draw(random, mayBeAbsent: true);
        Shape controller = Shape.Draw(random, mayBeAbsent: true);
        Shape weight = Shape.Draw(random, mayBeAbsent: true);

        // The overlay's lives: from a listing to a listing, ended by a length of 0, maybe begun again.
        int born = random.Next(1, 60);
        int dies = born + random.Next(10, 120);
        int reborn = random.Next(2) == 0 ? int.MaxValue : dies + random.Next(4, 60);

        List<(int, SetConVarMessage)> conVars = [];

        if (random.Next(4) == 0)
        {
            conVars.Add((2, Ratio(5)));
        }

        if (random.Next(3) != 0)
        {
            conVars.Add((2 * random.Next(12, 80), Ratio(10)));
        }

        Extras extras = extended ? Extras.Draw(new Random(random.Next()), secondDeep) : Extras.None;
        List<(int, INetMessage)> after = [];

        if (extras.PauseAt != int.MaxValue)
        {
            after.Add((extras.PauseAt, new SetPauseMessage(true)));

            if (extras.UnpauseAt != int.MaxValue)
            {
                after.Add((extras.UnpauseAt, new SetPauseMessage(false)));
            }
        }

        float x = 0f;
        float cycleValue = 0.1f;
        float controllerValue = 0.2f;
        float weightValue = 0.8f;
        bool alive = false;
        bool away = false;
        List<SweptFrame> frames = [];

        foreach (int tick in
                 Enumerable.Range(1, 10).Concat(Enumerable.Range(6, (LastTick / 2) - 5).Select(half => half * 2)))
        {
            // A paused server is frozen: its `net_Tick` holds and it sends nothing, so it resumes behind by the pause.
            bool paused = tick > extras.PauseAt && tick <= extras.UnpauseAt;
            int pausedFor = Math.Max(0, Math.Min(tick, extras.UnpauseAt) - extras.PauseAt);
            int server = tick - (tick >= stepAt ? lagStep : 0) - (tick >= extras.SecondStepAt ? extras.SecondStep : 0) -
                pausedFor;
            bool listed = !paused && (tick <= 20 || ((tick - 20) % every == 0 && random.Next(8) != 0));

            // Leaving the PVS, then entering it again with everything restated.
            EntityUpdateType kind = EntityUpdateType.Delta;

            if (listed && tick == extras.LeavesAt)
            {
                (kind, away) = (EntityUpdateType.Leave, true);
            }
            else if (listed && away && tick >= extras.EntersAt)
            {
                (kind, away) = (EntityUpdateType.Enter, false);
            }
            else if (away)
            {
                listed = false;
            }

            if (listed)
            {
                x = origin.Next(random, tick, x);
                cycleValue = cycle.Next(random, tick, cycleValue);
                controllerValue = controller.Next(random, tick, controllerValue);
                weightValue = weight.Next(random, tick, weightValue);
            }

            bool lives = weight.Present && ((tick >= born && tick < dies) || tick >= reborn);
            int? length = listed && alive && !lives ? 0 : null;
            alive = listed ? lives : alive;

            SweptFrame frame = new(
                tick,
                server,
                server,
                x,
                cycle.Present && listed ? cycleValue : null,
                listed && lives ? weightValue : null,
                length,
                controller.Present && listed ? controllerValue : null,
                listed,
                kind);

            frames.Add(frame);

            // A re-send the tick after, stamped below the frame before it, which flushes it
            // (`interpolatedvar.h:709-714`); or, once, stamped 40 to 110 ticks back, below every entry a trim keeps
            // (round 10). Drawn every frame, so a seed's round-9 shape is unchanged.
            int shallow = server - Pick(random, 1, 2, 6);
            bool deep = tick == extras.DeepAt || tick == extras.SecondDeepAt;
            int stamped = deep ? server - extras.DeepBy : shallow;

            if ((resent || deep) && listed && kind == EntityUpdateType.Delta && tick >= 20 &&
                stamped >= EntityState.NetworkBase(server + 1, SyntheticAnimatingProp.EntityIndex))
            {
                frames.Add(
                    frame with { Tick = tick + 1, ServerTick = server + 1, Simulated = stamped, OverlayLength = null });
            }
        }

        last = frames[^1].Tick;
        packets = Packets(frames);
        return SyntheticAnimatingProp.SweptDemo([.. conVars], frames, [.. after]);
    }

    /// <summary>Each frame's demo tick and its packet's `net_Tick`: every swept frame is one packet.</summary>
    internal static Dictionary<int, int> Packets(IEnumerable<SweptFrame> frames) =>
        frames.ToDictionary(frame => frame.Tick, frame => frame.ServerTick);

    private static int Pick(Random random, params int[] choices) => choices[random.Next(choices.Length)];

    /// <summary>`sv_client_min_interp_ratio` and `sv_client_max_interp_ratio`, which pin the watcher's ratio.</summary>
    internal static SetConVarMessage Ratio(int ratio) => new(
    [
        new KeyValuePair<string, string>("sv_client_min_interp_ratio", $"{ratio}"),
        new KeyValuePair<string, string>("sv_client_max_interp_ratio", $"{ratio}"),
    ]);

    /// <summary>
    /// Round 10's shapes, each drawn or not: a second clock step, one re-send 40 to 110 ticks back, a server pause
    /// (maybe never lifted), and a stay outside the PVS. <see cref="int.MaxValue"/> is never.
    /// </summary>
    private readonly record struct Extras(
        int SecondStepAt, int SecondStep, int DeepAt, int DeepBy, int PauseAt, int UnpauseAt, int LeavesAt,
        int EntersAt, int SecondDeepAt = int.MaxValue)
    {
        public static Extras None { get; } = new(
            int.MaxValue, 0, int.MaxValue, 0, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);

        public static Extras Draw(Random random, bool secondDeep)
        {
            bool stepTwice = random.Next(2) == 0;
            bool deep = random.Next(2) == 0;
            bool pause = random.Next(3) == 0;
            bool leave = random.Next(3) == 0;
            int pauseAt = 2 * random.Next(30, 85);
            int leavesAt = 20 + (4 * random.Next(5, 30));
            int secondStepAt = stepTwice ? 2 * random.Next(60, 90) : int.MaxValue;
            Extras drawn = new(
                secondStepAt,
                Pick(random, -15, 12, 30),
                deep ? 2 * random.Next(60, 95) : int.MaxValue,
                random.Next(40, 111),
                pause ? pauseAt : int.MaxValue,
                pause && random.Next(4) != 0 ? pauseAt + (2 * random.Next(2, 15)) : int.MaxValue,
                leave ? leavesAt : int.MaxValue,
                leave ? leavesAt + (2 * random.Next(3, 20)) : int.MaxValue);

            // A second deep re-stamp 2 to 20 ticks before the second step (round 12, Fable's low), drawn last so the
            // round-10 shapes of a seed are unchanged.
            return secondDeep && stepTwice && random.Next(2) == 0
                ? drawn with { SecondDeepAt = secondStepAt - (2 * random.Next(1, 11)) }
                : drawn;
        }
    }

    /// <summary>How one variable changes: never sent, sparsely, or at every listing until it rests.</summary>
    private readonly record struct Shape(bool Present, bool Dense, int RestsAt)
    {
        public static Shape Draw(Random random, bool mayBeAbsent) => new(
            !mayBeAbsent || random.Next(3) != 0, random.Next(2) == 0, random.Next(10, 160));

        /// <summary>The value at a listing: a new one at a change, the same otherwise.</summary>
        public float Next(Random random, int tick, float value)
        {
            bool changes = Present && (Dense ? tick < RestsAt : random.Next(8) == 0);

            // Values on a 1/64 grid inside 0 to 1 (or growing, for the origin), so the wire carries them exactly.
            return changes ? (value + ((1 + random.Next(8)) / 64f)) % 1f : value;
        }
    }
}

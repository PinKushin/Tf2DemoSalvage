using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// B876 session 5h, item 4, on a real match: a client-side-animated entity's per-frame `LATCH_ANIMATION_VAR` latch,
/// through the scene's pass over what `PropsAt` serves.
/// </summary>
/// <remarks>
/// **Why `z1800`**: the era specimens are solo recordings with no buildings; a real match has client-side-animated
/// entities whose pose parameters the wire changes (a sentry's aim). `CDynamicProp` is left out because without the
/// model its zero-cycle-rate exemption (`c_props.cpp:104-117`) cannot be decided.
/// **The prediction**, stepped a tick a frame: after a value settled for 30 ticks, the frame whose packet changes it draws
/// the wire's value (the variable is not armed, so nothing overwrites it), and the next frame draws the OLD value — armed
/// now, its interpolation target an interpolation amount back, where every entry is the old value.
/// </remarks>
public sealed class PoseLatchCorpusTests
{
    private const int SettledTicks = 30;

    [Test]
    public void LatchAnimationVariables_OnARealMatch_DrawsTheWireThenTheOldValue()
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo("z1800"));
        EntityModelSet models = new() { IntervalPerTick = timeline.IntervalPerTick };
        Dictionary<int, (float Value, int Since)> stated = [];
        (int Entity, float Old, float New)? pending = null;
        List<SceneProp> props = [];

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            props.Clear();
            timeline.PropsAt(tick, props);
            List<(int Entity, float Before, float Wire)> changed = [];

            foreach (SceneProp prop in props)
            {
                if (!prop.ClientSideAnimated || prop.Pose.Speed is not null || prop.Pose.PoseParameters.Count == 0 ||
                    prop.ClassName == "CDynamicProp")
                {
                    continue;
                }

                float value = prop.Pose.PoseParameters[0];
                bool known = stated.TryGetValue(prop.EntityIndex, out (float Value, int Since) last);
                bool same = known && BitConverter.SingleToInt32Bits(last.Value) == BitConverter.SingleToInt32Bits(value);

                if (known && !same && tick - last.Since >= SettledTicks)
                {
                    changed.Add((prop.EntityIndex, last.Value, value));
                }

                stated[prop.EntityIndex] = same ? last : (value, tick);
            }

            models.LatchAnimationVariables(props, tick * timeline.IntervalPerTick);

            if (pending is { } check)
            {
                float drawn = Drawn(props, check.Entity);
                drawn.ShouldNotBe(check.New, "the next frame's interpolation overwrites the wire's value");
                drawn.ShouldBe(check.Old, 1e-5f);
                TestContext.Out.WriteLine(
                    $"entity {check.Entity} ({props.Find(prop => prop.EntityIndex == check.Entity)!.ClassName}) at tick {tick - 1}: " +
                    $"{check.Old} -> {check.New}, drawn {check.New} then {drawn}");
                return;
            }

            if (changed.Count > 0)
            {
                (int entity, float before, float wire) = changed[0];
                Drawn(props, entity).ShouldBe(wire, "the frame of the change draws the wire: not armed yet");
                pending = (entity, before, wire);
            }
        }

        Assert.Fail("no client-side-animated entity changed a settled pose parameter in z1800");
    }

    private static float Drawn(List<SceneProp> props, int entity) =>
        props.Find(prop => prop.EntityIndex == entity).ShouldNotBeNull().Pose.PoseParameters[0];
}

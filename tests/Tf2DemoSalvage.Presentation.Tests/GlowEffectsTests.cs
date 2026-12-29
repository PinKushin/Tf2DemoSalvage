using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>What is outlined reaches the device, with what hangs from it and posed where no view drew it (B1228).</summary>
public sealed class GlowEffectsTests
{
    private const string Model = "models/items/medkit_medium.mdl";

    /// <summary>
    /// `GlowObjectDefinition_t::DrawModel` (glow_outline_effect.cpp:383-400): himself and each first move child, but for one with an outline of its
    /// own; nothing of whom nothing draws.
    /// </summary>
    [Test]
    public void Step_APlayerWithHisThings_IsOutlinedWithThem()
    {
        SceneProp[] drawn = [Prop(40, 2), Prop(2), Prop(2), Prop(41, 2), Prop(42, 40), Prop(3), Prop(50)];
        FakeFrameDevice device = Stepped(drawn, [new GlowObject(2, default), new GlowObject(41, default), new GlowObject(9, default)], seen: false);

        device.Glows.Draws.Select(static draw => string.Join(' ', draw.Entities)).ShouldBe(["2 40", "41"]);
    }

    /// <summary>Behind the watcher, or behind a wall, no view posed him: he is posed for this. One a view drew keeps the frame's own.</summary>
    [TestCase(false, new[] { 2 })]
    [TestCase(true, new int[0])]
    public void Step_WhatNoViewDrew_IsPosed(bool seen, int[] posed) =>
        Stepped([Prop(2), Prop(3)], [new GlowObject(2, default)], seen).Glows.Instances.Select(static instance => instance.EntityIndex).ShouldBe(posed);

    private static FakeFrameDevice Stepped(SceneProp[] drawn, GlowObject[] spectated, bool seen)
    {
        DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo([.. drawn.Select(static prop => new SyntheticEffects.Placed(
            prop.EntityIndex, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2)))], [], [], []));
        EntityModelSet models = new();
        FakeFrameDevice device = new();

        models.Add(drawn, static path => Tf2DemoSalvage.Scene.Tests.ModelFramesFixture.OneSecondLoop(path) with
        {
            HeaderBounds = new Content.Assets.StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        });

        if (seen)
        {
            models.Instances(drawn, new List<ModelInstance>());
            models.InView.ShouldContain(2, "the control");
        }

        new GlowEffects(models).Step(new HudState(true, true, 0, 0, false), spectated, host, drawn, device);
        return device;
    }

    private static SceneProp Prop(int entity, int? on = null) => new(entity, Model, SceneModelKind.Studio, new ScenePose { X = 100f }, null) { AttachedTo = on };
}

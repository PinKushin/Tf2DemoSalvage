using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// The outlines TF2 draws through walls, worked out each frame they are asked for and handed to the device (B1228): the list is
/// <see cref="GlowObjects"/>', and what no view drew is posed here, as `DrawModel` poses it (glow_outline_effect.cpp:383-400).
/// </summary>
/// <param name="models">The posed models.</param>
internal sealed class GlowEffects(EntityModelSet models)
{
    private readonly List<GlowObject> _glows = [];
    private readonly List<SceneProp> _undrawn = [];

    /// <summary>Two lists, one a frame: the device may still be drawing the last one's, and the models keep matrices for each list they fill.</summary>
    private readonly List<ModelInstance>[] _instances = [[], []];
    private int _half;

    /// <summary>Works out this frame's outlines and hands them over; only where <see cref="GlowObjects.Shown"/>.</summary>
    /// <param name="state">The frame as the HUD reads it.</param>
    /// <param name="spectated">Those the spectator's HUD switched on.</param>
    /// <param name="host">The client, or null for none.</param>
    /// <param name="drawn">What the moment draws, in view or not.</param>
    /// <param name="device">The device that draws them.</param>
    /// <param name="carts">The map's payload carts, for a demo whose server names none; null without a map.</param>
    public void Step(
        HudState state, IEnumerable<GlowObject> spectated, DemoHost? host, IReadOnlyList<SceneProp> drawn, IFrameDevice device, PayloadCarts? carts)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(device);

        if (host?.Table is not { } table)
        {
            device.SetGlows(GlowFrame.None);
            return;
        }

        GlowObjects.Into(
            state, table, index => host.Entities?.Get(index) is not { IsDormant: false }, spectated, _glows, watcher => carts?.For(watcher, table, host.ModelName));

        Dictionary<int, List<int>> entities = [];

        foreach (GlowObject glow in _glows)
        {
            entities[glow.Entity] = [];
        }

        _undrawn.Clear();

        // `ShouldDraw()`: an entity the moment does not draw has none, nor has what hangs from it.
        foreach (SceneProp prop in drawn)
        {
            bool itself = entities.TryGetValue(prop.EntityIndex, out List<int>? own);

            if (!itself && (prop.AttachedTo is not { } parent || !entities.TryGetValue(parent, out own)))
            {
                continue;
            }

            if (!own!.Contains(prop.EntityIndex))
            {
                own.Insert(itself ? 0 : own.Count, prop.EntityIndex);
            }

            if (!models.InView.Contains(prop.EntityIndex))
            {
                _undrawn.Add(prop);
            }
        }

        List<GlowDraw> draws = [];

        foreach (GlowObject glow in _glows)
        {
            if (entities[glow.Entity] is { Count: > 0 } list && list[0] == glow.Entity)
            {
                draws.Add(new GlowDraw(glow.Color * glow.Alpha, glow.Alpha, list));
            }
        }

        List<ModelInstance> instances = _instances[_half];
        _half ^= 1;
        models.ShadowInstances(_undrawn, instances, EntityModelSet.GlowPass);
        device.SetGlows(new GlowFrame(draws, instances));
    }
}

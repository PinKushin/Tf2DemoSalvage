using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>The ring over a dropped flag that empties until it goes home: `CCaptureFlagReturnIcon::DrawReturnProgressBar` (`entity_capture_flag.cpp:2912-3040`, B1351).</summary>
/// <remarks>
/// A server entity, `item_teamflag_return_icon`, made as the flag is dropped and hung over it (`CreateReturnIcon`, `:2408`). It draws a whole ring dim and what is
/// left of the time bright over it, in eighths from the top round to the right, each corner moved along the square's side and not along the arc.
/// </remarks>
internal static class FlagReturnRing
{
    /// <summary>`cl_flag_return_size`: half the ring's width, a cheat's to change (`:27`).</summary>
    /// <param name="conVars">The watcher's console variables, or null for their defaults.</param>
    internal static float SizeOf(Func<string, string?>? conVars) => conVars?.Invoke("cl_flag_return_size") is { } set ? ConVarNumber.GetFloat(set) : 20f;

    private const string Empty = "vgui/flagtime_empty", Full = "vgui/flagtime_full";

    /// <summary>What a level loads for it.</summary>
    internal static IReadOnlyList<string> Materials { get; } = [Empty, Full];

    /// <summary>`Segments` (`:2866-2876`): where each eighth ends on the square, and the way along its side.</summary>
    private static readonly (Vector2 End, Vector2 Swipe)[] Segments =
    [
        (new(1f, 0f), new(1f, 0f)), (new(1f, 0.5f), new(0f, 1f)), (new(1f, 1f), new(0f, 1f)), (new(0.5f, 1f), new(-1f, 0f)),
        (new(0f, 1f), new(-1f, 0f)), (new(0f, 0.5f), new(0f, -1f)), (new(0f, 0f), new(0f, -1f)), (new(0.5f, 0f), new(1f, 0f)),
    ];

    /// <summary>`GetRenderBounds` (`:2891`).</summary>
    /// <param name="at">The icon's origin.</param>
    internal static (Vector3 Min, Vector3 Max) BoxOf(Vector3 at) => (at - new Vector3(20f), at + new Vector3(20f));

    /// <summary>Whether it draws at all: a flag that will go home, in a round where one may be captured, seen from a view that is not on its side.</summary>
    /// <param name="flag">The flag, its owner.</param>
    /// <param name="roundState">`State_Get()`; null for no game rules.</param>
    /// <param name="right">The view's right.</param>
    internal static bool Draws(in SceneFlag flag, int? roundState, Vector3 right) =>
        flag.MaxResetTime > 0f && MathF.Abs(right.Z) <= 0.95f &&
        roundState is not (Hud.HudState.RoundStateTeamWin or Hud.HudState.RoundStatePreround);

    /// <summary>Its corners.</summary>
    /// <param name="flag">The flag.</param>
    /// <param name="at">The icon's origin.</param>
    /// <param name="right">The view's right, which is laid level.</param>
    /// <param name="up">The view's up, which is not.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="size">`cl_flag_return_size`.</param>
    /// <param name="cornersFor">Each material's corners.</param>
    internal static void Build(
        in SceneFlag flag, Vector3 at, Vector3 right, Vector3 up, float curTime, float size, Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        Vector3 color = flag.Team switch
        {
            SceneTeams.Red => Vector3.UnitX,
            SceneTeams.Blu => Vector3.UnitZ,
            _ => new Vector3(200f / 255f),
        };
        Vector3 across = Vector3.Normalize(right with { Z = 0f }) * (size * 2f), down = up * (size * -2f);
        DetailSpriteVertex topLeft = Corner(Vector2.Zero), topRight = Corner(Vector2.UnitX), bottomRight = Corner(Vector2.One), bottomLeft = Corner(Vector2.UnitY);

        cornersFor(Empty).AddRange((ReadOnlySpan<DetailSpriteVertex>)[topLeft, topRight, bottomRight, topLeft, bottomRight, bottomLeft]);

        float progress = flag.ReturnProgress(curTime);
        List<DetailSpriteVertex> into = cornersFor(Full);

        for (int each = 0; each < Segments.Length; each++)
        {
            float ends = (each + 1) * 0.125f;

            if (progress < ends)
            {
                (Vector2 end, Vector2 swipe) = Segments[each];
                float within = Math.Clamp((progress - (ends - 0.125f)) / 0.125f, 0f, 1f);

                into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[Corner(new(0.5f, 0.5f)), Corner(end - (swipe * ((1f - within) * 0.5f))), Corner(end)]);
            }
        }

        DetailSpriteVertex Corner(Vector2 on)
        {
            Vector3 place = at + (across * (on.X - 0.5f)) + (down * (on.Y - 0.5f));

            return new DetailSpriteVertex(place.X, place.Y, place.Z, on.X, on.Y, color.X, color.Y, color.Z, 1f, on.X, on.Y, 0f);
        }
    }
}

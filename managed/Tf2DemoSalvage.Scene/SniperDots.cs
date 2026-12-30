using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Every sniper's dot, as `CSniperDot::DrawModel` draws it (B989).</summary>
/// <remarks>
/// <code>
/// GetRenderingPositions (tf_weapon_sniperrifle.cpp:1491-1581)
///   the owner dormant  → at the entity's own place, size 6
///   the local player   → a line from the view, 384 long, size 2; scoped out but aiming, size 4 times its distance over 200, never less
///   anyone else        → a line from his EyePosition() along his EyeAngles(), MAX_TRACE_LENGTH long, size 6
///   MASK_SHOT, then 4 units back toward the eye
/// DrawModel (:1587-1661)
///   strength = clamp( m_flChargedDamage / 150, 0.1, 1 ), or from m_flChargeStartTime where he holds no sniper rifle
///   DrawSprite( size, alpha 128 ), then DrawSprite( size * strength, alpha 255 )
/// ShouldDraw (:1666-1676):  not EF_NODRAW, not in third person
/// </code>
/// **The line starts where the client has his eyes**: `m_vecViewOffset` goes to the player himself and to SourceTV, so in a recording by a
/// player another sniper's is whatever his baseline said as he entered, as the client that recorded it had it.
/// The dot of the local player is his own view's only while the watcher looks through his eyes; from a camera of the viewer's own, which TF2
/// does not have for a demo a player recorded, he is anyone else.
/// While his taunt's camera is out no dot is drawn, anyone's: `CAM_IsThirdPerson()` is the watcher's own (B1042).
/// *Not built*: the laser of Mann vs. Machine's robots (`ClientThink`).
/// </remarks>
public sealed class SniperDots
{
    /// <summary>`SNIPER_DOT_SPRITE_RED` and `_BLUE` (`:43-44`).</summary>
    public const string RedMaterial = "effects/sniperdot_red.vmt", BlueMaterial = "effects/sniperdot_blue.vmt";

    /// <summary>`TF_TEAM_BLUE`.</summary>
    private const int Blue = 3;

    /// <summary>`MAX_TRACE_LENGTH` (`worldsize.h`).</summary>
    private const float Farthest = SkyboxView.FarPlane;

    /// <summary>`TF_WEAPON_SNIPERRIFLE_DAMAGE_MAX` and `TF_WEAPON_SNIPERRIFLE_CHARGE_PER_SEC`.</summary>
    private const float FullCharge = 150f, ChargePerSecond = 50f;

    private readonly List<Dot> _dots = [];
    private readonly List<(PlacedBatches Placed, List<ParticleBatch> Batches)> _outputs = [];

    private readonly record struct Dot(
        int Entity, string Material, Vector3 Origin, Vector3 End, float Size, float Charge, Func<Vector3, Vector3, Vector3>? OwnView, bool Grows);

    /// <summary>The frame's dots and where each lands, but for the local player's, which each view places.</summary>
    /// <param name="host">The host, its frame run.</param>
    /// <param name="lines">The frame's traces, a sniper and his team to the one that passes over him (<see cref="ClientShots.LinesOf"/>), null before a map; asked with the first dot.</param>
    /// <param name="own">The player whose eyes the watcher looks through, when he is the local player; else null.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Place(DemoHost? host, Func<Func<int, int, Func<Vector3, Vector3, Vector3>>?> lines, int? own)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _dots.Clear();

        Func<int, int, Func<Vector3, Vector3, Vector3>>? line = null;

        if (host?.Entities is not { } entities || host.ThirdPersonView is not null)
        {
            return;
        }

        foreach (ClientEntity entity in entities.All)
        {
            if (entity.SniperDot is not { } dot || entity.IsDormant || (entity.Effects & ClientEntity.NoDrawEffect) != 0 ||
                host.Table?.Resolve(dot.Owner) is not { } sniper || entities.Get(sniper) is not { IsPlayer: true } owner)
            {
                continue;
            }

            (float x, float y, float z) = entity.AbsOrigin;
            Vector3 place = new(x, y, z);
            Dot made = new(
                entity.Index, dot.Team == Blue ? BlueMaterial : RedMaterial, place, place, 6f, Strength(dot, owner, entities, host.CurTime), null, false);

            if (!owner.IsDormant && PlayerNow(host, sniper) is { } player && LineOf(sniper, owner.Team, dot.IsWranglers) is { } trace)
            {
                if (sniper == own)
                {
                    bool grows = !dot.IsWranglers && owner.Conditions.Has(PlayerConditions.Aiming) && !owner.Conditions.Has(PlayerConditions.Zoomed);

                    made = made with { Size = grows ? 4f : 2f, OwnView = trace, Grows = grows };
                }
                else
                {
                    (float fx, float fy, float fz) = AngleVectors.Forward(player.EyePitch ?? 0f, player.EyeYaw ?? 0f);

                    made = made with
                    {
                        End = Landed(trace, new Vector3(player.X, player.Y, player.Z + (player.ViewOffsetZ ?? 0f)), new Vector3(fx, fy, fz), Farthest),
                    };
                }
            }

            _dots.Add(made);
        }

        Func<Vector3, Vector3, Vector3>? LineOf(int player, int team, bool wranglers) =>
            wranglers ? DemoMoments.ShotsOf(host)?.OpposingLineOf(host, player, team) : (line ??= lines())?.Invoke(player, team);
    }

    /// <summary>One view's dots, two sprites each.</summary>
    /// <param name="view">The view.</param>
    /// <param name="sprites">The sprite materials as loaded.</param>
    /// <param name="sees">Whether the view collates a box; null for all.</param>
    /// <param name="slot">Which view's output, each valid until its next draw.</param>
    /// <param name="placeOf">The view's place for a box, which makes each its own placed renderable; null draws them after the walk.</param>
    /// <returns>The batches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sprites"/> is null.</exception>
    public IReadOnlyList<ParticleBatch> Draw(
        BeamView view, IReadOnlyDictionary<string, EngineSprite> sprites, Func<CollatedBox, bool>? sees = null, int slot = 0,
        Func<CollatedBox, int>? placeOf = null)
    {
        ArgumentNullException.ThrowIfNull(sprites);

        while (_outputs.Count <= slot)
        {
            _outputs.Add((new PlacedBatches(), []));
        }

        (PlacedBatches placed, List<ParticleBatch> batches) = _outputs[slot];

        placed.Begin();
        batches.Clear();

        foreach (Dot dot in _dots)
        {
            // `UTIL_SetSize( pDot, -Vector( 4 ), Vector( 4 ) )` round the entity, not where the dot is drawn (`:1451`).
            (Vector3 Min, Vector3 Max) bounds = (dot.Origin - new Vector3(4f), dot.Origin + new Vector3(4f));

            if (!sprites.TryGetValue(dot.Material, out EngineSprite sprite) || (sees is not null && !sees(bounds)))
            {
                continue;
            }

            (Vector3 end, float size) = (dot.End, dot.Size);

            if (dot.OwnView is { } trace)
            {
                end = Landed(trace, view.Origin, view.Forward, 384f);
                size *= dot.Grows ? MathF.Max(1f, Vector3.Distance(end, view.Origin) / 200f) : 1f;
            }

            Sprite(size, 128f / 255f);
            Sprite(size * dot.Charge, 1f);

            void Sprite(float across, float alpha)
            {
                List<DetailSpriteVertex> corners;

                if (placeOf is not null)
                {
                    corners = placed.Next(PlacedBatches.Of(placeOf(bounds), bounds, dot.Entity, dot.Origin), sprite.Material);
                }
                else
                {
                    corners = [];
                    batches.Add(new ParticleBatch(corners, sprite.Material));
                }

                (Vector3 right, Vector3 up) = Facing(view, end);
                (Vector3 color, float opacity) = EntitySprites.ShaderInput(sprite, RenderModes.Normal, Vector3.One, alpha);

                EntitySprites.Corners(end, right, up, new SpriteExtents(-0.5f, 0.5f, 0.5f, -0.5f), across, color, opacity, corners);
            }
        }

        placed.AppendTo(batches);

        return batches;
    }

    /// <summary>`tr.endpos + vecDir * -4`.</summary>
    private static Vector3 Landed(Func<Vector3, Vector3, Vector3> trace, Vector3 eye, Vector3 forward, float length) =>
        trace(eye, eye + (forward * length)) - (forward * 4f);

    /// <summary>`DrawSprite`'s axes (`beamdraw.cpp:125-153`): square to the line to the eye, upright by the view's own up.</summary>
    private static (Vector3 Right, Vector3 Up) Facing(in BeamView view, Vector3 at)
    {
        Vector3 toward = view.Origin - at;

        if (toward.Length() < 0.001f)
        {
            return (Vector3.UnitX, Vector3.UnitY);
        }

        toward = Vector3.Normalize(toward);
        Vector3 right = Vector3.Cross(view.Up, toward);

        if (right.Length() >= 0.001f)
        {
            right = Vector3.Normalize(right);

            return (right, Vector3.Cross(toward, right));
        }

        Vector3 up = Vector3.Normalize(Vector3.Cross(toward, view.Right));

        return (Vector3.Cross(up, toward), up);
    }

    private static float Strength(ClientSniperDot dot, ClientEntity owner, ClientEntityList entities, float now)
    {
        // A Wrangler's by the clock alone, at the plain rate (`tf_weapon_laser_pointer.cpp:450-451`).
        if (!dot.IsWranglers && owner.ActiveWeapon is { } held && entities.Get(held) is { } weapon &&
            weapon.ClassName?.StartsWith("CTFSniperRifle", StringComparison.Ordinal) == true)
        {
            return Math.Clamp(weapon.Weapon.ChargedDamage / FullCharge, 0.1f, 1f);
        }

        float rate = ChargePerSecond * (!dot.IsWranglers && owner.Conditions.Has(PlayerConditions.SniperChargeRageBuff) ? 1.25f : 1f);

        // `RemapValClamped( flLifeTime, 0.0, 150 / flChargePerSec, 0.1f, 1.0f )`.
        return 0.1f + (0.9f * Math.Clamp((now - dot.ChargeStartTime) / (FullCharge / rate), 0f, 1f));
    }

    private static ScenePlayer? PlayerNow(DemoHost host, int entity)
    {
        foreach (ScenePlayer player in host.PlayersNow())
        {
            if (player.EntityIndex == entity)
            {
                return player;
            }
        }

        return null;
    }
}

using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Where a wrangled sentry's laser ends: the trace of `C_ObjectSentrygun::ClientThink` (`c_obj_sentrygun.cpp:412-440`, B1310).</summary>
public static class SentryLaser
{
    /// <summary>
    /// The place, from the sentry's muzzle to its enemy's middle, or to three quarters of the eyes of the one it aims itself at, for every sentry of a
    /// frame (<see cref="ClientEntityList.LaserEnds"/>).
    /// </summary>
    /// <param name="host">The host, at the frame asking; null for none.</param>
    /// <returns>A sentry, its `m_hEnemy` and its `m_hAutoAimTarget` or null, to the trace's end; null before a map.</returns>
    /// <remarks>
    /// A sentry without a muzzle of its level, or that its model does not pose, has none and its beam stays. TF2 traces from a place it never set there
    /// (`GetAttachment` leaves `vecMuzzleOrigin` as it was, :427); no model of TF2's is such a one.
    /// </remarks>
    public static Func<ClientEntity, ClientEntity, ClientEntity?, Vector3?>? EndsOf(DemoHost? host)
    {
        if (host?.Entities is not { } entities || DemoMoments.ShotsOf(host)?.OpposingLinesOf(host) is not { } lines)
        {
            return null;
        }

        return (sentry, enemy, aimed) =>
        {
            string? muzzle = sentry.Sentry?.Sent.UpgradeLevel switch { 1 => "muzzle", 2 => "muzzle_l", 3 => "rocket_l", _ => null };

            if (muzzle is null || sentry.Builder is not { } builder || entities.Get(builder) is not { } owner ||
                sentry.Model?.LookupAttachment?.Invoke(muzzle) is not (> 0 and int number) ||
                entities.AttachmentToWorld?.Invoke(host, sentry.Index, number) is not { } placed)
            {
                return null;
            }

            return lines(builder, owner.Team)(new Vector3(placed[3], placed[7], placed[11]), AimedAt(enemy, aimed));
        };
    }

    /// <summary>`vEnd` (:432-436).</summary>
    /// <param name="enemy">The enemy.</param>
    /// <param name="aimed">The one it aims itself at, or null.</param>
    /// <returns>The place.</returns>
    internal static Vector3 AimedAt(ClientEntity enemy, ClientEntity? aimed)
    {
        if (aimed is not null)
        {
            (float ax, float ay, float az) = aimed.AbsOrigin;

            return new Vector3(ax, ay, az + (OverheadIcons.EyeHeight(aimed.PlayerClass, aimed.ModelScale) * 0.75f));
        }

        (float x, float y, float z) = enemy.AbsOrigin;
        (float pitch, float yaw, float roll) = enemy.AbsAngles;

        return WorldSpaceCenter.Of(new ScenePose { X = x, Y = y, Z = z, Pitch = pitch, Yaw = yaw, Roll = roll }, enemy.Collision);
    }
}

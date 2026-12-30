using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Where a wrangled sentry's laser ends: the trace of `C_ObjectSentrygun::ClientThink` (`c_obj_sentrygun.cpp:412-440`, B1310).</summary>
public static class SentryLaser
{
    /// <summary>The place, from the sentry's muzzle to its enemy's middle, or to three quarters of the eyes of the one it aims itself at.</summary>
    /// <param name="shots">What to trace against.</param>
    /// <param name="host">The host, at the frame asking.</param>
    /// <param name="sentry">The sentry.</param>
    /// <param name="enemy">Its `m_hEnemy`.</param>
    /// <param name="aimed">Its `m_hAutoAimTarget`, or null.</param>
    /// <returns>The trace's end; null before a map, and for a sentry without such a muzzle.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Vector3? EndOf(ClientShots shots, DemoHost host, ClientEntity sentry, ClientEntity enemy, ClientEntity? aimed)
    {
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(sentry);
        ArgumentNullException.ThrowIfNull(enemy);

        string? muzzle = sentry.Sentry?.Sent.UpgradeLevel switch { 1 => "muzzle", 2 => "muzzle_l", 3 => "rocket_l", _ => null };

        if (muzzle is null || sentry.Builder is not { } builder || host.Entities is not { } entities || entities.Get(builder) is not { } owner ||
            sentry.Model?.LookupAttachment?.Invoke(muzzle) is not (> 0 and int number) ||
            entities.AttachmentToWorld?.Invoke(host, sentry.Index, number) is not { } placed)
        {
            return null;
        }

        return shots.OpposingLineOf(host, builder, owner.Team)?.Invoke(new Vector3(placed[3], placed[7], placed[11]), AimedAt(enemy, aimed));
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

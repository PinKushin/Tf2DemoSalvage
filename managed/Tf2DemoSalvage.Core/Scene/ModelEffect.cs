using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One effect a model's own key values list, which `C_BaseAnimating::DelayedInitModelEffects` starts on an entity that has it (B1026).</summary>
/// <param name="System">`name`.</param>
/// <param name="AttachType">`attachment_type`, by the name `GetAttachTypeFromString` knows it by.</param>
/// <param name="Attachment">`attachment_point`: a name, or a number.</param>
public readonly record struct ModelEffect(string System, string AttachType, string Attachment)
{
    /// <summary>
    /// Those of the models any match has, which a map loads whether or not the demo's table lists them: the server precaches what its own copies of
    /// the models name (`CBaseEntity::PrecacheModelComponents`, `baseentity.cpp:5250-5315`), and an old server's named fewer than today's.
    /// </summary>
    public static IReadOnlyList<string> Systems { get; } =
    [
        "sapper_sentry1_fx", "spark_electric01", "sentry_rocket", "halloween_rockettrail", "blood_trail_red_01_goop", "fuse_sparks", "fuse_spark",
        "candle_light1", "candle_light2",
    ];
}

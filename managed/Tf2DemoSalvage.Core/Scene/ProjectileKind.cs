using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The TF2 projectile base a client class descends from, which decides how it seeds its history at creation and how long
/// its `DrawModel` draws nothing (D283 step 6, group A): its send table descends from the base's.
/// </summary>
public enum ProjectileKind
{
    /// <summary>Not one of these bases.</summary>
    None,

    /// <summary>`C_TFBaseRocket` (`DT_TFBaseRocket`): seeded at `PostDataUpdate`, hidden for 0.2 s from `Spawn`.</summary>
    Rocket,

    /// <summary>`C_TFBaseProjectile` (`DT_TFBaseProjectile`): seeded at `PostDataUpdate`, hidden for 0.1 s from `Spawn`.</summary>
    BaseProjectile,

    /// <summary>`C_TFWeaponBaseGrenadeProj` (`DT_TFWeaponBaseGrenadeProj`): seeded at `OnDataChanged`, never hidden.</summary>
    Grenade,

    /// <summary>
    /// `C_TFGrenadePipebombProjectile` (`DT_TFProjectile_Pipebomb`): a grenade hidden for 0.1 s from its `OnDataChanged`.
    /// </summary>
    Pipebomb,
}

/// <summary>
/// The arrow family, whose `OnDataChanged` replaces the rocket's without calling a base and which thinks on the client
/// (`c_tf_projectile_arrow.cpp:63-140`). Every member is also a <see cref="ProjectileKind.Rocket"/>.
/// </summary>
public enum ArrowFamily
{
    /// <summary>Not an arrow.</summary>
    None,

    /// <summary>`C_TFProjectile_Arrow` and the healing bolt (`DT_TFProjectile_Arrow`): its think hides it while dormant.</summary>
    Arrow,

    /// <summary>`C_TFProjectile_GrapplingHook` (`DT_TFProjectile_GrapplingHook`): its think is its rope only (`:273-276`).</summary>
    GrapplingHook,
}

/// <summary>The send tables that name each <see cref="ProjectileKind"/>.</summary>
public static class ProjectileKinds
{
    /// <summary>`DT_TFBaseRocket`.</summary>
    public const string RocketTable = "DT_TFBaseRocket";

    /// <summary>`DT_TFBaseProjectile`.</summary>
    public const string BaseProjectileTable = "DT_TFBaseProjectile";

    /// <summary>`DT_TFWeaponBaseGrenadeProj`.</summary>
    public const string GrenadeTable = "DT_TFWeaponBaseGrenadeProj";

    /// <summary>`DT_TFProjectile_Pipebomb`.</summary>
    public const string PipebombTable = "DT_TFProjectile_Pipebomb";

    /// <summary>Each kind's table, the most derived first: a class is the first whose table its own descends from.</summary>
    public static IReadOnlyList<(string Table, ProjectileKind Kind)> Tables { get; } =
    [
        (PipebombTable, ProjectileKind.Pipebomb),
        (GrenadeTable, ProjectileKind.Grenade),
        (RocketTable, ProjectileKind.Rocket),
        (BaseProjectileTable, ProjectileKind.BaseProjectile),
    ];

    /// <summary>Each <see cref="ArrowFamily"/>'s table, the most derived first.</summary>
    public static IReadOnlyList<(string Table, ArrowFamily Family)> ArrowTables { get; } =
    [
        ("DT_TFProjectile_GrapplingHook", ArrowFamily.GrapplingHook),
        ("DT_TFProjectile_Arrow", ArrowFamily.Arrow),
    ];

    /// <summary>The table that declares a kind's `m_vInitialVelocity`, or null for none.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The table name.</returns>
    public static string? VelocityTable(ProjectileKind kind) => kind switch
    {
        ProjectileKind.Rocket => RocketTable,
        ProjectileKind.BaseProjectile => BaseProjectileTable,
        ProjectileKind.Grenade or ProjectileKind.Pipebomb => GrenadeTable,
        _ => null,
    };
}

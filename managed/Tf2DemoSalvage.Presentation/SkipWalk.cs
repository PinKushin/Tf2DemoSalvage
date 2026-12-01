namespace Tf2DemoSalvage.Presentation;

/// <summary>A model-decal replay under way: where it is going, whether it is still running, and what its report line says.</summary>
/// <remarks>
/// What is left of the skip walk (B708) since D270 (B876): a seek draws the playthrough, not TF2's `demo_gototick` batches, so
/// only the decals' own replay window (`DecalEffects.Replay`) still walks.
/// </remarks>
/// <param name="target">The tick it replays to.</param>
internal sealed class DecalWalk(int target)
{
    public int Target { get; } = target;

    /// <summary>Whether the decals' replay is still running.</summary>
    public bool DecalsUnderWay { get; set; }

    public SkipCounts Counts { get; } = new();
}

/// <summary>What a decal replay's report line says, added up over its steps.</summary>
internal sealed class SkipCounts
{
    public long LookbackTicks { get; set; }

    public long BuildingTicks { get; set; }

    public long PosingTicks { get; set; }

    public long DecalTicks { get; set; }

    public int DecalStart { get; set; }

    public long DecalSimulate { get; set; }

    public long DecalSetup { get; set; }

    public long DecalSkin { get; set; }
}

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A fixture property's index from its name, the same in every process.</summary>
/// <remarks>
/// **FNV-1a, not <c>string.GetHashCode</c>**, which .NET randomises per process: two names sharing its low byte collided in
/// about one run in 256, one property overwrote the other, and
/// `ReentryPreservesStateTests.WithFullPacketReleases_AnEntityTheFullPacketOmits_ReEntersAsANewObject` failed once in six
/// full runs (B876 session 5m).
/// </remarks>
internal static class StablePropertyIndex
{
    /// <summary>The name's FNV-1a hash, low byte.</summary>
    public static int Of(string name)
    {
        uint hash = 2166136261;

        foreach (char letter in name)
        {
            hash = (hash ^ letter) * 16777619;
        }

        return (int)(hash & 0xFF);
    }
}

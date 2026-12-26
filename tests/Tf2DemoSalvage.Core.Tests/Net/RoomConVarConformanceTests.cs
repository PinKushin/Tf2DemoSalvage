using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>The room effect's two switches, as engine.dll registers them (B1020).</summary>
/// <remarks>
/// **Absent from the SDK**, so read from the static initializers of TF2's x64 <c>engine.dll</c> of 2026-12-23:
///
/// <code>
/// 0x1800025c1  ConVar @1804c82f0 "dsp_off"       default @18035ee48 "0"  flags 0x44000 (FCVAR_CHEAT | FCVAR_ALLOWED_IN_COMPETITIVE)
/// 0x1800026c1  ConVar @1804c8380 "dsp_slow_cpu"  default @18035ee48 "0"  flags 0x10080 (FCVAR_ARCHIVE | FCVAR_DEMO)
/// </code>
/// </remarks>
public sealed class RoomConVarConformanceTests
{
    [TestCase("dsp_off", true)]
    [TestCase("dsp_slow_cpu", false)]
    public void Declaration_ForARoomConVar_MatchesTheRegistration(string name, bool cheat)
    {
        EngineConVar declared = EngineConVars.ByName(name);

        declared.Default.ShouldBe("0");
        declared.Replicated.ShouldBeFalse();
        declared.Cheat.ShouldBe(cheat);
    }
}

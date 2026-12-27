using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>The room effect's own ConVars, as engine.dll registers them (B1020).</summary>
/// <remarks>
/// **Absent from the SDK**, so read from the static initializers of TF2's x64 <c>engine.dll</c> of 2026-12-23:
///
/// <code>
/// 0x1800025c1  ConVar @1804c82f0 "dsp_off"       default @18035ee48 "0"  flags 0x44000 (FCVAR_CHEAT | FCVAR_ALLOWED_IN_COMPETITIVE)
/// 0x180002541  ConVar "dsp_enhance_stereo"         default @18035ee48 "0"  flags 0x80 (FCVAR_ARCHIVE)
/// 0x180002841  ConVar "dsp_volume"                 default "1.0"           flags 0x10080
/// 0x180002641  ConVar "dsp_room"                   default "0"             flags 0x10000 (FCVAR_DEMO)
/// 0x180002681  ConVar "room_type"                  default "0"             flags 0x10000
/// 0x180002881  ConVar "dsp_water"                 default "14"            flags 0x10000
/// 0x180002601  ConVar "dsp_player"                 default "0"             flags 0x10010000 (FCVAR_DEMO, and FCVAR_SERVER_CAN_EXECUTE)
/// 0x180002701 ConVar "dsp_spatial"                default "40"            flags 0x10000
/// 0x1800026c1  ConVar @1804c8380 "dsp_slow_cpu"  default @18035ee48 "0"  flags 0x10080 (FCVAR_ARCHIVE | FCVAR_DEMO)
/// </code>
/// </remarks>
public sealed class RoomConVarConformanceTests
{
    [TestCase("dsp_off", "0", true)]
    [TestCase("dsp_slow_cpu", "0", false)]
    [TestCase("dsp_enhance_stereo", "0", false)]
    [TestCase("dsp_volume", "1.0", false)]
    [TestCase("dsp_room", "0", false)]
    [TestCase("room_type", "0", false)]
    [TestCase("dsp_water", "14", false)]
    [TestCase("dsp_spatial", "40", false)]
    [TestCase("dsp_player", "0", false)]
    public void Declaration_ForARoomConVar_MatchesTheRegistration(string name, string expected, bool cheat)
    {
        EngineConVar declared = EngineConVars.ByName(name);

        declared.Default.ShouldBe(expected);
        declared.Replicated.ShouldBeFalse();
        declared.Cheat.ShouldBe(cheat);
    }
}

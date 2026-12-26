using System.Text;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The room effect's ConVars as a point-of-view recording writes them at its start (B1020), in the words of
/// <c>hudref-cp_process_f12-2026-10-17-pov.dem</c>.
/// </summary>
public sealed class RecordedRoomConVarsTests
{
    [Test]
    public void After_TheOpeningOfARealRecording_HoldsEachValue()
    {
        RecordedRoomConVars recorded = default;

        foreach (string command in (string[])
            [
                "dsp_dist_min \"0\"", "dsp_mix_min \"0.3\"", "dsp_mix_max \"0.8\"", "dsp_db_min \"75\"", "dsp_db_mixdrop \"0.3\"",
                "dsp_room \"0\"", "dsp_water \"0\"", "dsp_spatial \"0\"", "dsp_slow_cpu \"0\"", "dsp_volume \"1\"", "gameui_hide",
            ])
        {
            recorded = recorded.After(Encoding.UTF8.GetBytes(command + "\0"));
        }

        recorded.ShouldBe(new RecordedRoomConVars
        {
            MixMin = 0.3f, MixMax = 0.8f, DecibelsMin = 75f, MixDrop = 0.3f, Water = 0, Spatial = 0, SlowCpu = false, Volume = 1f,
        });
    }

    [TestCase("DSP_WATER 14")]
    [TestCase("dsp_water  \"14\" ")]
    public void After_ACommandSpelledAnotherWay_IsTheSame(string command) =>
        default(RecordedRoomConVars).After(Encoding.UTF8.GetBytes(command)).Water.ShouldBe(14);

    [TestCase("")]
    [TestCase("dsp_water")]
    [TestCase("say dsp_water 2")]
    [TestCase("dsp_mix_max \"nan\"")]
    [TestCase("dsp_volume inf")]
    public void After_AnyOtherCommand_ChangesNothing(string command) =>
        default(RecordedRoomConVars).After(Encoding.UTF8.GetBytes(command)).ShouldBe(default);
}

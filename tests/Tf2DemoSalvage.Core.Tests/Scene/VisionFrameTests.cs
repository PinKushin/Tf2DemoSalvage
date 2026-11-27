using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The view-time half of `ValidateModelIndex` and of a TF weapon's translation (B873 review 6, items 2-3): the watcher's
/// `tf_spectate_pyrovision` read per frame, and the value each update was PLAYED with.
/// </summary>
public sealed class VisionFrameTests
{
    private const string Plain = "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl";

    private const string Pyro = "models/weapons/c_models/c_rainblower/c_rainblower.mdl";

    /// <summary>
    /// **An update keeps the value it was played with** (`c_tf_player.cpp:153-160`, `:8112-8131`): a console change runs
    /// `CalculateVisionUsingCurrentFlags`, which re-validates wearables only, so a weapon translated at an update before the
    /// change keeps that translation and one after takes the new. Frames at 0, 10, 20 (the change), 30.
    /// </summary>
    /// <param name="updateTick">The update's tick.</param>
    /// <param name="expected">The value it was played with.</param>
    [TestCase(5, false)]
    [TestCase(10, false)]
    [TestCase(15, true)]
    [TestCase(25, true)]
    public void PlayedWith_AChangeMidPlayback_SplitsTheUpdatesAtTheFrameBeforeIt(int updateTick, bool expected)
    {
        ConVarPlayback playback = new();

        playback.Observe(0d, false);
        playback.Observe(10d, false);
        playback.Observe(20d, true);
        playback.Observe(30d, true);

        playback.PlayedWith(updateTick).ShouldBe(expected);
    }

    /// <summary>
    /// **A seek backwards replays every update with the value then**, as a demo rewind does: the record starts again. The
    /// control is the same frames with no seek, where the update at 15 kept the old value.
    /// </summary>
    /// <param name="seeksBack">Whether the last frame seeks back to tick 2.</param>
    /// <param name="expected">The value the update at 15 was played with.</param>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void PlayedWith_ASeekBackwards_ReplaysWithTheValueNow(bool seeksBack, bool expected)
    {
        ConVarPlayback playback = new();

        playback.Observe(0d, false);
        playback.Observe(20d, false);
        playback.Observe(seeksBack ? 2d : 30d, true);

        playback.PlayedWith(15).ShouldBe(expected);
    }

    /// <summary>`ConVar::GetBool()` is `!!GetInt()` of the value's `atof` (review 6, item 10).</summary>
    /// <param name="value">The cvar's string.</param>
    /// <param name="expected">Whether it reads as true.</param>
    [TestCase("1", true)]
    [TestCase("1abc", true)]
    [TestCase("0.5", false)]
    [TestCase("2.5", true)]
    [TestCase(" -1", true)]
    [TestCase("abc", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsTrue_ACvarString_ReadsAsAtofTruncated(string? value, bool expected) =>
        LocalVisionHistory.IsTrue(value).ShouldBe(expected);

    /// <summary>
    /// **A local spectator's flags take the cvar of the frame; a player's never do** (`c_tf_player.cpp:8080-8087`), and the
    /// weapon check returns the forced flags first (`:8048-8051`).
    /// </summary>
    /// <param name="spectator">Whether the local player is on `TEAM_SPECTATOR`.</param>
    /// <param name="forced">The freeze cam's forced flags.</param>
    /// <param name="expectedVision">`g_nLocalPlayerVisionFlags` with the cvar on.</param>
    /// <param name="expectedWeapon">The weapons' flags with the cvar on.</param>
    [TestCase(true, 0, VisionModels.PyroFlag, VisionModels.PyroFlag)]
    [TestCase(false, 0, 0, 0)]
    [TestCase(true, VisionModels.HalloweenFlag, VisionModels.PyroFlag, VisionModels.HalloweenFlag)]
    public void At_TheCvarOn_ReachesOnlyASpectatorsUnforcedFlags(bool spectator, int forced, int expectedVision, int expectedWeapon)
    {
        LocalVisionHistory history = new();
        history.Note(0, 0, spectator, forced);

        history.At(5d, spectatePyrovision: true).ShouldBe((expectedVision, expectedWeapon));
    }

    /// <summary>
    /// **A TF weapon's translation uses the flags of the frame that played its update** (review 6, item 3); a wearable's,
    /// this frame's. The cvar turned on at the frame of tick 20: a weapon updated at 10 keeps the plain model, one updated at
    /// 25 takes the Rainblower, and a wearable — no update tick — takes it now.
    /// </summary>
    /// <param name="updatedAt">The weapon's update, or null for a per-draw choice.</param>
    /// <param name="expected">The model drawn at tick 30.</param>
    [TestCase(10, Plain)]
    [TestCase(25, Pyro)]
    [TestCase(null, Pyro)]
    public void Resolve_AWeaponTranslatedAtAnUpdate_TakesTheValueItWasPlayedWith(int? updatedAt, string expected)
    {
        LocalVisionHistory history = new();
        history.Note(0, 0, spectator: true, forced: 0);
        ConVarPlayback playback = new();
        playback.Observe(0d, false);
        playback.Observe(10d, false);
        playback.Observe(20d, true);
        playback.Observe(30d, true);
        (int vision, int weaponVision) = history.At(30d, spectatePyrovision: true);

        new VisionFrame(vision, weaponVision, history, playback)
            .Resolve(Pyro, new VisionModels(null, null, null, null, Plain, Pyro, updatedAt), parachuteActive: false)
            .ShouldBe(expected);
    }
}

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A no-draw entity's prop, built on demand for the moment's hidden pass (B903).</summary>
/// <remarks>
/// **Only a no-draw entity answers.** A holstered weapon carries `EF_NODRAW` and is in no prop list, yet a crit glow on it
/// reads its hitboxes (`particlesystemquery.cpp:392-462`), so the moment asks for it by index. A drawn entity is already in
/// the props, and answering for it too would pose it twice.
/// </remarks>
public sealed class HiddenPropAtTests
{
    private const int Weapon = 30;

    [TestCase(true, true)]
    [TestCase(false, false)]
    public void HiddenPropAt_AnEntityDrawnOrNot_AnswersOnlyWhenHidden(bool hidden, bool answers)
    {
        DemoTimeline timeline = DemoTimeline.ForTracks([Track(hidden)]);

        SceneProp? prop = timeline.HiddenPropAt(Weapon, 10);

        prop?.EntityIndex.ShouldBe(Weapon);
        (prop is not null).ShouldBe(answers);
    }

    [Test]
    public void HiddenPropAt_AnIndexWithNoTrack_IsNull() =>
        DemoTimeline.ForTracks([Track(hidden: true)]).HiddenPropAt(Weapon + 1, 10).ShouldBeNull();

    /// <remarks>**Built once while its pose and facts hold**: the moment asks every frame, and an unchanged answer is reused.</remarks>
    [Test]
    public void HiddenPropAt_AskedAgainAtAnUnchangedPose_ReturnsTheSameProp()
    {
        DemoTimeline timeline = DemoTimeline.ForTracks([Track(hidden: true)]);

        SceneProp? first = timeline.HiddenPropAt(Weapon, 10);

        first.ShouldNotBeNull();
        timeline.HiddenPropAt(Weapon, 15).ShouldBeSameAs(first);
    }

    private static ScenePropTrack Track(bool hidden)
    {
        ScenePropTrack weapon = new(Weapon, "models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", 5);
        weapon.Add(0, new ScenePose { Hidden = hidden });
        return weapon;
    }
}

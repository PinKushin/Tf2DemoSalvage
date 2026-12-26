using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Tests.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A level loads its models in the order the open demo numbers their animations in (B380), on TF2's own hands.</summary>
public sealed class LoadedMapSequenceOrderTests
{
    /// <remarks>
    /// The scout's pistol is drawn on 16 in a demo of May 2013 and on 17 since Halloween 2013, when `r_handposes` was put in before it. A model loaded late,
    /// as this one is, goes through the reader the level load made.
    /// </remarks>
    [TestCase("CTFPlayer", 16)]
    [TestCase("CTFSpellBook", 17)]
    public void Read_ForADemoOfItsTime_DrawsThePistolOnTheDemosNumber(string serverClass, int number)
    {
        Loaded("models/weapons/c_models/c_scout_arms.mdl", protocol: 24, serverClass).Skinned.ShouldNotBeNull().SequenceByLabel("p_draw").ShouldBe(number);
    }

    /// <remarks>
    /// Each animation keeps its own box under its old number: the sticky launcher's of 2008 are today's one place on, `ref` having been put in before them.
    /// The control is that they are not all one box.
    /// </remarks>
    [Test]
    public void Read_ForADemoOf2008_BoundsEachAnimationByItsOwnBox()
    {
        const string StickyLauncher = "models/weapons/v_models/v_stickybomb_launcher_demo.mdl";
        PropModels.ModelFrames then = Loaded(StickyLauncher, protocol: 14, "CTFPlayer");
        PropModels.ModelFrames today = Loaded(StickyLauncher, protocol: 24, "CTFSpellBook");

        StudioBox[] boxes = [.. Enumerable.Range(1, 7).Select(today.RenderBoundsFor)];
        Enumerable.Range(0, 7).Select(then.RenderBoundsFor).ShouldBe(boxes);
        boxes.Distinct().Count().ShouldBeGreaterThan(1);
    }

    /// <remarks>
    /// **The flamethrower and the machete of 2007 to 2010 are gone, and the class's hands are read for them** (B1041), numbered as those were: the old
    /// flamethrower's own list was idle, fire, draw, and the machete's ref, idle, draw and two swings (both read in the 2007 and 2008 files).
    /// The control is the same name in a demo of today's, which has the hands' own numbers.
    /// </remarks>
    [TestCase("models/weapons/v_models/v_flamethrower_pyro.mdl", new[] { "ft_idle", "ft_fire", "ft_draw" }, new[] { 0, 1, 2 })]
    [TestCase("models/weapons/v_models/v_machete_sniper.mdl", new[] { "m_draw", "m_swing_a", "m_swing_b" }, new[] { 2, 3, 4 })]
    public void Read_AWeaponGoneSince2010_IsTheHandsOnTheDemosNumbers(string model, string[] labels, int[] numbers)
    {
        int[] Numbers(int protocol, string serverClass) => [.. labels.Select(Loaded(model, protocol, serverClass).Skinned.ShouldNotBeNull().SequenceByLabel)];

        foreach (int protocol in new[] { 11, 14, 15 })
        {
            Numbers(protocol, "CTFPlayer").ShouldBe(numbers, $"protocol {protocol}");
        }

        Numbers(24, "CTFSpellBook").ShouldNotBe(numbers);
    }

    /// <remarks>The airblast came in June 2008, in the time of protocols 14 and 15; its number is a guess (`sequence-eras.txt`). The control: 2007 had none.</remarks>
    [TestCase(14, 3)]
    [TestCase(15, 3)]
    [TestCase(11, null)]
    public void Read_TheFlamethrowersAirblast_FollowsItsThreeSince2008(int protocol, int? number)
    {
        int found = Loaded("models/weapons/v_models/v_flamethrower_pyro.mdl", protocol, "CTFPlayer").Skinned.ShouldNotBeNull().SequenceByLabel("ft_alt_fire");

        (found == 3 ? found : (int?)null).ShouldBe(number);
    }

    private static PropModels.ModelFrames Loaded(string model, int protocol, string serverClass)
    {
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);
        CarriedItems demo = new() { NetworkProtocol = protocol };
        demo.ServerClasses.Add(serverClass);

        return LoadedMap.Read(
                SyntheticBsp.Build(new Dictionary<int, byte[]>()), game, null, demo, textureQuality: 64, NullLoggerFactory.Instance, "synthetic")
            .Assets.ShouldNotBeNull()
            .LoadModel(model, mustSkin: true).ShouldNotBeNull();
    }
}

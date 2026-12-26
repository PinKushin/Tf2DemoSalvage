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

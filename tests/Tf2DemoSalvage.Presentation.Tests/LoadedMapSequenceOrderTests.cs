using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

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
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);
        CarriedItems demo = new() { NetworkProtocol = 24 };
        demo.ServerClasses.Add(serverClass);

        LoadedMap map = LoadedMap.Read(
            SyntheticBsp.Build(new Dictionary<int, byte[]>()), game, null, demo, textureQuality: 64, NullLoggerFactory.Instance, "synthetic");

        map.Assets.ShouldNotBeNull()
            .LoadModel("models/weapons/c_models/c_scout_arms.mdl", mustSkin: true).ShouldNotBeNull()
            .Skinned.ShouldNotBeNull().SequenceByLabel("p_draw").ShouldBe(number);
    }
}

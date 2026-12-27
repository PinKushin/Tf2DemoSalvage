using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A worn item whose file Valve has moved is drawn from today's (D303), and no other prop's model is changed here (B957).
/// </summary>
/// <remarks>
/// The answer is <see cref="WeaponModels.Shipped"/>, which needs an installed game; it is passed in, so what is tested is
/// which props it is asked about, what it is asked, and what is done with the answer.
/// </remarks>
public sealed class WornItemFilesTests
{
    private const string AWearable = "models/player/items/all_class/a_wearable.mdl";

    private const string Today = "models/today.mdl";

    private const int Hat = 1033;

    /// <remarks>
    /// B1041: a name of a file Valve has moved since. Asked with the wearer's class, which a corpse's copy carries itself: its wearer is on no list
    /// by his corpse.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_AWornItemWhoseFileIsGone_DrawsWhatIsShippedForItsClass(bool corpse)
    {
        SceneProp hat = Prop(wearable: true);
        List<SceneProp> drawn = [corpse ? hat with { TfWearable = false, ItemDefinitionIndex = null, OwnedBy = 900, AttachedTo = 900, GibItem = (Hat, null), WearerClass = 1 } : hat];
        (string, int?, int?)? asked = null;

        WornItemFiles.Resolve(drawn, [Player(3, playerClass: 1)], (wire, item, playerClass) =>
        {
            asked = (wire, item, playerClass);
            return Today;
        });

        asked.ShouldBe((AWearable, Hat, 1));
        drawn[0].ModelPath.ShouldBe(Today);
    }

    /// <remarks>A spy's disguise wears the hats of the class he is disguised as; his own he wears as a spy.</remarks>
    [TestCase(true, 6)]
    [TestCase(false, 8)]
    public void Resolve_ASpysHatWhoseFileIsGone_IsAskedForTheClassThatWearsIt(bool ofDisguise, int expected)
    {
        List<SceneProp> drawn = [Prop(wearable: true) with { OfDisguise = ofDisguise }];
        int? asked = null;

        WornItemFiles.Resolve(drawn, [Player(3, playerClass: 8) with { DisguiseClass = 6 }], (wire, _, playerClass) =>
        {
            asked = playerClass;
            return wire;
        });

        asked.ShouldBe(expected);
    }

    /// <remarks>A wearer this moment does not know is no class, not somebody else's.</remarks>
    [Test]
    public void Resolve_AWearerOnNoList_IsAskedWithNoClass()
    {
        int? asked = 99;

        WornItemFiles.Resolve([Prop(wearable: true)], [Player(8, playerClass: 5)], (wire, _, playerClass) =>
        {
            asked = playerClass;
            return wire;
        });

        asked.ShouldBeNull();
    }

    /// <remarks>
    /// **A weapon, and a dropped one, keep the model the host gave them** (B957): `UpdateModelIndex` chose the first
    /// (`tf_weaponbase.cpp:3462-3484`), the server the second (`tf_dropped_weapon.cpp:98`). The control is a hat beside them.
    /// </remarks>
    [Test]
    public void Resolve_AWeaponAndADroppedOne_KeepTheHostsModel()
    {
        List<SceneProp> drawn =
        [
            Prop(wearable: false) with { WeaponState = EntityState.WeaponActive, ClassName = "CTFRocketLauncher" },
            Prop(wearable: false) with { ClassName = "CTFDroppedWeapon" },
            Prop(wearable: true),
        ];

        WornItemFiles.Resolve(drawn, [], (_, _, _) => Today);

        (drawn[0].ModelPath, drawn[1].ModelPath, drawn[2].ModelPath).ShouldBe((AWearable, AWearable, Today));
    }

    private static SceneProp Prop(bool wearable) =>
        new(
            EntityIndex: 40,
            ModelPath: AWearable,
            Kind: SceneModelKind.Studio,
            Pose: default,
            AttachedTo: 3,
            OwnedBy: 3,
            BoneMerged: true,
            ItemDefinitionIndex: Hat,
            ClassName: "CTFWearable",
            TfWearable: wearable);

    private static ScenePlayer Player(int entityIndex, int playerClass) =>
        new(entityIndex, 0f, 0f, 0f, Team: 3, Health: 150, PlayerClass: playerClass);
}

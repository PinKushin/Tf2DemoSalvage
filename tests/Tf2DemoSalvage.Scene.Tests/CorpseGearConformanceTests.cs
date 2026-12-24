using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What a corpse's copy of a hat takes from the item it copies (B1004): `C_TFPlayer::CreateBoneAttachmentsFromWearables`
/// (`c_tf_player.cpp:10169-10252`), one `C_EconWearableGib` per wearable.
/// </summary>
/// <remarks>
/// The gib holds the item (`SetItem( pEconItemView )`, `:10229`) and the ragdoll's team (`:10238`), and nothing ever sends it an
/// update. So the tint proxy, which asks the item at the draw (`econ_wearable.cpp:476-548`), paints it, while what
/// `CEconEntity::OnDataChanged` alone fills stays empty: `m_MaterialOverrides` (`econ_entity.cpp:1046-1057`) and
/// `m_vecAttachedModels` (`:1073`, `:1079-1131`).
/// </remarks>
public sealed class CorpseGearConformanceTests
{
    private const int Hat = 486;

    private const int Wearer = 3;

    private const string HatModel = "models/hat.mdl";

    /// <summary>`GetTeam()->GetTeamNumber() == TF_TEAM_BLUE` of the gib's own `m_iTeamNum`, the ragdoll's (`:10238`).</summary>
    [TestCase(SceneTeams.Red, 1f, 0f)]
    [TestCase(SceneTeams.Blu, 0f, 1f)]
    public void Instances_ACorpsesPaintedHat_IsTintedForTheCorpsesTeam(int team, float red, float blue) =>
        Drawn(Worn(team, Painted())).Paint.ShouldBe((red, 0f, blue));

    [Test]
    public void Instances_ACorpsesUnpaintedHat_IsNotTinted() => Drawn(Worn(SceneTeams.Red, [])).Paint.ShouldBeNull();

    /// <summary>A forced material and an item's extra models come with a networked update, which a gib never has.</summary>
    [Test]
    public void Instances_ACorpsesHat_HasNeitherItsItemsMaterialNorItsExtraModels()
    {
        SceneProp gib = Worn(SceneTeams.Red, Painted());
        SceneProp living = gib with { ItemDefinitionIndex = Hat, ItemTeam = SceneTeams.Red };

        Drawn(living).MaterialOverride.ShouldBe("models/forced.vmt", "the control: the hat in life");
        Drawn(gib).MaterialOverride.ShouldBeNull();
        DrawnAll(living with { OwnedBy = Wearer }).Count.ShouldBe(2, "the control: the hat and its extra");
        DrawnAll(gib with { OwnedBy = Wearer }).Count.ShouldBe(1);
    }

    /// <summary>`SetBodygroup( 1, pRagdoll->GetClass() - 1 )` when `UsesPerClassBodygroups( GetTeamNumber() )` (`:10245-10249`).</summary>
    [TestCase(SceneTeams.Blu, 14)]
    [TestCase(SceneTeams.Red, 0)]
    public void Fill_AnItemWithAPartPerClass_ShowsTheCorpsesClass(int team, int body) =>
        Worn(team, []).Pose.Body.ShouldBe(body, "group 1, class 5 less one, for the team whose block says so");

    private static SceneProp Worn(int team, IReadOnlyList<EconAttributeValue> attributes)
    {
        SceneRagdoll corpse = new(
            20, Serial: 1, PlayerClass: 5, Team: team, 0f, 0f, 0f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false,
            FirstTick: 100, LastTick: 200)
        {
            Worn =
            [
                new SceneWornItem(HatModel, Hat, Item: new SceneItem(
                    7, "CTFWearable", Hat, new EconAttributeWire(attributes, [], HasValidItemId: true), IsWeapon: false)),
            ],
        };
        List<SceneProp> scene = [];

        RagdollProps.Fill(
            [corpse], tick: 150d, static _ => "models/player/medic.mdl", scene,
            items: ItemSchema.Read(Encoding.UTF8.GetBytes(Schema)), bodygroups: new PartsPerClass(), skins: Weapons().Skins).ShouldBe(2);

        return scene[1];
    }

    /// <summary>The prop as the scene's own delegates draw it, stood on its own: the body it hangs on is not the subject.</summary>
    private static ModelInstance Drawn(SceneProp prop) => DrawnAll(prop)[0];

    /// <summary>With a red player for an owner to be, whose team chooses the extra models.</summary>
    private static List<ModelInstance> DrawnAll(SceneProp prop)
    {
        PropModels.ModelFrames frames = WeaponModelsPaintKitsConformanceTests.Frames();
        EntityModelSet models = new() { Geometry = _ => frames };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger()) { Weapons = Weapons() };
        SceneProp alone = prop with { AttachedTo = null, BoneMerged = false };
        List<ModelInstance> instances = [];

        scene.Build([new ScenePlayer(Wearer, 0f, 0f, 0f, Team: SceneTeams.Red, Health: 125, PlayerClass: 5)], [], default);
        models.Add([alone, alone with { ModelPath = "models/extra.mdl" }], _ => frames);
        models.Instances([alone], instances);

        return instances;
    }

    private static WeaponModels Weapons() => new(
        static path => path == "scripts/items/items_game.txt" ? Encoding.UTF8.GetBytes(Schema) : null, new RecordingLogger());

    /// <summary>A two-team paint: pure red, and pure blue for BLU.</summary>
    private static IReadOnlyList<EconAttributeValue> Painted() => [Float(142, 0xFF0000), Float(261, 0x0000FF)];

    private static EconAttributeValue Float(int definition, float value) => new(definition, BitConverter.SingleToInt32Bits(value));

    /// <summary>Answers with what it was asked, so a body of 14 is group 1 set to 4.</summary>
    private sealed class PartsPerClass : IModelBodygroups
    {
        public int FindBodygroup(string modelPath, string group) => -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) =>
            modelPath == HatModel ? body + (group * 10) + value : body;
    }

    private const string Schema = """
        "items_game"
        {
            "attributes"
            {
                "142" { "name" "set item tint rgb" }
                "261" { "name" "set item tint rgb 2" }
            }
            "items"
            {
                "486"
                {
                    "name" "Hat"
                    "visuals_red"
                    {
                        "material_override" "models/forced"
                        "attached_models" { "0" { "model" "models/extra.mdl" } }
                    }
                    "visuals_blu" { "use_per_class_bodygroups" "1" }
                }
            }
        }
        """;
}

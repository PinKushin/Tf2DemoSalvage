using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.SdkReference;

// Namespaced away from `Tf2DemoSalvage.Corpus.Tests.*`, where `Corpus` binds to the namespace rather than to the helper
// class — the same reason `CorpusHeldWeaponWorldModelTests` beside it gives.
namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// On a real recording, every medigun's and minigun's pose history is the width of its ITEM's model (B873): the client
/// sets that model before the update's latch, so `OnNewModel` sized the history from it.
/// </summary>
/// <remarks>
/// **The output read is the width the build used** (<see cref="ScenePropTrack.PoseParameterWidth"/>), against the item
/// model's parameter count read from the install — `MAX(1, n)`, `SetMaxCount`'s clamp. Before B873 neither weapon sends a
/// model the facts answered for (`CWeaponMedigun` sends none on `cp_fulgur`), so the history kept the constructor's
/// `MAXSTUDIOPOSEPARAM`. z1800 (gcor) is a nine-versus-nine match with medics and heavies on both sides; the control is
/// that it has them, and that the install answers for each item model.
/// </remarks>
public sealed class CorpusWeaponPoseWidthTests
{
    [Test]
    public void Build_TheMedigunsAndMinigunsInZ1800_HaveTheirItemModelsPoseWidth()
    {
        string path = Corpus.Demo("z1800");
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);
        StudioModelFacts facts = game.ModelFacts;

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path), models: facts);

        List<ScenePropTrack> weapons =
        [
            .. timeline.Props.Where(track =>
                track.ClassName is "CWeaponMedigun" or "CTFMinigun"
                && (timeline.IsSourceTv || track.OwnedBy != timeline.RecorderEntityIndex)),
        ];

        weapons.ShouldNotBeEmpty("the control: z1800's medics and heavies hold these");

        weapons.Select(weapon => weapon.ItemDefinitionIndex ?? -1).Where(item => !ByHand.ContainsKey(item)).Distinct()
            .ShouldBeEmpty("items with no hand-read model here; read items_game.txt and add each");

        foreach (ScenePropTrack weapon in weapons)
        {
            string model = ByHand[weapon.ItemDefinitionIndex ?? -1];
            ModelFacts read = facts.FactsOf(model)
                .ShouldNotBeNull($"the control: the install answers for {model}");

            weapon.PoseParameterWidth.ShouldBe(
                System.Math.Max(1, read.PoseParameterLoops.Count),
                $"entity {weapon.EntityIndex}, item {weapon.ItemDefinitionIndex}, {model}");

            // **And the model itself** (B873 review 3, item 12): a width matches any model of the same parameter count, so
            // the path the build set — the client's held model, carried — is read beside it.
            weapon.HeldModel.ShouldBe(model, $"entity {weapon.EntityIndex}, item {weapon.ItemDefinitionIndex}");
        }
    }

    /// <summary>
    /// **Each item's model, read by hand from the shipped `items_game.txt`** (B873 review 2, item 11) — not computed by
    /// `WeaponModels.WorldModel`, the rule under test, which would agree with itself. None of these items names a
    /// `model_world` or a style, so the answer is its `model_player` (prefab-inherited where noted).
    /// </summary>
    /// <remarks>Read 2026-11-27 from the install's `tf/scripts/items/items_game.txt`, the items z1800's weapons state.</remarks>
    private static readonly Dictionary<int, string> ByHand = new()
    {
        // Medi Guns: TF_WEAPON_MEDIGUN and the upgradeable one, prefab `weapon_medigun` (211's styles change only skins).
        [29] = "models/weapons/c_models/c_medigun/c_medigun.mdl",
        [211] = "models/weapons/c_models/c_medigun/c_medigun.mdl",

        // The Kritzkrieg, prefab `weapon_kritzkrieg`.
        [35] = "models/weapons/c_models/c_medigun/c_medigun.mdl",

        // The Quick-Fix, its own `model_player`.
        [411] = "models/weapons/c_models/c_proto_medigun/c_proto_medigun.mdl",

        // Miniguns: TF_WEAPON_MINIGUN and the Carbonado Botkiller Mk.I, prefab `weapon_minigun`.
        [15] = "models/weapons/c_models/c_minigun/c_minigun.mdl",
        [900] = "models/weapons/c_models/c_minigun/c_minigun.mdl",

        // The Iron Curtain, prefab `iron_curtain`.
        [298] = "models/workshop/weapons/c_models/c_iron_curtain/c_iron_curtain.mdl",

        // The Tomislav, prefab `weapon_tomislav` (its styles change only skins).
        [424] = "models/workshop/weapons/c_models/c_tomislav/c_tomislav.mdl",
    };
}

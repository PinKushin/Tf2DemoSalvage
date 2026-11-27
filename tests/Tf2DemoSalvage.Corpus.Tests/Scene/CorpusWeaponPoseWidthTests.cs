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
    /// <summary>`TF_CLASS_MEDIC`.</summary>
    private const int Medic = 5;

    /// <summary>`TF_CLASS_HEAVYWEAPONS`.</summary>
    private const int Heavy = 6;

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

        foreach (ScenePropTrack weapon in weapons)
        {
            int holder = weapon.ClassName == "CWeaponMedigun" ? Medic : Heavy;
            string model = game.Weapons.WorldModel(weapon.ItemDefinitionIndex, weapon.ClassName, holder)
                .ShouldNotBeNull($"the control: the install names entity {weapon.EntityIndex}'s item model");
            ModelFacts read = facts.FactsOf(model)
                .ShouldNotBeNull($"the control: the install answers for {model}");

            weapon.PoseParameterWidth.ShouldBe(
                System.Math.Max(1, read.PoseParameterLoops.Count),
                $"entity {weapon.EntityIndex}, item {weapon.ItemDefinitionIndex}, {model}");
        }
    }
}

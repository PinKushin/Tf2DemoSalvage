using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What <see cref="DemoMoments"/> answers from the host that is not a plain pass-through.</summary>
public sealed class DemoMomentsTests
{
    /// <summary>
    /// A demo whose server holds every holiday off from tick 1 and forces <paramref name="holiday"/> at tick 10:
    /// `tf_force_holidays_off` is read before the calendar, so tick 5 answers no on any date (B848 review 1, Fable).
    /// </summary>
    private static byte[] HolidayForcedAtTen(int holiday) =>
        Core.Tests.SyntheticPlayer.DemoOfOnePlayerWithMessagesAt(
            (1, [new Core.Net.SetConVarMessage([new("tf_force_holidays_off", "1")])]),
            (10, [new Core.Net.SetConVarMessage(
                [new("tf_force_holidays_off", "0"), new("tf_forced_holiday", holiday.ToString(CultureInfo.InvariantCulture))])]),
            (20, []));

    /// <remarks>
    /// **The holiday vision reads the server's ConVars as of its tick** (B848), as the client applies each `net_SetConVar`
    /// as its packet is read: holidays off until tick 10, then Halloween forced, so tick 5 has no flag and tick 15 has it,
    /// whatever the date (review 1, Fable: the calendar control failed on Halloween and full-moon days).
    /// </remarks>
    [Test]
    public void HolidayVisionFlags_BeforeAndAfterTheServerForcedHalloween_FollowsEachTick()
    {
        DemoMoments moments = OpenedDemo.Moments(HolidayForcedAtTen(2));
        using DemoPlayback playback = moments.Playback;

        moments.Run(5d, playing: true);
        int before = moments.HolidayVisionFlags;
        moments.Run(15d, playing: true);

        (before, moments.HolidayVisionFlags).ShouldBe((0, VisionVisibility.HalloweenFlag));
    }

    /// <remarks>
    /// **A match group's description overrides the ConVar** (B848 review 1, Fable): `IsFixedWeaponSpreadEnabled` takes
    /// `BUsesFixedWeaponSpread()` whenever `GetMatchGroupDescription` finds one (`tf_fx_shared.cpp:419-423`). Only the ladder
    /// description sets it (`tf_match_description_comp.cpp:42`), which 6v6 ladder (2) and the event placeholder (8) use;
    /// MvM (0, 1) and casual 12v12 (7) keep the base's false (`tf_match_description.h:167`); a group nothing registers,
    /// and invalid (-1), has none and leaves the ConVar.
    /// </remarks>
    [TestCase(2, false, true)]
    [TestCase(8, false, true)]
    [TestCase(0, true, false)]
    [TestCase(1, true, false)]
    [TestCase(7, true, false)]
    [TestCase(5, true, true)]
    [TestCase(-1, true, true)]
    [TestCase(-1, false, false)]
    public void FixedWeaponSpreadFor_AMatchGroup_OverridesTheConVarWhereItHasADescription(int group, bool conVar, bool expected) =>
        DemoMoments.FixedWeaponSpreadFor(group, conVar).ShouldBe(expected);

    /// <remarks>
    /// **The wiring, which is the only level that could catch this one** (B395).
    /// `RagdollBodygroupConformanceTests` proves `RagdollProps.Fill` computes a corpse's
    /// `m_nBody` when it is handed an appearance and a part table; it says nothing about whether
    /// anything ever hands them over. A supplier nobody sets is exactly the shape this project has
    /// shipped three no-ops through, every one with a green suite
    /// (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
    ///
    /// **Both suppliers are read through the source's own `PropsInto`**, so the assertion fails if
    /// either is dropped on the way to `Fill` — which is the hop that has no other test.
    /// </remarks>
    [Test]
    public void PropsInto_ForACorpse_HandsTheAppearanceAndPartTableToTheBodygroupPass()
    {
        DemoMoments moments = OpenedDemo.Moments(Core.Tests.SyntheticPlayer.DemoOfACorpse(
            5, string.Empty, gear: true, corpseLater: [(110, Core.Schema.EntityUpdateType.Leave)]));
        using DemoPlayback playback = moments.Playback;
        moments.ClassModels = () => _ => "models/player/medic.mdl";
        moments.Appearance = () => new HidesTheHead();
        moments.Bodygroups = () => new OnePart();
        moments.Run(103d, playing: true);

        List<SceneProp> scene = [];
        moments.PropsInto(scene);
        scene.RemoveAll(static prop => prop.EntityIndex < RagdollProps.FirstCorpseEntityIndex);

        // **The corpse itself, which `RagdollProps.Fill` appends before its wearables.**
        scene.ShouldNotBeEmpty("the corpse should have been drawn at all");

        scene[0].Pose.Body.ShouldBe(
            HeadGroup,
            "neither supplier reached RagdollProps.Fill, so every corpse draws at body 0");
    }

    /// <summary>
    /// A corpse is dressed as it is made and never again (`CreateTFRagdoll`, `c_tf_player.cpp:681-993`; B1217): by the client's physics, from the model's
    /// own file, so not by what has loaded, which here is nothing until it is dead; its body and gear, or its pieces, are the same objects frame after
    /// frame. A seek back to it, and one past its death from before it, land on what playing there shows (D270).
    /// </summary>
    [TestCase("m_bGoldRagdoll", ExpectedResult = "3 props, body 4, skin 1, models/player/shared/gold_player.vmt; the last skin 1, models/player/shared/gold_player.vmt")]
    [TestCase("m_bGib", ExpectedResult = "2 props, body 0, skin 0, none; the last skin 0, none")]
    public string PropsInto_ACorpseTheClientMade_IsDressedOnceAndTheSameAfterASeek(string death)
    {
        int asked = 0;
        bool loaded = false;
        DemoMoments moments = Moments(() => asked++);
        using DemoPlayback playback = moments.Playback;

        // The watcher's own appearance and parts are none, so a body that says anything was dressed by the client.
        moments.Run(103d, playing: true);
        List<SceneProp> first = Dead(moments);
        int once = asked;
        loaded = true;

        once.ShouldBeGreaterThan(0, "the control: it was dressed");

        for (double tick = 103.5; tick <= 108d; tick += 0.5)
        {
            moments.Run(tick, playing: true);
            List<SceneProp> later = Dead(moments);
            later.Count.ShouldBe(first.Count);
            later.Zip(first).ShouldAllBe(static pair => ReferenceEquals(pair.First, pair.Second));
        }

        asked.ShouldBe(once);

        moments.Jumps = static () => 1;
        moments.Run(90d, playing: true);
        Dead(moments).ShouldBeEmpty("the control: sought to before it");
        moments.Run(103d, playing: true);
        asked.ShouldBeGreaterThan(once, "the control: played to it again, it was made again");
        Dead(moments).Select(Shown).ShouldBe(first.Select(Shown), "sought back to and played over");

        DemoMoments sought = Moments(static () => { });
        using DemoPlayback other = sought.Playback;
        sought.Run(90d, playing: true);
        sought.Jumps = static () => 1;
        sought.Run(107d, playing: true);
        Dead(sought).Select(Shown).ShouldBe(first.Select(Shown), "jumped past its death from before it");

        moments.Run(108d, playing: true);
        moments.Jumps = static () => 2;
        moments.Run(105d, playing: true);
        Dead(moments).Select(Shown).ShouldBe(first.Select(Shown), "sought back to while it lies there");

        SceneProp body = first[0], last = first[^1];
        return $"{first.Count} props, body {body.Pose.Body}, skin {body.Pose.Skin}, {body.MaterialOverride ?? "none"}; the last skin {last.Pose.Skin}, {last.MaterialOverride ?? "none"}";

        static (int, string, int, int, string?, int?) Shown(SceneProp prop) =>
            (prop.EntityIndex, prop.ModelPath, prop.Pose.Skin, prop.Pose.Body, prop.MaterialOverride, prop.AttachedTo);

        static List<SceneProp> Dead(DemoMoments of)
        {
            List<SceneProp> scene = [];
            of.PropsInto(scene);
            scene.RemoveAll(static prop => prop.EntityIndex < RagdollProps.FirstCorpseEntityIndex);
            return scene;
        }

        DemoMoments Moments(Action dressing)
        {
            CorpseBodies whole = LoosePropFixture.Bodies();
            StudioModelFacts files = new(static _ => SyntheticStudioFile.WithParts("body", "hat", "head"));
            PhysicsBreakPiece[] broken = [new("shard", 0f, 10f), new("shard", 0f, 10f)];
            ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with
            {
                Corpses = new CorpseBodies
                {
                    Geometry = path => loaded ? whole.Geometry(path) : null,
                    ClassModels = whole.ClassModels,
                    Gibs = _ => broken,
                    Appearance = () =>
                    {
                        dressing();
                        return new HidesTheHead();
                    },
                },
            };
            DemoMoments made = OpenedDemo.Moments(
                Core.Tests.SyntheticPlayer.DemoOfACorpse(
                    5, string.Empty, gear: true, corpseLater: [(110, Core.Schema.EntityUpdateType.Leave)], corpseFlags: [death]),
                () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level), Install = () => files });
            made.ClassModels = whole.ClassModels;
            return made;
        }
    }

    /// <summary>
    /// The dead are dressed by all the install says of them (<see cref="CorpseBodies.Of"/>): the class's model, what the hat hides of it, by the model's
    /// own file, and the hat's own skin. Each of the three is another answer without its part of the install.
    /// </summary>
    [Test]
    public void PropsInto_ACorpseOfAnInstall_WearsWhatTheInstallSays()
    {
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-corpse-");

        try
        {
            Write("scripts/playerclasses/medic.txt", Encoding.ASCII.GetBytes("\"PlayerClass\"\n{\n  \"model\" \"models/player/medic.mdl\"\n}\n"));
            Write("models/player/medic.mdl", SyntheticStudioFile.WithParts("body", "hat", "head"));
            Write("scripts/items/items_game.txt", Encoding.ASCII.GetBytes("""
                "items_game"
                {
                    "items"
                    {
                        "30" { "item_slot" "misc" "used_by_classes" { "medic" "1" } "visuals" { "skin" "4" "player_bodygroups" { "head" "1" } } "model_player" "models/hat.mdl" }
                    }
                }
                """));
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());
            ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with { Corpses = CorpseBodies.Of(game, static _ => null) };
            DemoMoments moments = OpenedDemo.Moments(
                Core.Tests.SyntheticPlayer.DemoOfACorpse(5, string.Empty, gear: true),
                () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level), Install = () => game.ModelFacts });
            using DemoPlayback playback = moments.Playback;
            moments.ClassModels = static () => static _ => null;

            moments.Run(103d, playing: true);

            CorpseOutfit made = ClientPhysics.Of(playback.Host)!.Corpses.Outfits.ShouldHaveSingleItem();
            (made.Body?.ModelPath, made.Body?.Pose.Body).ShouldBe(("models/player/medic.mdl", 4));
            made.Worn.Select(static worn => (worn.GibItem?.DefinitionIndex, worn.Pose.Skin)).ShouldBe([(31, 0), (30, 4)]);
        }
        finally
        {
            tf.Delete(recursive: true);
        }

        void Write(string path, byte[] bytes)
        {
            string at = Path.Combine(tf.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            File.WriteAllBytes(at, bytes);
        }
    }

    /// <summary>The part it hides, and so the body a corpse wearing it must have.</summary>
    private const int HeadGroup = 2;

    private sealed class HidesTheHead : IPlayerAppearance
    {
        /// <inheritdoc/>
        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) =>
            itemDefinitionIndex == 30
                ? new ItemBodygroups(new Dictionary<string, int>(), false, HeadGroup, 1)
                : ItemBodygroups.None;

        /// <inheritdoc/>
        public string? ModelOf(int playerClass) => null;

        /// <inheritdoc/>
        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => null;


        /// <inheritdoc/>
        public string? Hands(int playerClass) => null;

        /// <inheritdoc/>
        public SceneTaunt? TauntForScene(string scene) => null;
    }

    private sealed class OnePart : IModelBodygroups
    {
        /// <inheritdoc/>
        public int FindBodygroup(string modelPath, string group) => -1;

        /// <inheritdoc/>
        public int SetBodygroup(string modelPath, int group, int value, int body) =>
            group < 0 ? body : body + group;
    }
}

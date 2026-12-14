using System;
using System.Collections.Generic;
using System.IO;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Working out every model a demo will show, before anything is drawn.
/// </summary>
/// <remarks>
/// **This was <c>MainForm.DemoModelPaths</c> and <c>WornModelPaths</c>** (B188, D90) — a question
/// about a demo and an install, asked from a window, and therefore untested.
///
/// **What is NOT covered here, said rather than left to look covered: the three timeline sources.**
/// Props, viewmodels and held weapons all need a `DemoTimeline`, whose only public factory reads a
/// demo file — so a device-free test cannot reach them, and they are covered end to end by the
/// corpus suites instead. What IS here is the source that needs no demo at all, and it is the one
/// that fails silently.
/// </remarks>
public sealed class DemoModelsTests
{
    // **A roster case was written here and removed, and the reason is worth keeping.** It asserted
    // that `Needed` returns the nine class models with no demo open, using the real locator — and it
    // FAILED, because `Tf2ConfigFiles.DefaultGameFolder` only looks under Program Files (x86) while
    // this machine keeps TF2 on another drive. The code was right; the test was measuring the
    // ENVIRONMENT.
    //
    // Pointing it at a better path would have hidden that rather than fixed it: a deterministic
    // suite that passes or fails on where somebody installed a game is not deterministic. The roster
    // needs an install, so it belongs with the suites that skip without one, alongside the three
    // timeline sources named above.

    [Test]
    public void Sprites_ARopeThatChangesMaterial_BacksOnlyTheMaterialItHeldAsARope()
    {
        // B548: a cable that is a rope under `cable/a.vmt`, then under `cable/b.vmt` is no rope. Both sprites load;
        // only the one held at a rope keyframe gets its `_back` anti-aliasing material.
        Core.Scene.ScenePropTrack cable = new(7, "cable/a.vmt");
        cable.Add(0, new Core.Scene.ScenePose
        {
            Rope = new Core.Scene.SceneRope(
                StartPoint: 1, StartAttachment: 0, EndPoint: 2, EndAttachment: 0, Slack: 120, Length: 300,
                LockedPoints: 3, Flags: 104, Segments: 10, ConstrainBetweenEndpoints: false, Subdiv: 2,
                TextureScale: 1f, Width: 2f, ScrollSpeed: 0f),
        });
        cable.Stamp(0);
        cable.Add(10, new Core.Scene.ScenePose { X = 1f });
        cable.Follow("cable/b.vmt");
        cable.Stamp(10);

        // The two materials come from the table, as the server's `PrecacheModel` of a rope material puts them there.
        HashSet<string> sprites = DemoModels.Sprites(Core.Scene.DemoTimeline.ForPrecaches(
            [Arrival(2, "cable/a.vmt"), Arrival(3, "cable/b.vmt")], [cable]));

        sprites.ShouldContain("cable/a.vmt");
        sprites.ShouldContain("cable/b.vmt");
        sprites.ShouldContain(EntityRopes.BackMaterialPath("cable/a.vmt"));
        sprites.ShouldNotContain(EntityRopes.BackMaterialPath("cable/b.vmt"));
    }

    /// <summary>One <c>modelprecache</c> entry, preloaded at signon.</summary>
    private static Core.Scene.PrecacheArrival Arrival(int index, string name, string table = Core.Scene.ModelPrecache.TableName) =>
        new(table, index, name, Preload: true, Tick: 0, Signon: true);

    /// <remarks>
    /// **The level's model list is the precache tables', as the engine's is** (D283 group D, finding 118; D89):
    /// `SetModel` (engine.dll x64 <c>0x1800a3d10</c>) loads every <c>modelprecache</c> entry carrying <c>RES_PRELOAD</c> as
    /// it arrives, and <c>DynamicModels</c> entries load when an entity names one. So a studio model the tables name is
    /// loaded although no entity in the recording ever uses it, and a sprite (<c>.vmt</c>, <c>.spr</c>) or a brush entry
    /// (<c>*N</c>) is not a studio model and goes on its own list. A sprite the tables name is on <see cref="DemoModels.Sprites"/>.
    /// An entry without <c>RES_PRELOAD</c>, a <c>DynamicModels</c> entry and a studio model arriving mid-match are not loaded
    /// at level load: <see cref="ModelLoader"/> loads each when the engine does. A mid-match sprite is, having no late loader.
    /// This is the engine's list, without D287's step (<see cref="DemoModels.LookAhead"/>, which adds the dynamic entry).
    /// The control: the same timeline with no arrivals lists none of them.
    /// </remarks>
    [Test]
    public void NeededAndSprites_ModelsOnlyThePrecacheTablesPreload_AreListedByKind()
    {
        GameContent game = Empty();
        Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForPrecaches(
        [
            Arrival(2, "models/props/unused.mdl"),
            Arrival(3, "*1"),
            Arrival(4, "sprites/glow.vmt"),
            Arrival(0, "models/items/dynamic.mdl", Core.Scene.ModelPrecache.DynamicTableName),
            new(Core.Scene.ModelPrecache.TableName, 5, "models/props/later.mdl", Preload: false, Tick: 0),
            new(Core.Scene.ModelPrecache.TableName, 6, "sprites/later.vmt", Preload: false, Tick: 0),

            // Mid-match: the studio model loads in the frame that reads it (`ModelLoader.Arrive`), the sprite at level load.
            new(Core.Scene.ModelPrecache.TableName, 7, "models/props/midmatch.mdl", Preload: true, Tick: 900),
            new(Core.Scene.ModelPrecache.TableName, 8, "sprites/midmatch.vmt", Preload: true, Tick: 900),
        ]);
        Core.Scene.DemoTimeline none = Core.Scene.DemoTimeline.ForPrecaches([]);

        DemoModels.Needed(timeline, [], game, lookAhead: false).ShouldBe(["models/props/unused.mdl"]);
        DemoModels.Sprites(timeline).ShouldBe(["sprites/glow.vmt", "sprites/midmatch.vmt", .. HeadLabelMaterials], ignoreOrder: true);
        DemoModels.Needed(none, [], game, lookAhead: false).ShouldBeEmpty("the control: no arrivals");
        DemoModels.Sprites(none).ShouldBe(HeadLabelMaterials, ignoreOrder: true, "the control: no arrivals, only the client's own");
    }

    /// <remarks>
    /// **The dynamic list is the <c>DynamicModels</c> table's studio models** (D283 group D, `GetModel` 0x1801c9d90): what
    /// <see cref="ModelLoader"/> queues. A <c>modelprecache</c> entry and a sprite are not on it. The control: no arrivals.
    /// </remarks>
    [Test]
    public void Dynamic_TheDynamicTablesStudioModels_AreListed()
    {
        Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForPrecaches(
        [
            Arrival(2, "models/props/static.mdl"),
            Arrival(0, "models/items/dynamic.mdl", Core.Scene.ModelPrecache.DynamicTableName),
            Arrival(1, "sprites/dynamic.vmt", Core.Scene.ModelPrecache.DynamicTableName),
        ]);

        DemoModels.Dynamic(timeline).ShouldBe(["models/items/dynamic.mdl"]);
        DemoModels.Dynamic(timeline).Contains("MODELS/ITEMS/DYNAMIC.MDL").ShouldBeTrue("compared without case");
        DemoModels.Dynamic(Core.Scene.DemoTimeline.ForPrecaches([])).ShouldBeEmpty("the control: no arrivals");
        DemoModels.Dynamic(null).ShouldBeEmpty();
    }

    /// <remarks>
    /// **D287 is one step on top, and nothing else differs** (D283 group D): the list with the look-ahead is the list
    /// without it plus <see cref="DemoModels.LookAhead"/>, which holds every <c>DynamicModels</c> entry an entity names (an
    /// item's and any other entity's) and the items' wire models. An entry no entity names stays off: the engine never
    /// reads it, so holding it would be heap the engine does not spend. Without the look-ahead the engine's own list keeps
    /// the signon's table entry and none of the dynamic ones.
    /// </remarks>
    [Test]
    public void Needed_WithAndWithoutTheLookAhead_DifferByTheLookAheadAlone()
    {
        GameContent game = Empty();
        Core.Scene.ScenePropTrack prop = new(5, "models/props/dynamic_prop.mdl");
        prop.Add(1, new Core.Scene.ScenePose());
        Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForPrecaches(
        [
            Arrival(2, "models/props/static.mdl"),
            Arrival(0, "models/props/dynamic_prop.mdl", Core.Scene.ModelPrecache.DynamicTableName),
            Arrival(1, "models/props/dynamic_unnamed.mdl", Core.Scene.ModelPrecache.DynamicTableName),
        ],
        [prop]);
        Core.Scene.CarriedItems carried = [("CTFWearable", 30168)];
        carried.WireModels.Add(StyledHat);

        HashSet<string> without = DemoModels.Needed(timeline, carried, game, lookAhead: false);

        without.ShouldBe(["models/props/static.mdl"]);
        DemoModels.LookAhead(timeline, carried, game).ShouldBe(["models/props/dynamic_prop.mdl", StyledHat], ignoreOrder: true);
        DemoModels.Needed(timeline, carried, game).ShouldBe([.. without, "models/props/dynamic_prop.mdl", StyledHat], ignoreOrder: true);
    }

    /// <remarks>
    /// **A sprite that arrives mid-match is held from the level load** (D287): the engine's `GetModel` (engine.dll x64
    /// <c>0x1800a2da0</c>) reads it in the frame that asks, and a sprite has no late loader here, so the level load holds it
    /// with the look-ahead's models. The control: a studio model arriving at the same tick is left to the frame that reads
    /// it (`ModelLoader.Arrive`).
    /// </remarks>
    [Test]
    public void SpritesAndNeeded_AMidMatchArrival_OnlyTheSpriteIsHeldFromTheLevelLoad()
    {
        Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForPrecaches(
        [
            new(Core.Scene.ModelPrecache.TableName, 2, "sprites/late_glow.vmt", Preload: true, Tick: 900, Signon: false),
            new(Core.Scene.ModelPrecache.TableName, 3, "models/props/late.mdl", Preload: true, Tick: 900, Signon: false),
        ]);

        (DemoModels.Sprites(timeline).Contains("sprites/late_glow.vmt"),
            DemoModels.Needed(timeline, [], Empty()).Contains("models/props/late.mdl")).ShouldBe((true, false));
    }

    /// <remarks>
    /// **The look-ahead's wire models are on the list and the worn list** (D283 group D): a wearable draws the model the
    /// server networked, its backpack style included (`CTFWearable::GetWorldModelIndex`, tf_item_wearable.cpp:453-509),
    /// and that is the `DynamicModels` entry the engine loads when the entity names it. A sprite the wire named is not a
    /// studio model and stays off. The control: the same pairs in a plain set carry no wire models and list none.
    /// </remarks>
    [Test]
    public void NeededAndWorn_TheLookAheadsWireModels_AreListed()
    {
        GameContent game = Empty();
        Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForPrecaches([]);
        Core.Scene.CarriedItems carried = [("CTFWearable", 30168)];
        carried.WireModels.Add(StyledHat);
        carried.WireModels.Add("sprites/glow.vmt");
        HashSet<(string ClassName, int Item)> plain = [("CTFWearable", 30168)];

        (DemoModels.Needed(timeline, carried, game).Contains(StyledHat), DemoModels.Worn(timeline, carried, game).Contains(StyledHat))
            .ShouldBe((true, true));
        DemoModels.Needed(timeline, carried, game).ShouldNotContain("sprites/glow.vmt");
        DemoModels.Needed(timeline, plain, game).ShouldNotContain(StyledHat, "the control: no wire models");
    }

    private const string StyledHat = "models/workshop/player/items/all_class/fall2013_the_special_eyes_style1/fall2013_the_special_eyes_style1_pyro.mdl";

    /// <summary>The two speaking head labels, which every demo loads (<c>SetupHeadLabelMaterials</c>).</summary>
    private static readonly string[] HeadLabelMaterials = [HeadLabels.RedMaterial, HeadLabels.BlueMaterial];

    /// <remarks>
    /// **The head labels load when the local player is created, not when somebody speaks**: <c>C_TFPlayer::OnDataChanged</c>
    /// calls <c>SetupHeadLabelMaterials</c> on <c>DATA_UPDATE_CREATED</c> for the local player (<c>c_tf_player.cpp:4641-4645</c>),
    /// which is the first entity packet at signon, voice or none. The timeline here carries no voice.
    /// </remarks>
    [Test]
    public void Sprites_ADemoWithoutVoice_ListsBothHeadLabels()
    {
        Core.Scene.DemoTimeline silent = Core.Scene.DemoTimeline.ForPrecaches([]);

        silent.Voice.ShouldBeEmpty("the condition: no voice");
        DemoModels.Sprites(silent).ShouldBe(HeadLabelMaterials, ignoreOrder: true);
    }

    [Test]
    public void Precache_WithNoDemoOpen_DoesNothingRatherThanThrowing()
    {
        // **The guard moved here from the call site** (B208). "There is no demo" and "the game
        // content is not open" are both statements about whether precaching is possible, and
        // leaving them in the window means every future caller rediscovers the same two
        // preconditions — which is how one of them eventually gets forgotten.
        RecordingLogger log = new();

        DemoModels.Precache(
            new EntityModelSet(new RecordingLoggerFactory()), timeline: null, items: [], game: null, log);

        log.Lines.ShouldBeEmpty("nothing was precached, so nothing should be reported");
    }

    [Test]
    public void Precache_WithAnInstallButNoDemo_StillDoesNothing()
    {
        // **The control on the guard above**, and it separates the two conditions. With only one
        // case, a `Precache` that checked the game and ignored the timeline would pass identically.
        RecordingLogger log = new();
        GameContent game = GameContent.Open(folder: null, new RecordingLoggerFactory());

        DemoModels.Precache(
            new EntityModelSet(new RecordingLoggerFactory()), timeline: null, items: [], game, log);

        log.Lines.ShouldBeEmpty();
    }

    /// <remarks>
    /// **A level's inline models load with the level, not with the moment that first shows one** (B933 part 1):
    /// `CModelLoader::Map_LoadModel` (engine-2011.dll <c>0x1013ab80</c>) runs <c>Mod_LoadSubmodels</c> and
    /// <c>SetupSubModels</c> as the world loads, and <c>FindModel</c> (<c>0x1013b050</c>) answers a <c>*N</c> name from that
    /// array without a load. So every <c>*N</c> the table names is asked of the loader by the level's precache, with or
    /// without <c>RES_PRELOAD</c>, at signon or later. The studio entry is the control that the precache ran at all. The
    /// world (<c>maps/&lt;map&gt;.bsp</c>, also a brush name) is the world pass's, and a <c>*</c> name in another table is
    /// not a submodel of the level, so neither is asked.
    /// </remarks>
    [Test]
    public void Precache_ALevelsInlineModels_AreLoadedWithTheLevel()
    {
        List<string> asked = [];
        EntityModelSet models = new(new RecordingLoggerFactory())
        {
            Geometry = path =>
            {
                asked.Add(path);
                return null;
            },
        };
        Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForPrecaches(
        [
            Arrival(2, "models/props/a.mdl"),
            Arrival(3, "*1"),
            new(Core.Scene.ModelPrecache.TableName, 4, "*2", Preload: false, Tick: 0),
            new(Core.Scene.ModelPrecache.TableName, 5, "*3", Preload: true, Tick: 900, Signon: false),
            Arrival(1, "maps/cp_test.bsp"),
            Arrival(0, "*4", Core.Scene.ModelPrecache.DynamicTableName),
        ]);

        DemoModels.Precache(models, timeline, [], Empty(), new RecordingLogger());

        asked.ShouldBe(["models/props/a.mdl", "*1", "*2", "*3"], ignoreOrder: true);
    }

    [Test]
    public void Precache_WithoutAModelSet_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => DemoModels.Precache(
            models: null!, timeline: null, items: [], game: null, new RecordingLogger()));
    }

    [Test]
    public void Needed_WithNoInstall_IsEmptyRatherThanThrowing()
    {
        // **The control, and the ordinary case on a machine with no TF2.** An empty set means
        // nothing packs, which is correct: there is nothing to pack from.
        GameContent game = GameContent.Open(folder: null, new RecordingLoggerFactory());

        DemoModels.Needed(timeline: null, items: [], game).ShouldBeEmpty();
    }

    [Test]
    public void Needed_WithNoTimeline_ComparesPathsIgnoringCase()
    {
        // A demo names models as the server sent them and the archives are case-insensitive, so a
        // set that treated `Models/Player/Scout.mdl` and `models/player/scout.mdl` as two would pack
        // the same geometry twice and grow the vertex buffer for nothing.
        HashSet<string> needed = DemoModels.Needed(timeline: null, items: [], Empty());

        needed.Comparer.ShouldBe(StringComparer.OrdinalIgnoreCase);
    }

    [Test]
    public void Worn_WithNoDemoOpen_IsEmpty()
    {
        // Nothing is worn by nobody. Empty rather than null, so the caller hands it straight on.
        DemoModels.Worn(timeline: null, items: [], Empty()).ShouldBeEmpty();
    }

    [Test]
    public void Needed_WithNoInstallSupplied_Refuses()
    {
        // A real object rather than null (D83): the install always answers, even when it is empty.
        Should.Throw<ArgumentNullException>(() => DemoModels.Needed(timeline: null, items: [], game: null!));
    }

    [Test]
    public void Worn_WithNoInstallSupplied_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => DemoModels.Worn(timeline: null, items: [], game: null!));
    }

    /// <remarks>
    /// **A `.phy` this project cannot parse costs the model its gib list, not the load** (B405, D32) — the contract
    /// `BreakPiecesOf` states and keeps by catching `InvalidDataException`. A file too short for `phyheader_t` was
    /// refused with `InvalidOperationException`, which went straight past that catch. **The control is the
    /// well-formed `.phy` in the same folder**, which must yield its one piece: without it, a folder the install
    /// never read would pass this test as well as a refusal that was caught.
    /// </remarks>
    [Test]
    public void BreakPiecesOf_APhyTooShortForItsHeader_IsEmptyRatherThanThrowing()
    {
        // A tf folder with no gameinfo.txt is read as loose files, which is what lets a test put a .phy in one.
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-phy-");

        try
        {
            string models = Directory.CreateDirectory(Path.Combine(tf.FullName, "models")).FullName;

            File.WriteAllBytes(Path.Combine(models, "truncated.phy"), [0x10, 0, 0, 0]);
            File.WriteAllBytes(Path.Combine(models, "gibbed.phy"), Gibbed());

            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());

            DemoModels.BreakPiecesOf("models/gibbed.mdl", game).Count.ShouldBe(1, "the control: the folder is read");
            DemoModels.BreakPiecesOf("models/truncated.mdl", game).ShouldBeEmpty();
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **A robot's pieces are loaded** (B763): the model is the table's (`SetCustomModel` precaches it,
    /// `tf_playerclass_shared.cpp:95-101`), but the break list is the CLIENT's, built by `InitPlayerGibs` from the custom
    /// model (`c_tf_player.cpp:7362`), so the pieces come from the timeline's custom models. The install is loose files:
    /// one class script and the robot's `.phy`. A demo with no custom model is the control.
    /// </remarks>
    [TestCase("models/bots/spy/bot_spy.mdl", true, TestName = "Needed_ADemoWithARobot_HoldsItsPieces")]
    [TestCase("", false, TestName = "Needed_ADemoWithNoRobot_HoldsNoPieces")]
    public void Needed_ACustomModel_HoldsItsPieces(string custom, bool held)
    {
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-robot-");

        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "playerclasses")).FullName;
            string bots = Directory.CreateDirectory(Path.Combine(tf.FullName, "models", "bots", "spy")).FullName;

            File.WriteAllText(Path.Combine(scripts, "spy.txt"), "\"PlayerClass\"\n{\n  \"model\" \"models/player/spy.mdl\"\n}\n");
            File.WriteAllBytes(Path.Combine(bots, "bot_spy.phy"), Breaking(@"bots\gibs\spybot_gib_head"));

            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());
            Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.Build(Core.Tests.SyntheticPlayer.DemoOfACorpse(8, custom));
            string piece = Content.Assets.PhysicsModel.GibPath(@"bots\gibs\spybot_gib_head");

            HashSet<string> set = DemoModels.Needed(timeline, WeaponModels.ItemsOf(timeline), game);
            set.ShouldNotContain(PlayerProps.GhostBlu, "no ghost in the demo, so none loaded (B767)");
            set.Contains(piece).ShouldBe(held);
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **A demo with a ghost in it loads both ghosts' pieces** (B766, B767): the ghosts themselves are the table's (the
    /// server precaches them for the holiday that brings ghosts, `tf_player.cpp:2893-2897`), and a gibbed ghost breaks his
    /// drawn model by the client's own break list (`CreatePlayerGibs`, `c_tf_player.cpp:7453-7454`). The same player out of
    /// ghost mode is the control.
    /// </remarks>
    [TestCase(true, TestName = "Needed_ADemoWithAGhost_HoldsBothGhostsPieces")]
    [TestCase(false, TestName = "Needed_ADemoWithNoGhost_HoldsNoGhostPieces")]
    public void Needed_AGhost_HoldsTheGhostsPieces(bool ghost)
    {
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-ghost-");

        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "playerclasses")).FullName;
            string halloween = Directory.CreateDirectory(Path.Combine(tf.FullName, "models", "props_halloween")).FullName;

            File.WriteAllText(Path.Combine(scripts, "soldier.txt"), "\"PlayerClass\"\n{\n  \"model\" \"models/player/soldier.mdl\"\n}\n");

            // A stand-in break list on the RED ghost: a ghost's pieces are what it breaks into (B766).
            File.WriteAllBytes(Path.Combine(halloween, "ghost_no_hat_red.phy"), Breaking(@"props_halloween\ghost_gib"));
            File.WriteAllBytes(Path.Combine(halloween, "ghost_no_hat.phy"), Breaking(@"props_halloween\blu_ghost_gib"));

            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());
            Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.Build(Core.Tests.SyntheticPlayer.DemoOfGestures(
                0.015f, Core.Scene.SceneTeams.Red, 3, rules: null, alwaysLoser: false,
                new Core.Tests.SyntheticPlayer.GestureSnapshot(100, 0f, 0)
                {
                    PlayerCondEx2 = ghost ? 1 << (Core.Scene.PlayerConditions.HalloweenGhostMode - 64) : 0,
                }));
            string piece = Content.Assets.PhysicsModel.GibPath(@"props_halloween\ghost_gib");
            string bluPiece = Content.Assets.PhysicsModel.GibPath(@"props_halloween\blu_ghost_gib");

            HashSet<string> set = DemoModels.Needed(timeline, WeaponModels.ItemsOf(timeline), game);
            (set.Contains(piece), set.Contains(bluPiece)).ShouldBe((ghost, ghost));
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **The HUD's layout models are on the level's preload** (B779 review 19, B812). The engine's panels load their models
    /// from the install on demand (basemodelpanel.cpp:407, mdlpanel.cpp:185); ours read the preload (`MapAssets.Geometry`, a
    /// lookup over `DemoModels.Needed`), so a model only a HUD layout names — the match doors, an attached model (a synthetic
    /// `versus_doors_lock.mdl`: the install's layout attaches none), the round sign, one of them inside the layout's
    /// `if_match` block — must be on it. Built the production way: an install folder, its
    /// `HudMatchStatus.res`, the two lists, and a model set whose loader answers only the preload's paths, as
    /// `MapAssets.Geometry` does; the doors then load with nothing else having asked. The control: a path no layout names
    /// is not on the list and does not load.
    /// </remarks>
    [Test]
    public void NeededAndToPack_AnInstallsHudLayout_HoldItsPanelModelsForTheLevelsLoad()
    {
        const string doors = "models/vgui/versus_doors.mdl";
        const string lockModel = "models/vgui/versus_doors_lock.mdl";
        const string sign = "models/props_ui/banner.mdl";
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-hudmodels-");

        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "playerclasses")).FullName;
            File.WriteAllText(Path.Combine(scripts, "spy.txt"), "\"PlayerClass\"\n{\n  \"model\" \"models/player/spy.mdl\"\n}\n");
            string ui = Directory.CreateDirectory(Path.Combine(tf.FullName, "resource", "UI")).FullName;
            File.WriteAllText(Path.Combine(ui, "HudMatchStatus.res"), $$"""
                "Resource/UI/HudMatchStatus.res"
                {
                    "MatchDoors" { "ControlName" "CModelPanel" "model" { "modelname" "{{doors}}" "attached_model" { "modelname" "{{lockModel}}" } } }
                    "if_match" { "RoundSignModel" { "ControlName" "CModelPanel" "model" { "modelname" "{{sign}}" } } }
                }
                """);
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());

            HashSet<string> preload = DemoModels.Needed(null, [], game);
            (preload.Contains(doors), preload.Contains(lockModel), preload.Contains(sign)).ShouldBe((true, true, true));
            PropModels.ModelFrames frames = new(
                [[new PropVertex(0f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) }]],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true],
                Skinned: SyntheticSkinnedModel.WithBones("root"));
            EntityModelSet models = new() { Geometry = path => preload.Contains(path) ? frames : null };

            models.LoadMdl("models/vgui/not_named.mdl").ShouldBeNull("the control: a path no layout names");
            models.LoadMdl(doors).ShouldNotBeNull();
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **A carried item's panel models are on the preload** (B779 review 19): the class panel attaches
    /// `TfPlayerModelPanel.DisplayModel` for its class and team, with the item's world attachments, and the item panels its
    /// display model with no team — for an item the player may never draw (`HoldFirstValidItem`), so no held-weapon walk names
    /// it. Here a scout's scattergun, one world attachment and one view attachment: the class's model and the world
    /// attachment are listed, the view attachment (never drawn by a panel) is not.
    /// </remarks>
    [Test]
    public void AddItemModels_AWeaponWithAttachments_ListsTheWorldAttachmentAlone()
    {
        Content.Assets.ItemSchema schema = Content.Assets.ItemSchema.Read(System.Text.Encoding.UTF8.GetBytes("""
            "items_game"
            {
                "items"
                {
                    "13"
                    {
                        "item_slot" "primary" "used_by_classes" { "scout" "1" } "model_player" "models/weapons/w_scattergun.mdl"
                        "visuals" { "attached_models" { "0" { "model_display_flags" "1" "model" "models/weapons/scattergun_world_bit.mdl" } "1" { "model_display_flags" "2" "model" "models/weapons/scattergun_view_bit.mdl" } } }
                    }
                }
            }
            """));
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        DemoModels.AddItemModels(new Hud.TfItemView(13, 6, new Dictionary<int, Core.Scene.EconAttributeValue>()), schema, paths);

        paths.ShouldBe(["models/weapons/w_scattergun.mdl", "models/weapons/scattergun_world_bit.mdl"], ignoreOrder: true);
    }

    /// <remarks>
    /// **Each class's stock weapon is on the preload** (B779 review 19): the class panel holds the class's base primary,
    /// else secondary, when nothing carried can be held (`HoldFirstValidItem`, tf_playermodelpanel.cpp:290-298), and a weapon
    /// nobody carries is named by no walk of the demo — measured missing on a 2015 POV demo, the spy's revolver. Here an
    /// install whose schema has the scout's base scattergun (a primary), the spy's base revolver (the spy has no primary, so
    /// the secondary arm, :294-296), and a non-base pistol. The control: the non-base item is not listed.
    /// </remarks>
    [Test]
    public void NeededAndToPack_AnInstallsSchema_HoldEachClasssStockWeapon()
    {
        const string stock = "models/weapons/c_models/c_scattergun.mdl";
        const string other = "models/weapons/c_models/c_pistol.mdl";
        const string secondaryOnly = "models/weapons/c_models/c_revolver.mdl";
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-stockitems-");

        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "playerclasses")).FullName;
            File.WriteAllText(Path.Combine(scripts, "scout.txt"), "\"PlayerClass\"\n{\n  \"model\" \"models/player/scout.mdl\"\n}\n");
            string items = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "items")).FullName;
            File.WriteAllText(Path.Combine(items, "items_game.txt"), $$"""
                "items_game"
                {
                    "items"
                    {
                        "13" { "item_slot" "primary" "baseitem" "1" "used_by_classes" { "scout" "1" } "model_player" "{{stock}}" }
                        "23" { "item_slot" "secondary" "used_by_classes" { "scout" "1" } "model_player" "{{other}}" }
                        "24" { "item_slot" "secondary" "baseitem" "1" "used_by_classes" { "spy" "1" } "model_player" "{{secondaryOnly}}" }
                    }
                }
                """);
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());

            HashSet<string> set = DemoModels.Needed(null, [], game);
            (set.Contains(stock), set.Contains(secondaryOnly), set.Contains(other)).ShouldBe((true, true, false));
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <summary>A carried, non-base item's model: in no list but by the carried-item walk.</summary>
    private const string CarriedModel = "models/weapons/c_carried.mdl";

    /// <summary>An install with a schema naming a base scattergun and a non-base carried item (30), and optionally a class script.</summary>
    private static DirectoryInfo CarryingInstall(bool classScripts)
    {
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-carried-");

        if (classScripts)
        {
            string scripts = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "playerclasses")).FullName;
            File.WriteAllText(Path.Combine(scripts, "scout.txt"), "\"PlayerClass\"\n{\n  \"model\" \"models/player/scout.mdl\"\n}\n");
        }

        string items = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "items")).FullName;
        File.WriteAllText(Path.Combine(items, "items_game.txt"), $$"""
            "items_game"
            {
                "items"
                {
                    "13" { "item_slot" "primary" "baseitem" "1" "used_by_classes" { "scout" "1" } "model_player" "models/weapons/c_scattergun.mdl" }
                    "30" { "item_slot" "secondary" "used_by_classes" { "scout" "1" } "model_player" "{{CarriedModel}}" }
                }
            }
            """);
        return tf;
    }

    /// <summary>A timeline whose one frame has a scout carrying item 30.</summary>
    private static Core.Scene.DemoTimeline Carrying() =>
        Core.Scene.DemoTimeline.ForTracks(
            [],
            [
                new Core.Scene.TimelineFrame(
                    0,
                    [
                        new Core.Scene.ScenePlayer(1, 0f, 0f, 0f, Team: 2, Health: 125, PlayerClass: 1)
                        {
                            Items = [new(40, "CTFPistol", 30, new Core.Scene.EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true)],
                        },
                    ]),
            ]);

    /// <remarks>
    /// **One carried-item walk serves the map read and the precache** (B779 review 21): `Needed` is asked at both, and each
    /// walked every frame, about 0.5 s of f12's load. Here a timeline whose scout carries a non-base item — its model is in
    /// no list but by the walk — and an install with its schema: both asks hold the carried model, the first walks and holds
    /// its result, and the second gets that same result. The controls: nothing is held before the first ask; another
    /// timeline under the same schema, and another schema, each walk again (review 21 item 9).
    /// </remarks>
    [Test]
    public void Needed_AskedTwiceOfOneTimelineWithACarriedItem_SharesOneCarriedWalk()
    {
        DirectoryInfo tf = CarryingInstall(classScripts: true);

        try
        {
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());
            Core.Scene.DemoTimeline timeline = Carrying();
            DemoModels.CarriedWalked(timeline).ShouldBeNull("the control: nothing walked yet");

            HashSet<string> needed = DemoModels.Needed(timeline, [], game);
            IReadOnlySet<string> walked = DemoModels.CarriedWalked(timeline).ShouldNotBeNull();
            HashSet<string> again = DemoModels.Needed(timeline, [], game);

            (needed.Contains(CarriedModel), again.Contains(CarriedModel), walked.Contains(CarriedModel)).ShouldBe((true, true, true));
            DemoModels.CarriedWalked(timeline).ShouldBeSameAs(walked);
            DemoModels.CarriedPanelModels(Carrying(), game.Weapons.Items.ShouldNotBeNull())
                .ShouldNotBeSameAs(walked, "the control: another timeline under the same schema walks again");
            DemoModels.CarriedPanelModels(timeline, CarriedSchema()).ShouldNotBeSameAs(walked, "the control: another schema walks again");
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **The worn models come from D287's pairs, not the timeline's tracks** (finding 118, group D): a timeline with no item
    /// track at all, and one pair carrying item 30, whose model no other source names (no frame carries it, so the panel
    /// walk does not). Both lists hold it. The control: the same timeline with no pairs holds it in neither.
    /// </remarks>
    [Test]
    public void NeededAndWorn_APairOnATimelineWithNoItemTrack_HoldTheItemsModel()
    {
        DirectoryInfo tf = CarryingInstall(classScripts: false);

        try
        {
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());
            Core.Scene.DemoTimeline timeline = Core.Scene.DemoTimeline.ForTracks([], []);
            (string ClassName, int Item)[] pairs = [("CTFWearable", 30)];

            (DemoModels.Needed(timeline, pairs, game).Contains(CarriedModel),
                DemoModels.Worn(timeline, pairs, game).Contains(CarriedModel)).ShouldBe((true, true));
            (DemoModels.Needed(timeline, [], game).Contains(CarriedModel),
                DemoModels.Worn(timeline, [], game).Contains(CarriedModel)).ShouldBe((false, false), "the control: no pairs");
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **The panel models need no class model** (B779 review 21 item 3): the engine's panels have no condition on the
    /// install's class scripts. Here an install with a schema and no class scripts: the list still holds the carried item's
    /// model and the class's stock weapon. The control: it lists no class model.
    /// </remarks>
    [Test]
    public void Needed_AnInstallWithNoClassScripts_StillListsThePanelModels()
    {
        DirectoryInfo tf = CarryingInstall(classScripts: false);

        try
        {
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());
            Core.Scene.DemoTimeline timeline = Carrying();

            HashSet<string> set = DemoModels.Needed(timeline, WeaponModels.ItemsOf(timeline), game);
            (set.Contains(CarriedModel), set.Contains("models/weapons/c_scattergun.mdl"), set.Contains("models/player/scout.mdl"))
                .ShouldBe((true, true, false));
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <remarks>
    /// **One level's asks read one HUD view** (B779 review 22 item 4; B195): the load fixes the HUD as it begins
    /// (`GameContent.BeginLevelLoad`), so a HUD changed between `Needed` at the map read and at the precache does not split
    /// them. Here a custom HUD chosen as the load begins and stock chosen before either ask: both list the custom HUD's
    /// doors and not the stock ones. The control: with no load begun, the list reads the HUD as it is now.
    /// </remarks>
    [Test]
    public void Needed_AHudChangedDuringALoad_ReadsTheHudTheLoadBeganWith()
    {
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-hudsnapshot-");

        try
        {
            const string stockDoors = "models/vgui/versus_doors.mdl";
            const string customDoors = "models/custom/chosen_doors.mdl";
            string chosen = Path.Combine(tf.FullName, "custom", "chosen_hud");
            WriteDoors(Path.Combine(tf.FullName, "resource", "UI"), stockDoors);
            WriteDoors(Path.Combine(chosen, "resource", "UI"), customDoors);
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());

            game.ChosenHud = null;
            DemoModels.Needed(null, [], game).Contains(stockDoors).ShouldBeTrue("the control: no load begun reads the HUD now");

            game.ChosenHud = chosen;
            game.BeginLevelLoad();
            game.ChosenHud = null;

            foreach (HashSet<string> set in (HashSet<string>[])[DemoModels.Needed(null, [], game), DemoModels.Needed(null, [], game)])
            {
                (set.Contains(customDoors), set.Contains(stockDoors)).ShouldBe((true, false));
            }

            // **The next load fixes the HUD again** (review 23 item 2): `ChosenHud` is null — stock — since the line before the
            // loop above, so this load fixes stock, and choosing the custom HUD after it changes nothing until the next load.
            // No `EndLevelLoad` between: a load's view is replaced by the next load's, not kept.
            game.ChosenHud.ShouldBeNull("the control: stock is current as this load begins");
            game.BeginLevelLoad();
            game.ChosenHud = chosen;

            DemoModels.Needed(null, [], game).Contains(customDoors).ShouldBeFalse("the next load's HUD");
            DemoModels.Needed(null, [], game).Contains(stockDoors).ShouldBeTrue("the next load's HUD");

            // **And a load's end lets its view go** (review 23 item 3): outside a load, the HUD as it is now — the custom.
            game.EndLevelLoad();
            DemoModels.Needed(null, [], game).Contains(customDoors).ShouldBeTrue("outside a load, the HUD as it is now");
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <summary>A `HudMatchStatus.res` in that `resource/UI` folder whose doors are this model.</summary>
    private static void WriteDoors(string ui, string doors)
    {
        Directory.CreateDirectory(ui);
        File.WriteAllText(
            Path.Combine(ui, "HudMatchStatus.res"),
            $$"""
            "Resource/UI/HudMatchStatus.res" { "MatchDoors" { "model" { "modelname" "{{doors}}" } } }
            """);
    }

    /// <remarks>
    /// **The preload reads the HUD the viewer draws** (B779 review 20 item 1): the chosen HUD over the stock files
    /// (`GameContent.HudArchives`), the view the HUD's own frame reads — not every `custom/` folder at once. An install with
    /// a stock layout and two custom HUDs, each naming its own doors: chosen, the first HUD's doors and not the other's;
    /// none chosen, the stock doors and neither custom's. The control: the custom HUDs are installed under `custom/`.
    /// </remarks>
    [Test]
    public void Needed_AChosenCustomHud_ListsThatHudsLayoutModelsAlone()
    {
        DirectoryInfo tf = Directory.CreateTempSubdirectory("tf2demosalvage-customhud-");

        try
        {
            string scripts = Directory.CreateDirectory(Path.Combine(tf.FullName, "scripts", "playerclasses")).FullName;
            File.WriteAllText(Path.Combine(scripts, "spy.txt"), "\"PlayerClass\"\n{\n  \"model\" \"models/player/spy.mdl\"\n}\n");
            WriteDoors(Path.Combine(tf.FullName, "resource", "UI"), "models/vgui/versus_doors.mdl");
            string chosen = Path.Combine(tf.FullName, "custom", "chosen_hud");
            WriteDoors(Path.Combine(chosen, "resource", "UI"), "models/custom/chosen_doors.mdl");
            WriteDoors(Path.Combine(tf.FullName, "custom", "other_hud", "resource", "UI"), "models/custom/other_doors.mdl");
            GameContent game = GameContent.Open(tf.FullName, new RecordingLoggerFactory());

            game.ChosenHud = chosen;
            HashSet<string> withChosen = DemoModels.Needed(null, [], game);
            game.ChosenHud = null;
            HashSet<string> stock = DemoModels.Needed(null, [], game);

            (withChosen.Contains("models/custom/chosen_doors.mdl"), withChosen.Contains("models/custom/other_doors.mdl"))
                .ShouldBe((true, false));
            (stock.Contains("models/vgui/versus_doors.mdl"), stock.Contains("models/custom/chosen_doors.mdl"),
                stock.Contains("models/custom/other_doors.mdl")).ShouldBe((true, false, false));
        }
        finally
        {
            tf.Delete(recursive: true);
        }
    }

    /// <summary>
    /// A schema for the carried-item rows: a scout scattergun whose world model differs from its player model (the Hot Hand's
    /// shape), with a festive-only world attachment and an extra wearable; a per-class pistol; a paint-kit StatTrak weapon.
    /// </summary>
    private static Content.Assets.ItemSchema CarriedSchema() => Content.Assets.ItemSchema.Read(System.Text.Encoding.UTF8.GetBytes("""
        "items_game"
        {
            "items"
            {
                "13"
                {
                    "item_slot" "primary" "used_by_classes" { "scout" "1" }
                    "model_player" "models/weapons/c_scattergun.mdl" "model_world" "models/weapons/w_scattergun.mdl"
                    "extra_wearable" "models/weapons/scattergun_extra.mdl"
                    "visuals" { "attached_models_festive" { "0" { "model_display_flags" "1" "model" "models/weapons/festive_lights.mdl" } } }
                }
                "23"
                {
                    "item_slot" "secondary" "used_by_classes" { "scout" "1" "engineer" "1" }
                    "model_player_per_class" { "scout" "models/weapons/pistol_scout.mdl" "engineer" "models/weapons/pistol_engineer.mdl" }
                }
                "15" { "item_slot" "primary" "used_by_classes" { "heavy" "1" } "model_player" "models/weapons/minigun.mdl" "static_attrs" { "weapon_uses_stattrak_module" "models/weapons/stattrack.mdl" } }
                "18"
                {
                    "item_slot" "primary" "used_by_classes" { "soldier" "1" }
                    "model_player_per_class" { "soldier" "models/weapons/rocket_plain.mdl" }
                    "visuals" { "styles" { "0" { "model_player_per_class" { "soldier" "models/weapons/rocket_style.mdl" } } } }
                }
            }
            "attributes"
            {
                "542" { "name" "item style override" }
                "834" { "name" "paintkit_proto_def_index" "stored_as_integer" "1" }
                "2001" { "name" "weapon_uses_stattrak_module" }
            }
        }
        """));

    /// <remarks>
    /// **Every model a panel can ask for one item** (B779 review 20 items 2 and 7): the class panel's `EquipItem` model, which is
    /// the world model when the item has one, and the item panel's `GetPlayerDisplayModel( first class, 0 )`
    /// (item_model_panel.cpp:330-343) — two different paths for the Hot Hand's shape; the extra wearable
    /// (tf_playermodelpanel.cpp, `EquipAllWearables`); a festive-only world attachment, which `AttachedModelsFor` adds to the
    /// plain list under `is_festivized` (econ_entity.cpp:1107-1131), so asking with it lists both; each class's
    /// per-class model; a paint-kit weapon's StatTrak module.
    /// </remarks>
    [Test]
    public void AddItemModels_ItemsOfEachShape_ListEveryPanelModel()
    {
        Content.Assets.ItemSchema schema = CarriedSchema();
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        DemoModels.AddItemModels(new Hud.TfItemView(13, 6, new Dictionary<int, Core.Scene.EconAttributeValue>()), schema, paths);
        DemoModels.AddItemModels(new Hud.TfItemView(23, 6, new Dictionary<int, Core.Scene.EconAttributeValue>()), schema, paths);
        DemoModels.AddItemModels(
            new Hud.TfItemView(15, 11, new Dictionary<int, Core.Scene.EconAttributeValue> { [834] = new(834, 350) }) { IteratesDefinition = true },
            schema,
            paths);

        paths.ShouldBe(
            [
                "models/weapons/w_scattergun.mdl", "models/weapons/c_scattergun.mdl", "models/weapons/scattergun_extra.mdl",
                "models/weapons/festive_lights.mdl", "models/weapons/pistol_scout.mdl", "models/weapons/pistol_engineer.mdl",
                "models/weapons/minigun.mdl", "models/weapons/stattrack.mdl",
            ],
            ignoreOrder: true);
    }

    /// <remarks>
    /// **What players carry, and a spy's disguise weapon** (B779 review 20 items 3 and 4): every frame's players' items and
    /// disguise weapons are walked, each instance once, and each model-deciding item once — keyed after its view is made, so
    /// two rows of one definition with different styles or paint kits are both resolved. Here one player carrying the
    /// scattergun and disguised with the pistol, then the same definition again with a paint kit.
    /// </remarks>
    [Test]
    public void AddCarriedItemModels_ItemsAndADisguiseWeapon_ListEachItemsModels()
    {
        Content.Assets.ItemSchema schema = CarriedSchema();
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        Core.Scene.SceneItem scattergun = new(40, "CTFScattergun", 13, new Core.Scene.EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true);
        Core.Scene.SceneItem pistol = new(41, "CTFPistol", 23, new Core.Scene.EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true);
        Core.Scene.SceneItem plainMinigun = new(42, "CTFMinigun", 15, new Core.Scene.EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true);
        Core.Scene.SceneItem kitMinigun = new(
            43, "CTFMinigun", 15, new Core.Scene.EconAttributeWire([new(834, 350)], [], HasValidItemId: false), IsWeapon: true);
        Core.Scene.SceneItem plainRocket = new(44, "CTFRocketLauncher", 18, new Core.Scene.EconAttributeWire([], [], HasValidItemId: false), IsWeapon: true);
        Core.Scene.SceneItem styledRocket = new(
            45, "CTFRocketLauncher", 18,
            new Core.Scene.EconAttributeWire([new(542, BitConverter.SingleToInt32Bits(0f))], [], HasValidItemId: false),
            IsWeapon: true);

        DemoModels.AddCarriedItemModels(
            [
                new Core.Scene.ScenePlayer(1, 0f, 0f, 0f, Team: 2, Health: 100, PlayerClass: 8) { Items = [scattergun], DisguiseWeaponItem = pistol },
                new Core.Scene.ScenePlayer(2, 0f, 0f, 0f, Team: 3, Health: 100, PlayerClass: 6) { Items = [plainMinigun, kitMinigun] },
                new Core.Scene.ScenePlayer(3, 0f, 0f, 0f, Team: 2, Health: 100, PlayerClass: 3) { Items = [plainRocket, styledRocket] },
            ],
            schema,
            paths);

        paths.ShouldContain("models/weapons/c_scattergun.mdl");
        paths.ShouldContain("models/weapons/pistol_scout.mdl", "the disguise weapon");
        paths.ShouldContain("models/weapons/stattrack.mdl", "the paint-kit row, after a plain row of its definition");
        paths.ShouldContain("models/weapons/rocket_plain.mdl", "the control: the plain row of the styled definition");
        paths.ShouldContain("models/weapons/rocket_style.mdl", "the styled row (style 0, the first in the list), after a plain row of its definition");
    }

    /// <summary>A <c>.phy</c> with no solids and one <c>break</c> block naming one piece.</summary>
    private static byte[] Breaking(string piece) =>
    [
        .. BitConverter.GetBytes(16),
        .. BitConverter.GetBytes(0),
        .. BitConverter.GetBytes(0),
        .. BitConverter.GetBytes(0),
        .. System.Text.Encoding.ASCII.GetBytes($"break {{\n  \"model\" \"{piece}\"\n  \"fadetime\" \"10\"\n}}\n"),
    ];

    /// <summary>A <c>.phy</c> with no solids and one <c>break</c> block.</summary>
    private static byte[] Gibbed() =>
    [
        .. BitConverter.GetBytes(16),  // size, sizeof(phyheader_t)
        .. BitConverter.GetBytes(0),   // id
        .. BitConverter.GetBytes(0),   // solidCount
        .. BitConverter.GetBytes(0),   // checkSum
        .. System.Text.Encoding.ASCII.GetBytes(
            "break {\n  \"model\" \"player\\gibs\\medicgib001\"\n  \"health\" \"0\"\n  \"fadetime\" \"10\"\n}\n"),
    ];

    /// <summary>An install that is not there, which is the only kind a unit test should assume.</summary>
    private static GameContent Empty() =>
        GameContent.Open(folder: null, new RecordingLoggerFactory());
}

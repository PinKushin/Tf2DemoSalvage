using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFPlayerModelPanel` (tf_playermodelpanel.cpp) dressing the class model, on synthetic models and a synthetic schema.</summary>
public sealed class TfPlayerModelPanelConformanceTests
{
    private const string ScoutModel = "models/player/scout.mdl";
    private const string Scattergun = "models/weapons/w_scattergun.mdl";
    private const string Pistol = "models/weapons/w_pistol.mdl";
    private const string Hat = "models/player/items/scout/hat.mdl";

    private const string Schema = """
        "items_game"
        {
            "items"
            {
                "13" { "item_slot" "primary" "baseitem" "1" "used_by_classes" { "scout" "1" } "model_player" "models/weapons/w_scattergun.mdl" "static_attrs" { "weapon_uses_stattrak_module" "models/weapons/c_models/stattrack.mdl" } }
                "14"
                {
                    "item_slot" "primary" "used_by_classes" { "scout" "1" } "model_player" "models/weapons/w_scattergun.mdl"
                    "visuals"
                    {
                        "attached_models_festive" { "0" { "model" "models/weapons/c_models/lights.mdl" } }
                        "styles" { "0" { "additional_forced_bodygroups" { "headphones" "3" "no_such" "1" } } "1" { "name" "x" } }
                    }
                }
                "357" { "item_slot" "melee" "item_class" "tf_weapon_katana" "used_by_classes" { "scout" "1" "demoman" "1" } "model_player" "models/weapons/w_pistol.mdl" }
                "23" { "item_slot" "secondary" "baseitem" "1" "used_by_classes" { "scout" "1" } "model_player" "models/weapons/w_pistol.mdl" }
                "50"
                {
                    "item_slot" "head"
                    "used_by_classes" { "scout" "1" }
                    "model_player" "models/player/items/scout/hat.mdl"
                    "visuals" { "use_per_class_bodygroups" "1" "player_bodygroups" { "hat" "1" } }
                }
                "1069" { "item_slot" "action" "act_as_weapon" "1" "item_class" "tf_weapon_spellbook" "used_by_classes" { "scout" "1" } "model_player" "models/weapons/w_pistol.mdl" }
                "51" { "item_slot" "misc" "used_by_classes" { "scout" "1" } "visuals" { "skin" "3" } "model_player" "models/player/items/scout/hat.mdl" }
            }
            "attributes"
            {
                "142" { "name" "set item tint rgb" }
                "261" { "name" "set item tint rgb 2" }
                "1000" { "name" "player skin override" }
                "134" { "name" "attach particle effect" }
                "834" { "name" "paintkit_proto_def_index" "stored_as_integer" "1" }
                "214" { "name" "kill eater" "stored_as_integer" "1" }
                "724" { "name" "weapon_stattrak_module_scale" }
                "2001" { "name" "weapon_uses_stattrak_module" }
                "2053" { "name" "is_festivized" }
                "542" { "name" "item style override" }
            }
            "attribute_controlled_attached_particles" { "cosmetic_unusual_effects" { "13" { "system" "superrare_burning1" } } }
        }
        """;

    private static ItemSchema Items() => ItemSchema.Read(Encoding.UTF8.GetBytes(Schema));

    private static (TfPlayerModelPanel Panel, FakeCache Cache) Panel(params string[] loaded)
    {
        HudViewport viewport = new()
        {
            Items = Items(),
            ClassModels = PlayerClassModels.Read(path => path == "scripts/playerclasses/scout.txt"
                ? Encoding.UTF8.GetBytes("\"PlayerClass\" { \"model\" \"models/player/scout.mdl\" }")
                : null),
        };

        FakeCache cache = new(loaded);

        return (new TfPlayerModelPanel(viewport, "classmodelpanel", cache), cache);
    }

    private static TfItemView Item(int definition, params EconAttributeValue[] attributes)
    {
        Dictionary<int, EconAttributeValue> byIndex = [];

        foreach (EconAttributeValue attribute in attributes)
        {
            byIndex[attribute.DefinitionIndex] = attribute;
        }

        return new TfItemView(definition, 6, byIndex);
    }

    [Test]
    public void UpdateModelPanel_AHeldScattergun_IsTheClassModelWithItMergedAndStandingPrimary()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Pistol);

        // tf_hud_playerstatus.cpp:479-512.
        panel.ClearCarriedItems();
        panel.SetToPlayerClass(1);
        panel.SetTeam(3);
        panel.AddCarriedItem(Item(23));
        panel.AddCarriedItem(Item(13));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary).ShouldBeTrue();

        panel.ModelName.ShouldBe(ScoutModel);
        panel.MergeMdls.ShouldHaveSingleItem().Path.ShouldBe(Scattergun, "only the held weapon; a weapon is not a wearable");
        panel.MergeMdls[0].Skin.ShouldBe(1, "no item skin: SetMDLSkinForTeam's team skin for BLU (:1185)");
        panel.Skin.ShouldBe(1, "UpdatePreviewVisuals: BLU's player skin");
        panel.Sequence.ShouldBe(0, "ACT_MP_STAND_PRIMARY is sequence 0 (:1015)");
        panel.CurrentSlotIndex.ShouldBe(ItemSchema.LoadoutSlotPrimary);
    }

    [Test]
    public void HoldFirstValidItem_NothingCarried_HoldsTheBasePrimary()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Pistol);

        panel.SetToPlayerClass(1);

        panel.HeldItem.ShouldNotBeNull().DefinitionIndex.ShouldBe(13, "GetBaseItemForClass( scout, PRIMARY ) (:291)");
        panel.MergeMdls.ShouldHaveSingleItem().Path.ShouldBe(Scattergun);
        panel.Skin.ShouldBe(0, "SetToPlayerClass ends on SetTeam( TF_TEAM_RED ) (:250)");
    }

    /// <summary>
    /// **A festive weapon's lights are on the weapon** (`RenderAttachedModels`, tf_playermodelpanel.cpp:1653, 2026-12 SDK, B1372): drawn after it, as no
    /// model merged onto the player, while it is the one held; and a style's forced bodygroups are set to their value, one the class lacks left out.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void EquipItem_AFestiveWeapon_DrawsItsLightsOnItAndForcesItsStylesBodygroups(bool festive)
    {
        const string Lights = "models/weapons/c_models/lights.mdl";
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Lights);
        GiveParticles(panel);

        panel.SetToPlayerClass(1);
        EconAttributeValue style = new(542, 0), lit = new(2053, BitConverter.SingleToInt32Bits(1f));
        panel.AddCarriedItem(festive ? Item(14, style, lit) : Item(14, style));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        System.Linq.Enumerable.Select(surface.Draws.ShouldHaveSingleItem().Models, static model => model.ModelPath)
            .ShouldBe(festive ? [ScoutModel, Scattergun, Lights] : [ScoutModel, Scattergun]);
        panel.MergeMdls.ShouldHaveSingleItem().Path.ShouldBe(Scattergun);
        panel.Body.ShouldBe(3, "headphones is group 0");
    }

    [Test]
    public void EquipAllWearables_AHatWithBodygroups_HidesTheHatGroupAndSetsItsClassBodygroup()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Hat);

        panel.SetToPlayerClass(1);
        panel.SetTeam(2);
        panel.AddCarriedItem(Item(13));
        panel.AddCarriedItem(Item(50));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        // The fake's radix is 16 per group; "hat" is group 1 on the class model: 1 * 16.
        panel.Body.ShouldBe(16);
        VguiMdl hat = panel.GetMergeMDL(Hat).ShouldNotBeNull();
        hat.Body.ShouldBe(0 + (1 - 1) * 16, "SetBodygroup( merge, 0, 1, class - 1 ): the scout is class 1 (:1223)");
        hat.Skin.ShouldBe(0, "no visuals skin: the RED team skin");
    }

    [Test]
    public void SetMDLSkinForTeam_AVisualsSkin_IsTheItemsSkin()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Hat);

        panel.SetToPlayerClass(1);
        panel.SetTeam(3);
        panel.AddCarriedItem(Item(13));
        panel.AddCarriedItem(Item(51));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        panel.GetMergeMDL(Hat).ShouldNotBeNull().Skin.ShouldBe(3);
    }

    [Test]
    public void AddCarriedItem_OnBlu_PaintsWithTheSecondColor()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Hat);

        panel.SetToPlayerClass(1);
        panel.SetTeam(3);
        panel.AddCarriedItem(Item(13));

        // 0xFF0000 and 0x0000FF as floats — the attribute's VALUE is the packed color.
        panel.AddCarriedItem(Item(51, new EconAttributeValue(142, BitConverter.SingleToInt32Bits(0xFF0000)),
            new EconAttributeValue(261, BitConverter.SingleToInt32Bits(0x0000FF))));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        panel.ItemsToCarry[1].ForceBlueTeam.ShouldBeTrue("kEconItemFlagClient_ForceBlueTeam (:1097)");
        panel.GetMergeMDL(Hat).ShouldNotBeNull().Paint.ShouldBe((0f, 0f, 1f));
    }

    [Test]
    public void UpdatePreviewVisuals_PlayerSkinOverride_IsTheZombieSkin()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Hat);

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(51, new EconAttributeValue(1000, BitConverter.SingleToInt32Bits(1f))));
        panel.SetTeam(3);

        panel.Skin.ShouldBe(5, "BLU's 1 + 4 (c_tf_player.cpp:7747)");
        TfPlayerModelPanel.AdjustSkinIndexForZombie(8, 1).ShouldBe(23, "the spy's mask skins, +22");
    }

    /// <remarks>
    /// **An item's model is loaded when its callback is answered** (B779 review 15 follow-up): `LoadAndAttachAdditionalModel`
    /// registers the model (`RegisterDynamicModel`, or `GetModelIndex`, tf_playermodelpanel.cpp:1131-1144), "The auto-addref
    /// of vecDynamicAssetsLoaded will actually trigger the load", and `RegisterModelLoadCallback` answers once it is loaded
    /// (:1165-1166, "callback triggers immediately if not dynamic"). Ours loads it when the callback is asked, at the
    /// registration and at each paint after, and merges it then. A model not yet on disk (`Available` names those that
    /// are) waits, and is merged at the first paint after it can load. The control: the model was not loaded before.
    /// </remarks>
    [Test]
    public void OnModelLoadComplete_AModelNotYetLoaded_LoadsAndMergesItAtTheRegistration()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel);

        cache.Available.Add(Scattergun);
        cache.FindMdl(Scattergun).ShouldBeNull("the control");
        panel.SetToPlayerClass(1);

        panel.MergeMdls.ShouldHaveSingleItem().Path.ShouldBe(Scattergun);
    }

    /// <remarks>
    /// **A root that failed on one level is decided again on the next** (B779 review 18 item 1). The engine's `FindMDL`
    /// reads from the install whatever the level (mdlpanel.cpp:185-190), so a root that fails at `SetMDL` failed for good.
    /// Ours loads from the level's preloaded set (`MapAssets.Geometry`), which a mapless demo leaves empty — so the class
    /// model fails there and loads on the next mapped level, where the HUD's `SetToPlayerClass` for the same class returns
    /// early (tf_playermodelpanel.cpp:198; ours :317) and never calls `SetMDL` again. The panel decides its root once per
    /// level: here a mapless level (nothing loads), its shutdown, a mapped level (the class and weapon load), the same
    /// class again, a paint. The control: the root was invalid on the mapless level.
    /// </remarks>
    [Test]
    public void ForgetLevel_AClassThatFailedOnAMaplessLevel_DrawsOnTheNextLevelWithNoNewSetMdl()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel();

        panel.SetToPlayerClass(1);
        panel.ModelName.ShouldBeNull("the control: invalid on the mapless level");

        panel.ForgetLevel();
        cache.Available.UnionWith([ScoutModel, Scattergun]);
        panel.SetToPlayerClass(1);
        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        surface.Draws.ShouldHaveSingleItem().Models.Select(model => model.ModelPath).ShouldBe([ScoutModel, Scattergun]);
    }

    /// <remarks>The waiting half (B779 review 15 follow-up): a model that cannot load yet is merged at the first paint after
    /// it can. The control: it waits while it cannot.</remarks>
    [Test]
    public void OnModelLoadComplete_AModelThatCannotLoadYet_IsMergedAtThePaintAfterItCan()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel);

        panel.SetToPlayerClass(1);
        panel.MergeMdls.ShouldBeEmpty("the control: the callback waits for the model");

        cache.Available.Add(Scattergun);
        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());

        panel.MergeMdls.ShouldHaveSingleItem().Path.ShouldBe(Scattergun);
    }

    /// <remarks>
    /// **The class model too, with nothing loaded** (B779 review 15 follow-up): `SetMDL` takes its handle from `FindMDL`
    /// (mdlpanel.cpp:185) and the draw reads the header through it (imdlcache.h:116-126), so the first paint draws the class
    /// model and its weapon with nothing having loaded either. The control: nothing was loaded.
    /// </remarks>
    [Test]
    public void Paint_AClassAndItsWeaponNothingLoaded_DrawsBoth()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel();

        cache.Available.UnionWith([ScoutModel, Scattergun]);
        cache.FindMdl(ScoutModel).ShouldBeNull("the control");
        panel.SetToPlayerClass(1);
        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        surface.Draws.ShouldHaveSingleItem().Models.Select(model => model.ModelPath).ShouldBe([ScoutModel, Scattergun]);
    }

    /// <summary>A system that emits every step, drawn as sprites, with no material key — the materials' "" entry.</summary>
    private static ParticleSystem Emitter(string name) => new(
        name,
        [new ParticleFunction("emit_continuously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal) { ["emission_rate"] = new DmxValue(DmxAttributeType.Real, 66d) })],
        [new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal) { ["lifetime_min"] = new DmxValue(DmxAttributeType.Real, 1d), ["lifetime_max"] = new DmxValue(DmxAttributeType.Real, 1d) })],
        [],
        [new ParticleFunction("render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
        [],
        new Dictionary<string, DmxValue>(StringComparer.Ordinal));

    private static void GiveParticles(TfPlayerModelPanel panel, params string[] names)
    {
        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in names)
        {
            systems[name] = Emitter(name);
        }

        panel.ParticleSystems = systems;
        panel.ParticleMaterials = new Dictionary<string, ParticleMaterial>(StringComparer.OrdinalIgnoreCase)
        {
            // A definition naming no material draws with `vgui/white` (B734).
            [ParticleEffects.DefaultMaterial] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };
        panel.FrameTime = 1f / 66f;
        panel.ApplySettings(KeyValuesTree.Load(Encoding.UTF8.GetBytes("r { }"), "r.res", _ => null), VguiModelPanelConformanceTests.Context());
    }

    /// <remarks>
    /// **The root's mouth is set up from the panel's own decaying flex controls, through Paint** (B725 5f, review 1 item 5).
    /// The rule `lip + 1` over `lip` −1..1: paint 1, the control −0.95 gives `$illumfactor` 0.05; paint 2, −0.9025 gives
    /// 0.0975. The zero controls a plain CMDLPanel draws with would give 1.
    /// </remarks>
    [Test]
    public void Paint_AClassModelWithTeethAndAMouth_SetsTheMouthFromTheDecayingControls()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel);
        cache.Faced = true;
        cache.Mouthed = true;
        panel.SetToPlayerClass(1);

        float[] expected = [0.05f, 0.0975f];

        for (int paint = 0; paint < expected.Length; paint++)
        {
            VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
            panel.Paint(surface, VguiModelPanelConformanceTests.Context());

            MouthShading mouth = surface.Draws.ShouldHaveSingleItem().Models[0].Face.ShouldNotBeNull().Mouth.ShouldNotBeNull();
            mouth.IllumFactor.ShouldBe(expected[paint], 1e-5f, $"paint {paint + 1}");
        }
    }

    /// <remarks>
    /// **The decay steps every paint whether or not anything reads the rules** (review 1 item 4): `SetupFlexWeights` runs at
    /// each `OnPaint3D` (mdlpanel.cpp:459), so a class model without teeth still moves `m_flexWeight`: 0.025, then 0.04875.
    /// </remarks>
    [Test]
    public void Paint_AClassModelWithoutTeeth_StillStepsTheDecay()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel);
        cache.Faced = true;
        panel.SetToPlayerClass(1);

        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());
        panel.FlexWeightAt(0).ShouldBe(0.025f, 1e-6f);

        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());
        panel.FlexWeightAt(0).ShouldBe(0.04875f, 1e-6f);
    }

    /// <remarks>
    /// **The class model's mesh is flexed by the decaying controls, teeth or none** (B779): `CMDL::Draw` runs the rules for
    /// every model with flex descriptors (TF2 `client.dll` `0x180937138-0x1809371a7`) and draws the mesh with them
    /// (`0x1809371f2`), after `SetupFlexWeights` decayed the controls (`tf_playermodelpanel.cpp:2275-2361`). The rule
    /// `lip + 1` over `lip` −1..1: paint 1 gives 0.05, the vertex (0.1, 0, 0); paint 2, 0.0975. A plain CMDLPanel's zero
    /// controls would give 1, and before this fix no face was drawn without teeth.
    /// </remarks>
    [Test]
    public void Paint_AClassModelWithAVertexFlexAndNoTeeth_DrawsItsMeshFromTheDecayingControls()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel);
        cache.Faced = true;
        panel.SetToPlayerClass(1);

        float[] expected = [0.05f, 0.0975f];

        for (int paint = 0; paint < expected.Length; paint++)
        {
            VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
            panel.Paint(surface, VguiModelPanelConformanceTests.Context());

            PanelMeshFlexFixture.ShouldBeFlexedBy(surface.Draws.ShouldHaveSingleItem().Models[0], expected[paint]);
        }
    }

    [Test]
    public void SetEyeGlowEffect_WithAnEyeglowAttachment_RendersTheGlowThere()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun);
        GiveParticles(panel, "killstreak_t1_lvl1", "killstreak_t0_lvl1_flash");
        panel.SetToPlayerClass(1);

        // tf_hud_playerstatus.cpp:400 hands over the effect and colors; UpdateEyeGlows builds it at eyeglow_R (:1731-1783).
        panel.SetEyeGlowEffect("killstreak_t1_lvl1", Vector3.One, Vector3.UnitX, forceUpdate: true, playSparks: true);

        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        panel.ParticleSystemNames[6].ShouldBe("killstreak_t1_lvl1", "SYSTEM_EYEGLOW_RIGHT");
        panel.ParticleSystemNames[8].ShouldBe("killstreak_t0_lvl1_flash", "SYSTEM_EYESPARK_RIGHT: sparks with a non-zero color 1 (:1759)");
        panel.ParticleSystemNames[5].ShouldBeNull("no eyeglow_L on this model (:1732)");
        surface.Particles.ShouldHaveSingleItem().ShouldNotBeEmpty("PostPaint3D renders them after the models (basemodel_panel.cpp:904-912)");
    }

    /// <remarks>
    /// `CParticleCollection::Init` gives an unseeded collection `(int)this + Plat_MSTime()` (B469), so no two of a panel's
    /// collections draw alike. D136's stand-in is a distinct, reproducible, non-zero seed per created collection (B490).
    /// </remarks>
    [Test]
    public void CreateParticleData_TwoCollections_AreSeededDistinctlyAndNonZero()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun);
        GiveParticles(panel, "killstreak_t1_lvl1", "killstreak_t0_lvl1_flash");
        panel.SetToPlayerClass(1);
        panel.SetEyeGlowEffect("killstreak_t1_lvl1", Vector3.One, Vector3.UnitX, forceUpdate: true, playSparks: true);
        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());

        int[] seeds = [.. panel.ParticleList.Select(data => data.Effect.Particles.Seed)];

        seeds.Length.ShouldBe(2);
        seeds.ShouldAllBe(seed => seed != 0);
        seeds[0].ShouldNotBe(seeds[1]);
    }

    [Test]
    public void RenderingMergedModel_AnUnusualHat_RunsItsAttachedParticle()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, Hat);
        GiveParticles(panel, "superrare_burning1");

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(13));
        panel.AddCarriedItem(Item(51, new EconAttributeValue(134, BitConverter.SingleToInt32Bits(13f))));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());

        panel.ParticleSystemNames[0].ShouldBe("superrare_burning1", "SYSTEM_HEAD: a misc item matches the HEAD row first (:1439)");
    }

    [Test]
    public void UpdateActionSlotEffects_AHeldSpellbook_RunsItsHandEffect()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Pistol);
        GiveParticles(panel, "spellbook_minor_burning");

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(1069));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotAction).ShouldBeTrue();

        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());

        // `m_bDrawActionSlotEffects` for a `tf_weapon_spellbook` (:761-764), then GetHandEffect's fancy book (:830-841).
        panel.ParticleSystemNames[4].ShouldBe("spellbook_minor_burning", "SYSTEM_ACTIONSLOT");
        TfPlayerModelPanel.SpellBookHandEffect(1069, 1).ShouldBe("spellbook_major_burning");
        TfPlayerModelPanel.SpellBookHandEffect(5605, 0).ShouldBe("spellbook_rainbow");
        TfPlayerModelPanel.SpellBookHandEffect(1070, 0).ShouldBe("spellbook_minor_fire");
    }

    private const string StatTrak = "models/weapons/c_models/stattrack.mdl";

    /// <remarks>
    /// **The StatTrak module's mesh is flexed at its CMDL's zero controls** (B779 review 1 item 3): `RenderStatTrack` draws it
    /// with `m_StatTrackModel.m_MDL.Draw( … )` (`tf_playermodelpanel.cpp:1574`), a `CMDL::Draw` like any other, whose rules
    /// run on `CMDL::CMDL`'s zeros (`client.dll` `0x180936e20`, `0x180937138-0x1809371a7`): `jaw + 0.25` over 0.5..1 is 0.25.
    /// No shipped stat clock has flexes; the module is the only second-level merge, so it is the case that holds the path.
    /// </remarks>
    [Test]
    public void RenderStatTrack_AModuleWithAVertexFlex_DrawsItsMeshAtZeroControls()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel, Scattergun, StatTrak);
        cache.FlexedPath = StatTrak;
        GiveParticles(panel);

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(13,
            new EconAttributeValue(834, 350),
            new EconAttributeValue(214, 12),
            new EconAttributeValue(724, BitConverter.SingleToInt32Bits(0.5f))) with { IteratesDefinition = true });
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        PanelMeshFlexFixture.ShouldBeFlexedBy(
            System.Linq.Enumerable.Single(surface.Draws.ShouldHaveSingleItem().Models, model => model.ModelPath == StatTrak), 0.25f);
    }

    /// <remarks>
    /// **A level's end releases the root's flex slots** (B779 review 9 item 4): the shared slots are kept per model's flex
    /// data, and kept past the level they hold the old level's model. The control: a paint built them.
    /// </remarks>
    [Test]
    public void ForgetLevel_AfterAFlexedRootWasPainted_ReleasesItsFlexSlots()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel);
        cache.Faced = true;
        panel.SetToPlayerClass(1);
        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());
        panel.HoldsFlexSlots.ShouldBeTrue("the control");

        panel.ForgetLevel();

        panel.HoldsFlexSlots.ShouldBeFalse();
    }

    /// <remarks>
    /// **A level's end releases the drawn StatTrak module's mesh face** (B779 review 4 item 2): the module is a CMDL outside
    /// the merge list, so `ForgetLevel`'s override releases it. Drawn as the row above draws it; the control: it held one.
    /// </remarks>
    [Test]
    public void ForgetLevel_AfterTheStatTrakModuleWasDrawnFlexed_ReleasesItsMeshFace()
    {
        (TfPlayerModelPanel panel, FakeCache cache) = Panel(ScoutModel, Scattergun, StatTrak);
        cache.FlexedPath = StatTrak;
        GiveParticles(panel);

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(13,
            new EconAttributeValue(834, 350),
            new EconAttributeValue(214, 12),
            new EconAttributeValue(724, BitConverter.SingleToInt32Bits(0.5f))) with { IteratesDefinition = true });
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);
        panel.Paint(new VguiModelPanelConformanceTests.RecordingModelSurface(), VguiModelPanelConformanceTests.Context());
        panel.StatTrackModel.MeshFlex.HoldsFrames.ShouldBeTrue("the control");

        panel.ForgetLevel();

        panel.StatTrackModel.MeshFlex.HoldsFrames.ShouldBeFalse();
    }

    [Test]
    public void RenderStatTrack_AStrangePaintkittedWeapon_DrawsItsModuleScaledOnTheWeapon()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, StatTrak);
        GiveParticles(panel);

        panel.SetToPlayerClass(1);

        // Read through the definition (no item ID, econ_item_view.cpp:641), so its string module is there.
        panel.AddCarriedItem(Item(13,
            new EconAttributeValue(834, 350),
            new EconAttributeValue(214, 12),
            new EconAttributeValue(724, BitConverter.SingleToInt32Bits(0.5f))) with { IteratesDefinition = true });
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        // tf_playermodelpanel.cpp:550-616, :1508-1511, :1567-1574: bone-merged onto the weapon, every axis halved.
        ModelInstance module = System.Linq.Enumerable.Single(surface.Draws.ShouldHaveSingleItem().Models, model => model.ModelPath == StatTrak);
        module.Bones.ShouldNotBeNull()[0][0].ShouldBe(0.5f, 0.0001f);
        module.SkinSwap.ShouldBeNull("the fake has no skin table; the skin is the team's (:1276)");
        panel.StatTrackModel.Skin.ShouldBe(0, "RED (:1276)");
    }

    [Test]
    public void RenderStatTrack_AnOwnedStrangePaintkittedWeapon_DrawsNoModule()
    {
        // With an item ID the walk reads the networked demo list, which holds no strings (econ_item_view.cpp:633), so
        // `GetStattrak` finds no module (B758).
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, StatTrak);
        GiveParticles(panel);

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(13, new EconAttributeValue(834, 350), new EconAttributeValue(214, 12)));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        surface.Draws.ShouldHaveSingleItem().Models.ShouldNotContain(model => model.ModelPath == StatTrak);
    }

    [Test]
    public void RenderStatTrack_ANotStrangeWeapon_DrawsNoModule()
    {
        (TfPlayerModelPanel panel, _) = Panel(ScoutModel, Scattergun, StatTrak);
        GiveParticles(panel);

        panel.SetToPlayerClass(1);
        panel.AddCarriedItem(Item(13, new EconAttributeValue(834, 350)));
        panel.HoldItemInSlot(ItemSchema.LoadoutSlotPrimary);

        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();
        panel.Paint(surface, VguiModelPanelConformanceTests.Context());

        panel.StatTrackModel.Disabled.ShouldBeTrue("quality 6 and no kill eater: not strange (:557-575)");
        surface.Draws.ShouldHaveSingleItem().Models.ShouldNotContain(model => model.ModelPath == StatTrak);
    }

    /// <summary>Models by path with the activities the panel asks for, and bodygroups as radix-16 digits.</summary>
    private sealed class FakeCache(IEnumerable<string> loaded) : IMdlCache
    {
        private readonly HashSet<string> _loaded = new(loaded, StringComparer.Ordinal);

        /// <summary>Paths on disk but not loaded: <see cref="LoadMdl"/> loads them; any other path does not load.</summary>
        public HashSet<string> Available { get; } = new(StringComparer.Ordinal);

        public PropModels.ModelFrames? LoadMdl(string path)
        {
            if (Available.Contains(path))
            {
                _loaded.Add(path);
            }

            return FindMdl(path);
        }

        /// <summary>
        /// The class model's face: teeth, a mouth on its bone reading descriptor 0, and one controller ranged −1..1 that the rule
        /// `lip + 1` reads into descriptor 0 (B725 review 1 item 5); with <see cref="Mouthed"/> false, the controller alone.
        /// </summary>
        public bool Faced { get; set; }

        public bool Mouthed { get; set; }

        /// <summary>A model path answered with a vertex flex at zero controls (B779 review 1 item 3), or null.</summary>
        public string? FlexedPath { get; set; }

        public PropModels.ModelFrames? FindMdl(string path)
        {
            if (!_loaded.Contains(path))
            {
                return null;
            }

            IReadOnlyList<StudioAttachment>? attachments = path == ScoutModel
                ?
                [
                    new StudioAttachment("eyeglow_R", 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 64f]),
                    new StudioAttachment("effect_hand_R", 0u, 0, [1f, 0f, 0f, 10f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 30f]),
                ]
                : null;

            // One bone, `bip_head`, so an attachment and a particle's default bone have something to hang from.
            PropModels.SkinnedModel activities = SyntheticSkinnedModel.WithActivities(
                ("stand_primary", "ACT_MP_STAND_PRIMARY"), ("stand_secondary", "ACT_MP_STAND_SECONDARY"));

            PropModels.ModelFrames frames = new(
                [], new Dictionary<int, (int, int, float)>(), [], [],
                Skinned: SyntheticSkinnedModel.WithBones("bip_head") with { Sequences = activities.Sequences, Groups = activities.Groups },
                Attachments: attachments);

            IReadOnlyList<StudioMouth> mouths = Mouthed ? [new StudioMouth(0, (1f, 0f, 0f), 0)] : [];

            // A model given the `jaw + 0.25` rule over 0.5..1 and the fixture's mesh flex: 0.25 at zero controls.
            if (path == FlexedPath)
            {
                return PanelMeshFlexFixture.Flexed(frames with
                {
                    Flex = new StudioFlexData(
                        ["jaw"],
                        [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                        [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 0.25f), new StudioFlexOp(4, 0, 0f)])],
                        []),
                });
            }

            return Faced && path == ScoutModel
                ? PanelMeshFlexFixture.Flexed(frames with
                {
                    Mouths = mouths,
                    HasTeeth = Mouthed,
                    Flex = new StudioFlexData(
                        ["lip"],
                        [new StudioFlexController("default", "lip", -1f, 1f)],
                        [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 1f), new StudioFlexOp(4, 0, 0f)])],
                        []),
                })
                : frames;
        }

        public IReadOnlyList<int>? PackedOrder(string path) => PanelMeshFlexFixture.Order;

        public int FindBodygroup(string modelPath, string group) => group switch
        {
            "headphones" => 0,
            "hat" => 1,
            _ => -1,
        };

        public int SetBodygroup(string modelPath, int group, int value, int body)
        {
            int scale = 1 << (4 * group);

            return body - ((body / scale) % 16 * scale) + (value * scale);
        }
    }
}

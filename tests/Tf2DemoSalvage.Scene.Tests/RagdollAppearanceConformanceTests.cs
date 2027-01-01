using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A corpse's appearance is DERIVED from its class and team, exactly as
/// <c>C_TFRagdoll::CreateTFRagdoll</c> derives it (B315).
/// </summary>
/// <remarks>
/// **`DT_TFRagdoll` is `IMPLEMENT_CLIENTCLASS_DT_NOBASE`, so a corpse carries no model index, no
/// skin and no body.** That is the whole reason nothing drew: the fields a prop is built from are
/// not on the wire and never will be. The client does not miss them because it never reads them —
/// it computes the appearance from two integers that ARE sent, `m_iClass` and `m_iTeam`:
///
/// <code>
/// TFPlayerClassData_t *pData = GetPlayerClassData( m_iClass );
/// if ( pData ) nModelIndex = modelinfo->GetModelIndex( pData->GetModelName() );
/// …
/// if ( nModelIndex != -1 )
/// {
///     SetModelIndex( nModelIndex );
///     if ( m_iTeam == TF_TEAM_RED ) m_nSkin = 0; else m_nSkin = 1;
/// }
/// </code>
///
/// `c_tf_player.cpp:681-720`. Read-from-source.
///
/// **The test that matters is the one that distinguishes derived from networked.** A corpse whose
/// class and team are the only inputs must still come back with a model and a skin — so every case
/// here supplies nothing else, and a would-be implementation that reached for a model index would
/// return null for all of them.
/// </remarks>
public sealed class RagdollAppearanceConformanceTests
{
    /// <remarks>
    /// **The two teams must differ, or the assertion is insensitive to the manipulation.** A skin
    /// rule returning a constant passes any single-team test, and `_white`-style constants are how
    /// this project has shipped a both-teams-red bug before (`StudioSkins`' own remarks).
    /// </remarks>
    [Test]
    public void Skin_ForTheTwoTeams_IsZeroForRedAndOneForBlu()
    {
        RagdollAppearance.Of(Corpse(playerClass: 5, team: SceneTeams.Red), Classes())
            .Skin.ShouldBe(0);

        RagdollAppearance.Of(Corpse(playerClass: 5, team: SceneTeams.Blu), Classes())
            .Skin.ShouldBe(1);
    }

    /// <remarks>
    /// **The engine's `else` is unconditional**, so anything that is not RED paints BLU — there is
    /// no third branch for spectator or unassigned. A corpse can only be made by a player who was
    /// on a team, so this is a statement about the code rather than a case seen on the wire.
    /// </remarks>
    [Test]
    public void Skin_ForNoTeamAtAll_IsBlu()
    {
        RagdollAppearance.Of(Corpse(playerClass: 5, team: null), Classes()).Skin.ShouldBe(1);
    }

    /// <remarks>
    /// **Two classes, because one cannot tell a lookup from a constant.** Medic is 5 and Pyro is 7
    /// in `ETFClass` (`tf_shareddefs.h:203`), and their models are different files.
    /// </remarks>
    [Test]
    public void Model_ForAClassIndex_IsThatClassesModel()
    {
        Func<int, string?> classes = Classes();

        RagdollAppearance.Of(Corpse(playerClass: 5, team: SceneTeams.Red), classes)
            .Model.ShouldBe("models/player/medic.mdl");

        RagdollAppearance.Of(Corpse(playerClass: 7, team: SceneTeams.Red), classes)
            .Model.ShouldBe("models/player/pyro.mdl");
    }

    /// <remarks>
    /// **A corpse carrying its player's custom model is drawn with it** (B763): `CreateTFRagdoll` asks the player's class
    /// for its model name (`c_tf_player.cpp:688-691`), the custom model when set. The class model is the control, and
    /// the skin is the team's either way.
    /// </remarks>
    [TestCase("models/bots/medic/bot_medic.mdl", "models/bots/medic/bot_medic.mdl", TestName = "Model_ForACorpseWithACustomModel_IsThatModel")]
    [TestCase(null, "models/player/medic.mdl", TestName = "Model_ForACorpseWithNoCustomModel_IsItsClasssModel")]
    public void Model_ACustomModel_ReplacesTheClasss(string? custom, string expected)
    {
        RagdollAppearance look = RagdollAppearance.Of(Corpse(playerClass: 5, team: SceneTeams.Blu) with { CustomModel = custom }, Classes());

        (look.Model, look.Skin).ShouldBe((expected, 1));
    }

    /// <remarks>
    /// **The class he is, not the one he died as** (`c_tf_player.cpp:688-699`, B1392): a corpse on the ground as a demo begins, its player back as
    /// a Scout. Drawn as his disguise, or not found, it is `m_iClass`.
    /// </remarks>
    [TestCase(1, false, "models/player/scout.mdl")]
    [TestCase(1, true, "models/player/medic.mdl")]
    [TestCase(null, false, "models/player/medic.mdl")]
    public void Model_ForAPlayerOfAnotherClassByNow_IsTheOneHeIs(int? owners, bool disguised, string expected) =>
        RagdollAppearance.Of(
                Corpse(playerClass: 5, team: SceneTeams.Red) with { OwnersClass = owners, DrawnAsDisguise = disguised },
                static number => number == 1 ? "models/player/scout.mdl" : "models/player/medic.mdl")
            .Model.ShouldBe(expected);

    /// <remarks>
    /// **A robot drawn as his disguise falls as his class's model** (`!pPlayer->ShouldDrawSpyAsDisguised()`,
    /// `c_tf_player.cpp:688-699`), though he carries the custom model. And with no install there is no class model, so
    /// nothing is drawn, custom model or not: the class table's answer gates both, as it does a living player's.
    /// </remarks>
    [Test]
    public void Model_ARobotDrawnAsHisDisguiseOrWithNoInstall_IsTheClasssOrNone()
    {
        SceneRagdoll robot = Corpse(playerClass: 5, team: SceneTeams.Blu) with { CustomModel = "models/bots/medic/bot_medic.mdl" };

        RagdollAppearance.Of(robot with { DrawnAsDisguise = true }, Classes()).Model.ShouldBe("models/player/medic.mdl");
        RagdollAppearance.Of(robot, static _ => null).Model.ShouldBeNull();
    }

    /// <remarks>
    /// **`GetPlayerClassData` can return a class with no model, and the engine checks.** Its guard
    /// is `if ( nModelIndex != -1 ) { SetModelIndex(…); … }` — so a corpse whose class resolves to
    /// nothing keeps no model AND no skin, because both live inside that one block. The skin coming
    /// back unset is the part a careless reading loses, since the two lines look independent.
    /// </remarks>
    [Test]
    public void Model_ForAClassWithNoModel_LeavesBothModelAndSkinUnset()
    {
        RagdollAppearance corpse =
            RagdollAppearance.Of(Corpse(playerClass: 42, team: SceneTeams.Blu), Classes());

        corpse.Model.ShouldBeNull();
        corpse.Skin.ShouldBeNull();
    }

    /// <remarks>
    /// **An ordinary corpse keeps its own materials**, which is the control the two below need: a
    /// `MaterialFor` returning a constant would satisfy either of them alone.
    /// </remarks>
    [Test]
    public void MaterialFor_ForAnOrdinaryCorpse_IsNone()
    {
        RagdollAppearance.MaterialFor(Corpse(playerClass: 5, team: SceneTeams.Red)).ShouldBeNull();
    }

    [Test]
    public void MaterialFor_ForAGoldAndAnIceCorpse_AreTheTwoOverrides()
    {
        RagdollAppearance.MaterialFor(Corpse(playerClass: 5, team: SceneTeams.Red) with { Gold = true })
            .ShouldBe(RagdollAppearance.GoldMaterial);

        RagdollAppearance.MaterialFor(Corpse(playerClass: 5, team: SceneTeams.Red) with { Ice = true })
            .ShouldBe(RagdollAppearance.IceMaterial);
    }

    /// <remarks>
    /// **Ice wins, because the engine assigns it SECOND and unconditionally.** Gold is set inside
    /// `if ( m_bFixedConstraints )` and ice is set after that block with no guard
    /// (`c_tf_player.cpp:952-971`), so a corpse that is somehow both comes out frozen. Order in a
    /// pair of assignments is exactly the kind of thing a reimplementation reverses without
    /// noticing, since both branches look independent.
    /// </remarks>
    [Test]
    public void MaterialFor_ForACorpseThatIsBothGoldAndIce_IsIce()
    {
        RagdollAppearance.MaterialFor(
            Corpse(playerClass: 5, team: SceneTeams.Red) with { Gold = true, Ice = true })
            .ShouldBe(RagdollAppearance.IceMaterial);
    }

    /// <remarks>
    /// **The material travels with the rest of the appearance**, or the derivation would compute it
    /// and drop it — which is the shape three no-ops have shipped in here.
    /// </remarks>
    [Test]
    public void Of_ForAnIceCorpse_CarriesTheMaterialAlongsideTheModel()
    {
        RagdollAppearance look = RagdollAppearance.Of(
            Corpse(playerClass: 5, team: SceneTeams.Blu) with { Ice = true }, Classes());

        look.Model.ShouldBe("models/player/medic.mdl");
        look.Skin.ShouldBe(1);
        look.Material.ShouldBe(RagdollAppearance.IceMaterial);
    }

    /// <summary>A corpse carrying only the two integers the appearance is derived from.</summary>
    private static SceneRagdoll Corpse(int playerClass, int? team) =>
        new(EntityIndex: 40,
            Serial: 1,
            PlayerClass: playerClass,
            Team: team,
            X: 0f,
            Y: 0f,
            Z: 0f,
            Gib: false,
            Burning: false,
            FeignDeath: false,
            WasDisguised: false,
            FirstTick: 100,
            LastTick: 200);

    /// <summary>
    /// A class table, in the shape the engine reads one: an index in, a model name out.
    /// </summary>
    /// <remarks>
    /// **Synthetic, and that makes it stronger rather than weaker** (D38). The real table is parsed
    /// from `scripts/playerclasses/*.txt` inside the game's VPKs, so a test built on it needs TF2
    /// installed and cannot run on CI or a measurement box — and it would be comparing two readings
    /// of Valve's data rather than checking our derivation. This one HAS ground truth, because the
    /// test put the answer in. `PlayerClassModels.Model` is the production binding and
    /// `ClassAirwalkTests` is what proves it reads the real files.
    /// </remarks>
    private static Func<int, string?> Classes() =>
        playerClass => playerClass switch
        {
            5 => "models/player/medic.mdl",
            7 => "models/player/pyro.mdl",
            _ => null,
        };
}

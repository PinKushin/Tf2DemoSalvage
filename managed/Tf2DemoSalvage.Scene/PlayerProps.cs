using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the installed game says a player looks like.</summary>
/// <remarks>
/// **An abstraction rather than the two concrete readers, because none of this is on the wire.** A
/// player's model, the suffix their weapon drives and whether their class air-walks all come from
/// the game's own scripts — <c>PlayerClassModels</c> and <c>WeaponRoles</c> — so a test that had to
/// supply them would need a TF2 install to assert how a player is placed.
/// </remarks>
public interface IPlayerAppearance
{
    /// <summary>The model a class is drawn with, or null when the install cannot say.</summary>
    public string? ModelOf(int playerClass);

    /// <summary>The activity table a held weapon drives, or null.</summary>
    /// <param name="weaponClass">The weapon's server class, or null when nothing is held.</param>
    /// <param name="playerClass">Who is holding it.</param>
    /// <param name="weaponItem">
    /// The weapon's <c>m_iItemDefinitionIndex</c>, or null when the demo names none — whose <c>anim_slot</c> replaces the
    /// script's type in <c>GetActivityWeaponRole</c> (<c>tf_weaponbase.cpp:4189-4197</c>, B105).
    /// </param>
    public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem);

    /// <summary>The held item's `animation_replacement` rows for a team, or null for none (B437).</summary>
    /// <param name="weaponItem">The weapon's <c>m_iItemDefinitionIndex</c>, or null.</param>
    /// <param name="team">The holder's team.</param>
    /// <returns>Activity to replacement, as `GetActivityOverride( iTeam, … )` reads them.</returns>
    public IReadOnlyDictionary<string, string>? ItemActivities(int? weaponItem, int team) => null;

    /// <summary>The held item's `player_poseparam` rows for a team, or none (B876).</summary>
    /// <param name="weaponItem">The weapon's <c>m_iItemDefinitionIndex</c>, or null.</param>
    /// <param name="team">The holder's team.</param>
    /// <returns>Each name and raw value, as `CTFWeaponBase::GetPlayerPoseParamList` (`tf_weaponbase.cpp:748-759`) reads them.</returns>
    public IReadOnlyList<(string Name, float Value)> ItemPlayerPoseParameters(int? weaponItem, int team) => [];

    /// <summary>The arms a class shows in first person, or null when the install cannot say.</summary>
    /// <param name="playerClass">The class being drawn.</param>
    /// <returns>The <c>c_&lt;class&gt;_arms</c> model, or null.</returns>
    /// <remarks>
    /// **The same question as the other three, and it was being asked from the window.** A player's
    /// arms come from the class script exactly as their body does, so `MainForm` reaching for
    /// <c>PlayerClassModels.Hands</c> to fill in a viewmodel argument was the view answering a
    /// domain question (B188, D90). Asked here, the scene resolves it from what it already holds.
    /// </remarks>
    public string? Hands(int playerClass);

    /// <summary>What an equipped item does to the body parts of whoever wears it.</summary>
    /// <param name="itemDefinitionIndex">The item, as <c>m_iItemDefinitionIndex</c> gives it.</param>
    /// <returns><see cref="ItemBodygroups.None"/> when the schema says nothing about it.</returns>
    /// <remarks>
    /// **Asked here for the same reason the model is: it is in the game's scripts, not on the
    /// wire** (B352). A demo carries the item's definition index and nothing about what the item
    /// hides, so a player prop built without an install keeps every default part — which is what a
    /// machine with no TF2 should draw, and is why this degrades to <c>None</c> rather than
    /// throwing.
    /// </remarks>
    /// <param name="team">The wearer's team — `pOwner->GetTeamNumber()` (econ_entity.cpp:2083).</param>
    public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team);

    /// <summary>What a compiled scene does to whoever it animates, for a taunt (B351).</summary>
    /// <param name="scene">The scene's filename, as the <c>Scenes</c> string table spells it.</param>
    /// <returns>The plan, or null when the archive has no such scene or there is no install.</returns>
    /// <remarks>
    /// **Asked here for the same reason the model is: it is in the game's own files, not on the
    /// wire.** `DT_SceneEntity` sends only `m_nSceneStringIndex`, and the sequence is a parameter
    /// string inside the compiled scene — `LookupSequence( event-&gt;GetParameters() )`
    /// (<c>c_tf_player.cpp:9456</c>). A demo carries the scene's name and nothing about the animation.
    ///
    /// **An EMPTY plan for a scene that plays no gesture, which most of the archive is.** A voice
    /// line is all `SPEAK` and flex; measured, 1,703 of 9,939 shipped scenes name a sequence at all,
    /// and of the twenty-three taunt scenes one real match played, twenty do — the other three being
    /// the Heavy's sandwich voice lines, whose events are `SPEAK` and `EXPRESSION`. Null is reserved
    /// for "cannot say".
    /// </remarks>
    public SceneTaunt? TauntForScene(string scene);

    /// <summary>Every scene and sentence-bearing voice line that drives a face (B513), or null for none.</summary>
    public FaceSources? Faces => null;
}

/// <summary>What one equipped item does to its wearer's body parts.</summary>
/// <param name="Named">Each body part NAME and the state the item puts it in.</param>
/// <param name="DeployedOnly">Whether it does so only while it is the active weapon.</param>
/// <param name="OverrideGroup">A part addressed by NUMBER, or -1 — <c>wm_bodygroup_override</c>.</param>
/// <param name="OverrideState">Which alternative that part takes, or -1 (B353).</param>
/// <remarks>
/// **One value rather than two members on <see cref="IPlayerAppearance"/>**, because the pair is
/// one question — what this item does to the body — and the flag is meaningless without the names.
///
/// **Named rather than indexed, because the engine resolves by name.**
/// `pOwner-&gt;FindBodygroupByName( pszBodyGroup )` (<c>econ_entity.cpp:2052</c>) runs against the
/// WEARER, so the same hat resolves to a different index on every class model and an item cannot
/// carry the answer.
///
/// **The override is the exception, and it is Valve's exception rather than ours.** The last arm of
/// `UpdateBodygroups` (<c>econ_entity.cpp:2083</c>) takes a part NUMBER straight from the schema
/// and applies it without a lookup, which is why the two forms sit side by side here.
///
/// **Use <see cref="None"/> rather than <c>default</c> for "nothing".** A default struct has null
/// names and zeroed override fields, and zero is a real part index — the guard that keeps this from
/// setting part 0 is `> -1` on both, exactly as the engine writes it.
/// </remarks>
public readonly record struct ItemBodygroups(
    IReadOnlyDictionary<string, int> Named,
    bool DeployedOnly,
    int OverrideGroup = -1,
    int OverrideState = -1)
{
    /// <summary>An item that changes nothing — the answer for anything the schema does not name.</summary>
    public static ItemBodygroups None { get; } =
        new(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), false);
}

/// <summary>A model's body parts, addressed the two ways the engine addresses them.</summary>
/// <remarks>
/// **Valve's own pair, kept apart because the engine keeps them apart** — `FindBodygroupByName` and
/// `SetBodygroup`, `shared/animation.cpp:927` and `:863`. An item's `player_bodygroups` names a
/// part and needs both; `wm_bodygroup_override` gives an INDEX and needs only the second (B353).
/// A single by-name operation cannot express the override at all, which is what this replaced.
///
/// **An interface rather than two delegates**, because they are one capability — what this model's
/// parts are — and a caller that could supply one without the other would be able to wire half of
/// it. The scene supplies <c>EntityModelSet</c>; anything with no models supplies
/// <see cref="NoBodygroups"/>.
/// </remarks>
public interface IModelBodygroups
{
    /// <summary>The index of a named part, or -1 when this model has none.</summary>
    /// <param name="modelPath">The model whose parts are being searched.</param>
    /// <param name="group">The part's name, as the item schema spells it.</param>
    /// <returns>An index for <see cref="SetBodygroup"/>, or -1.</returns>
    public int FindBodygroup(string modelPath, string group);

    /// <summary>A body number with one part set to one of its alternatives.</summary>
    /// <param name="modelPath">The model the number describes.</param>
    /// <param name="group">Which part, as <see cref="FindBodygroup"/> gives it.</param>
    /// <param name="value">Which alternative.</param>
    /// <param name="body">The body number to start from.</param>
    /// <returns>The new body number, or <paramref name="body"/> when the request cannot be honoured.</returns>
    /// <remarks>
    /// **It takes the body to start from, because parts share one integer.** They are digits of a
    /// mixed-radix number, so setting one has to subtract the digit it currently holds rather than
    /// OR a bit in — and returning contributions to be added carries into the NEXT part's digit
    /// whenever two items name the same part (B352).
    /// </remarks>
    public int SetBodygroup(string modelPath, int group, int value, int body);
}

/// <summary>A model set with nothing loaded, which answers every question honestly.</summary>
/// <remarks>
/// **Not a stand-in: this is a real state the production path passes through.** A model is packed
/// on first sight, so the frame a player first appears on has no <c>.mdl</c> to resolve against and
/// the engine's own lookup would fail too. Answering "no such part" leaves every default piece
/// drawn, which is one frame of a hat over hair rather than a piece removed on a guess.
/// </remarks>
public sealed class NoBodygroups : IModelBodygroups
{
    /// <summary>The only instance, since it holds nothing.</summary>
    public static NoBodygroups Instance { get; } = new();

    /// <inheritdoc/>
    public int FindBodygroup(string modelPath, string group) => -1;

    /// <inheritdoc/>
    public int SetBodygroup(string modelPath, int group, int value, int body) => body;
}

/// <summary>What the installed game actually says, from its own scripts.</summary>
/// <param name="Classes">The class script, or null when no install was found.</param>
/// <param name="Roles">The weapon-to-activity map, or null.</param>
/// <param name="Items">The item schema, or null when no install was found (B352).</param>
/// <param name="Taunts">
/// Every scene the recording plays, already resolved, or null when no install was found (B351).
/// </param>
/// <remarks>
/// **Null means "no install", and answering null is the honest response.** A viewer with no TF2
/// draws what it can rather than refusing, so every member here degrades to "cannot say" rather
/// than throwing — and a player whose model cannot be named is simply not drawn, which
/// <see cref="PlayerProps.Add"/> treats as a reason to skip.
/// </remarks>
public sealed record GameAppearance(
    PlayerClassModels? Classes,
    WeaponRoles? Roles,
    ItemSchema? Items = null,
    IReadOnlyDictionary<string, SceneTaunt>? Taunts = null)
    : IPlayerAppearance
{
    /// <inheritdoc/>
    /// <remarks>
    /// **A dictionary rather than the archive itself, because resolving is not cheap.** A filename
    /// becomes a plan through a CRC search, an LZMA decompression and an event walk; asking per
    /// player per sampled tick would repeat all three several hundred times for one five-second
    /// taunt. `DemoAppearance.Ensure` resolves every scene the recording mentions, once, exactly as
    /// it reads only the weapon roles this recording needs.
    /// </remarks>
    public SceneTaunt? TauntForScene(string scene) =>
        Taunts is not null && Taunts.TryGetValue(scene, out SceneTaunt? taunt) ? taunt : null;

    /// <inheritdoc/>
    public string? ModelOf(int playerClass) => Classes?.Model(playerClass);

    /// <inheritdoc/>
    public FaceSources? Faces { get; init; }

    /// <inheritdoc/>
    /// <remarks>
    /// **The item's slot comes from the same schema the models do**, and an item the schema does not know — or no item
    /// at all — answers -1, `GetAnimationSlot`'s own answer when the view has no static data
    /// (`econ_item_view.cpp:1095-1096`), which leaves the script's type in place.
    /// </remarks>
    public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) =>
        Roles?.Suffix(
            weaponClass,
            playerClass,
            weaponItem is { } item && Items is { } items ? items.AnimSlot(item) : -1);

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string>? ItemActivities(int? weaponItem, int team) =>
        weaponItem is { } item ? Items?.ActivityReplacements(item, team) : null;

    /// <inheritdoc/>
    public IReadOnlyList<(string Name, float Value)> ItemPlayerPoseParameters(int? weaponItem, int team) =>
        weaponItem is { } item && Items is { } items ? items.PlayerPoseParametersFor(item, team) : [];

    /// <inheritdoc/>
    public string? Hands(int playerClass) => Classes?.Hands(playerClass);

    /// <inheritdoc/>
    /// <remarks>
    /// `UpdateBodygroups` (econ_entity.cpp:2041-2045) reads `GetModifiedBodyGroup( 0, ... )` — the base visuals block
    /// alone — and the override for the owner's team (:2083).
    /// </remarks>
    public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team)
    {
        if (Items is null)
        {
            return ItemBodygroups.None;
        }

        (int group, int state) = Items.WorldmodelBodygroupOverrideFor(itemDefinitionIndex, team);

        return new ItemBodygroups(
            Items.BasePlayerBodygroupsFor(itemDefinitionIndex),
            Items.HidesBodygroupsWhenDeployedOnly(itemDefinitionIndex),
            group,
            state);
    }
}

/// <summary>Turns the timeline's players into props the draw loop can pose.</summary>
/// <remarks>
/// **Players become props rather than getting a pipeline of their own.** A player is a model at a
/// pose, which is exactly what the prop path already draws, lights and interpolates — and a second
/// implementation would agree with the first only until one of them gained a feature.
///
/// **The conversion is OURS, not the engine's**, and that is why it carries this much comment.
/// Valve has no equivalent step: a player is already a <c>C_BaseAnimating</c> in the renderables
/// list (<c>clientleafsystem.h:48</c>). Ours exists because <c>DemoTimeline</c> keeps
/// <c>PlayerTracks</c> apart from <c>Props</c> — a player's model is never networked, so the
/// timeline cannot name it and resolves it from the installed game instead.
/// </remarks>
public static class PlayerProps
{
    /// <summary>The model a player is drawn with, or null when they are not drawn at all.</summary>
    /// <param name="player">The player.</param>
    /// <param name="appearance">What the installed game says they look like.</param>
    /// <returns>The model path, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="appearance"/> is null.</exception>
    /// <remarks>
    /// **One predicate, because two callers have to agree and nothing made them.** The draw loop
    /// adds a model for a player, and the marker pass draws a DOT for a player with no model — so
    /// the two answers are the same question asked from opposite sides, and any disagreement gives
    /// a player both a body and a dot on top of it, or neither.
    ///
    /// **Three separate reasons not to draw, and they are not interchangeable.**
    ///
    /// <list type="bullet">
    /// <item><b>Not playing</b> — spectators and the SourceTV camera are <c>CTFPlayer</c> entities
    /// with real positions that follow the action, so drawing everything puts convincing players
    /// where nobody is standing.</item>
    /// <item><b>Not drawn</b> — the dead keep a team and a position: the position of whoever they
    /// are spectating. Several corpses therefore stack inside the living player they are watching,
    /// which is what "two soldiers in a ball" was. **And the marker pass is where this is easiest
    /// to get wrong**: "no model means a dot" would turn every corpse into a marker gliding around
    /// the map behind whoever it was spectating — the same defect in a cheaper primitive.</item>
    /// <item><b>No class, or no model for it</b> — the install cannot say what they look like, and
    /// a prop with no model draws as a missing asset, which reads as a loading fault rather than as
    /// a player we could not name.</item>
    /// </list>
    /// </remarks>
    public static string? ModelFor(ScenePlayer player, IPlayerAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        // **The class we DRAW them as, which is not always the class they are.**
        // `C_TFPlayer::ValidateModelIndex` (`c_tf_player.cpp:8998`) takes the model from
        // `GetPlayerClassData( GetDisguiseClass() )` when a spy is disguised and we are on the other
        // team. `Disguise.VisibleClass` is that branch and its `else`.
        // Stryker disable all : a mutant that turns the last '&&' into '||' can reach
        // 'appearance.ModelOf(playerClass)' without 'Disguise.VisibleClass' having matched,
        // leaving 'playerClass' unassigned (CS0165), and Safe Mode then drops every mutation in
        // this method — B410.
        if (!player.IsPlaying || !player.Drawn || Disguise.VisibleClass(player) is not { } playerClass ||
            appearance.ModelOf(playerClass) is not { } classModel)
        {
            return null;
        }

        // Stryker restore all

        // **First the dispenser disguise** (`:8990-8998`), crouched on a held ground entity, to an enemy (B768).
        if (Disguise.DrawnAsDispenser(player))
        {
            return Disguise.DispenserModel;
        }

        if (Disguise.IsDisguisedToUs(player))
        {
            return classModel;
        }

        // **Then ghost mode, by team** (`:9004-9014`, B767), ahead of the class model and any custom one.
        if (player.Conditions.Has(PlayerConditions.HalloweenGhostMode))
        {
            return GhostOf(player.Team);
        }

        // **Then `pClass->GetModelName()`** (`:9015-9021`): the custom model when one is set
        // (`tf_playerclass_shared.cpp:136`, B763), as a Mann vs. Machine robot carries. Only with an install, as the
        // class model is: the custom one is loaded beside the roster (`DemoTimeline.CustomModels`).
        return player.CustomModel ?? classModel;
    }

    /// <summary>A BLU ghost's model (`c_tf_player.cpp:9008`).</summary>
    public const string GhostBlu = ScenePlayer.GhostBlu;

    /// <summary>Every other team's ghost (`:9012`).</summary>
    public const string GhostRed = ScenePlayer.GhostRed;

    /// <summary>`ValidateModelIndex`' ghost by team (`:9006-9013`).</summary>
    /// <param name="team">`GetTeamNumber()`.</param>
    /// <returns>The ghost model.</returns>
    public static string GhostOf(int? team) => team == SceneTeams.Blu ? GhostBlu : GhostRed;

    /// <summary>`C_TFPlayer::BuildTransformations`' head scale: 1.5 for a ghost, `m_flHeadScale` otherwise (`:8815`, B767).</summary>
    private static float HeadScaleOf(ScenePlayer player) =>
        player.Conditions.Has(PlayerConditions.HalloweenGhostMode) ? 1.5f : player.HeadScale;

    /// <summary>Adds a prop for every player who should be drawn.</summary>
    /// <param name="players">The players at this moment, from the timeline.</param>
    /// <param name="into">The draw list to add to.</param>
    /// <param name="appearance">What the installed game says they look like.</param>
    /// <param name="bodygroups">
    /// The model's body parts — <c>EntityModelSet</c> in production. Passed in rather than reached
    /// for, because only the model set has the <c>.mdl</c> and only it knows which index a part's
    /// name has on this model.
    /// </param>
    /// <param name="viewerHalloweenVision">Whether the recorder has Halloween vision, for `BRenderAsZombie` (c_tf_player.cpp:7754).</param>
    /// <param name="curTime">The server clock, which `GetSkin`'s hidden-unless-damaged übercharge is judged at (B776).</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **<paramref name="into"/> is read as well as written, and the order is the reason it is a
    /// list.** The props already in it are this moment's wearables and weapons, so it stands in for
    /// the engine's <c>m_hMyWearables</c> and <c>m_hMyWeapons</c>; the player props appended below
    /// are not equipment and are deliberately not looked at, which is what the captured count
    /// enforces. Enumerating a list while adding to it would throw in any case.
    /// </remarks>
    public static void Add(
        IReadOnlyList<ScenePlayer> players,
        IList<SceneProp> into,
        IPlayerAppearance appearance,
        IModelBodygroups bodygroups,
        bool viewerHalloweenVision = false,
        float curTime = 0f)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(bodygroups);

        // Captured before a single player is appended, so the equipment scan below reads only what
        // the props pass produced — see the remarks.
        int equipment = into.Count;

        foreach (ScenePlayer player in players)
        {
            // **Three separate reasons not to draw, and they are not interchangeable.**
            //
            // `IsPlaying` keeps out spectators and the SourceTV camera, which are CTFPlayer
            // entities with real positions that follow the action — drawing them puts convincing
            // players where nobody is standing.
            //
            // `Drawn` keeps out the dead, who keep a team and a position: the position of whoever
            // they are spectating. Several corpses therefore stack inside the living player they
            // are watching, which is what "two soldiers in a ball" was.
            //
            // A missing class or model means the install cannot say what they look like, and a prop
            // with no model draws as a missing asset — which reads as a loading fault rather than
            // as a player we could not name.
            // Stryker disable all : a mutant that empties the guard body leaves 'model' unassigned below
            // (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (ModelFor(player, appearance) is not { } model || player.PlayerClass is null)
            {
                continue;
            }

            // Stryker restore all

            // `GetRenderOrigin` adds the custom model's offset whenever he has one (`c_tf_player.cpp:10697-10703`).
            (float X, float Y, float Z) offset = player.CustomModel is null ? default : player.CustomModelOffset ?? default;

            // **What their equipment does to them, before anything else writes a body number**
            // (B352). This is `RecalculatePlayerBodygroups`' own starting point — the field is
            // cleared and rebuilt from the items — so the mask below composes onto it.
            int equipped = Equipped(player, into, equipment, appearance, bodygroups, model);

            // `TranslateActivity`'s inputs for the body, resolved by the same rule a gesture's are (B619).
            GestureTranslation translation = Translate(
                new GestureHolder(
                    player.WeaponClass,
                    player.WeaponItem,
                    player.ActivityOverride,
                    player.CompetitiveWinner,
                    player.PlayerClass,
                    player.Team),
                appearance);

            SceneProp prop = new(
                player.EntityIndex,
                model,
                SceneModelKind.Studio,
                new ScenePose
                {
                    X = player.X + offset.X,
                    Y = player.Y + offset.Y,
                    Z = player.Z + offset.Z,

                    // `m_angRender`: zero pitch and roll but for a custom model's set rotation (B765).
                    Pitch = player.RenderPitch,
                    Yaw = player.Yaw,
                    Roll = player.RenderRoll,
                    Scale = 1f,

                    // **Carried through, because this pose is built field by field** (B312). A
                    // value with no assignment here is one the renderer never sees whatever the
                    // timeline decoded — the failure `docs/memory/output-level-assertion-or-it-is-not-done.md#a-moves-regressions-are-wiring`
                    // records, where three fields shipped lost with the suite green.
                    HeadScale = HeadScaleOf(player),
                    TorsoScale = player.TorsoScale,
                    HandScale = player.HandScale,
                    Speed = player.Speed,
                    Flags = player.Flags,

                    // `GetGroundEntity()`, which the duck-jump offset is gated on (B768).
                    GroundEntity = player.GroundEntity,

                    // `IsNoInterpolationFrame()`, which the transitioner reads at the setup (B880 review 3). **The
                    // one that made this comment's warning real** (B346, as the stamp it replaced): carried on the prop
                    // track first, where it read zero across 570 tracks — all 332 sends that change it belong to
                    // `CTFPlayer`, and a player is not a prop track. `PlayerPoseWiringCompletenessTests` guards this hop
                    // as a CLASS rather than one field at a time — it has lost four now (B259, B312 x3, B346).
                    NoInterpolationFrame = player.NoInterpolationFrame,

                    // **With the item, whose `anim_slot` outranks the script** (B105) — the demoman's launchers are
                    // each the other's table without it.
                    Slot = translation.Slot,
                    JumpActivity = player.JumpActivity,
                    MainRestarts = player.MainRestarts,
                    ActivityOverride = translation.ActivityOverride,
                    CompetitiveWinnerClass = translation.CompetitiveWinnerClass,
                    Posture = player.Posture,
                    ItemActivities = translation.ItemActivities,
                    EyePitch = player.EyePitch,
                    EyeYaw = player.EyeYaw,
                    AimYaw = player.AimYaw,
                    WaterLevel = player.WaterLevel,

                    // **Which way the legs run.** A movement sequence is a blend grid and these are
                    // its coordinates; without them the grid's corner is taken, which is one fixed
                    // direction regardless of facing.
                    MoveX = player.MoveX,
                    MoveY = player.MoveY,
                    AnimStateWritesPose = player.AnimStateWritesPose,
                    AnimStateUpdates = player.AnimStateUpdates,
                    WeaponPoseParameters = WeaponPoseParameters(player, appearance),

                    // **RED is skin 0 and BLU is skin 1**, which is the game's own convention:
                    // `m_nSkin = ( team == TF_TEAM_RED ) ? 0 : 1`. Without it every player draws in
                    // the model's first family, which is red — both teams in red.
                    //
                    // **Computed here rather than read from the entity, deliberately.** For a
                    // player the client computes it itself: `c_tf_player.cpp:712-719` assigns
                    // `m_nSkin` from `m_iTeam` while setting the model, and the field is marked
                    // FTYPEDESC_PRIVATE in the prediction data. It is client state derived from
                    // team, not a value the server sends for players. Props are the opposite case:
                    // a capture point's skin comes from ownership on the server and must be read.
                    //
                    // **Via the disguise, which changes both the team and the family.**
                    // `C_TFPlayer::GetSkin` (`c_tf_player.cpp:7801`) substitutes the disguise team
                    // for an enemy and then adds a mask offset; `Disguise.VisibleSkin` carries
                    // those branches, with the ones it does not implement named at its declaration.
                    Skin = Disguise.VisibleSkin(player, viewerHalloweenVision, curTime),

                    // **The other half of the mask, and the half that was missing.** `GetSkin`
                    // above decides WHICH mask is painted; the mask MESH is a body part, and at
                    // `m_nBody = 0` it is not drawn at all — measured on the shipped
                    // `models/player/spy.mdl`, part 1 named `spyMask`, two alternatives, mask at
                    // alternative 1. So a spy drew with a soldier's mask texture on a mesh nobody
                    // drew, which reached the owner as *"is not wearing the mask"*.
                    //
                    // `C_TFPlayer::ValidateModelIndex`'s tail (`c_tf_player.cpp:9024`) sets it in
                    // exactly the two cases `GetSkin` adds an offset for, which is what makes the
                    // two one mechanism.
                    //
                    // **Applied OVER the equipment, because that is the order in one frame**
                    // (B352). `C_TFPlayer::DrawModel` calls `RecalcBodygroupsIfDirty()`
                    // (`c_tf_player.cpp:6935`), which clears `m_nBody` and rebuilds it from the
                    // items, and then falls through to `C_BaseAnimating::DrawModel`, which calls
                    // `ValidateModelIndex()` (`c_baseanimating.cpp:3195`) under TF_CLIENT_DLL. The
                    // mask therefore survives the rebuild rather than being wiped by it, and a
                    // hat's part keeps its own digit.
                    Body = Disguise.WearsMask(player)
                        ? bodygroups.SetBodygroup(
                            model,
                            bodygroups.FindBodygroup(model, Disguise.MaskBodygroup),
                            1,
                            equipped)
                        : equipped,

                    // **A player's gestures, which are the only animation layers they have**
                    // (B282). `tf_player.cpp:774` excludes `overlay_vars` from the player's send
                    // table, so the reload and the flinch arrive as `CTEPlayerAnimEvent` temp
                    // entities and the timeline turns them into slots.
                    //
                    // **The taunt's scene is resolved here**: the wire names a compiled scene and only the installed
                    // game holds the sequence name inside it (B351). The class script's `bNewJump` and
                    // `bValidAirWalkClass` are the timeline's now — carried into it (B437) — so nothing here
                    // second-guesses a landing or a reload.
                    Gestures = Resolved(player.Gestures, appearance),
                },
                ClientSideAnimated: player.ClientSideAnimated,

                // **His hull** (B69), which a fast-cull item's origin is the centre of (`c_baseanimating.cpp:5989-5993`).
                Collision: PlayerHull.Collision(player.Flags),

                // A newcomer in the player's slot is a new C_TFPlayer, with none of the last one's state (B727).
                SerialNumber: player.SerialNumber);

            into.Add(player.HostPose is { } host && string.Equals(host.ModelPath, model, StringComparison.OrdinalIgnoreCase)
                ? Hosted(prop, host)
                : prop);
        }
    }

    /// <summary>
    /// A player the D283 host posed (step 6, group A players, step 4), drawn as `C_TFPlayer::UpdateClientSideAnimation`
    /// left him (`c_tf_player.cpp:4275-4303`): the frame derives nothing again, so no speed for the scene's activity and
    /// pose latch, no gestures besides the anim state's overlays, and no client animation of the scene's own.
    /// </summary>
    private static SceneProp Hosted(SceneProp prop, HostPlayerPose host) => prop with
    {
        Pose = prop.Pose with
        {
            Sequence = host.Sequence,
            Cycle = host.Cycle,
            PoseParameters = host.PoseParameters,
            Layers = host.Layers,
            Pitch = host.RenderAngles.Pitch,
            Yaw = host.RenderAngles.Yaw,
            Roll = host.RenderAngles.Roll,
            Speed = null,
            Gestures = null,
        },
        ClientSideAnimated = false,
    };

    /// <summary>
    /// The active weapon's `GetPlayerPoseParamList` (`tf_playeranimstate.cpp:392-412`), which the anim state sets on the
    /// player every update (B876).
    /// </summary>
    /// <param name="player">The holder.</param>
    /// <param name="appearance">The item schema's reader.</param>
    /// <returns>Each name and raw value, in the list's order; none without an active weapon.</returns>
    /// <remarks>
    /// `CTFGrapplingHook` overrides it with a table of its own by the owner's class (`tf_weapon_grapplinghook.cpp:171-198`);
    /// every other weapon takes `CTFWeaponBase`'s, the item's `player_poseparam` for the owner's team
    /// (`tf_weaponbase.cpp:748-759`).
    /// </remarks>
    internal static IReadOnlyList<(string Name, float Value)> WeaponPoseParameters(ScenePlayer player, IPlayerAppearance appearance) =>
        player.ActiveWeapon is null ? [] : WeaponPoseParameters(player.WeaponClass, player.PlayerClass, player.WeaponItem, player.Team, appearance);

    /// <summary>The active weapon's `GetPlayerPoseParamList` for a holder: the host's anim state asks it (D283 step 6).</summary>
    /// <param name="holder">What the player holds and is; no weapon class is no active weapon.</param>
    /// <param name="appearance">The item schema's reader.</param>
    /// <returns>Each name and raw value, in the list's order.</returns>
    public static IReadOnlyList<(string Name, float Value)> WeaponPoseParameters(GestureHolder holder, IPlayerAppearance appearance) =>
        holder.WeaponClass is null ? [] : WeaponPoseParameters(holder.WeaponClass, holder.PlayerClass, holder.WeaponItem, holder.Team, appearance);

    private static IReadOnlyList<(string Name, float Value)> WeaponPoseParameters(
        string? weaponClass, int? playerClass, int? weaponItem, int? team, IPlayerAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        if (weaponClass == "CTFGrapplingHook")
        {
            return playerClass == EngineerClass ? GrapplingHookEngineer : GrapplingHookNormal;
        }

        return appearance.ItemPlayerPoseParameters(weaponItem, team ?? 0);
    }

    /// <summary>`TF_CLASS_ENGINEER` (`tf_shareddefs.h`).</summary>
    private const int EngineerClass = 9;

    /// <summary>`s_grapplinghook_normal_poseparamtable` (`tf_weapon_grapplinghook.cpp:171-175`).</summary>
    private static readonly (string Name, float Value)[] GrapplingHookNormal = [("R_hand_grip", 14f), ("R_arm", 2f)];

    /// <summary>`s_grapplinghook_engineer_poseparamtable` (`tf_weapon_grapplinghook.cpp:177-180`).</summary>
    private static readonly (string Name, float Value)[] GrapplingHookEngineer = [("r_handposes_engineer", 1f)];

    /// <summary>`TranslateActivity`'s inputs, resolved against the installed game: the body's and each gesture's (B619).</summary>
    /// <param name="holder">What the player holds and is.</param>
    /// <param name="appearance">The game's scripts and item schema.</param>
    /// <returns>The weapon's table, the player's own, the winner's class and the item's replacements.</returns>
    /// <remarks>
    /// **With the item, whose `anim_slot` outranks the script** (B105). The item's replacements come after the weapon's
    /// table and only while a weapon is held (B437).
    /// </remarks>
    private static GestureTranslation Translate(GestureHolder holder, IPlayerAppearance appearance) =>
        new(
            appearance.WeaponSuffix(holder.WeaponClass, holder.PlayerClass, holder.WeaponItem),
            holder.ActivityOverride,
            holder.CompetitiveWinner ? holder.PlayerClass : null,
            holder.WeaponClass is null ? null : appearance.ItemActivities(holder.WeaponItem, holder.Team ?? 0));

    /// <summary>`CTFPlayerAnimState::TranslateActivity` for a holder, by the body's own route: the host's anim state asks it (D283 step 6).</summary>
    /// <param name="holder">What the player holds and is.</param>
    /// <param name="activity">The activity's name: `CalcMainActivity`'s answer, or a gesture's.</param>
    /// <param name="appearance">The game's scripts and item schema.</param>
    /// <param name="declared">Whether the player's model declares a name, or null for no model.</param>
    /// <returns>The name the model is asked for.</returns>
    public static string TranslateActivity(
        GestureHolder holder, string activity, IPlayerAppearance appearance, Func<string, bool>? declared)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        GestureTranslation translation = Translate(holder, appearance);

        // The primary forms when nothing resolved the weapon's table, as the timeline's body asks (`DesiredSequence`).
        return PlayerActivityTable.Translate(
            activity,
            translation.Slot ?? "PRIMARY",
            translation.ActivityOverride,
            translation.CompetitiveWinnerClass,
            translation.ItemActivities,
            declared);
    }

    /// <summary>The gestures with their taunts and their start-time translations resolved, once per list (B351, B619).</summary>
    /// <param name="gestures">The gestures the timeline collected, or null.</param>
    /// <param name="appearance">What the installed game says.</param>
    /// <returns>The resolved gestures, or null.</returns>
    /// <remarks>
    /// **Cached on the timeline's own list**, which it hands back unchanged for as long as no slot changes, so a
    /// player holding a stale gesture for minutes resolves it once rather than once a frame. Weak, so a list the
    /// timeline drops is not held here.
    /// </remarks>
    private static IReadOnlyList<SceneGesture>? Resolved(IReadOnlyList<SceneGesture>? gestures, IPlayerAppearance appearance)
    {
        if (gestures is not { Count: > 0 })
        {
            return gestures;
        }

        if (ResolvedGestures.TryGetValue(gestures, out ResolvedList? cached) && ReferenceEquals(cached.Appearance, appearance))
        {
            return cached.Gestures;
        }

        IReadOnlyList<SceneGesture>? resolved = Translated(Choreographed(gestures, appearance), appearance);

        ResolvedGestures.AddOrUpdate(gestures, new ResolvedList(appearance, resolved));
        return resolved;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<SceneGesture>, ResolvedList>
        ResolvedGestures = [];

    /// <summary>One list's resolution, and the appearance it was resolved against.</summary>
    private sealed record ResolvedList(IPlayerAppearance Appearance, IReadOnlyList<SceneGesture>? Gestures);

    /// <summary>Each gesture's start-time translation from the holder the timeline stamped on it (B619).</summary>
    /// <remarks>
    /// **`RestartGesture` translates once, with the weapon of that moment** (<c>multiplayer_animstate.cpp:603</c>), and
    /// `AddToGestureSlot` keeps the sequence (<c>:633</c>). A gesture with no holder keeps none, and the layer then
    /// translates with the pose's.
    /// </remarks>
    private static IReadOnlyList<SceneGesture>? Translated(IReadOnlyList<SceneGesture>? gestures, IPlayerAppearance appearance)
    {
        if (gestures is null)
        {
            return null;
        }

        List<SceneGesture>? translated = null;

        for (int index = 0; index < gestures.Count; index++)
        {
            SceneGesture gesture = gestures[index];

            // Only a gesture `TranslateActivity` will see: a taunt names a sequence and a custom gesture a number.
            if (gesture.Holder is not { } holder || gesture.Translation is not null || gesture.ActivityName is not { Length: > 0 })
            {
                translated?.Add(gesture);
                continue;
            }

            if (translated is null)
            {
                translated = new List<SceneGesture>(gestures.Count);

                for (int before = 0; before < index; before++)
                {
                    translated.Add(gestures[before]);
                }
            }

            translated.Add(gesture with { Translation = Translate(holder, appearance) });
        }

        return translated ?? gestures;
    }

    /// <summary>Fills in the sequence name a taunt's compiled scene declares (B351).</summary>
    /// <param name="gestures">The gestures the timeline collected, or null.</param>
    /// <param name="appearance">What the installed game says, which is where the scene archive is.</param>
    /// <returns>The gestures with any VCD slot's sequence resolved.</returns>
    /// <remarks>
    /// **A scene that stages no gesture is DROPPED, which is the engine's own behaviour**:
    /// `if ( info-&gt;m_nSequence &lt; 0 ) return false;` (<c>c_tf_player.cpp:9457</c>) abandons the
    /// gesture rather than substituting one. Keeping it would leave a gesture nothing can resolve in
    /// the slot, holding it against the next taunt.
    ///
    /// **A STOPPED scene is dropped only if it loops**, which is the rule
    /// `C_TFPlayer::StopGestureSceneEvent` states in a comment
    /// (<c>c_tf_player.cpp:9491</c>): *"The ResetGestureSlot call will prevent people from doing
    /// running taunts (which they like to do), so let's only reset the gesture slot if the scene
    /// contains a loop (such as the high five pose)."* So a one-shot taunt whose scene the server has
    /// stopped keeps playing out, and a high-five pose ends the moment it is released.
    ///
    /// **On a machine with no TF2 every taunt is dropped**, and that is the honest answer: the
    /// sequence genuinely cannot be named, and the same rule that leaves a player undrawn when their
    /// model cannot be named applies here.
    /// </remarks>
    private static IReadOnlyList<SceneGesture>? Choreographed(
        IReadOnlyList<SceneGesture>? gestures, IPlayerAppearance appearance)
    {
        if (gestures is not { Count: > 0 })
        {
            return gestures;
        }

        List<SceneGesture>? resolved = null;

        for (int index = 0; index < gestures.Count; index++)
        {
            SceneGesture gesture = gestures[index];

            // Stryker disable once : a mutant that empties the guard body leaves 'scene'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (gesture.SceneName is not { Length: > 0 } scene)
            {
                resolved?.Add(gesture);
                continue;
            }

            // **The first scene-carrying gesture is where the list has to be copied**, because
            // everything before it is unchanged and most players carry none at all — this runs once
            // per player per sampled tick, so the common case must allocate nothing.
            if (resolved is null)
            {
                resolved = [];

                for (int before = 0; before < index; before++)
                {
                    resolved.Add(gestures[before]);
                }
            }

            // Stryker disable once : a mutant that empties the guard body leaves 'taunt'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (appearance.TauntForScene(scene) is not { Gestures.Count: > 0 } taunt)
            {
                continue;
            }

            if (gesture.StoppedSeconds is not null && taunt.Loops)
            {
                continue;
            }

            resolved.Add(gesture with { Taunt = taunt });
        }

        if (resolved is null)
        {
            return gestures;
        }

        return resolved.Count > 0 ? resolved : null;
    }

    /// <summary>The body number a player's equipment leaves them with.</summary>
    /// <param name="player">Whose equipment, and whose active weapon decides the deployed-only items.</param>
    /// <param name="props">This moment's props; only the first <paramref name="equipment"/> are read.</param>
    /// <param name="equipment">How many props existed before any player was appended.</param>
    /// <param name="appearance">What the installed game says each item hides.</param>
    /// <param name="bodygroups">The wearer's model's body parts.</param>
    /// <param name="model">The wearer's model, on which the names are resolved.</param>
    /// <returns>Zero for a player wearing nothing the schema names.</returns>
    /// <remarks>
    /// **`CTFPlayerShared::RecalculatePlayerBodygroups` (`tf_player_shared.cpp:13693`), whose three
    /// passes collapse into this one loop — for reasons of arithmetic, not convenience:**
    ///
    /// <code>
    ///   m_pOuter-&gt;m_nBody = 0;
    ///   CTFWeaponBase::UpdateWeaponBodyGroups( m_pOuter, false );
    ///   CEconWearable::UpdateWearableBodyGroups( m_pOuter );
    ///   CTFWeaponBase::UpdateWeaponBodyGroups( m_pOuter, true );
    /// </code>
    ///
    /// Both callers pass a state of 1 — `pWpn-&gt;UpdateBodygroups( pPlayer, 1 )`
    /// (`tf_weaponbase.cpp:6229`) and `nVisibleState = 1` (`econ_wearable.cpp:317`) — and
    /// `CEconEntity::UpdateBodygroups` applies an entry only when its value equals that state
    /// (`econ_entity.cpp:2046`). Every entry that CAN apply therefore sets its group to 1, no two
    /// applied entries can disagree, and the order between passes cannot change the result.
    ///
    /// **The one thing the split really decides is the deployed-only weapon**, which survives here
    /// as its own condition against <c>ActiveWeapon</c>.
    ///
    /// **What is deliberately not reproduced, and what it would cost:**
    /// <list type="bullet">
    /// <item><c>nVisibleState = 0</c> for a pyro-vision-filtered item, the only route by which an
    /// entry valued 0 applies. It is a client vision filter, not demo state.</item>
    /// <item><c>IsBeingRepurposedForTaunt</c> and <c>IsDynamicModelLoading</c>, which skip a weapon
    /// mid-taunt and one whose model has not arrived. Taunt props are B351; a model we have not
    /// loaded produces no prop here to walk.</item>
    /// <item>The style arm of <c>UpdateBodygroups</c>, and this one is PROVED dead rather than
    /// deferred: <c>GetStyleInfo</c> needs <c>GetSOCData</c>, which finds an inventory only for the
    /// subscribed account (<c>econ_item_view.cpp:839</c>), and a demo has none. The exception is
    /// the networked `item style override` attribute — B234.</item>
    /// <item><c>wm_bodygroup_override</c>, which sets a part by INDEX rather than by name. Two
    /// shipped items declare it and it needs a second resolver — B353.</item>
    /// </list>
    ///
    /// **The equipped set is read from the draw list rather than from a roster, and that IS the
    /// engine's own reconstruction.** `m_hMyWearables` is a server-side vector; the client rebuilds
    /// its copy from each wearable entity as it arrives, keyed by the owner the entity names. The
    /// owner-or-wearer chain here is the same one the paint and the burn level resolve through
    /// (`MomentScene.cs:305`).
    /// </remarks>
    private static int Equipped(
        ScenePlayer player,
        IList<SceneProp> props,
        int equipment,
        IPlayerAppearance appearance,
        IModelBodygroups bodygroups,
        string model)
    {
        int body = 0;

        for (int index = 0; index < equipment; index++)
        {
            SceneProp prop = props[index];

            // Stryker disable all : a mutant that empties the guard body leaves 'item'
            // unassigned below (CS0165), and Safe Mode then drops every mutation in this
            // method — B410.
            if (prop.ItemDefinitionIndex is not { } item
                || (prop.OwnedBy ?? prop.AttachedTo) != player.EntityIndex)
            {
                continue;
            }

            // Stryker restore all

            body = Bodygroup(
                item, player.ActiveWeapon == prop.EntityIndex, appearance, bodygroups, model, body, player.Team ?? 0);
        }

        return body;
    }

    /// <summary>One item's contribution to a body, the engine's three passes (B395).</summary>
    /// <param name="item">The item definition index.</param>
    /// <param name="deployed">Whether this is the weapon its owner is holding.</param>
    /// <param name="appearance">Where an item's declared bodygroups come from.</param>
    /// <param name="bodygroups">The model, for turning a part's NAME into its index.</param>
    /// <param name="model">The wearer's model path.</param>
    /// <param name="body">The body so far.</param>
    /// <param name="team">The wearer's team, for the override's visuals block (econ_entity.cpp:2083).</param>
    /// <returns>The body with this item applied.</returns>
    /// <remarks>
    /// **Extracted so a corpse and a living player cannot disagree** (B395). `CreateTFRagdoll`
    /// copies `m_nBody` whole off the player (`c_tf_player.cpp:790-793`), so the two must compute
    /// it the same way or a corpse is a second, quietly different answer to one question —
    /// `docs/memory/one-place-or-it-drifts.md`.
    ///
    /// **The caller supplies `deployed` rather than this asking**, because the two callers know it
    /// differently: a live player compares the prop's entity against `m_hActiveWeapon`, and a
    /// corpse has no active weapon at all — it is dead, and its wearables are not weapons.
    /// </remarks>
    internal static int Bodygroup(
        int item,
        bool deployed,
        IPlayerAppearance appearance,
        IModelBodygroups bodygroups,
        string model,
        int body,
        int team)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(bodygroups);

        ItemBodygroups groups = appearance.BodygroupsOf(item, team);

            // `if ( bHideBodygroupsDeployedOnly && pPlayer->GetActiveWeapon() != pWpn ) continue;`
        // (`tf_weaponbase.cpp:6226`). All eight shipped items that set the flag are weapons, so
        // asking whether this prop is the one being held is the whole of the third pass.
        if (groups.DeployedOnly && !deployed)
        {
            return body;
        }

        if (groups.Named is { Count: > 0 } named)
        {
            foreach ((string name, int state) in named)
            {
                // `if ( iBody != iState ) continue;` with iState fixed at 1 — see the remarks.
                // The name is then resolved and set separately because that is the engine's own
                // pair: `FindBodygroupByName` answering -1 is a `continue`, not a body of -1.
                if (state == AppliedState)
                {
                    body = bodygroups.SetBodygroup(
                        model, bodygroups.FindBodygroup(model, name), AppliedState, body);
                }
            }
        }

        // **The last arm, and the only one that takes a part NUMBER** (B353,
        // `econ_entity.cpp:2083`). It runs after the named entries because the engine runs it
        // there, and both guards are Valve's: the fields default to -1
        // (`econ_item_schema.h:1065`) and half a declaration does nothing.
        //
        // **An item can declare ONLY this**, which is why the empty-names check above is no
        // longer a `continue` — the Purity Fist has no `player_bodygroups` at all.
        if (groups.OverrideGroup > -1 && groups.OverrideState > -1)
        {
            body = bodygroups.SetBodygroup(
                model, groups.OverrideGroup, groups.OverrideState, body);
        }

        return body;
    }

    /// <summary>The state both equipment passes run at, and so the only value that applies.</summary>
    private const int AppliedState = 1;
}

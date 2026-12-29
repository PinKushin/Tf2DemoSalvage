using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a model's studio header says that `C_BaseAnimating::OnNewModel` and the interpolator read (B870).</summary>
/// <param name="PoseParameterLoops">
/// One entry per pose parameter the model declares, in its order, true where `Pose.loop != 0.0f`. Its COUNT is a fact of
/// its own: `m_iv_flPoseParameter.SetMaxCount( hdr->GetNumPoseParameters() )` (`c_baseanimating.cpp:1124`).
/// </param>
/// <param name="StaticProp">Whether the header carries `STUDIOHDR_FLAGS_STATIC_PROP` (`c_baseanimating.cpp:4745`).</param>
/// <param name="SequenceLoops">
/// Whether a sequence loops as the model plays it — `IsSequenceLooping` (`c_baseanimating.cpp:4471-4472`); null when the
/// model cannot say, which is the engine's no-model answer, nothing loops.
/// </param>
public sealed record ModelFacts(IReadOnlyList<bool> PoseParameterLoops, bool StaticProp, Func<int, bool>? SequenceLoops)
{
    /// <summary>The root model's bone controllers in declaration order (B876): `hdr->pBonecontroller( i )`.</summary>
    /// <remarks>
    /// Their COUNT sizes `m_iv_flEncodedController`, at most `MAXSTUDIOBONECTRLS` (`c_baseanimating.cpp:1140-1142`); each
    /// one's type decides whether element i loops (`:1146-1147`), and `SetBoneController( i, 0.0 )` reads the one whose input
    /// is i (`:1148`, `Studio_SetController`, `bone_setup.cpp:4994-5044`). `CStudioHdr::numbonecontrollers` reads the root
    /// header alone, so an `$includemodel`'s controllers are not among them.
    /// </remarks>
    public IReadOnlyList<ModelBoneController> BoneControllers { get; init; } = [];

    /// <summary>
    /// `IsSequenceLooping( hdr, sequence )` as written (`game/shared/animation.cpp:572-580`): false for a sequence the model
    /// does not have — unlike <see cref="SequenceLoops"/>, which answers for the sequence the model PLAYS. Read by the
    /// layers' guard (`c_baseanimatingoverlay.cpp:258`, `:277`); null is the engine's no-model answer, nothing loops (B876).
    /// </summary>
    public Func<int, bool>? SequenceLooping { get; init; }

    /// <summary>
    /// `GetSequenceCycleRate( hdr, sequence )` with the pose parameters given (`c_baseanimating.cpp:5258-5267`): the
    /// reciprocal of `Studio_Duration`, which `Studio_CPS` blends by the pose parameters (`bone_setup.cpp:5532-5564`), so it
    /// depends on the pose drawn that frame (B876 session 5e). Arguments: the sequence as the entity holds it, and its
    /// normalised pose parameters. Null when the model cannot say.
    /// </summary>
    public Func<int, IReadOnlyList<float>, float>? SequenceCycleRate { get; init; }

    /// <summary>
    /// The merged pose parameters in `GetNumPoseParameters` order, as `LookupPoseParameter` (`c_baseanimating.cpp:5825-5840`)
    /// and `Studio_SetPoseParameter` (`bone_setup.cpp:5099-5126`) read them; empty when the model declares none.
    /// </summary>
    public IReadOnlyList<ModelPoseParameter> PoseParameters { get; init; } = [];

    /// <summary>`CStudioHdr::GetNumSeq()`: the merged sequence count.</summary>
    public int SequenceCount { get; init; }

    /// <summary>`GetSequenceActivity`'s name for a merged sequence, or empty for none or out of range.</summary>
    public Func<int, string>? SequenceActivity { get; init; }

    /// <summary>
    /// `SelectWeightedSequence( activity )` (`animation.cpp:277-335`): the activity's name, the sequence playing now (−1 for
    /// none), and the roll, reduced modulo the activity's total weight; −1 when no sequence answers to it.
    /// </summary>
    public Func<string, int, ulong, int>? SelectWeightedSequence { get; init; }

    /// <summary>
    /// An activity's total weight (`animation.cpp:312`), the range prediction's `SharedRandomInt` draws the roll from; 0
    /// when no sequence answers to it (B862).
    /// </summary>
    public Func<string, long>? ActivityTotalWeight { get; init; }

    /// <summary>
    /// Whether the merged model declares an activity name, which registers it when the model loads: what
    /// `TranslateActivity` asks of an item's `animation_replacement` outside the shared list (`econ_item_schema.cpp:3582-3590`).
    /// </summary>
    public Func<string, bool>? DeclaresActivity { get; init; }

    /// <summary>
    /// `GetSequenceGroundSpeed( sequence )` with the pose parameters given (`Studio_SeqMovement`, `bone_setup.cpp:5738`), in
    /// units a second; zero when nothing in the blend travels.
    /// </summary>
    public Func<int, IReadOnlyList<float>, float>? SequenceGroundSpeed { get; init; }

    /// <summary>`LookupSequence( label )` (`Studio_LookupSequence`, labels compared without case): −1 for none.</summary>
    public Func<string, int>? LookupSequence { get; init; }

    /// <summary>`SequenceDuration( sequence )` with the pose parameters given, normalised: 0.1 for none, 0 for a cps of 0.</summary>
    public Func<int, IReadOnlyList<float>, float>? SequenceDuration { get; init; }

    /// <summary>`pSeqdesc( sequence ).pEvent`: a merged sequence's animation events in file order, empty for none.</summary>
    public Func<int, IReadOnlyList<StudioEvent>>? SequenceEvents { get; init; }

    /// <summary>
    /// `FindTransitionSequence( current, goal, NULL )` (`c_baseanimating.cpp:5614-5634`): the next sequence through the node
    /// graph, the goal where none lies between, −1 for a backward step (B862).
    /// </summary>
    public Func<int, int, int>? FindTransitionSequence { get; init; }

    /// <summary>A merged sequence's `fadeintime`, `fadeouttime` and `STUDIO_SNAP`; none of them for one the model lacks.</summary>
    public Func<int, SequenceFade>? SequenceFade { get; init; }

    /// <summary>`FindBodygroupByName( name )` (`shared/animation.cpp:927`), without case: -1 for none.</summary>
    public Func<string, int>? FindBodygroup { get; init; }

    /// <summary>`SetBodygroup( group, value )` over a body (`shared/animation.cpp:863`): the body unchanged for a group or a value the model lacks.</summary>
    public Func<int, int, int, int>? SetBodygroup { get; init; }

    /// <summary>`LookupAttachment( name )` (`c_baseanimating.cpp:5078-5089`), one-based and without case: 0 for none.</summary>
    public Func<string, int>? LookupAttachment { get; init; }

    /// <summary>`m_Attachments.Count()`, past which `GetAttachment( number )` finds none.</summary>
    public int AttachmentCount { get; init; }

    /// <summary>The effects its own key values list (`c_baseanimating.cpp:1296-1306`), in their order; empty for none.</summary>
    public IReadOnlyList<ModelEffect> Effects { get; init; } = [];
}

/// <summary>One merged pose parameter, as `mstudioposeparamdesc_t` declares it.</summary>
/// <param name="Name">`pszName()`, matched without case.</param>
/// <param name="Start">The value a normalised 0 means.</param>
/// <param name="End">The value a normalised 1 means.</param>
/// <param name="Loop">The wrap span; 0 for none.</param>
public readonly record struct ModelPoseParameter(string Name, float Start, float End, float Loop);

/// <summary>One bone controller of a model, as `OnNewModel` and `Studio_SetController` read it (B876).</summary>
/// <param name="Type">`mstudiobonecontroller_t::type`: the axis, and whether it is a rotation.</param>
/// <param name="Start">The value an encoded 0 means.</param>
/// <param name="End">The value an encoded 1 means.</param>
/// <param name="InputField">Which element of `m_flEncodedController` drives it.</param>
public readonly record struct ModelBoneController(int Type, float Start, float End, int InputField)
{
    /// <summary>`STUDIO_XR | STUDIO_YR | STUDIO_ZR` (`studio.h`): the rotation types, which wrap.</summary>
    public const int Rotations = 0x0008 | 0x0010 | 0x0020;

    /// <summary>Whether it rotates: `type &amp; (STUDIO_XR | STUDIO_YR | STUDIO_ZR)` (`c_baseanimating.cpp:1146`).</summary>
    public bool Rotates => (Type & Rotations) != 0;

    /// <summary>
    /// `Studio_SetController( hdr, input, 0.0, ctlValue )`'s encoding of zero (`bone_setup.cpp:4994-5044`): what
    /// `SetBoneController( input, 0.0 )` writes into `m_flEncodedController[input]` (`c_baseanimating.cpp:5971-5982`).
    /// </summary>
    /// <param name="controllers">The model's controllers, in declaration order.</param>
    /// <param name="input">The element.</param>
    /// <returns>The encoded value: 0 when no controller reads that input (`FindController`, `:4975-4985`, `:5000-5004`).</returns>
    public static float EncodedZero(IReadOnlyList<ModelBoneController> controllers, int input)
    {
        ArgumentNullException.ThrowIfNull(controllers);

        foreach (ModelBoneController controller in controllers)
        {
            // `FindController`: the first controller whose input matches.
            if (controller.InputField == input)
            {
                return controller.EncodeZero();
            }
        }

        return 0f;
    }

    /// <summary>`Studio_SetController( hdr, input, 0.0, ctlValue )`'s encoding, transcribed (`bone_setup.cpp:5006-5032`).</summary>
    /// <remarks>
    /// **Zero is the only value `OnNewModel` passes**, so only the arms zero can reach are written (B876 review 1): the
    /// "ugly hack" inversion for `end &lt; start` makes it −0, which every comparison and the encoding read as 0; a wrapping
    /// controller (`start + 359.0 &lt; end`) moves only a value above 360 or below 0, which zero is not. A non-wrapping one
    /// moves zero by 360 when its range's middle is past ±180. The comparisons promote to double where the engine writes
    /// `359.0`, `2.0` and `360.0`, and every assignment narrows back.
    /// </remarks>
    private float EncodeZero()
    {
        float angle = 0f;

        // "does the controller not wrap?"
        if (Rotates && Start + 359.0 >= End)
        {
            if (angle > ((Start + End) / 2.0) + 180)
            {
                angle -= 360f;
            }

            if (angle < ((Start + End) / 2.0) - 180)
            {
                angle += 360f;
            }
        }

        float encoded = (angle - Start) / (End - Start);

        if (encoded < 0f)
        {
            encoded = 0f;
        }

        if (encoded > 1f)
        {
            encoded = 1f;
        }

        return encoded;
    }
}

/// <summary>Answers <see cref="ModelFacts"/> for a model path, which only the game's own files can (B870).</summary>
/// <remarks>
/// **Handed to the build because the engine reads these when the recording SETS the model** — `OnNewModel` runs inside the
/// update that changed it (`c_baseentity.cpp:2609`, `:1782-1791`) — and Core cannot open a model. The install implements
/// it, as it does <see cref="IClassAnimationScripts"/>.
/// </remarks>
public interface IModelFacts : IWeaponModelFacts
{
    /// <summary>The model's facts, or null when the install has none for it — the file is absent, unreadable or not a
    /// studio model. The build tells the two kinds of null apart by path (B870): a brush model or a sprite has no studio
    /// header, which is the engine's early return before `SetMaxCount` (`c_baseanimating.cpp:1042-1043`); a `.mdl` without
    /// facts is unknown (B873).</summary>
    /// <param name="modelPath">The model, as the precache table names it.</param>
    /// <returns>The facts, or null.</returns>
    public ModelFacts? FactsOf(string modelPath);
}

/// <summary>
/// What a TF weapon's client class asks the install for its model (B873): the item schema, the weapon and object scripts,
/// the holiday calendar. Beside <see cref="IModelFacts.FactsOf"/>, which reads model files, and answered by a separate
/// reader of the scripts.
/// </summary>
public interface IWeaponModelFacts
{
    /// <summary>
    /// `GetWorldModel()` of a TF weapon's client class (B873): `CTFWeaponBase::GetWorldModel` — the valid item's
    /// `model_world`, else `GetPlayerDisplayModel( iClass, iTeam )` — and the overrides of it, `C_TFWeaponBuilder`'s and
    /// `CPasstimeGun`'s; for an invalid item, the weapon script's `playermodel`.
    /// </summary>
    /// <param name="question">The weapon and its owner as the creating update left them.</param>
    /// <returns>The answer; null when the install cannot say, which leaves the decision to the wire.</returns>
    /// <remarks>
    /// **Beside <see cref="IModelFacts.FactsOf"/> because the two travel together**: a walk handed one and not the other draws a weapon's
    /// history wrong (B872's lesson). **Abstract, with no default** (B873 review 1): a default
    /// let a wrapper drop it silently, so every implementer must answer.
    /// </remarks>
    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question);

    /// <summary>
    /// What `C_TFWeaponBuilder::PostDataUpdate` names for `m_iViewModelIndex` at `DATA_UPDATE_CREATED`, before its base
    /// runs (`c_tf_weapon_builder.cpp:175-190`): `GetViewModel( 0 )` of a builder or a sapper, every branch (B873 review 3).
    /// </summary>
    /// <param name="question">The weapon and its owner as the creating update left them.</param>
    /// <returns>The name; null or "" when it names nothing, so the wire's index stands; null for any other class.</returns>
    /// <remarks>
    /// `C_TFWeaponBuilder::GetViewModel` (`:385-401`): no player owner, or no valid object type, or an object that
    /// `UseItemInfo`s, is `CTFWeaponBase::GetViewModel` (`tf_weaponbase.cpp:649-676`) — the owner class's hand model for a
    /// valid item that attaches to hands, else the script's `szViewModel`, and with no player owner the script's alone —
    /// and any other object is its `Viewmodel`; `C_TFWeaponSapper::GetViewModel` is always `CTFWeaponBase::GetViewModel`
    /// (`:447-451`). The caller indexes the name, as `CBaseEntity::PrecacheModel` does on the client — `GetModelIndex`
    /// (`c_baseentity.cpp:4730-4733`).
    /// </remarks>
    public string? CreatedViewModel(WeaponModelQuestion question);

    /// <summary>
    /// A taunt item's prop for a class — `GetTauntData()->GetProp( iClass )` — when its `GetPropIntroScene( iClass )` is
    /// unset (`tf_weaponbase.cpp:3571-3578`, `tf_item_schema.cpp:824-830`); null otherwise (B873 review 3).
    /// </summary>
    /// <param name="tauntItem">The taunt item's definition index.</param>
    /// <param name="playerClass">The taunter's class.</param>
    /// <returns>The prop's model, or null for no taunt data, an intro scene, no prop, or an item the schema lacks.</returns>
    public string? TauntProp(int tauntItem, int playerClass);

    /// <summary>
    /// `CALL_ATTRIB_HOOK_FLOAT` over attribute lists in the order given (`attribute_manager.cpp:730-751`, B873 review 3).
    /// </summary>
    /// <param name="attributeClass">The hook, such as `set_weapon_mode`.</param>
    /// <param name="value">The value hooked.</param>
    /// <param name="sources">The lists: an item's, through `IterateAttributes`, or a player's own.</param>
    /// <returns>The hooked value; <paramref name="value"/> when the install has no schema.</returns>
    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources);

    /// <summary>
    /// `TFGameRules()->IsHolidayActive( kHoliday_HalloweenOrFullMoon )`, which `C_TFPlayer::GetVisionFilterFlags` ORs in as
    /// `TF_VISION_FILTER_HALLOWEEN` (`c_tf_player.cpp:8092-8095`, B873 review 5, item 2).
    /// </summary>
    /// <param name="serverConVar">The demo's replicated cvars.</param>
    /// <param name="mapHolidayType">`m_nMapHolidayType`.</param>
    /// <returns>Whether it is active, the calendar half on the watcher's clock; false when the install cannot say.</returns>
    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType);

    /// <summary>`GetStaticData()->GetLoadoutSlot( iClass )` of an item (`tf_item_schema.cpp:1271`); 0, the primary, without a schema.</summary>
    /// <param name="item">The item's definition index.</param>
    /// <param name="playerClass">The class holding it.</param>
    /// <returns>The slot.</returns>
    public int LoadoutSlot(int item, int playerClass);

    /// <summary>The system a kill streak puts in a player's eyes (`c_tf_player.cpp:10523-10573`); null for none, or without a schema.</summary>
    /// <param name="effect">His weapon's `killstreak_effect`.</param>
    /// <param name="count">The streak.</param>
    /// <param name="team">His team.</param>
    /// <returns>The system, or null.</returns>
    public string? EyeGlow(int effect, int count, int team);
}

/// <summary>One attribute list an attribute hook walks (B873 review 3).</summary>
/// <param name="Item">An item's definition index; null for the `default` item or a player's own list.</param>
/// <param name="Wire">An item's networked attributes; null for none.</param>
/// <param name="Own">A player's own `m_AttributeList`; null for an item.</param>
public readonly record struct AttributeSource(int? Item, EconAttributeWire? Wire, IReadOnlyList<EconAttributeValue>? Own);

/// <summary>What a TF weapon's client asks its own class for its model (B873).</summary>
/// <param name="WeaponClass">The server class, which names the client class and its script.</param>
/// <param name="Item">`m_iItemDefinitionIndex`; null when the entity states none, an invalid item.</param>
/// <param name="Attributes">The item's networked attributes, for `GetItemStyle()`; null for none.</param>
/// <param name="OwnerClass">
/// `m_iClass` of `ToTFPlayer( GetOwner() )`; null when the owner is no player, which `GetWorldModel` reads as class 0.
/// </param>
/// <param name="OwnerTeam">The owner's `GetTeamNumber()`; 0 when it has none (`tf_weaponbase.cpp:690-696`).</param>
/// <param name="ObjectType">A builder's `m_iObjectType`; null when unsent, `BUILDER_INVALID_OBJECT`.</param>
/// <param name="ServerConVar">The demo's replicated cvars at the update, null for one never set.</param>
/// <param name="MapHolidayType">`m_nMapHolidayType`, 0 when unsent.</param>
public sealed record WeaponModelQuestion(
    string? WeaponClass,
    int? Item,
    EconAttributeWire? Attributes,
    int? OwnerClass,
    int OwnerTeam,
    int? ObjectType,
    Func<string, string?> ServerConVar,
    int MapHolidayType)
{
    /// <summary>
    /// The item view's `m_bInitialized` — `CEconItemView::IsValid()` (`econ_item_view.h:217`), networked
    /// (`econ_item_view.cpp:189`, `:202`) — or null where the recording's schema declares no such field, an item stated
    /// then being taken as valid (B873 review 3).
    /// </summary>
    public bool? ItemInitialized { get; init; }

    /// <summary>`IsValid()` as the client reads it: the networked flag, else an item stated.</summary>
    public bool ItemValid => ItemInitialized ?? Item is not null;

    /// <summary>
    /// The owner's attribute lists — its own, then each item it carries — for a hook on the owner; null unless asked
    /// (a builder's creation, `wrench_builds_minisentry`, `tf_weaponbase.cpp:660-664`).
    /// </summary>
    public IReadOnlyList<AttributeSource>? OwnerSources { get; init; }
}

/// <summary>`GetWorldModel()`'s answer for a TF weapon (B873).</summary>
/// <param name="Path">The model; null for the NULL pointer (`GetModelIndex` → -1), "" for an empty name (index 0).</param>
/// <param name="FromScript">
/// Whether it is the weapon script's `szWorldModel` — `CBaseCombatWeapon::GetWorldModel`, reached for an invalid item. The
/// server's `Precache` indexed that same string into the networked `m_iWorldModelIndex`
/// (`basecombatweapon_shared.cpp:248-318`), so the build prefers the demo's own wire to the install's script.
/// </param>
/// <param name="Undefined">Whether <paramref name="Path"/> is null because this install's item list has no such item, not because the item has no model (B957).</param>
public readonly record struct WeaponModelAnswer(string? Path, bool FromScript, bool Undefined = false);

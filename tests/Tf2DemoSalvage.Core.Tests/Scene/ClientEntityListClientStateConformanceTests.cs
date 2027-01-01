using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Which of <see cref="ClientEntityList"/>'s members a second `dem_datatables` keeps (B862 rounds 9 to 14). The demo
/// player's `dem_datatables` case only parses the block (engine.dll `0x180072ee0`, *decompiled*), so a member standing for
/// an engine global — `CClientState`, `CPrediction` (`prediction.h:130-148`), vstdlib's stream, the usercmd ring — outlives
/// the list, and <see cref="ClientEntityList.TakeClientState"/> must take it over. Every other member is the list's own
/// (its entities and their lists), given by its factory, set again by the host before it is read (the `gpGlobals`
/// members, the player slot, the view entity, the convars), or brought by the first full packet (the local view angles,
/// the game rules). Six rounds of review each
/// found one more global the new list lost; this partition names every member, so a new one fails here until it is put
/// on a side.
/// </summary>
public sealed class ClientEntityListClientStateConformanceTests
{
    /// <summary>Members standing for an engine global, which the new list takes over.</summary>
    private static readonly string[] Carried =
    [
        "_engineViewAngles",
        "<LastCommandAck>k__BackingField",
        "_oldClientPredicts",
        "_commandsPredicted",
        "_serverCommandsAcknowledged",
        "_previousAckHadErrors",
        "_fieldsHadErrors",
        "_observing",
        "_errorTickBase",
        "<RandomStream>k__BackingField",
        "<RandState>k__BackingField", // the C library's `rand()`
        "<Input>k__BackingField",
        "<SoundMixer>k__BackingField", // `snd_soundmixer`, a ConVar (engine.dll `0x180001ea0`, B1019)
        "<SoundMixerWrites>k__BackingField", // and how often it was written (B1022)
        "<EyeColorsTurn>k__BackingField", // `ClientKillStreakBuffThink`'s `static bool` (`tf_player_shared.cpp:6536`, B1056)
        "<RobotImpacts>k__BackingField", // `g_MvMRobotImpactCount` (`tf_fx_impacts.cpp:21`, B1338)
        "<TankImpacts>k__BackingField", // `g_MvMTankImpactCount` (`:22`)
        "<BuilderMenus>k__BackingField", // `m_bBuilderEquipped` of the HUD's menus (`tf_hud_base_build_menu.h:63`, B1309)
        "<DisguiseMenuTeam>k__BackingField", // `CHudMenuSpyDisguise::m_iShowingTeam` (B1309)
    ];

    /// <summary>The list's own, or set by the host before it is read.</summary>
    private static readonly string[] NotCarried =
    [
        // The entities, and what hangs off them: each player's anim state is the player's own (`m_PlayerAnimState`).
        "_entities",
        "_winds", // which of them are an `env_wind`, the first made first (B990)
        "_particles", // how many motes and puffs they have together
        "_interpolationList",
        "_teleportList",
        "_clientSideAnimationList",
        "<Gestures>k__BackingField",
        "<MedicCallers>k__BackingField", // panels whose `m_hEntity` goes with the entities (B1342)
        "<Hits>k__BackingField", // the words over who is hit, particles of a level, which goes with it (B1308)
        "_pausedHold", // the viewer's pause drawn on these entities, given back before any frame runs (B944)
        "_landings", // the landing sounds this frame's prediction played, read the frame they were made
        "_landingsFrame",
        "_ownSounds", // the same frame's sounds of his weapons (B945)
        "<WeaponSounds>k__BackingField", // the weapons' sound patches: `SystemReset` at `LevelShutdownPreEntity` ends them (`soundenvelope.cpp:752-755`)
        "_ownShots", // the last prediction pass's shots, traced as it ends
        "_ownSmacks", // and its melee landings, likewise
        "_ownSyringes", // the frame's syringes of his, made by the shells the same frame (B1032)
        "_skipped", // how far a prediction pass has come, 0 and -1 again as it ends (B947)
        "_ran",
        "<SwingTrace>k__BackingField", // the host's swing trace, there only while a command runs (B947)
        "_fireballs", // and the fireballs whose think asked for theirs
        "_nearMisses", // and the projectiles whose think passed him by (B1034)
        "<PredictionTickCount>k__BackingField", // that pass's own clock
        "_fired", // the frame's animation events, forgotten as the next frame begins
        "_brokenGuitars", // the same frame's broken guitars
        "_queuedInUpdate", // false again as each walk of the data change queue ends
        "<WeaponsShown>k__BackingField", // what a frame leaves in it, its events' weapons, the next one asks by the queue and clears
        "_acted", // how many of those have written what they write, 0 again with them
        "_crossed", // one walk's scratch

        // Given by the factory that builds every list.
        "<alwaysInterpolates>P",
        "<modelFacts>P",
        "<ClassModel>k__BackingField",
        "<ClassScripts>k__BackingField",
        "<TranslateActivity>k__BackingField",
        "<WeaponPoseParameters>k__BackingField",
        "<TempEntities>k__BackingField",
        "<ClientSounds>k__BackingField",
        "<FlameTrace>k__BackingField",
        "<AttachmentToWorld>k__BackingField",
        "<LaserEnds>k__BackingField",
        "<ShotLines>k__BackingField",
        "<SentryShields>k__BackingField", // client entities, which go with the level (B1310)
        "<Banners>k__BackingField", // and these (B1397)
        "<ItemTauntCamera>k__BackingField",
        "<CameraTrace>k__BackingField",
        "<KartGround>k__BackingField",
        "<LocallyRecorded>k__BackingField", // the demo's header's
        "<BlueprintWorld>k__BackingField",
        "<PaintedCalcViews>k__BackingField",
        "<ClientDecals>k__BackingField",
        "<ClientTempModels>k__BackingField",
        "<Physics>k__BackingField", // `physenv`, which a level's end destroys and the next level's start makes anew (`physics.cpp:382, 404-410`)
        "<LocalPrediction>k__BackingField",
        "<CommandSimulation>k__BackingField",
        "<ScenePlans>k__BackingField",
        "<ItemDefinitionAttribute>k__BackingField",
        "<Install>k__BackingField",
        "<PlayerAttribute>k__BackingField",
        "<PointContents>k__BackingField",
        "<SolidInModel>k__BackingField",
        "<ClientConVars>k__BackingField",

        // Set by the host when it builds the list (`ReadDataTables`), each packet before its entities, or each frame.
        "<LocalPlayer>k__BackingField",
        "<ViewEntity>k__BackingField",
        "<IntervalPerTick>k__BackingField",
        "<MaxClients>k__BackingField",
        "<FlagLayout>k__BackingField",
        "<InterpolateAll>k__BackingField",
        "<ClientPredicts>k__BackingField",
        "<ConVars>k__BackingField",
        "<InterpolationFraction>k__BackingField",
        "<FrameCount>k__BackingField", // `gpGlobals->framecount`, which the host counts and hands every list
        "<EnginePaused>k__BackingField", // `cl.m_bPaused`, which the host keeps and hands every list (B949)
        "<FrameTick>k__BackingField", // the playback tick a frame's medigun sound acts are stamped with
        "<MedigunSounds>k__BackingField", // the host's feed, handed every list
        "<CritBoosts>k__BackingField", // the same
        "<Shields>k__BackingField", // the same
        "<LocalPyrovision>k__BackingField", // the watcher's vision, which the host works out each frame
        "<Particles>k__BackingField", // the same
        "<CritRules>k__BackingField", // the install's answers, given when the list is made

        // The local player's `pl.v_angle`, on his entity; and the game rules, from their proxy entity, which the new
        // list's first full packet carries.
        "<LocalViewAngles>k__BackingField",
        "<GameRules>k__BackingField",
    ];

    private static FieldInfo[] Fields() =>
        typeof(ClientEntityList).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    [Test]
    public void Fields_EveryMember_IsOnOneSide()
    {
        string[] names = [.. Fields().Select(field => field.Name).Order(StringComparer.Ordinal)];

        names.Except(Carried).Except(NotCarried).ShouldBeEmpty();
        Carried.Concat(NotCarried).Except(names).ShouldBeEmpty();
        Carried.Intersect(NotCarried).ShouldBeEmpty();
    }

    /// <summary>Each carried member, given a value no new list starts with, arrives on the new list.</summary>
    [Test]
    public void TakeClientState_EveryCarriedMember_ArrivesOnTheNewList()
    {
        ClientEntityList previous = new(_ => false);
        Dictionary<string, object> sent = [];
        foreach (FieldInfo field in Fields().Where(field => Carried.Contains(field.Name)))
        {
            object value = Distinct(field.FieldType);
            field.SetValue(previous, value);
            sent[field.Name] = value;
        }

        ClientEntityList list = new(_ => false);
        list.TakeClientState(previous);

        Fields().Where(field => Carried.Contains(field.Name)).ShouldAllBe(field => Equals(field.GetValue(list), sent[field.Name]));
    }

    private static object Distinct(Type type) => type switch
    {
        _ when type == typeof(bool) || type == typeof(bool?) => true,
        _ when type == typeof(int) || type == typeof(int?) => 41,
        _ when type == typeof(uint) => 41u,
        _ when type == typeof((float, float, float)) => (1f, 2f, 3f),
        _ when type == typeof(RandomStreamPosition) => new RandomStreamPosition(7, 3),
        _ when type == typeof(CommandBuffer) => new CommandBuffer(),
        _ when type == typeof(BuilderMenus) => BuilderMenus.Destroy,
        _ when type == typeof(SoundMixerChoice) => new SoundMixerChoice(SoundMixerSetter.Soundscape, 41),
        _ => throw new NotSupportedException(type.Name),
    };
}

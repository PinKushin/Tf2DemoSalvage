using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A demo of players, weapons and the one-shot effects a presenter draws: explosions, blood, effect dispatches, TF
/// particle effects and fired bullets, each a temp entity with the values the test chose (D38, D214).
/// </summary>
/// <remarks>
/// **Every float is `SPROP_NOSCALE`**, so a value read back is the value written and a test can assert it exactly. The
/// real tables quantise; what a feed does with the number afterwards is what these demos are for, and the wire widths
/// have their own conformance tests.
///
/// **An effect FIRES an interpolation window after it arrives** (`DemoHost.FireTick`), six ticks at the default
/// 0.1 s and this demo's 0.015 s a tick. A test reads the tick off the feed rather than adding six.
/// </remarks>
internal static class SyntheticEffects
{
    /// <summary>The demo's seconds per tick.</summary>
    public const float Interval = 0.015f;

    /// <summary>The tick the entities' one full snapshot arrives on.</summary>
    public const int PlayersTick = 10;

    /// <summary>The players' class.</summary>
    public const string PlayerClass = "CTFPlayer";

    /// <summary>The class a weapon entity is created with: one that reaches `DT_BaseCombatWeapon`.</summary>
    public const string WeaponClass = "CTFScattergun";

    /// <summary>The class a viewmodel entity is created with.</summary>
    public const string ViewmodelClass = "CTFViewModel";

    /// <summary>The game rules' class, holding `m_bPlayingMannVsMachine`.</summary>
    public const string RulesClass = "CTFGameRulesProxy";

    /// <summary>The player resource's class, holding `m_iPlayerClass` by slot (`000` to `003`).</summary>
    public const string ResourceClass = "CTFPlayerResource";

    private const int NoScale = 1 << 2;

    private static readonly (string Class, SendTable Table)[] EffectTables =
    [
        ("CTETFExplosion", new SendTable("DT_TETFExplosion", NeedsDecoder: true,
        [
            Float("m_vecOrigin[0]"), Float("m_vecOrigin[1]"), Float("m_vecOrigin[2]"), Vector("m_vecNormal"),
            Int("m_iWeaponID"), Int("entindex"), Int("m_iCustomParticleIndex"),
        ])),
        ("CTEExplosion", new SendTable("DT_TEExplosion", NeedsDecoder: true,
        [
            Float("m_vecOrigin[0]"), Float("m_vecOrigin[1]"), Float("m_vecOrigin[2]"), Int("m_nRadius"), Int("m_nMagnitude"),
            Float("m_fScale"), Int("m_nFlags"),
        ])),
        ("CTETFBlood", new SendTable("DT_TETFBlood", NeedsDecoder: true,
        [
            Float("m_vecOrigin[0]"), Float("m_vecOrigin[1]"), Float("m_vecOrigin[2]"), Vector("m_vecNormal"),
            Int("entindex"),
        ])),
        ("CTEEffectDispatch", new SendTable("DT_TEEffectDispatch", NeedsDecoder: true,
        [
            Float("m_vOrigin[0]"), Float("m_vOrigin[1]"), Float("m_vOrigin[2]"),
            Float("m_vStart[0]"), Float("m_vStart[1]"), Float("m_vStart[2]"),
            Vector("m_vAngles"), Vector("m_vNormal"), Int("m_iEffectName"), Int("m_fFlags"),
            Int("m_nAttachmentIndex"), Int("m_nSurfaceProp"), Int("m_nDamageType"), Int("m_nHitBox"), Int("entindex"),
            Int("m_bControlPoint1"),
            Float("m_ControlPoint1.m_vecOffset[0]"), Float("m_ControlPoint1.m_vecOffset[1]"),
            Float("m_ControlPoint1.m_vecOffset[2]"), Float("m_flScale"), Int("m_nMaterial"), Int("m_bCustomColors"),
            Vector("m_CustomColors.m_vecColor1"), Vector("m_CustomColors.m_vecColor2"),
        ])),
        ("CTESparks", new SendTable("DT_TESparks", NeedsDecoder: true,
        [
            Float("m_vecOrigin[0]"), Float("m_vecOrigin[1]"), Float("m_vecOrigin[2]"), Int("m_nMagnitude"),
            Int("m_nTrailLength"), Vector("m_vecDir"),
        ])),
        ("CTEMetalSparks", new SendTable("DT_TEMetalSparks", NeedsDecoder: true,
        [
            Vector("m_vecPos"), Vector("m_vecDir"),
        ])),
        ("CTETFParticleEffect", new SendTable("DT_TETFParticleEffect", NeedsDecoder: true,
        [
            Float("m_vecOrigin[0]"), Float("m_vecOrigin[1]"), Float("m_vecOrigin[2]"),
            Float("m_vecStart[0]"), Float("m_vecStart[1]"), Float("m_vecStart[2]"),
            Vector("m_vecAngles"), Int("m_iParticleSystemIndex"), Int("entindex"), Int("m_iAttachType"),
            Int("m_iAttachmentPointIndex"),
        ])),
        ("CTEFireBullets", new SendTable("DT_TEFireBullets", NeedsDecoder: true,
        [
            Vector("m_vecOrigin"), Float("m_vecAngles[0]"), Float("m_vecAngles[1]"), Int("m_iWeaponID"),
            Int("m_iMode"), Int("m_iSeed"), Int("m_iPlayer"), Float("m_flSpread"), Int("m_bCritical"),
        ])),
        (DecalFeed.WorldClassName, new SendTable("DT_TEWorldDecal", NeedsDecoder: true, [Vector("m_vecOrigin"), Int("m_nIndex")])),
        (DecalFeed.EntityClassName, new SendTable("DT_TEDecal", NeedsDecoder: true,
        [
            Vector("m_vecOrigin"), Vector("m_vecStart"), Int("m_nEntity"), Int("m_nHitbox"), Int("m_nIndex"),
        ])),
        (DecalFeed.BrushClassName, new SendTable("DT_TEBSPDecal", NeedsDecoder: true,
        [
            Vector("m_vecOrigin"), Int("m_nEntity"), Int("m_nIndex"),
        ])),
        (DecalFeed.PlayerClassName, new SendTable("DT_TEPlayerDecal", NeedsDecoder: true,
            [Vector("m_vecOrigin"), Int("m_nEntity"), Int("m_nPlayer")])),
    ];

    /// <summary>A brush door, drawn with the map's model <c>*1</c>: the `modelprecache` a demo with one of these carries, at index 1.</summary>
    public const string DoorClass = "CBaseDoor";

    /// <summary>A solid entity with a studio model, `models/solid.mdl` at index 2 of the `modelprecache` a demo with one carries.</summary>
    public const string SolidClass = "CObjectDispenser";

    /// <summary>The Dragon's Fury's shot.</summary>
    public const string FireballClass = "CTFProjectile_BallOfFire";

    /// <summary>One of the two classes `IsCombatItem()` answers true for, by its name alone: its table is <see cref="SolidClass"/>'s.</summary>
    public const string CombatItemClass = "CTFReviveMarker";

    /// <summary>Mann vs. Machine's tank, known by its name alone: its table is <see cref="SolidClass"/>'s.</summary>
    public const string TankClass = "CTFTankBoss";

    /// <summary>A sniper rifle, by its class's name alone: its table is <see cref="WeaponClass"/>'s.</summary>
    public const string RifleClass = "CTFSniperRifle";

    /// <summary>A spy's watch, by its class's name alone: its table is <see cref="WeaponClass"/>'s.</summary>
    public const string WatchClass = "CTFWeaponInvis";

    /// <summary>The corpses' class (<see cref="SyntheticPlayer.DemoOfACorpse"/> has every field of it).</summary>
    public const string RagdollClass = "CTFRagdoll";

    /// <summary>The decal at index 1 of every demo's `decalprecache` table; index 0 is empty.</summary>
    public const string DecalName = "decals/concrete/shot1";

    /// <summary>One entity, entering on <see cref="PlayersTick"/>.</summary>
    /// <param name="EntityIndex">Its slot.</param>
    /// <param name="ClassName">Its class: <see cref="PlayerClass"/> or <see cref="WeaponClass"/>.</param>
    /// <param name="Values">Its properties.</param>
    /// <param name="EntersAt">The tick it enters on, alone in a delta when later than <see cref="PlayersTick"/>.</param>
    internal sealed record Placed(
        int EntityIndex, string ClassName, IReadOnlyDictionary<string, PropertyValue> Values, int EntersAt = PlayersTick);

    /// <summary>A later change to one entity's properties, alone in its snapshot.</summary>
    /// <param name="Tick">The tick the snapshot arrives on.</param>
    /// <param name="EntityIndex">The entity.</param>
    /// <param name="Values">The properties that changed.</param>
    /// <param name="Update">How it arrives: a delta, or <see cref="EntityUpdateType.Delete"/>, which sends no properties.</param>
    /// <param name="OnDeletionList">Whether the packet's deletion list names it, after its update.</param>
    internal sealed record Change(
        int Tick, int EntityIndex, IReadOnlyDictionary<string, PropertyValue> Values, EntityUpdateType Update = EntityUpdateType.Delta,
        bool OnDeletionList = false);

    /// <summary>One temp entity: the tick its message arrives on, its class, and its fields by name.</summary>
    /// <param name="Tick">The tick the message arrives on.</param>
    /// <param name="ClassName">The effect's class, `CTETFExplosion` and the like.</param>
    /// <param name="Values">Its fields.</param>
    internal sealed record Effect(int Tick, string ClassName, IReadOnlyDictionary<string, PropertyValue> Values);

    /// <summary>The players' schema, a weapon class, and a table and class for each effect.</summary>
    /// <remarks>
    /// The players' `DT_BaseEntity` gains `m_hOwnerEntity` and their `DT_BaseAnimating` `m_nMuzzleFlashParity`, appended,
    /// because the demo reads both by their declaring table's name and a second table of that name cannot be
    /// declared. Only this fixture's demos carry them.
    /// </remarks>
    public static DemoSchema Schema()
    {
        DemoSchema players = SyntheticPlayer.Schema();

        SendTable[] weapon =
        [
            new("DT_ScriptCreatedItem", NeedsDecoder: true, [Int("m_iItemDefinitionIndex")]),
            new("DT_BaseCombatWeapon", NeedsDecoder: true,
            [
                Table("baseanimating", "DT_BaseAnimating"),
                Table("item", "DT_ScriptCreatedItem"),
            ]),
            new("DT_TFScattergun", NeedsDecoder: true, [Table("combatweapon", "DT_BaseCombatWeapon")]),

            // The first-person flash travels in the viewmodel's own counter, beside its weapon and owner (B415).
            new("DT_BaseViewModel", NeedsDecoder: true, [Int("m_hWeapon"), Int("m_hOwner"), Int("m_nMuzzleFlashParity")]),

            // A monitor's camera: what `PointCamera` needs to call it one, its FOV and whether it is active (B736).
            new(PointCameraFeed.Table, NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity"), Float("m_FOV"), Int("m_bActive")]),

            // A rope, which takes `SetForce`'s entity message as its impulse (B478).
            new("DT_RopeKeyframe", NeedsDecoder: true,
                [Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin"), Int("m_nSegments"), Int("m_RopeFlags"), Int("m_iRopeMaterialModelIndex")]),

            // A map's smoke stack, which the client moves by itself (B990).
            new(ClientSmokeStackEntity.Table, NeedsDecoder: true,
            [
                Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin"), Float("m_SpreadSpeed"), Float("m_Speed"), Float("m_Rate"), Float("m_JetLength"),
                Int("m_bEmit"), Float("m_flTwist"), Float("m_flRollSpeed"),
            ]),
            new(ClientSteamJet.Table, NeedsDecoder: true,
            [
                Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin"), Float("m_SpreadSpeed"), Float("m_Speed"), Float("m_Rate"), Float("m_JetLength"),
                Int("m_bEmit"), Int("m_nType"), Float("m_flRollSpeed"),
            ]),
            new(ClientWorldText.Table, NeedsDecoder: true,
                [Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin"), Text("m_szText"), Int("m_bRainbow")]),

            // A dropped flag and the ring over it, which it owns (B1351).
            new("DT_CaptureFlag", NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity"), Float("m_flResetTime"), Float("m_flMaxResetTime")]),
            new("DT_CaptureFlagReturnIcon", NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin")]),

            // Pass Time's logic and its ball (B1349).
            new("DT_TFPasstimeLogic", NeedsDecoder: true, [Int("m_hBall")]),
            new("DT_PasstimeBall", NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin"), Int("m_hCarrier")]),
            new(ColorCorrectionFeed.Table, NeedsDecoder: true,
            [
                Vector("m_vecOrigin"), Float("m_MinFalloff"), Float("m_MaxFalloff"), Float("m_flCurWeight"), Text("m_netlookupFilename"),
                Int("m_bEnabled"),
            ]),
            new("DT_VGuiScreen", NeedsDecoder: true,
                [Table("baseclass", "DT_BaseEntity"), Float("m_flWidth"), Float("m_flHeight"), Int("m_fScreenFlags"), Int("m_nAttachmentIndex")]),
            new("DT_Precipitation", NeedsDecoder: true,
                [Table("baseclass", "DT_BaseEntity"), Table("m_Collision", "DT_CollisionProperty"), Int("m_nPrecipType")]),

            // The first players' classes, which name their models, and the rules a bullet's trace filter asks.
            new("m_iPlayerClass", NeedsDecoder: true, [Int("000"), Int("001"), Int("002"), Int("003")]),
            new("m_iMaxHealth", NeedsDecoder: true, [Int("000"), Int("001"), Int("002"), Int("003")]),
            new("DT_TFPlayerResource", NeedsDecoder: true,
                [Table("m_iPlayerClass", "m_iPlayerClass"), Table("m_iMaxHealth", "m_iMaxHealth")]),
            new("DT_TFGameRules", NeedsDecoder: true, [Int("m_bPlayingMannVsMachine"), Int("m_bTruceActive")]),
            new("DT_TFPlayerShared", NeedsDecoder: true, [Int("m_nPlayerCond"), Int("m_nDisguiseClass"), Int("m_nDisguiseTeam")]),
            new("DT_TFRagdoll", NeedsDecoder: true,
            [
                Int("m_iClass"), Int("m_iTeam"), Int("m_iPlayerIndex"), Vector("m_vecRagdollOrigin"), Vector("m_vecRagdollVelocity"), Int("m_bGib"),
                Int("m_iDamageCustom"), Int("m_bBecomeAsh"), Int("m_bBurning"),
            ]),
            new("DT_TFGameRulesProxy", NeedsDecoder: true, [Table("tf_gamerules_data", "DT_TFGameRules")]),
            new("DT_BaseDoor", NeedsDecoder: true,
                [Table("baseclass", "DT_BaseEntity"), Table("m_Collision", "DT_CollisionProperty"), Vector("m_vecOrigin"), Vector("m_angRotation")]),
            new("DT_CollisionProperty", NeedsDecoder: true,
                [Vector("m_vecMins"), Vector("m_vecMaxs"), Int("m_nSolidType"), Int("m_usSolidFlags")]),
            new("DT_BaseObject", NeedsDecoder: true,
            [
                Table("baseclass", "DT_BaseAnimating"), Table("m_Collision", "DT_CollisionProperty"), Vector("m_vecOrigin"),
                Vector("m_angRotation"), Int("m_iHealth"), Int("m_iMaxHealth"), Int("m_bHasSapper"),
            ]),
            new("DT_ObjectDispenser", NeedsDecoder: true, [Table("baseclass", "DT_BaseObject")]),
            new(ClientSniperDot.Table, NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity"), Vector("m_vecOrigin"), Float("m_flChargeStartTime")]),
            new("DT_LocalPlayerExclusive", NeedsDecoder: true, [Float("m_vecViewOffset[2]")]),
            new("DT_BaseCombatCharacter", NeedsDecoder: true, [Int("m_hActiveWeapon")]),

            // The Dragon's Fury's shot, a rocket by its table, whose drawn half the client makes (B1032).
            new(ProjectileKinds.RocketTable, NeedsDecoder: true, [Table("baseclass", "DT_BaseAnimating"), Vector("m_vecOrigin")]),
            new("DT_TFProjectile_BallOfFire", NeedsDecoder: true,
                [Table("baseclass", ProjectileKinds.RocketTable), Vector("m_vecSpawnOrigin"), Vector("m_vecInitialVelocity")]),
        ];

        return new DemoSchema(
            [
                .. players.Tables.Select(table => table.Name switch
                {
                    "DT_BaseEntity" =>
                        new SendTable(table.Name, table.NeedsDecoder, [.. table.Properties, Int("m_hOwnerEntity"), Int("m_CollisionGroup"), Int("moveparent"), Int("m_nRenderMode"), Int(SimulationTime), Int("movetype")]),
                    "DT_BaseAnimating" =>
                        new SendTable(table.Name, table.NeedsDecoder, [.. table.Properties, Int("m_nMuzzleFlashParity"), Int("m_hLightingOrigin")]),
                    "DT_BasePlayer" =>
                        new SendTable(table.Name, table.NeedsDecoder, [.. table.Properties, Int("m_iHealth"), Table("localdata", "DT_LocalPlayerExclusive")]),
                    "DT_TFPlayer" =>
                        new SendTable(
                            table.Name, table.NeedsDecoder,
                            [
                                .. table.Properties, Int("m_bIsMiniBoss"), Table("playershared", "DT_TFPlayerShared"),
                                Table("combatcharacter", "DT_BaseCombatCharacter"),
                            ]),
                    _ => table,
                }),
                .. weapon,
                .. EffectTables.Select(effect => effect.Table),
            ],
            [
                .. players.ServerClasses,
                new ServerClass(players.ServerClasses.Count, WeaponClass, "DT_TFScattergun"),
                new ServerClass(players.ServerClasses.Count + 1, ViewmodelClass, "DT_BaseViewModel"),
                .. EffectTables.Select((effect, index) =>
                    new ServerClass(players.ServerClasses.Count + 2 + index, effect.Class, effect.Table.Name)),
                new ServerClass(players.ServerClasses.Count + 2 + EffectTables.Length, PointCameraFeed.ClassName, PointCameraFeed.Table),
                new ServerClass(players.ServerClasses.Count + 3 + EffectTables.Length, RopeImpulseFeed.RopeClassName, "DT_RopeKeyframe"),
                new ServerClass(players.ServerClasses.Count + 4 + EffectTables.Length, RulesClass, "DT_TFGameRulesProxy"),
                new ServerClass(players.ServerClasses.Count + 5 + EffectTables.Length, ResourceClass, "DT_TFPlayerResource"),
                new ServerClass(players.ServerClasses.Count + 6 + EffectTables.Length, RagdollClass, "DT_TFRagdoll"),
                new ServerClass(players.ServerClasses.Count + 7 + EffectTables.Length, DoorClass, "DT_BaseDoor"),
                new ServerClass(players.ServerClasses.Count + 8 + EffectTables.Length, SolidClass, "DT_ObjectDispenser"),
                new ServerClass(players.ServerClasses.Count + 9 + EffectTables.Length, ClientSniperDot.ClassName, ClientSniperDot.Table),
                new ServerClass(players.ServerClasses.Count + 10 + EffectTables.Length, RifleClass, "DT_TFScattergun"),
                new ServerClass(players.ServerClasses.Count + 11 + EffectTables.Length, FireballClass, "DT_TFProjectile_BallOfFire"),
                new ServerClass(players.ServerClasses.Count + 12 + EffectTables.Length, CombatItemClass, "DT_ObjectDispenser"),
                new ServerClass(players.ServerClasses.Count + 13 + EffectTables.Length, ClientSmokeStackEntity.ClassName, ClientSmokeStackEntity.Table),
                new ServerClass(players.ServerClasses.Count + 14 + EffectTables.Length, ClientPrecipitation.ClassName, "DT_Precipitation"),
                new ServerClass(players.ServerClasses.Count + 15 + EffectTables.Length, ClientSteamJet.ClassName, ClientSteamJet.Table),
                new ServerClass(players.ServerClasses.Count + 16 + EffectTables.Length, ClientWorldText.ClassName, ClientWorldText.Table),
                new ServerClass(players.ServerClasses.Count + 17 + EffectTables.Length, ColorCorrectionFeed.ClassName, ColorCorrectionFeed.Table),
                new ServerClass(players.ServerClasses.Count + 18 + EffectTables.Length, ClientVguiScreen.ClassName, "DT_VGuiScreen"),
                new ServerClass(players.ServerClasses.Count + 19 + EffectTables.Length, WatchClass, "DT_TFScattergun"),
                new ServerClass(players.ServerClasses.Count + 20 + EffectTables.Length, TankClass, "DT_ObjectDispenser"),
                new ServerClass(players.ServerClasses.Count + 21 + EffectTables.Length, "CCaptureFlag", "DT_CaptureFlag"),
                new ServerClass(players.ServerClasses.Count + 22 + EffectTables.Length, "CCaptureFlagReturnIcon", "DT_CaptureFlagReturnIcon"),
                new ServerClass(players.ServerClasses.Count + 23 + EffectTables.Length, "CTFPasstimeLogic", "DT_TFPasstimeLogic"),
                new ServerClass(players.ServerClasses.Count + 24 + EffectTables.Length, "CPasstimeBall", "DT_PasstimeBall"),
            ]);
    }

    /// <summary>A demo of these entities, entering on <see cref="PlayersTick"/>, their later changes, and these effects.</summary>
    /// <param name="entities">Each entity's slot, class and properties.</param>
    /// <param name="effectNames">The `EffectDispatch` string table, by index.</param>
    /// <param name="particleNames">The `ParticleEffectNames` string table, by index.</param>
    /// <param name="changes">Later changes, in tick order, each after <see cref="PlayersTick"/>.</param>
    /// <param name="effects">The temp entities, in tick order; one message each.</param>
    /// <returns>The demo's bytes.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static byte[] Demo(
        IReadOnlyList<Placed> entities,
        IReadOnlyList<string> effectNames,
        IReadOnlyList<string> particleNames,
        IReadOnlyList<Change> changes,
        params Effect[] effects) =>
        DemoWithLightStyles(entities, effectNames, particleNames, [], changes, effects);

    /// <summary>
    /// A host played through <paramref name="demo"/> to its end (D283 group G), at the default interp: its feeds are what
    /// the viewer's presenters read in place of the demo's lists.
    /// </summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="eachFrame">Called after every frame, or null.</param>
    /// <param name="list">Makes the host's entity list, or null for a bare one.</param>
    /// <returns>The host, stopped at the demo's end; the caller owns it.</returns>
    /// <remarks>
    /// **An empty packet is added an interp window and more past the last**, so an effect in the demo's last packets
    /// fires: the host stops at the demo's end with any event still queued unfired, as the client does.
    /// </remarks>
    public static DemoHost Played(
        ReadOnlyMemory<byte> demo, Action<DemoHost>? eachFrame = null, Func<ClientEntityList>? list = null)
    {
        List<DemoCommand> read = [.. DemoCommandReader.Read(demo[DemoHeader.SizeBytes..]).Where(command => command.Type != DemoCommandType.Stop)];
        int last = read.Where(command => command.Type == DemoCommandType.Packet).Max(command => command.Tick);
        read.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, last + 20));
        byte[] tailed = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. read]);

        DemoHost host = new(
            [.. DemoCommandReader.Read(tailed.AsMemory(DemoHeader.SizeBytes))],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => list?.Invoke() ?? new ClientEntityList(_ => false));

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            eachFrame?.Invoke(host);
        }

        return host;
    }

    /// <summary>A demo of <see cref="Demo"/>'s whose server says more in its signon.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="signon">What it says, after its string tables.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Saying(byte[] demo, params INetMessage[] signon)
    {
        ArgumentNullException.ThrowIfNull(demo);

        List<DemoCommand> read = [.. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        read.Insert(1, SyntheticDemo.PacketAfter(ServerInfo(Schema().ServerClasses.Count, sourceTv: false), 0, signon));
        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. read]);
    }

    /// <summary>A demo whose server says more in a packet of its own in the middle of it.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="tick">The packet's tick, which no other has.</param>
    /// <param name="said">What it says.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] SayingAt(byte[] demo, int tick, params INetMessage[] said)
    {
        ArgumentNullException.ThrowIfNull(demo);

        List<DemoCommand> read = [.. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        int after = read.FindIndex(command => command.Type == DemoCommandType.Packet && command.Tick > tick);
        read.Insert(after < 0 ? read.Count : after, SyntheticDemo.PacketAfter(ServerInfo(Schema().ServerClasses.Count, sourceTv: false), tick, said));
        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. read]);
    }

    /// <summary>A demo with an empty packet at every tick its own packets leave out, up to its last.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <returns>The padded demo's bytes.</returns>
    /// <remarks>
    /// **A skip's read loops are counted in commands, not ticks** (B873 review 11, item 5): a demo of a handful of packets
    /// skips to any target in one loop, as the engine's would. A recording has a packet every tick, so a skip's frames
    /// fall every 99 ticks only when the fixture has one too.
    /// </remarks>
    public static byte[] WithAPacketEveryTick(byte[] demo)
    {
        ArgumentNullException.ThrowIfNull(demo);

        List<DemoCommand> read = [.. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        int last = read.Where(command => command.Type == DemoCommandType.Packet).Max(command => command.Tick);
        HashSet<int> written = [.. read.Where(command => command.Type == DemoCommandType.Packet).Select(command => command.Tick)];
        List<DemoCommand> padded = [];
        int next = read.First(command => command.Type == DemoCommandType.Packet).Tick + 1;

        foreach (DemoCommand command in read)
        {
            for (; command.Type == DemoCommandType.Packet && next < command.Tick; next++)
            {
                if (!written.Contains(next))
                {
                    padded.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, next));
                }
            }

            padded.Add(command);
        }

        for (; next <= last; next++)
        {
            if (!written.Contains(next))
            {
                padded.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, next));
            }
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. padded]);
    }

    /// <summary>The same, with a `lightstyles` table at signon: each style's pattern, by index.</summary>
    /// <param name="entities">Each entity's slot, class and properties.</param>
    /// <param name="effectNames">The `EffectDispatch` string table, by index.</param>
    /// <param name="particleNames">The `ParticleEffectNames` string table, by index.</param>
    /// <param name="lightStyles">Each light style's pattern, by index — `"m"`, `"a"`, `"az"`; empty for no table.</param>
    /// <param name="changes">Later changes, in tick order, each after <see cref="PlayersTick"/>.</param>
    /// <param name="effects">The temp entities, in tick order; one message each.</param>
    /// <returns>The demo's bytes.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static byte[] DemoWithLightStyles(
        IReadOnlyList<Placed> entities,
        IReadOnlyList<string> effectNames,
        IReadOnlyList<string> particleNames,
        IReadOnlyList<string> lightStyles,
        IReadOnlyList<Change> changes,
        params Effect[] effects) =>
        Built(entities, effectNames, particleNames, lightStyles, changes, sourceTv: true, effects);

    /// <summary>The same as <see cref="Demo"/>, recorded by a player rather than SourceTV: its ServerInfo says so.</summary>
    /// <param name="entities">Each entity's slot, class and properties.</param>
    /// <param name="changes">Later changes, in tick order, each after <see cref="PlayersTick"/>.</param>
    /// <param name="effects">The temp entities, each at its tick.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] PointOfViewDemo(IReadOnlyList<Placed> entities, IReadOnlyList<Change> changes, params Effect[] effects) =>
        Built(entities, [], [], [], changes, sourceTv: false, effects);

    /// <summary>A demo of these entities and effects with a `userinfo` table: each slot's `player_info_t`, from slot 0.</summary>
    /// <param name="entities">Each entity's slot, class and properties.</param>
    /// <param name="roster">Each slot's record.</param>
    /// <param name="effects">The temp entities, each at its tick.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithRoster(IReadOnlyList<Placed> entities, IReadOnlyList<byte[]> roster, params Effect[] effects) =>
        Built(entities, [string.Empty, "Impact"], [], [], [], sourceTv: true, effects, roster);

    private static byte[] Built(
        IReadOnlyList<Placed> entities,
        IReadOnlyList<string> effectNames,
        IReadOnlyList<string> particleNames,
        IReadOnlyList<string> lightStyles,
        IReadOnlyList<Change> changes,
        bool sourceTv,
        Effect[] effects,
        IReadOnlyList<byte[]>? roster = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(effectNames);
        ArgumentNullException.ThrowIfNull(particleNames);
        ArgumentNullException.ThrowIfNull(lightStyles);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(effects);

        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        // **Every later packet is written AFTER this one**, as a reader reads it: `SyntheticDemo.Packet` encodes at
        // protocol 0, where `svc_TempEntities` states its length in 17 bits and not a VarInt, and the body then lands
        // nine bits out and decodes to "no class" (B112).
        ServerInfoMessage serverInfo = ServerInfo(schema.ServerClasses.Count, sourceTv);

        // A style's entry is its index as text; the PATTERN travels in the entry's user data (`LightStyleFeed`).
        List<INetMessage> signon =
        [
            serverInfo,
            SyntheticDemo.StringTable(EffectDispatchFeed.TableName, [.. effectNames], maxEntries: 64),
            SyntheticDemo.StringTable(EffectDispatchFeed.ParticleTableName, [.. particleNames], maxEntries: 64),
            SyntheticDemo.StringTable(DecalFeed.TableName, [string.Empty, DecalName], maxEntries: 64),
        ];

        if (entities.Any(static entity => entity.ClassName is DoorClass or SolidClass or RopeImpulseFeed.RopeClassName))
        {
            signon.Add(SyntheticDemo.StringTable(
                "modelprecache", [string.Empty, "*1", "models/solid.mdl", "models/other.mdl", "cable/cable.vmt"], maxEntries: 64));
        }

        if (roster is not null)
        {
            signon.Add(SyntheticDemo.StringTable(
                RosterBuilder.TableName,
                [.. roster.Select((record, index) => (index.ToString(System.Globalization.CultureInfo.InvariantCulture), (IReadOnlyList<byte>)record))],
                maxEntries: 64));
        }

        if (lightStyles.Count > 0)
        {
            signon.Add(SyntheticDemo.StringTable(
                LightStyleFeed.TableName,
                [
                    .. lightStyles.Select((pattern, index) => (
                        index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        (IReadOnlyList<byte>)System.Text.Encoding.ASCII.GetBytes(pattern))),
                ],
                maxEntries: 64));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, [.. signon]),
            SyntheticDemo.DataTables(schema),
        ];

        if (entities.Count > 0)
        {
            // Ascending by slot: a snapshot's entity indices are delta-coded.
            List<DecodedEntity> entering =
            [
                .. entities.Where(entity => entity.EntersAt == PlayersTick).OrderBy(entity => entity.EntityIndex).Select(entity => new DecodedEntity(
                    entity.EntityIndex,
                    ClassId(schema, entity.ClassName),
                    SerialNumber: entity.EntityIndex,
                    EntityUpdateType.Enter,
                    Properties(decoder, ClassId(schema, entity.ClassName), entity.Values))),
            ];

            byte[] snapshot = decoder.EncodeEntities(entering, [], isDelta: false, 0, out int bits);

            commands.Add(SyntheticDemo.PacketAfter(
                serverInfo,
                PlayersTick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entering.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: snapshot)));
        }

        // One packet each, in tick order; a change before an effect of its own tick, as a snapshot precedes its events.
        List<(int Tick, int Order, DemoCommand Command)> later = [];
        int from = PlayersTick;

        IEnumerable<Change> entered = entities.Where(entity => entity.EntersAt != PlayersTick)
            .Select(entity => new Change(entity.EntersAt, entity.EntityIndex, entity.Values, EntityUpdateType.Enter));

        foreach (Change change in changes.Concat(entered).OrderBy(change => change.Tick))
        {
            int classId = ClassId(schema, entities.First(entity => entity.EntityIndex == change.EntityIndex).ClassName);
            DecodedEntity changed = new(
                change.EntityIndex,
                classId,
                SerialNumber: change.EntityIndex,
                change.Update,
                change.Update is EntityUpdateType.Delete or EntityUpdateType.Leave ? [] : Properties(decoder, classId, change.Values));

            byte[] body = decoder.EncodeEntities([changed], change.OnDeletionList ? [change.EntityIndex] : [], isDelta: true, 0, out int bits);

            // A time is stated against the server's tick, which these packets otherwise leave out.
            INetMessage[] ticked = change.Values.ContainsKey(SimulationTime) ? [new NetTickMessage(change.Tick, 0, 0)] : [];
            later.Add((change.Tick, 0, SyntheticDemo.PacketAfter(
                serverInfo,
                change.Tick,
                [.. ticked, new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: true,
                    DeltaFromTick: from,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)])));

            from = change.Tick;
        }

        foreach (Effect effect in effects)
        {
            int classId = ClassId(schema, effect.ClassName);

            byte[] body = decoder.EncodeTempEntities(
                [new DecodedTempEntity(classId, DelaySeconds: 0f, Properties(decoder, classId, effect.Values))],
                reliable: false,
                lengthBits: 0);

            later.Add((effect.Tick, 1, SyntheticDemo.PacketAfter(
                serverInfo,
                effect.Tick,
                new TempEntitiesMessage(Count: 1, BodyBits: body.Length * 8, Body: body))));
        }

        commands.AddRange(
            later.OrderBy(packet => packet.Tick).ThenBy(packet => packet.Order).Select(packet => packet.Command));

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>A player's properties: where he stands, his team, alive.</summary>
    /// <param name="x">His origin's x.</param>
    /// <param name="y">His origin's y.</param>
    /// <param name="z">His origin's z.</param>
    /// <param name="team">His team.</param>
    /// <returns>The properties.</returns>
    public static IReadOnlyDictionary<string, PropertyValue> Standing(float x, float y, float z, int team) =>
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(x, y),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(z),
            ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(team),
            ["m_lifeState"] = PropertyValue.FromInt(0),
        };

    /// <summary>
    /// The same for one on his way, whom the client interpolates by the time he says he was there; its packet carries its `net_Tick`.
    /// </summary>
    /// <param name="entity">His slot.</param>
    /// <param name="tick">The packet's tick.</param>
    /// <param name="x">X.</param>
    /// <param name="y">Y.</param>
    /// <param name="z">Z.</param>
    /// <param name="team">`m_iTeamNum`.</param>
    /// <returns>His properties.</returns>
    public static IReadOnlyDictionary<string, PropertyValue> Passing(int entity, int tick, float x, float y, float z, int team) =>
        new Dictionary<string, PropertyValue>(Standing(x, y, z, team), StringComparer.Ordinal)
        {
            [SimulationTime] = PropertyValue.FromInt((tick - EntityState.NetworkBase(tick, entity)) & 0xff),
        };

    private const string SimulationTime = "m_flSimulationTime";

    private static int ClassId(DemoSchema schema, string className) =>
        schema.ServerClasses.First(entry => string.Equals(entry.ClassName, className, StringComparison.Ordinal)).Id;

    /// <summary>`DT_TETFExplosion`, every float unscaled: the table another fixture's demo declares for its blasts.</summary>
    internal static SendTable ExplosionTable => EffectTables[0].Table;

    /// <summary>The <paramref name="values"/> of a <paramref name="classId"/>, by name, in the decoder's flattened order.</summary>
    internal static List<DecodedProperty> Properties(
        EntityDecoder decoder, int classId, IReadOnlyDictionary<string, PropertyValue> values)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(classId);
        List<DecodedProperty> properties = [];

        foreach ((string name, PropertyValue value) in values)
        {
            int index = IndexOf(flat, name);
            properties.Add(new DecodedProperty(index, flat[index], value));
        }

        // Sorted by property index: properties are delta-coded against the one before.
        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return properties;
    }

    /// <summary>The flattened index of a property by its bare or table-qualified name; throws naming what there is.</summary>
    private static int IndexOf(IReadOnlyList<FlatProperty> flat, string name)
    {
        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal) ||
                string.Equals($"{flat[index].OwnerTable}.{flat[index].Property.Name}", name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        throw new ArgumentException(
            $"'{name}' is not in the flattened list. It holds: " +
            string.Join(", ", flat.Select(entry => $"{entry.OwnerTable}.{entry.Property.Name}")),
            nameof(name));
    }

    private static ServerInfoMessage ServerInfo(int classes, bool sourceTv) => new(
        NetworkProtocol: SyntheticDemo.DefaultProtocol,
        ServerCount: 1,
        IsSourceTv: sourceTv,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: (ushort)classes,
        MapHash: new byte[16],
        PlayerSlot: 0,
        MaxPlayers: 24,
        IntervalPerTick: Interval,
        Platform: 'w',
        GameDirectory: "tf",
        Map: "cp_process_final",
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    private static SendProperty Int(string name) =>
        new(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0);

    private static SendProperty Float(string name) =>
        new(SendPropType.Float, name, NoScale, string.Empty, 0f, 0f, 32, 0);

    private static SendProperty Vector(string name) =>
        new(SendPropType.Vector, name, NoScale, string.Empty, 0f, 0f, 32, 0);

    private static SendProperty Text(string name) =>
        new(SendPropType.String, name, 0, string.Empty, 0f, 0f, 0, 0);

    private static SendProperty Table(string name, string referenced) =>
        new(SendPropType.DataTable, name, 0, referenced, 0f, 0f, 0, 0);
}

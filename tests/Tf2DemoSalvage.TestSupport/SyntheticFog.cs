using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A point-of-view demo with a local player and fog controllers, hand-built, for every test project that asks what a landed
/// host draws as fog (D283): the builder <c>PlayerFogConformanceTests</c> held, moved whole so Presentation.Tests can use it.
/// </summary>
internal static class SyntheticFog
{
    public const float Interval = 1f / 64f;

    public const int PlayerIndex = 1;

    public const int ControllerA = 100;

    public const int ControllerB = 101;

    public const int Serial = 5;

    public const int PlayerClass = 0;

    public const int ControllerClass = 1;

    public const int CameraClass = 2;

    public const int ParentClass = 3;

    /// <summary>The entity <see cref="Demo"/>'s <c>parentYaw</c> enters and parents the player to.</summary>
    public const int ParentIndex = 120;

    public const int Unsigned = 1 << 0;

    public const int NoScaleFlag = 1 << 2;

    /// <summary>`MAX_EDICT_BITS`.</summary>
    public const int EdictBits = 11;

    /// <summary>Red 200, green 100, blue 0, red in the low byte.</summary>
    public const int Amber = 200 | (100 << 8);

    /// <summary>Red 0, green 100, blue 200.</summary>
    public const int Azure = (100 << 8) | (200 << 16);

    /// <summary>A controller's `m_fog` as sent.</summary>
    public sealed record Controller(
        int Index, int Colour, float Start, float End, float Duration = 0f, int Enable = 1, float StartLerpTo = 0f,
        float EndLerpTo = 0f, int ColourLerpTo = 0, float LerpTime = 0f, int Blend = 0, int Secondary = 0,
        (float X, float Y, float Z) Direction = default, float FarZ = 0f);

    public static readonly Controller A = new(ControllerA, Amber, 100f, 1100f);

    /// <summary>A second controller whose fade takes four ticks.</summary>
    public static readonly Controller B = new(ControllerB, Azure, 1000f, 3000f, Duration: 4 * Interval);

    /// <summary>
    /// A `point_camera`, its fog red 0, green 100, blue 200 from 50 to 500 when on; <paramref name="Leaves"/> leaves the PVS
    /// at tick 2, which makes it dormant.
    /// </summary>
    public sealed record Camera(int Index, int FogOn, int Active = 1, bool Leaves = false, float MaxDensity = 0f, int Radial = 0);

    public static DemoHost Host(byte[] demo, IHostHud? hud = null)
    {
        ReadOnlyMemory<byte> file = demo;
        return Host([.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])], hud);
    }

    public static DemoHost Host(List<DemoCommand> commands, IHostHud? hud = null)
    {
        return new DemoHost(
            commands,
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false),
            hud: hud);
    }

    /// <summary>
    /// A point-of-view demo whose player (entity 1, the local player) enters at tick 1 naming <paramref name="first"/>
    /// beside <paramref name="controllers"/>, optionally names another on a delta, and optionally carries an
    /// `m_skybox3d.fog` written as a controller's, which the change's delta can carry again; the player can be left out.
    /// <paramref name="skyArea"/> sends `m_skybox3d.area` on the enter and again on the change's delta; unsent it reads 0.
    /// <paramref name="recreated"/> sends the change as a new player, an enter with the next serial.
    /// <paramref name="parentYaw"/> enters <see cref="ParentIndex"/> turned by it and sends the player's <c>moveparent</c> as it.
    /// </summary>
    public static byte[] Demo(
        Controller[] controllers, int? first, (int Tick, int Index)? change, Controller? sky = null, Camera[]? cameras = null,
        bool resendSky = false, bool withPlayer = true, (int Entered, int Changed)? skyArea = null, bool recreated = false,
        float? parentYaw = null)
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_FogController", NeedsDecoder: true,
                [
                    Int("m_fog.enable", 1), Int("m_fog.blend", 1), Int("m_fog.radial", 1),
                    new SendProperty(SendPropType.Vector, "m_fog.dirPrimary", NoScaleFlag, string.Empty, 0f, 0f, 0, 0),
                    Int("m_fog.colorPrimary", 32), Int("m_fog.colorSecondary", 32),
                    NoScale("m_fog.start"), NoScale("m_fog.end"), NoScale("m_fog.farz"), NoScale("m_fog.maxdensity"),
                    Int("m_fog.colorPrimaryLerpTo", 32), Int("m_fog.colorSecondaryLerpTo", 32),
                    NoScale("m_fog.startLerpTo"), NoScale("m_fog.endLerpTo"), NoScale("m_fog.lerptime"),
                    NoScale("m_fog.duration"),
                ]),
                new SendTable("DT_Local", NeedsDecoder: true,
                [
                    Int("m_PlayerFog.m_hCtrl", 21), Int("m_skybox3d.area", 8),
                    Int("m_skybox3d.fog.enable", 1), Int("m_skybox3d.fog.blend", 1),
                    new SendProperty(SendPropType.Vector, "m_skybox3d.fog.dirPrimary", NoScaleFlag, string.Empty, 0f, 0f, 0, 0),
                    Int("m_skybox3d.fog.colorPrimary", 32), Int("m_skybox3d.fog.colorSecondary", 32),
                    NoScale("m_skybox3d.fog.start"), NoScale("m_skybox3d.fog.end"), NoScale("m_skybox3d.fog.maxdensity"),
                ]),
                new SendTable("DT_TFPlayer", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "baseclass", 0, "DT_BaseEntity", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "localdata", 0, "DT_Local", 0f, 0f, 0, 0),
                ]),
                new SendTable("DT_BaseEntity", NeedsDecoder: false,
                [
                    Int("moveparent", 21),
                    new SendProperty(SendPropType.Vector, "m_angRotation", NoScaleFlag, string.Empty, 0f, 0f, 0, 0),
                ]),
                new SendTable("DT_Parent", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "baseclass", 0, "DT_BaseEntity", 0f, 0f, 0, 0),
                ]),
                new SendTable(PointCameraFeed.Table, NeedsDecoder: true,
                [
                    NoScale("m_FOV"), Int("m_bActive", 1), Int("m_bFogEnable", 1), Int("m_FogColor", 32),
                    NoScale("m_flFogStart"), NoScale("m_flFogEnd"), NoScale("m_flFogMaxDensity"), Int("m_bFogRadial", 1),
                ]),
            ],
            [
                new ServerClass(PlayerClass, "CTFPlayer", "DT_TFPlayer"),
                new ServerClass(ControllerClass, "CFogController", "DT_FogController"),
                new ServerClass(CameraClass, PointCameraFeed.ClassName, PointCameraFeed.Table),
                new ServerClass(ParentClass, "CFuncTrackTrain", "DT_Parent"),
            ]);

        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> player = decoder.FlattenedFor(PlayerClass);
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ControllerClass);
        IReadOnlyList<FlatProperty> lens = decoder.FlattenedFor(CameraClass);

        List<DecodedProperty> local = [Handle(player, first)];
        if (skyArea is { } areas)
        {
            local.Add(Property(player, "m_skybox3d.area", PropertyValue.FromInt(areas.Entered)));
        }

        if (sky is not null)
        {
            local.AddRange(
            [
                Property(player, "m_skybox3d.fog.enable", PropertyValue.FromInt(sky.Enable)),
                Property(player, "m_skybox3d.fog.blend", PropertyValue.FromInt(sky.Blend)),
                Property(player, "m_skybox3d.fog.dirPrimary", PropertyValue.FromVector(sky.Direction.X, sky.Direction.Y, sky.Direction.Z)),
                Property(player, "m_skybox3d.fog.colorPrimary", PropertyValue.FromInt(sky.Colour)),
                Property(player, "m_skybox3d.fog.colorSecondary", PropertyValue.FromInt(sky.Secondary)),
                Property(player, "m_skybox3d.fog.start", PropertyValue.FromFloat(sky.Start)),
                Property(player, "m_skybox3d.fog.end", PropertyValue.FromFloat(sky.End)),
                Property(player, "m_skybox3d.fog.maxdensity", PropertyValue.FromFloat(0f)),
            ]);
        }

        List<DecodedEntity> entered = [];
        if (parentYaw is { } yaw)
        {
            local.Add(Property(player, "moveparent", PropertyValue.FromInt(ParentIndex | (Serial << EdictBits))));
            entered.Add(new DecodedEntity(ParentIndex, ParentClass, Serial, EntityUpdateType.Enter,
                [Property(decoder.FlattenedFor(ParentClass), "m_angRotation", PropertyValue.FromVector(0f, yaw, 0f))]));
        }

        if (withPlayer)
        {
            entered.Add(new DecodedEntity(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Enter, local));
        }

        foreach (Controller controller in controllers)
        {
            entered.Add(new DecodedEntity(controller.Index, ControllerClass, Serial, EntityUpdateType.Enter,
            [
                Property(flat, "m_fog.enable", PropertyValue.FromInt(controller.Enable)),
                Property(flat, "m_fog.blend", PropertyValue.FromInt(controller.Blend)),
                Property(flat, "m_fog.dirPrimary", PropertyValue.FromVector(controller.Direction.X, controller.Direction.Y, controller.Direction.Z)),
                Property(flat, "m_fog.colorPrimary", PropertyValue.FromInt(controller.Colour)),
                Property(flat, "m_fog.colorSecondary", PropertyValue.FromInt(controller.Secondary)),
                Property(flat, "m_fog.start", PropertyValue.FromFloat(controller.Start)),
                Property(flat, "m_fog.end", PropertyValue.FromFloat(controller.End)),
                Property(flat, "m_fog.maxdensity", PropertyValue.FromFloat(0f)),
                Property(flat, "m_fog.farz", PropertyValue.FromFloat(controller.FarZ)),
                Property(flat, "m_fog.colorPrimaryLerpTo", PropertyValue.FromInt(controller.ColourLerpTo)),
                Property(flat, "m_fog.startLerpTo", PropertyValue.FromFloat(controller.StartLerpTo)),
                Property(flat, "m_fog.endLerpTo", PropertyValue.FromFloat(controller.EndLerpTo)),
                Property(flat, "m_fog.lerptime", PropertyValue.FromFloat(controller.LerpTime)),
                Property(flat, "m_fog.duration", PropertyValue.FromFloat(controller.Duration)),
            ]));
        }

        foreach (Camera camera in cameras ?? [])
        {
            entered.Add(new DecodedEntity(camera.Index, CameraClass, Serial, EntityUpdateType.Enter,
            [
                Property(lens, "m_FOV", PropertyValue.FromFloat(90f)),
                Property(lens, "m_bActive", PropertyValue.FromInt(camera.Active)),
                Property(lens, "m_bFogEnable", PropertyValue.FromInt(camera.FogOn)),
                Property(lens, "m_FogColor", PropertyValue.FromInt(Azure)),
                Property(lens, "m_flFogStart", PropertyValue.FromFloat(50f)),
                Property(lens, "m_flFogEnd", PropertyValue.FromFloat(500f)),
                Property(lens, "m_flFogMaxDensity", PropertyValue.FromFloat(camera.MaxDensity)),
                Property(lens, "m_bFogRadial", PropertyValue.FromInt(camera.Radial)),
            ]));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticPlayer.ServerInfo(Interval, sourceTv: false)),
            SyntheticDemo.DataTables(schema),
            Entities(decoder, 1, null, entered, new NetTickMessage(640, 0, 0)),
        ];

        int last = 1;
        List<DecodedEntity> leaving = [];
        foreach (Camera camera in cameras ?? [])
        {
            if (camera.Leaves)
            {
                leaving.Add(new DecodedEntity(camera.Index, CameraClass, Serial, EntityUpdateType.Leave, []));
            }
        }

        if (leaving.Count > 0)
        {
            commands.Add(Entities(decoder, 2, last, leaving));
            last = 2;
        }

        if (change is { } changed)
        {
            List<DecodedProperty> delta = [Handle(player, changed.Index)];
            if (skyArea is { } later)
            {
                delta.Add(Property(player, "m_skybox3d.area", PropertyValue.FromInt(later.Changed)));
            }

            if (resendSky && sky is not null)
            {
                delta.Add(Property(player, "m_skybox3d.fog.dirPrimary", PropertyValue.FromVector(sky.Direction.X, sky.Direction.Y, sky.Direction.Z)));
            }

            commands.Add(Entities(
                decoder, changed.Tick, last,
                [recreated
                    ? new DecodedEntity(PlayerIndex, PlayerClass, Serial + 1, EntityUpdateType.Enter, delta)
                    : new DecodedEntity(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Delta, delta)]));
        }

        // A last packet past every tick read, so `dem_stop` comes after them.
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 20));
        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    public static DemoCommand Entities(
        EntityDecoder decoder, int tick, int? deltaFrom, List<DecodedEntity> entities, params INetMessage[] before)
    {
        byte[] body = decoder.EncodeEntities(entities, [], isDelta: deltaFrom is not null, 0, out int bits);
        return SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            tick,
            [
                .. before,
                new PacketEntitiesMessage(
                    MaxEntries: 256,
                    IsDelta: deltaFrom is not null,
                    DeltaFromTick: deltaFrom,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body),
            ]);
    }

    /// <summary>`m_PlayerFog.m_hCtrl`: the slot in the low eleven bits, the serial above; none sends the invalid value.</summary>
    public static DecodedProperty Handle(IReadOnlyList<FlatProperty> player, int? index) =>
        Property(player, "m_PlayerFog.m_hCtrl", PropertyValue.FromInt(index is { } slot ? slot | (Serial << EdictBits) : (1 << 21) - 1));

    public static SendProperty Int(string name, int bits) =>
        new(SendPropType.Int, name, Unsigned, string.Empty, 0f, 0f, bits, 0);

    public static SendProperty NoScale(string name) => new(SendPropType.Float, name, NoScaleFlag, string.Empty, 0f, 0f, 0, 0);

    public static DecodedProperty Property(IReadOnlyList<FlatProperty> flat, string name, PropertyValue value)
    {
        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal))
            {
                return new DecodedProperty(index, flat[index], value);
            }
        }

        throw new InvalidOperationException($"the fixture schema declares no {name}");
    }
}

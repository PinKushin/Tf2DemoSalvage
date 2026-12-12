using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The local player's view fog as the client runs it on the host (D283 group B): `C_BasePlayer::OnDataChanged` calls
/// `FogControllerChanged( updateType == DATA_UPDATE_CREATED )` when `m_PlayerFog.m_hCtrl` differs from the handle
/// `OnPreDataChanged` saved (`c_baseplayer.cpp:799`, `:1051-1056`); `Simulate` runs `UpdateFogController` each frame
/// (`:2174-2180`), which fades the old colour, start and end into the new controller's over its `duration` from the
/// change's `curtime` (`UpdateFogBlend`, `:2840-2873`); and the draw lerps toward the `*LerpTo` values while `lerptime`
/// is ahead of `curtime` (`GetFogColorTransition`, `GetFogStart`, `GetFogEnd`, `viewrender.cpp:1503-1631`).
/// </summary>
/// <remarks>
/// One tick a frame at 1/64 s, so every clock reads exactly. The first packet's `net_Tick` 640 slams the client tick, so
/// the frame reading it draws at `curtime` 10.
/// </remarks>
public sealed class PlayerFogConformanceTests
{
    private const float Interval = 1f / 64f;

    private const int PlayerIndex = 1;

    private const int ControllerA = 100;

    private const int ControllerB = 101;

    private const int Serial = 5;

    private const int PlayerClass = 0;

    private const int ControllerClass = 1;

    private const int Unsigned = 1 << 0;

    private const int NoScaleFlag = 1 << 2;

    /// <summary>`MAX_EDICT_BITS`.</summary>
    private const int EdictBits = 11;

    /// <summary>Red 200, green 100, blue 0, red in the low byte.</summary>
    private const int Amber = 200 | (100 << 8);

    /// <summary>Red 0, green 100, blue 200.</summary>
    private const int Azure = (100 << 8) | (200 << 16);

    /// <summary>A controller's `m_fog` as sent.</summary>
    private sealed record Controller(
        int Index, int Colour, float Start, float End, float Duration = 0f, int Enable = 1, float StartLerpTo = 0f,
        float EndLerpTo = 0f, int ColourLerpTo = 0, float LerpTime = 0f, int Blend = 0, int Secondary = 0,
        (float X, float Y, float Z) Direction = default);

    private static readonly Controller A = new(ControllerA, Amber, 100f, 1100f);

    /// <summary>A second controller whose fade takes four ticks.</summary>
    private static readonly Controller B = new(ControllerB, Azure, 1000f, 3000f, Duration: 4 * Interval);

    /// <summary>
    /// A handle change on a delta fades from what was drawn to the new controller over its duration on the host's clock:
    /// the frame reading it draws the old values (`flScale` 0), each frame after a quarter more, the fourth the new
    /// controller's slammed. The colour is a `color32`, so each blend truncates to a byte (`SetR`).
    /// </summary>
    [Test]
    public void RunFrame_AHandleChangeOnADelta_FadesOverTheNewControllersDuration()
    {
        using DemoHost host = Host(Demo([A, B], ControllerA, (3, ControllerB)));

        Dictionary<int, SceneFog?> drawn = Play(host, 8);

        (drawn[3], drawn[4], drawn[5], drawn[6], drawn[7]).ShouldBe((
            Fog(100f, 1100f, 200, 100, 0),
            Fog(325f, 1575f, 150, 100, 50),
            Fog(550f, 2050f, 100, 100, 100),
            Fog(775f, 2525f, 50, 100, 150),
            Fog(1000f, 3000f, 0, 100, 200)));
    }

    /// <summary>
    /// The player's creation snaps (`bSnap`, `m_flTransitionTime = -1`): the first frame draws the controller's own values,
    /// not a fade from the zeroed `m_CurrentFog` a new entity starts with (`C_BaseEntity::operator new` clears it), which
    /// even a controller with a duration would otherwise give.
    /// </summary>
    [Test]
    public void RunFrame_ThePlayersCreation_SnapsToTheController()
    {
        using DemoHost host = Host(Demo([B], ControllerB, null));

        Play(host, 3)[1].ShouldBe(Fog(1000f, 3000f, 0, 100, 200));
    }

    /// <summary>
    /// With no controller the handle names, `UpdateFogController` sets `enable` false and the view draws none
    /// (`c_baseplayer.cpp:2824-2832`, `GetFogEnable`), however many controllers the map has. The same demo with the handle
    /// is the control.
    /// </summary>
    [TestCase(null, false)]
    [TestCase(ControllerA, true)]
    public void RunFrame_AHandleNamingNoController_DrawsNoFog(int? handle, bool fogged)
    {
        using DemoHost host = Host(Demo([A], handle, null));

        (Play(host, 3)[2] is not null).ShouldBe(fogged);
    }

    /// <summary>
    /// The draw lerps toward `startLerpTo` while `lerptime > curtime` and the colour toward `colorPrimaryLerpTo` while
    /// `lerptime >= curtime`, by `1 - (lerptime - curtime) / duration`. Lerp time 10.0625, duration 0.125: at 10 the
    /// percent is a half, at 10.015625 five eighths; at 10.0625 the start is back to `start` while the colour reaches the
    /// target; past it both are the controller's own. The end equals its target and never moves.
    /// </summary>
    [Test]
    public void RunFrame_ALerpTimeAhead_LerpsTheDrawnStartAndColour()
    {
        Controller lerping = A with
        {
            Duration = 8 * Interval, StartLerpTo = 900f, EndLerpTo = 1100f, ColourLerpTo = Azure, LerpTime = 10.0625f,
        };
        using DemoHost host = Host(Demo([lerping], ControllerA, null));

        Dictionary<int, SceneFog?> drawn = Play(host, 7);

        (drawn[1], drawn[2], drawn[5], drawn[6]).ShouldBe((
            Fog(500f, 1100f, 100f, 100f, 100f),
            Fog(600f, 1100f, 75f, 100f, 125f),
            Fog(100f, 1100f, 0f, 100f, 200f),
            Fog(100f, 1100f, 200f, 100f, 0f)));
    }

    /// <summary>
    /// `blend` mixes the two colours by the eye's angle to the normalised `dirPrimary`: no view sets the local player's
    /// angles here, so his forward is +X, and a direction of (-2, 0, 0) normalises to -X, a blend factor of 0, the
    /// secondary colour. Unnormalised it would be -0.5 and draw red at -100.
    /// </summary>
    [Test]
    public void RunFrame_ABlendingController_MixesByTheEyesAngle()
    {
        Controller blending = A with { Blend = 1, Secondary = Azure, Direction = (-2f, 0f, 0f) };
        using DemoHost host = Host(Demo([blending], ControllerA, null));

        Play(host, 3)[2].ShouldBe(Fog(100f, 1100f, 0f, 100f, 200f));
    }

    private static SceneFog Fog(float start, float end, float red, float green, float blue) =>
        new(start, end, red * (1f / 255f), green * (1f / 255f), blue * (1f / 255f), 0f);

    /// <summary>The drawn fog of each frame, by its playback tick.</summary>
    private static Dictionary<int, SceneFog?> Play(DemoHost host, int lastTick)
    {
        Dictionary<int, SceneFog?> drawn = [];
        while (!host.Stopped && host.PlaybackTick < lastTick)
        {
            // The host's own interval, so the frame before `svc_ServerInfo` leaves no remainder.
            host.RunFrame(host.IntervalPerTick);
            drawn[host.PlaybackTick] = host.WorldFog;
        }

        return drawn;
    }

    private static DemoHost Host(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        return new DemoHost(
            commands,
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 64f),
            _ => new ClientEntityList(_ => false));
    }

    /// <summary>
    /// A point-of-view demo whose player (entity 1, the local player) enters at tick 1 naming <paramref name="first"/>
    /// beside <paramref name="controllers"/>, and optionally names another on a delta.
    /// </summary>
    private static byte[] Demo(Controller[] controllers, int? first, (int Tick, int Index)? change)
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
                new SendTable("DT_Local", NeedsDecoder: true, [Int("m_PlayerFog.m_hCtrl", 21)]),
                new SendTable("DT_TFPlayer", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "localdata", 0, "DT_Local", 0f, 0f, 0, 0),
                ]),
            ],
            [
                new ServerClass(PlayerClass, "CTFPlayer", "DT_TFPlayer"),
                new ServerClass(ControllerClass, "CFogController", "DT_FogController"),
            ]);

        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> player = decoder.FlattenedFor(PlayerClass);
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ControllerClass);

        List<DecodedEntity> entered = [new(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Enter, [Handle(player, first)])];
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
                Property(flat, "m_fog.colorPrimaryLerpTo", PropertyValue.FromInt(controller.ColourLerpTo)),
                Property(flat, "m_fog.startLerpTo", PropertyValue.FromFloat(controller.StartLerpTo)),
                Property(flat, "m_fog.endLerpTo", PropertyValue.FromFloat(controller.EndLerpTo)),
                Property(flat, "m_fog.lerptime", PropertyValue.FromFloat(controller.LerpTime)),
                Property(flat, "m_fog.duration", PropertyValue.FromFloat(controller.Duration)),
            ]));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticPlayer.ServerInfo(Interval, sourceTv: false)),
            SyntheticDemo.DataTables(schema),
            Entities(decoder, 1, null, entered, new NetTickMessage(640, 0, 0)),
        ];

        if (change is { } changed)
        {
            commands.Add(Entities(
                decoder, changed.Tick, 1,
                [new DecodedEntity(PlayerIndex, PlayerClass, Serial, EntityUpdateType.Delta, [Handle(player, changed.Index)])]));
        }

        // A last packet past every tick read, so `dem_stop` comes after them.
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 20));
        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    private static DemoCommand Entities(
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
    private static DecodedProperty Handle(IReadOnlyList<FlatProperty> player, int? index) =>
        Property(player, "m_PlayerFog.m_hCtrl", PropertyValue.FromInt(index is { } slot ? slot | (Serial << EdictBits) : (1 << 21) - 1));

    private static SendProperty Int(string name, int bits) =>
        new(SendPropType.Int, name, Unsigned, string.Empty, 0f, 0f, bits, 0);

    private static SendProperty NoScale(string name) => new(SendPropType.Float, name, NoScaleFlag, string.Empty, 0f, 0f, 0, 0);

    private static DecodedProperty Property(IReadOnlyList<FlatProperty> flat, string name, PropertyValue value)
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

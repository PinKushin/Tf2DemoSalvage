using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CTEEffectDispatch` as `C_TEEffectDispatch` receives its `DT_EffectData` (`effect_dispatch_data.cpp:36`) (B415).</summary>
public sealed class EffectDispatchFeedConformanceTests
{
    [Test]
    public void Record_NothingSent_IsZeroThroughEachProxy()
    {
        // An unsent field is a zero the server left out, received through its proxy — not `CEffectData`'s
        // constructor. `RecvProxy_EntIndex(0)` is the world (`effect_dispatch_data.cpp:31`), which TF's
        // `ImpactCallback` needs non-null (`tf_fx_impacts.cpp:32`) or no world bullet hole would draw; and
        // `RecvProxy_ShortSubOne(0)` is −1.
        EffectDispatchFeed feed = new();

        feed.Record(EffectDispatchFeed.EventClassName, Effect(), 3).ShouldBeTrue();

        SceneEffectDispatch dispatch = feed.All[0];

        dispatch.Scale.ShouldBe(0f);
        dispatch.Entity.ShouldBe(0);
        dispatch.SurfaceProp.ShouldBe(-1);
    }

    [TestCase(1, 0)]
    [TestCase(0, -1)]
    [TestCase(30, 29)]
    public void Record_ASurfaceProp_IsTheSentValueLessOneAsAShort(int sent, int expected)
    {
        // `RecvProxy_ShortSubOne` (`recvproxy.cpp:33`): `*(short *)pOut = m_Int - 1`.
        EffectDispatchFeed feed = new();

        feed.Record(EffectDispatchFeed.EventClassName, Effect(Int("m_nSurfaceProp", sent)), 1);

        feed.All[0].SurfaceProp.ShouldBe(expected);
    }

    [Test]
    public void Record_AnImpact_ReadsItsNameOriginStartAndEntity()
    {
        EffectDispatchFeed feed = new();

        feed.Record(
            EffectDispatchFeed.EventClassName,
            Effect(
                Int("m_iEffectName", 4),
                Float("m_vOrigin[0]", 1f), Float("m_vOrigin[1]", 2f), Float("m_vOrigin[2]", 3f),
                Float("m_vStart[0]", 4f), Float("m_vStart[1]", 5f), Float("m_vStart[2]", 6f),
                Int("entindex", 0)),
            7);

        SceneEffectDispatch dispatch = feed.All[0];

        dispatch.Name.ShouldBe(4);
        dispatch.Origin.ShouldBe((1f, 2f, 3f));
        dispatch.Start.ShouldBe((4f, 5f, 6f));
        dispatch.Entity.ShouldBe(0, "the world");
    }

    [Test]
    public void Record_CustomColoursAndControlPointOne_AreReadWithTheirFlags()
    {
        // `ParticleEffectCallback` reads both only behind their flags (`c_particle_system.cpp:247`, `:253`).
        EffectDispatchFeed feed = new();

        feed.Record(
            EffectDispatchFeed.EventClassName,
            Effect(
                Int("m_bCustomColors", 1),
                Vector("m_CustomColors.m_vecColor1", (1f, 0.5f, 0f)),
                Vector("m_CustomColors.m_vecColor2", (0f, 0.25f, 1f)),
                Int("m_bControlPoint1", 1),
                Float("m_ControlPoint1.m_vecOffset[0]", 10f),
                Float("m_ControlPoint1.m_vecOffset[1]", 20f),
                Float("m_ControlPoint1.m_vecOffset[2]", 30f)),
            2);

        SceneEffectDispatch dispatch = feed.All[0];

        dispatch.CustomColours.ShouldBeTrue();
        dispatch.ColourOne.ShouldBe((1f, 0.5f, 0f));
        dispatch.ColourTwo.ShouldBe((0f, 0.25f, 1f));
        dispatch.HasControlPoint1.ShouldBeTrue();
        dispatch.ControlPoint1.ShouldBe((10f, 20f, 30f));
    }

    [Test]
    public void Record_EveryRemainingField_IsReadIntoItsOwnSlot()
    {
        // `DT_EffectData` (`effect_dispatch_data.cpp:36`): each field lands where `CEffectData` keeps it, and a name
        // the table does not declare is ignored.
        EffectDispatchFeed feed = new();

        feed.Record(
            EffectDispatchFeed.EventClassName,
            Effect(
                Vector("m_vNormal", (0f, 0f, 1f)),
                Vector("m_vAngles", (10f, 20f, 30f)),
                Int("m_fFlags", 5),
                Float("m_flScale", 2.5f),
                Int("m_nAttachmentIndex", 3),
                Int("m_nMaterial", 7),
                Int("m_nDamageType", 64),
                Int("m_nHitBox", 9),
                Int("entindex", 12),
                Int("m_nColor", 2),
                Int("m_nNotAField", 99)),
            4);

        SceneEffectDispatch dispatch = feed.All[0];

        dispatch.Tick.ShouldBe(4);
        dispatch.Normal.ShouldBe((0f, 0f, 1f));
        dispatch.Angles.ShouldBe((10f, 20f, 30f));
        dispatch.Flags.ShouldBe(5);
        dispatch.Scale.ShouldBe(2.5f);
        dispatch.Attachment.ShouldBe(3);
        dispatch.Material.ShouldBe(7);
        dispatch.DamageType.ShouldBe(64);
        dispatch.HitBox.ShouldBe(9);
        dispatch.Entity.ShouldBe(12);
        dispatch.Colour.ShouldBe(2);
    }

    [Test]
    public void Record_AShakeRopes_ReadsItsMagnitudeAndRadius()
    {
        // `ShakeRopesCallback` reads `m_flMagnitude` and `m_flRadius` (`c_rope.cpp:858-860`); both are in
        // `DT_EffectData` (`effect_dispatch_data.cpp:49`, `:62`), and unsent they are zero (B478).
        EffectDispatchFeed feed = new();

        feed.Record(EffectDispatchFeed.EventClassName, Effect(Float("m_flMagnitude", 25f), Float("m_flRadius", 300f)), 2);
        feed.Record(EffectDispatchFeed.EventClassName, Effect(), 3);

        (feed.All[0].Magnitude, feed.All[0].Radius).ShouldBe((25f, 300f));
        (feed.All[1].Magnitude, feed.All[1].Radius).ShouldBe((0f, 0f));
    }

    [Test]
    public void Record_AnotherClass_IsNotADispatch()
    {
        new EffectDispatchFeed().Record("CTETFBlood", Effect(), 1).ShouldBeFalse();
    }

    // When an entity's dispatched particle effect stops — Valve's two messages and the owner's deletion, not a window:
    // particle_parse.cpp:500-519  StopParticleEffects( pEntity ) → DispatchEffect( "ParticleEffectStop", data )
    // c_particle_system.cpp:269   ParticleEffectStopCallback: pEnt->ParticleProp()->StopEmission()   — every effect it owns
    // c_particle_system.cpp:193   ParticleEffectCallback, PARTICLE_DISPATCH_RESET_PARTICLES: StopEmission() before Create
    private const int ParticleEffect = 1;
    private const int ParticleEffectStop = 2;

    [Test]
    public void Stops_AStopOnTheSameEntity_StopsItThere()
    {
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1), (300, ParticleEffectStop, 8, 1), (500, ParticleEffectStop, 7, 1));

        feed.Stops[0].ShouldBe(500, "the stop on another entity is not its own");
    }

    [Test]
    public void Stops_ALaterResetDispatchOnTheSameEntity_StopsTheEarlierOne()
    {
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1), (200, ParticleEffect, 7, 3));

        feed.Stops[0].ShouldBe(200);
        feed.Stops[1].ShouldBeNull("the reset stops what came before it, not itself");
    }

    [Test]
    public void Stops_AnEffectFromNoEntity_IsNeverStopped()
    {
        // `CNewParticleEffect::Create( NULL, … )`: nobody's to stop.
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 0), (200, ParticleEffectStop, 7, 1));

        feed.Stops[0].ShouldBeNull();
    }

    [Test]
    public void Stops_ADispatchAfterAStop_IsNotStoppedByIt()
    {
        EffectDispatchFeed feed = Fed((100, ParticleEffectStop, 7, 1), (200, ParticleEffect, 7, 1));

        feed.Stops[1].ShouldBeNull();
    }

    [Test]
    public void Stops_TwoStops_TheFirstStopsIt()
    {
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1), (300, ParticleEffectStop, 7, 1), (400, ParticleEffectStop, 7, 1));

        feed.Stops[0].ShouldBe(300);
    }

    [Test]
    public void Stops_AResetWithoutFromEntity_StopsNothing()
    {
        // `PARTICLE_DISPATCH_RESET_PARTICLES` is read only inside the FROM_ENTITY branch (c_particle_system.cpp:189-196).
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1), (200, ParticleEffect, 7, 2));

        feed.Stops[0].ShouldBeNull();
    }

    [Test]
    public void Stops_AStopOnTheSameTickAfterIt_StopsItAtThatTick()
    {
        // Effects fire in order within a tick: a stop sent after the effect, on its tick, stops it there.
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1), (100, ParticleEffectStop, 7, 1));

        feed.Stops[0].ShouldBe(100);
    }

    [Test]
    public void StopEmission_TheOwnerDeletedBeforeAStopToItsIndex_EndsAtTheDelete()
    {
        // The owner deleted ends it, and its index used again is another entity: a stop sent after belongs to the new one.
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1));

        feed.StopEmission(7, 250);
        Feed(feed, 400, ParticleEffectStop, 7, 1);

        feed.Stops[0].ShouldBe(250);
    }

    [Test]
    public void StopEmission_AfterAStop_LeavesItAtTheStop()
    {
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1), (200, ParticleEffectStop, 7, 1));

        feed.StopEmission(7, 250);

        feed.Stops[0].ShouldBe(200);
    }

    /// <remarks>An unplaced effect's update stops every effect of its name (`particle_property.cpp:608-617`), a dispatch's of that frame too.</remarks>
    [Test]
    public void Stops_ADispatchInTheFrameOfAnUnplacedEffectOfItsName_IsStoppedByItsUpdate()
    {
        EffectDispatchFeed feed = Fed();
        feed.ParticleNames.Apply([new StringTableEntry(0, "steam", [])]);

        feed.Orphan(7, "Steam", 100, updates: true);
        Feed(feed, 100, ParticleEffect, 8, 1);
        Feed(feed, 100, ParticleEffect, 7, 1);
        feed.ForgetOrphans();
        Feed(feed, 100, ParticleEffect, 7, 1);

        feed.Stops.ShouldBe([null, 100, null]);
    }

    [Test]
    public void StopEmission_AnotherEntity_StopsNothingOfThisOne()
    {
        EffectDispatchFeed feed = Fed((100, ParticleEffect, 7, 1));

        feed.StopEmission(8, 250);
        feed.Stops[0].ShouldBeNull("the control: entity 8 owns nothing");

        feed.StopEmission(7, 260);
        feed.Stops[0].ShouldBe(260);
    }

    /// <remarks>
    /// D283: `ImpactCallback` reads the struck entity as the dispatch fires (`tf_fx_impacts.cpp:30-49`), so the host stamps
    /// what it read then, with its frame. Only an `"Impact"` on an entity is stamped; the world, another effect and an index
    /// the client holds nothing at are not, and the last is the callback's `if ( !pEntity ) return` (`:32`).
    /// </remarks>
    [TestCase("Impact", Struck, 3, TestName = "Record_AnImpactOnAnEntity_StampsTheStruckEntity")]
    [TestCase("Impact", 0, null, TestName = "Record_AnImpactOnTheWorld_StampsNothing")]
    [TestCase("Impact", Struck + 1, null, TestName = "Record_AnImpactOnAnIndexTheClientHoldsNothingAt_StampsNothing")]
    [TestCase("ParticleEffect", Struck, null, TestName = "Record_AnotherEffectOnAnEntity_StampsNothing")]
    public void Record_OnTheHost_StampsTheFrameAndOnlyAnImpactsStruckEntity(string effect, int entity, int? team)
    {
        EffectDispatchFeed feed = new();
        feed.Names.Apply([new StringTableEntry(1, "Impact", []), new StringTableEntry(2, "ParticleEffect", [])]);
        ClientEntity struck = new(Struck) { Team = 3 };

        feed.Record(
            EffectDispatchFeed.EventClassName,
            Effect(Int("m_iEffectName", effect == "Impact" ? 1 : 2), Int("entindex", entity)),
            40,
            frameTick: 42,
            entity: index => index == Struck ? struck : null);

        feed.All[0].FrameTick.ShouldBe(42);
        feed.All[0].Struck.ShouldBe(team is { } t ? new StruckEntity(t, null) : null);
    }

    [Test]
    public void Record_OffTheHost_StampsNoFrameAndNoStruckEntity()
    {
        EffectDispatchFeed feed = new();
        feed.Names.Apply([new StringTableEntry(1, "Impact", [])]);

        feed.Record(EffectDispatchFeed.EventClassName, Effect(Int("m_iEffectName", 1), Int("entindex", Struck)), 40);

        feed.All[0].FrameTick.ShouldBeNull();
        feed.All[0].Struck.ShouldBeNull();
    }

    /// <remarks>
    /// `ImpactCallback` asks `GetDisguiseTeam()` only of a player `InCond( TF_COND_DISGUISED )` (`tf_fx_impacts.cpp:44-48`).
    /// </remarks>
    [TestCase(true, true, 2, TestName = "Of_ADisguisedPlayer_CarriesHisDisguiseTeam")]
    [TestCase(true, false, null, TestName = "Of_AnUndisguisedPlayer_CarriesNoDisguiseTeam")]
    [TestCase(false, true, null, TestName = "Of_ANonPlayerWithTheBitSet_CarriesNoDisguiseTeam")]
    public void Of_AStruckEntity_CarriesItsTeamAndADisguisedPlayersDisguise(bool player, bool disguised, int? expected)
    {
        ClientEntity struck = new(Struck)
        {
            Team = 3,
            DisguiseTeam = 2,
            Conditions = new PlayerConditions(disguised ? 1 << PlayerConditions.Disguised : 0, 0, 0, 0, 0),
        };
        struck.IsPlayer = player;

        StruckEntity.Of(struck).ShouldBe(new StruckEntity(3, expected));
    }

    [Test]
    public void Of_NoEntity_IsNull() => StruckEntity.Of(null).ShouldBeNull();

    private const int Struck = 5;

    private static EffectDispatchFeed Fed(params (int Tick, int Name, int Entity, int Flags)[] dispatches)
    {
        EffectDispatchFeed feed = new();
        feed.Names.Apply([new StringTableEntry(ParticleEffect, "ParticleEffect", []), new StringTableEntry(ParticleEffectStop, "ParticleEffectStop", [])]);

        foreach ((int tick, int name, int entity, int flags) in dispatches)
        {
            Feed(feed, tick, name, entity, flags);
        }

        return feed;
    }

    private static void Feed(EffectDispatchFeed feed, int tick, int name, int entity, int flags) =>
        feed.Record(EffectDispatchFeed.EventClassName, Effect(Int("m_iEffectName", name), Int("m_fFlags", flags), Int("entindex", entity)), tick);

    private static DecodedTempEntity Effect(params DecodedProperty[] properties) =>
        new(ClassId: 150, DelaySeconds: 0f, Properties: properties);

    private static DecodedProperty Int(string name, int value) =>
        Declared(name, SendPropType.Int, PropertyValue.FromInt(value));

    private static DecodedProperty Float(string name, float value) =>
        Declared(name, SendPropType.Float, PropertyValue.FromFloat(value));

    private static DecodedProperty Vector(string name, (float X, float Y, float Z) value) =>
        Declared(name, SendPropType.Vector, PropertyValue.FromVector(value.X, value.Y, value.Z));

    private static DecodedProperty Declared(string name, SendPropType type, PropertyValue value) =>
        new(
            Index: 0,
            Definition: new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_EffectData", null),
            Value: value);
}

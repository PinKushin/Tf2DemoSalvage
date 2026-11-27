using System;
using System.Linq;

using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// <c>m_flSimulationTime</c>, which is a tick offset rather than a time.
/// </summary>
/// <remarks>
/// **The value on the wire is eight bits and means nothing without the tick it arrived on.**
/// <c>server/baseentity.cpp:265</c>:
///
/// <code>
/// SendPropInt( SENDINFO(m_flSimulationTime), SIMULATION_TIME_WINDOW_BITS,
///              SPROP_UNSIGNED|SPROP_CHANGES_OFTEN|SPROP_ENCODED_AGAINST_TICKCOUNT,
///              SendProxy_SimulationTime ),
/// </code>
///
/// with the proxy (<c>baseentity.cpp:132</c>) sending the offset from a per-entity base:
///
/// <code>
/// int ticknumber = TIME_TO_TICKS( pEntity->m_flSimulationTime );
/// int tickbase = gpGlobals->GetNetworkBase( gpGlobals->tickcount, pEntity->entindex() );
/// int addt = 0;
/// if ( ticknumber >= tickbase ) addt = ( ticknumber - tickbase ) &amp; 0xff;
/// </code>
///
/// and the client (<c>c_baseentity.cpp:344</c>) inverting it, then RE-CENTRING the result within
/// ±127 ticks of now — which is what makes an eight-bit field able to name a tick at all.
///
/// **The base is per-entity on purpose.** <c>GetNetworkBase</c> (<c>globalvars_base.h:95</c>) is
/// <c>100 * floor( (tick − entindex % 32) / 100 )</c>, and Valve's comment beside
/// <c>nTimestampRandomizeWindow</c> says why: it "prevents them from getting lockstepped", spreading
/// the moment when every entity's offset wraps at once. An implementation that used a plain
/// <c>tick / 100</c> would agree for entity 0 and drift for the other 31 residues — which is a
/// difference no synthetic single-entity fixture would catch, so the cases below vary the index.
///
/// **Why this matters here at all**: the engine timestamps an entity's interpolation history with
/// this value, not with the tick the packet arrived on
/// (<c>C_BaseEntity::GetLastChangeTime</c>, <c>c_baseentity.cpp</c>), and this project stamps every
/// keyframe with the packet tick. Whether that is a divergence is a question about real demos, and
/// answering it needs this arithmetic first (B273).
/// </remarks>
public sealed class SimulationTimeConformanceTests
{
    [Test]
    public void NetworkBase_ForEntityZero_IsTheHundredTickBoundaryBelow()
    {
        EntityState.NetworkBase(tick: 1234, entityIndex: 0).ShouldBe(1200);
    }

    /// <remarks>
    /// **The entity index shifts the boundary, which is the whole point of the randomisation.**
    /// Entity 33 has residue 1, so the division is of 1233 rather than 1234 — the same answer here,
    /// and the case below is where it is not.
    /// </remarks>
    [Test]
    public void NetworkBase_JustAfterABoundary_ShiftsWithTheEntityIndex()
    {
        // Tick 1201, entity 0: floor(1201/100)*100 = 1200.
        EntityState.NetworkBase(tick: 1201, entityIndex: 0).ShouldBe(1200);

        // Entity 5 has residue 5, so it divides 1196 and lands a whole base EARLIER.
        EntityState.NetworkBase(tick: 1201, entityIndex: 5).ShouldBe(1100);
    }

    /// <remarks>
    /// The window is 32, so entity 32 behaves as entity 0 does — asserted because a modulus written
    /// against the wrong constant (256, or the entity count) is invisible at low indices.
    /// </remarks>
    [Test]
    public void NetworkBase_ForEntity32_MatchesEntityZero()
    {
        EntityState.NetworkBase(tick: 1201, entityIndex: 32)
            .ShouldBe(EntityState.NetworkBase(tick: 1201, entityIndex: 0));
    }

    [Test]
    public void SimulationTick_ForAnEntitySimulatingOnThePacketTick_IsThePacketTick()
    {
        // The ordinary case, and the one that decides whether this project's keyframe stamping
        // diverges at all: an entity that simulated this tick sends the offset that decodes to it.
        Round(tick: 1234, entityIndex: 7, simulated: 1234).ShouldBe(1234);
    }

    [Test]
    public void SimulationTick_ForAnEntityThatSimulatedEarlier_IsTheEarlierTick()
    {
        Round(tick: 1234, entityIndex: 7, simulated: 1230).ShouldBe(1230);
    }

    /// <remarks>
    /// **Across a base boundary**, where the offset wraps and the re-centring has to undo it. An
    /// implementation without the <c>while</c> loops answers 256 ticks out — six seconds, which is
    /// not subtle, but only for entities whose base is on the far side of the boundary.
    /// </remarks>
    [Test]
    public void SimulationTick_AcrossABaseBoundary_IsStillTheSimulatedTick()
    {
        Round(tick: 1301, entityIndex: 3, simulated: 1298).ShouldBe(1298);
    }

    /// <remarks>
    /// Every entity index in the randomisation window, at a tick chosen to sit just past a boundary
    /// so the residues straddle it. This is the control against a `tick / 100` that agrees for
    /// entity 0: without the residue, half of these come back a hundred ticks wrong.
    /// </remarks>
    [Test]
    public void SimulationTick_ForEveryEntityInTheWindow_RoundTrips()
    {
        for (int entity = 0; entity < 64; entity++)
        {
            Round(tick: 1305, entityIndex: entity, simulated: 1303).ShouldBe(
                1303, $"entity {entity} must decode to the tick it simulated on");
        }
    }

    /// <remarks>
    /// **<c>m_flAnimTime</c> is the same encoding on a different table**, and the client's proxy is
    /// byte-identical to the simulation one — <c>RecvProxy_AnimTime</c>
    /// (<c>c_baseentity.cpp:316</c>) against <c>RecvProxy_SimulationTime</c>
    /// (<c>:344</c>). Only the SEND guards differ, and a decoder never runs those:
    /// <c>SendProxy_AnimTime</c> encodes when <c>ticknumber >= tickbase - 100</c> where the
    /// simulation one wants <c>>= tickbase</c>.
    ///
    /// **It lives in its own table**, <c>DT_AnimTimeMustBeFirst</c>, named for the ordering the
    /// engine needs — and confirmed against a real demo rather than assumed, since three other
    /// tables also declare an <c>m_flAnimTime</c>: the flattened <c>CObjectSentrygun</c> on the
    /// 2013 foundry recording carries <c>DT_AnimTimeMustBeFirst.m_flAnimTime</c>.
    /// </remarks>
    [Test]
    public void AnimationTick_ForAnEntityAnimatingEarlier_IsTheEarlierTick()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");

        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set(
            "DT_AnimTimeMustBeFirst.m_flAnimTime",
            PropertyValue.FromInt((1230 - tickbase) & 0xff));

        state.NoteTickEncodedTimes(1234);

        state.AnimatedAtTick.ShouldBe(1230);
    }

    /// <remarks>
    /// **The control that keeps the two apart.** They share a decode and are read from different
    /// tables, so an implementation that keyed both off one property would pass every case above —
    /// this is the one where the two values differ and each must come back as itself.
    /// </remarks>
    [Test]
    public void AnimationAndSimulationTicks_WhenTheyDiffer_AreEachTheirOwn()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");

        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set(
            "DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1234 - tickbase) & 0xff));
        state.Set(
            "DT_AnimTimeMustBeFirst.m_flAnimTime", PropertyValue.FromInt((1226 - tickbase) & 0xff));

        state.NoteTickEncodedTimes(1234);

        state.SimulatedAtTick.ShouldBe(1234);
        state.AnimatedAtTick.ShouldBe(1226);
    }

    /// <remarks>
    /// An entity that sends one and not the other is ordinary — a resting prop simulates without
    /// animating, and a client-side-animated player sends no meaningful anim time at all
    /// (<c>SendProxy_AnimTime</c> asserts <c>!IsUsingClientSideAnimation()</c>). Null must stay
    /// null rather than falling back to the other, which would be a plausible number from the
    /// wrong clock.
    /// </remarks>
    [Test]
    public void AnimationTick_WhenOnlySimulationWasSent_StaysUnknown()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt(0));
        state.NoteTickEncodedTimes(1234);

        state.SimulatedAtTick.ShouldNotBeNull();
        state.AnimatedAtTick.ShouldBeNull();
    }

    /// <summary>
    /// **A time the update did not write keeps its decoded value** (B880 review 8): the receive proxy runs only for a
    /// property its buffer names (`RecvTable_Decode`, engine.dll x64 PE stamp `0x6AC41507`, `FUN_18018b740`), so a delta
    /// omitting <c>m_flAnimTime</c> leaves the absolute time. Entity 7's base is 1200 at tick 1234 and 1300 at 1400, so a
    /// re-decode of the retained offset 30 at 1400 gives 1330 — the control that the case can fail.
    /// </summary>
    [Test]
    public void NoteTickEncodedTimes_ADeltaOmittingTheTimeAcrossABaseChange_KeepsTheDecodedTime()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");
        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set("DT_AnimTimeMustBeFirst.m_flAnimTime", PropertyValue.FromInt((1230 - tickbase) & 0xff));
        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1234 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1234);

        EntityState.NetworkBase(tick: 1400, entityIndex: 7).ShouldNotBe(tickbase, "the control: the base changed");

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1399 - EntityState.NetworkBase(1400, 7)) & 0xff));
        state.NoteTickEncodedTimes(1400);

        state.AnimatedAtTick.ShouldBe(1230, "not written at 1400, so the time decoded at 1234 stands");
        state.SimulatedAtTick.ShouldBe(1399, "written at 1400, so decoded against 1400");
        state.SimulationBaseTick.ShouldBe(1400);
    }

    /// <summary>
    /// **A re-entry from a held baseline that omits the time keeps it** (B880 review 8): the same rule through
    /// <see cref="EntityStateTable"/>, where an entity stated <c>m_flAnimTime</c>, left, and re-entered at a later base
    /// with a wire and baseline that both omit it. A new object holds none: another serial, and the same serial in a full
    /// packet, which the engine recreates (B877) — the second is the one `EntityState.Forget` serves.
    /// </summary>
    [Test]
    public void Apply_AReEntryWhoseBuffersOmitTheAnimTime_KeepsTheDecodedTime()
    {
        foreach ((int serial, bool full, int? expected) in new[] { (91, false, (int?)1230), (92, false, null), (91, true, null) })
        {
            EntityStateTable table = new(EntityBaselines.None) { PacketTick = 1234 };
            int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

            table.Apply(new DecodedEntity(
                7, 0, 91, EntityUpdateType.Enter, [Int("DT_AnimTimeMustBeFirst", "m_flAnimTime", (1230 - tickbase) & 0xff)]));
            table.Apply(new DecodedEntity(7, 0, 0, EntityUpdateType.Leave, []));
            table.PacketTick = 1400;
            table.Apply(new DecodedEntity(7, 0, serial, EntityUpdateType.Enter, [Int("DT_BaseEntity", "m_iTeamNum", 2)]), full);

            table.TryGet(7, out EntityState? state).ShouldBeTrue();
            state.AnimatedAtTick.ShouldBe(expected, $"serial {serial}, full packet {full}");
        }
    }

    /// <summary>
    /// **The simulation half of the same rule** (B880 review 9, Fable M1): a delta writing only <c>m_flAnimTime</c> across
    /// a base change leaves <c>m_flSimulationTime</c> as decoded. Entity 7's base is 1200 at 1234 and 1300 at 1400; a
    /// re-decode of the retained offset 34 at 1400 gives 1334 — the control that the case can fail.
    /// </summary>
    [Test]
    public void NoteTickEncodedTimes_ADeltaOmittingTheSimulationTimeAcrossABaseChange_KeepsTheDecodedTime()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");
        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1234 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1234);

        state.Set("DT_AnimTimeMustBeFirst.m_flAnimTime", PropertyValue.FromInt((1398 - EntityState.NetworkBase(1400, 7)) & 0xff));
        state.NoteTickEncodedTimes(1400);

        state.SimulatedAtTick.ShouldBe(1234, "not written at 1400, so the time decoded at 1234 stands");
        state.AnimatedAtTick.ShouldBe(1398, "written at 1400, so decoded against 1400");
        state.SimulationBaseTick.ShouldBe(1400);
    }

    /// <summary>
    /// **A re-entry whose buffers omit the simulation time keeps it** (B880 review 9, Fable M1): the twin of the anim-time
    /// case. A new serial holds none; a full packet's same-serial restatement is a new object, which
    /// <see cref="EntityState.Forget"/> serves — and must clear the simulation time as well as the anim time.
    /// </summary>
    [Test]
    public void Apply_AReEntryWhoseBuffersOmitTheSimulationTime_KeepsTheDecodedTime()
    {
        foreach ((int serial, bool full, int? expected) in new[] { (91, false, (int?)1233), (92, false, null), (91, true, null) })
        {
            EntityStateTable table = new(EntityBaselines.None) { PacketTick = 1234 };
            int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

            table.Apply(new DecodedEntity(
                7, 0, 91, EntityUpdateType.Enter, [Int("DT_BaseEntity", "m_flSimulationTime", (1233 - tickbase) & 0xff)]));
            table.Apply(new DecodedEntity(7, 0, 0, EntityUpdateType.Leave, []));
            table.PacketTick = 1400;
            table.Apply(new DecodedEntity(7, 0, serial, EntityUpdateType.Enter, [Int("DT_BaseEntity", "m_iTeamNum", 2)]), full);

            table.TryGet(7, out EntityState? state).ShouldBeTrue();
            state.SimulatedAtTick.ShouldBe(expected, $"serial {serial}, full packet {full}");
            state.SimulationStampTick.ShouldBe(expected, $"serial {serial}, full packet {full}: the stamp goes with the time");
        }
    }

    /// <summary><see cref="EntityState.Forget"/> clears both times and both stamps (B880 review 9, Fable M1).</summary>
    [Test]
    public void Forget_AnEntityHoldingBothTimes_ClearsTimesAndStamps()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");
        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1234 - tickbase) & 0xff));
        state.Set("DT_AnimTimeMustBeFirst.m_flAnimTime", PropertyValue.FromInt((1230 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1234, demoTick: 34);

        state.SimulatedAtTick.ShouldBe(1234, "the control: held before the forget");
        state.AnimationStampTick.ShouldBe(30, "the control: stamped before the forget");

        state.Forget();

        state.SimulatedAtTick.ShouldBeNull();
        state.AnimatedAtTick.ShouldBeNull();
        state.SimulationStampTick.ShouldBeNull();
        state.AnimationStampTick.ShouldBeNull();
    }

    /// <summary>
    /// **The stamp is placed on the demo's axis ONCE, at the write** (B880 review 9, Fable L2, Sonnet M1). The engine
    /// compares <c>m_flSimulationTime</c> with its old value (<c>c_baseentity.cpp:2570-2590</c>); a stamp recomputed
    /// every packet as <c>demoTick - (serverTick - time)</c> moves whenever the two clocks drift — a POV packet is stamped
    /// on arrival (finding 106) — and fakes a change. Here the demo clock gains a tick on the server's between two
    /// updates: unwritten, and restated with the same value, the stamp stays; a new value restamps.
    /// </summary>
    [Test]
    public void NoteTickEncodedTimes_UnderADriftingDemoClock_StampsOnlyAChangedTime()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");
        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1230 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1234, demoTick: 34);
        state.SimulationStampTick.ShouldBe(30);

        state.NoteTickEncodedTimes(1240, demoTick: 41);
        state.SimulationStampTick.ShouldBe(30, "unwritten: kept, where recomputing gives 41 - (1240 - 1230) = 31");
        state.SimulationTimeWritten.ShouldBeFalse();

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1230 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1240, demoTick: 41);
        state.SimulationStampTick.ShouldBe(30, "restated with the same time: the engine sees no change");
        state.SimulationTimeWritten.ShouldBeTrue();

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1239 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1240, demoTick: 41);
        state.SimulatedAtTick.ShouldBe(1239);
        state.SimulationStampTick.ShouldBe(40, "a new time is stamped against the packet that carried it");
    }

    /// <summary>
    /// **An update writing only the anim time, and one writing neither** (B880 review 9, Sonnet's mutants): the simulation
    /// time and stamp stay; the base tick is every update's server tick, as <c>gpGlobals->tickcount</c> is every packet's.
    /// </summary>
    [Test]
    public void NoteTickEncodedTimes_AnUpdateWritingOneOrNeither_LeavesTheOthers()
    {
        EntityState state = new(entityIndex: 7, 0, 0, "CObjectSentrygun");
        int tickbase = EntityState.NetworkBase(tick: 1234, entityIndex: 7);

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt((1234 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1234, demoTick: 34);

        state.Set("DT_AnimTimeMustBeFirst.m_flAnimTime", PropertyValue.FromInt((1236 - tickbase) & 0xff));
        state.NoteTickEncodedTimes(1237, demoTick: 37);

        state.SimulatedAtTick.ShouldBe(1234);
        state.SimulationStampTick.ShouldBe(34);
        state.SimulationTimeWritten.ShouldBeFalse();
        state.AnimatedAtTick.ShouldBe(1236);
        state.AnimationStampTick.ShouldBe(36);
        state.AnimationTimeWritten.ShouldBeTrue();

        state.NoteTickEncodedTimes(1239, demoTick: 39);

        state.SimulationStampTick.ShouldBe(34);
        state.AnimationStampTick.ShouldBe(36);
        state.AnimationTimeWritten.ShouldBeFalse();
        state.SimulationBaseTick.ShouldBe(1239, "every update's server tick, written or not");
    }

    /// <summary>
    /// **Through the timeline: a kept time keeps its stamp and adds no latch** (B880 review 9, Fable M1, Sonnet M1). A still
    /// prop states its time 4998 at server tick 5000 (demo 100), then three updates omit it while the demo clock drifts a
    /// tick from the server's; the fourth states 5029 at 5030 (demo 131). The engine latches the first and the last
    /// (<c>c_baseentity.cpp:2570-2590</c>: nothing moved, the time changed only there), stamped with the time itself —
    /// here 100 - 2 = 98 and 131 - 1 = 130. A stamp recomputed per packet gives 99 at the drifted packet and latches.
    /// </summary>
    [Test]
    public void Build_AStillPropWhoseTimeIsKept_LatchesOnlyWhereTheTimeChanges()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithSimulationTimes(
            (100, 5000, 4998), (110, 5010, null), (121, 5020, null), (131, 5030, 5029)));

        ScenePropTrack track = timeline.TrackFor(SyntheticProp.PropEntityIndex, 131).ShouldNotBeNull();

        int[] stamps = [.. Enumerable.Range(0, track.Simulation.Count).Select(entry => track.Simulation.ChangeTimeAt(entry))];

        // The latch at the write (98), `ResetLatched`'s three seeds at the creating arrival (100, B871: `Reset` re-seeds at
        // `curtime`), and the latch at 130 — nothing at 110 or 121, where the stamp recomputed per packet gave 98 and 99.
        stamps.ShouldBe([98, 100, 100, 100, 130]);
        track.AppliedAt(2).ShouldBe(98, "the drifted packet's keyframe keeps the stamp placed at the write");
    }

    private static DecodedProperty Int(string table, string name, int value) =>
        new(name.GetHashCode(StringComparison.Ordinal) & 0xFF,
            new FlatProperty(new SendProperty(SendPropType.Int, name, 1, string.Empty, 0f, 0f, 32, 0), table, null),
            PropertyValue.FromInt(value));

    /// <summary>Encodes as the server does, then decodes as this project must.</summary>
    /// <remarks>
    /// **A round trip rather than a table of expected bytes**, because the encoding is the half
    /// this project never performs — so a fixture asserting the offset would be asserting our own
    /// reading of the proxy twice. Encoding here is Valve's three lines, transcribed in the test
    /// where they cannot be mistaken for production code.
    /// </remarks>
    private static int Round(int tick, int entityIndex, int simulated)
    {
        int tickbase = EntityState.NetworkBase(tick, entityIndex);
        int addt = simulated >= tickbase ? (simulated - tickbase) & 0xff : 0;

        EntityState state = new(entityIndex, 0, 0, "CBaseEntity");

        state.Set("DT_BaseEntity.m_flSimulationTime", PropertyValue.FromInt(addt));
        state.NoteTickEncodedTimes(tick);

        return state.SimulatedAtTick ?? int.MinValue;
    }
}

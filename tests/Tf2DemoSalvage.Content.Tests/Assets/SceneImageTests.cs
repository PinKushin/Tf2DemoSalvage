using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// Reading a compiled scene archive, and finding the sequence a taunt plays (B351).
/// </summary>
/// <remarks>
/// **Synthetic, and the fixture is written the way `CChoreoScene::SaveToBinaryBuffer` writes**
/// (<c>choreoscene.cpp:3702</c>): the top-level event list carries only the events with NO actor,
/// and everything belonging to an actor lives under actor → channel → event. A taunt's gesture is
/// an actor's, so a reader that stops at the top-level list finds a `LOOP` and gives up — which is
/// exactly what a real `taunt_hi5_start.vcd` did before this test existed.
///
/// The fixture HAS ground truth because this file put the sequence name there (D38). The one value
/// stored twice is the directory's CRC: <see cref="TauntCrc"/> is written into the fixture by hand
/// and found by production's own hashing, so the two must agree.
/// </remarks>
[TestFixture]
public sealed class SceneImageTests
{
    /// <summary><c>Crc32("scenes\test\taunt.vcd")</c>, read back little-endian.</summary>
    private const uint TauntCrc = 0xF86749A5;

    /// <summary><c>MAKEID('V','S','I','F')</c>.</summary>
    private const uint SceneImageId = 0x46495356;

    /// <summary><c>MAKEID('b','v','c','d')</c>.</summary>
    private const uint SceneTag = 0x64637662;

    /// <summary>Pool slot of the name the gesture's parameter carries.</summary>
    private const short SequenceSlot = 3;

    /// <summary>What the fixture's gesture names, and what the reader must return.</summary>
    private const string Sequence = "taunt_hi5_start";

    /// <summary>The strings the fixture pools, index 0 empty as the compiler's pool starts.</summary>
    private static string[] Pool => ["", "loop_event", "hi5", Sequence, new string('p', 3000), "NULL"];

    /// <summary>Pool slot of the name <c>C_SceneEntity::StartEvent</c> refuses to dispatch.</summary>
    private const short NullSlot = 5;

    /// <summary>Pool slot of a parameter longer than the engine's 2,048-byte buffer.</summary>
    private const short LongSlot = 4;

    [TestCase(LongSlot, 2047)]
    [TestCase(SequenceSlot, 15)]
    [TestCase((short)6, 0)]
    [TestCase((short)-1, 0)]
    public void EventsAt_APooledParameter_IsWhatTheEnginesStringPoolCopies(short slot, int length)
    {
        // **`CChoreoStringPool::GetString`** (`c_sceneentity.cpp:738`) asks
        // `scenefilecache->GetSceneString`, which in TF2's x64 `scenefilecache.dll` (vtable slot 9,
        // 0x180001db0, disassembly) is `SceneImageHeader_t::String` exactly: no image, a negative
        // index or one at or past `nNumStrings` gives NULL, and NULL copies as "". A found string
        // is `V_strncpy`'d into `char params[ 2048 ]` (`choreoevent.cpp:4256`), so at most 2,047
        // bytes survive.
        byte[] image = Image(TauntCrc, Scene(
            loose: [],
            channelled: [Gesture(name: 2, parameters: slot)]));

        SceneImage.Read(image).ShouldNotBeNull().EventsAt(0)[0].Parameters.Length.ShouldBe(length);
    }

    [Test]
    public void EventsAt_AnExpression_KeepsItsSettingItsRampAndItsTracks()
    {
        // B513: the face reads an EXPRESSION's second parameter (the setting), its ramp, and a FLEXANIMATION's tracks.
        byte[] expression = [.. Common(2, name: 2, parameters: 2, flexSamples: 3, rampSamples: 3, parameters2: SequenceSlot)];
        byte[] image = Image(TauntCrc, Scene(loose: [], channelled: [expression]));

        SceneEvent read = SceneImage.Read(image).ShouldNotBeNull().EventsAt(0).ShouldHaveSingleItem();

        read.Parameters.ShouldBe("hi5");
        read.Parameters2.ShouldBe(Sequence);
        read.Ramp.ShouldBe([new(0f, 0f), new(0.03f, 127 / 255f), new(0.06f, 1f)]);

        SceneFlexTrack track = read.FlexTracks.ShouldHaveSingleItem();
        track.Controller.ShouldBe("loop_event");
        (track.Active, track.Combo, track.Min, track.Max).ShouldBe((true, false, 0f, 1f));
        track.Samples.ShouldBe([new(0f, 0f, 1), new(0.1f, 1 / 255f, 1), new(0.2f, 2 / 255f, 1)]);
    }

    [Test]
    public void TauntFor_AnExpressionWhoseFileIsAbsent_MovesNoFace()
    {
        byte[] expression = [.. Common(2, name: 2, parameters: 2, flexSamples: 0, parameters2: SequenceSlot)];
        SceneImage archive = SceneImage.Read(Image(TauntCrc, Scene(loose: [], channelled: [expression]))).ShouldNotBeNull();

        archive.TauntFor("test/taunt", _ => null).ShouldNotBeNull().Expressions.ShouldBeEmpty();
        archive.TauntFor("test/taunt").ShouldNotBeNull().Duration.ShouldBe(2.5f, "FindStopTime: the latest end");
    }

    [Test]
    public void TauntFor_AFlexAnimationNamedNull_IsNeverStarted()
    {
        // `if ( !Q_stricmp( event->GetName(), "NULL" ) ) return;` — c_sceneentity.cpp:463, before any dispatch.
        byte[] kept = [.. Common(10, name: 2, parameters: 2, flexSamples: 3)];
        byte[] refused = [.. Common(10, name: NullSlot, parameters: 2, flexSamples: 3)];
        SceneImage archive = SceneImage.Read(Image(TauntCrc, Scene(loose: [], channelled: [kept, refused]))).ShouldNotBeNull();

        SceneFlexAnimation animation = archive.TauntFor("test/taunt", _ => null).ShouldNotBeNull().FlexAnimations.ShouldHaveSingleItem();
        animation.Tracks.ShouldHaveSingleItem().Controller.ShouldBe("loop_event");
    }

    /// <summary>
    /// D283: the client scene needs `m_Events` in file order — the actor-less events, then each actor's channels — with each
    /// event's actor index (`FindActorIndex`) and a loop's count, read by `GetChar` and so signed (`choreoevent.cpp:4335`).
    /// </summary>
    [Test]
    public void TauntFor_ALoopAndAnActorsGesture_CarriesTheirActorsChannelsAndSignedCount()
    {
        byte[] image = Image(TauntCrc, Scene(
            loose: [Loop(name: 1, loopCount: -5)],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        SceneTaunt taunt = SceneImage.Read(image).ShouldNotBeNull().TauntFor("test/taunt").ShouldNotBeNull();

        taunt.Events.Select(one => (one.Type, one.Name, one.Actor, one.Channel, one.LoopCount, one.Parameters))
            .ShouldBe([(SceneChoreoEvent.Loop, "loop_event", -1, -1, -5, ""), (SceneChoreoEvent.Gesture, "hi5", 0, 0, -1, Sequence)]);
    }

    [Test]
    public void SequenceFor_AGestureUnderAnActor_IsFoundPastTheActorlessEvents()
    {
        // **The manipulation: a scene shaped like a real taunt.** One actor-less `LOOP` first —
        // which is all a `taunt_hi5_start` has at the top level — then the actor whose channel
        // holds the gesture.
        byte[] image = Image(TauntCrc, Scene(
            loose: [Loop(name: 1, loopCount: 3)],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        SceneImage archive = SceneImage.Read(image).ShouldNotBeNull();

        archive.Count.ShouldBe(1);
        archive.CrcAt(0).ShouldBe(TauntCrc);

        // Production's own normalisation and hashing must land on the CRC written above.
        archive.SequenceFor("test/taunt").ShouldBe(Sequence);
    }

    [Test]
    public void SequenceFor_ASpeakBeforeTheGesture_StillReachesIt()
    {
        // **A `SPEAK` writes three extra fields after its flex tracks** — caption type, token and
        // flags (`choreoevent.cpp:4221`). Skipping them leaves the cursor four bytes inside the
        // next event, so the gesture that follows decodes as some other type and is lost.
        byte[] image = Image(TauntCrc, Scene(
            loose: [Speak(name: 1, caption: 2)],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        SceneImage.Read(image).ShouldNotBeNull()
            .SequenceFor("test/taunt").ShouldBe(Sequence);
    }

    [Test]
    public void SequenceFor_AGestureCarryingFlexTracks_StillReachesTheNextEvent()
    {
        // **A flex sample is seven bytes, not five** — a float time, a byte value and an unsigned
        // short curve type (`choreoevent.cpp:4419`). Two bytes short per sample walks the cursor
        // into the middle of whatever follows, and the error grows with the sample count.
        byte[] image = Image(TauntCrc, Scene(
            loose: [Flexed(name: 1, samples: 5)],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        SceneImage.Read(image).ShouldNotBeNull()
            .SequenceFor("test/taunt").ShouldBe(Sequence);
    }

    [Test]
    public void SequenceFor_ASceneWithNoGesture_IsNull()
    {
        // The control for every assertion above: a reader that returned something for everything
        // would pass them all.
        byte[] image = Image(TauntCrc, Scene(
            loose: [Loop(name: 1, loopCount: 1)],
            channelled: []));

        SceneImage.Read(image).ShouldNotBeNull().SequenceFor("test/taunt").ShouldBeNull();
    }

    [Test]
    public void SequenceFor_ANameNotInTheDirectory_IsNull()
    {
        byte[] image = Image(TauntCrc, Scene(
            loose: [],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        SceneImage.Read(image).ShouldNotBeNull().SequenceFor("test/missing").ShouldBeNull();
    }

    [Test]
    public void EventsFor_ASceneWithThreeEvents_CarriesEachTypeAndTime()
    {
        // **Playback needs the times, not one name** — the engine runs the events on the scene's own
        // clock, so a scene staging two gestures cannot be reduced to whichever came first.
        byte[] image = Image(TauntCrc, Scene(
            loose: [Loop(name: 1, loopCount: 2), Speak(name: 1, caption: 2)],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        IReadOnlyList<SceneEvent> events =
            SceneImage.Read(image).ShouldNotBeNull().EventsFor("test/taunt");

        events.Count.ShouldBe(3);

        // The actor-less events first, in the order the compiler wrote them, then the channel's.
        events[0].Type.ShouldBe<byte>(12);
        events[1].Type.ShouldBe<byte>(5);
        events[2].Type.ShouldBe<byte>(6);

        events[2].Start.ShouldBe(0.5f);
        events[2].End.ShouldBe(2.5f);
        events[2].Parameters.ShouldBe(Sequence);

        // Each offset must be past the one before it: an event read from the wrong place is the
        // failure this whole walk exists to avoid, and a repeated offset is what that looks like.
        events[1].At.ShouldBeGreaterThan(events[0].At);
        events[2].At.ShouldBeGreaterThan(events[1].At);
    }

    [Test]
    public void SequenceAt_ASceneCutShort_ReportsAnIncompleteWalk()
    {
        // **A null sequence and an incomplete walk are different findings.** Collapsing them is how
        // the actor tree stayed missing, so the truncated case has to be distinguishable from the
        // scene that simply plays no gesture.
        byte[] whole = Image(TauntCrc, Scene(
            loose: [],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)]));

        SceneImage.Read(whole).ShouldNotBeNull().SequenceAt(0).Complete.ShouldBeTrue();

        // The same image with eight bytes lopped off the scene body, which the directory still
        // claims are there.
        byte[] cut = Image(TauntCrc, Scene(
            loose: [],
            channelled: [Gesture(name: 2, parameters: SequenceSlot)])[..^8]);

        SceneWalk walk = SceneImage.Read(cut).ShouldNotBeNull().SequenceAt(0);

        walk.Complete.ShouldBeFalse();
        walk.Length.ShouldBeGreaterThan(0);
    }

    [TestCase(255, true)]
    [TestCase(259, false)]
    [TestCase(520, false)]
    public void SequenceAt_AnExpressionRampPastAByteOfSamples_DesyncsAsTheEngineDoes(
        int rampSamples, bool complete)
    {
        // **B376. `CCurveData::SaveToBuffer` writes its count with `PutUnsignedChar` and then EVERY
        // sample** (`choreoevent.cpp:4364`) — `Assert( c <= 255 )` is all that stands between them,
        // and it is compiled out. `RestoreFromBuffer` takes the wrapped byte at its word, and so
        // does this reader: the target is what TF2 shows, and TF2 desyncs here.
        byte[] image = Image(TauntCrc, Scene(
            loose: [],
            channelled:
            [
                Expression(name: 1, rampSamples),
                Gesture(name: 2, parameters: SequenceSlot),
            ]));

        SceneImage.Read(image).ShouldNotBeNull().SequenceAt(0).Complete.ShouldBe(complete);
    }

    [Test]
    public void EventsAt_AReadThatOverrunsTheScene_ReturnsZeroForItAndForEveryReadAfter()
    {
        // **`CUtlBuffer` overflow is sticky and silent** (`utlbuffer.cpp:801`, `utlbuffer.h:639`): a
        // read that does not fit sets `GET_OVERFLOW`, yields 0 and does NOT advance, and every read
        // after it yields 0 too — even a one-byte read with bytes left. No restore returns false on
        // it (`CChoreoChannel::RestoreFromBuffer`, `choreochannel.cpp:540`), so the engine keeps the
        // event. The manipulation: a channel declaring two events with only `06 01` of the second.
        // Event two then reads type 6, a name of 0x0101 (its 01 and the channel flag), and a start
        // time that needs four of the three bytes left: overflow, 0, and the cursor stays put.
        byte[] scene = Scene(
            loose: [],
            channelled: [Gesture(name: 2, parameters: SequenceSlot), [6, 1]]);

        SceneImage archive = SceneImage.Read(Image(TauntCrc, scene)).ShouldNotBeNull();
        IReadOnlyList<SceneEvent> events = archive.EventsAt(0);
        SceneWalk walk = archive.SequenceAt(0);

        events.Count.ShouldBe(2);
        events[1].Type.ShouldBe<byte>(6);
        events[1].Start.ShouldBe(0f);
        events[1].End.ShouldBe(0f);
        events[1].Parameters.ShouldBe(string.Empty);

        walk.Complete.ShouldBeFalse();
        walk.Overflowed.ShouldBeTrue();
        walk.Stopped.ShouldBe(walk.Length - 3);
        walk.Sequence.ShouldBe(Sequence);
    }

    [Test]
    public void SequenceAt_AFlexTrackWithANegativeSampleCount_ReadsNoSamples()
    {
        // **The flex sample count is `GetShort`, SIGNED** (`choreoevent.cpp:4473`), and the loop is
        // `j < s`, so a count past 32,767 reads zero samples — it does not step backwards.
        List<byte> flexed = Common(10, 1, 0, flexSamples: 0);

        flexed[^1] = 1;                                     // one flex track
        flexed.AddRange(BitConverter.GetBytes((short)1));
        flexed.Add(0x01);
        flexed.AddRange(BitConverter.GetBytes(0.0f));
        flexed.AddRange(BitConverter.GetBytes(1.0f));
        flexed.AddRange(BitConverter.GetBytes((short)-1));

        byte[] image = Image(TauntCrc, Scene(
            loose: [],
            channelled: [[.. flexed], Gesture(name: 2, parameters: SequenceSlot)]));

        SceneWalk walk = SceneImage.Read(image).ShouldNotBeNull().SequenceAt(0);

        walk.Complete.ShouldBeTrue();
        walk.Sequence.ShouldBe(Sequence);
    }

    [Test]
    public void SequenceAt_ABytePastTheIgnorePhonemesFlag_IsIncomplete()
    {
        // **A walk is complete only when it lands EXACTLY on the end** — the scene ramp and
        // `m_bIgnorePhonemes` are the last things `SaveToBinaryBuffer` writes
        // (`choreoscene.cpp:3757`). "Short is fine" is what let B376 hide at two bytes.
        byte[] exact = Scene(loose: [], channelled: [Gesture(name: 2, parameters: SequenceSlot)]);

        SceneImage.Read(Image(TauntCrc, exact)).ShouldNotBeNull().SequenceAt(0).Complete.ShouldBeTrue();
        SceneImage.Read(Image(TauntCrc, [.. exact, 0])).ShouldNotBeNull().SequenceAt(0).Complete
            .ShouldBeFalse();
    }

    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void SequenceAt_EverySceneTheGameShips_LandsExactlyExceptTheTwoTheEngineDesyncs()
    {
        // **The census as an assertion** (B376): every compiled scene in the installed game, not
        // the 7.3% the taunts are. The control is the count — an archive that read as empty would
        // pass a loop over nothing. The two that do not land are the jackhammer-rodeo scenes whose
        // expression ramp wrapped its count byte; the live game misreads them the same way.
        GameArchives archives = GameArchives.Open(GameInstall.Require());
        SceneImage archive = SceneImage.Read(archives.Read("scenes/scenes.image").ShouldNotBeNull())
            .ShouldNotBeNull();

        archive.Count.ShouldBeGreaterThan(9_000);

        List<uint> desynced = [];

        for (int slot = 0; slot < archive.Count; slot++)
        {
            if (!archive.SequenceAt(slot).Complete)
            {
                desynced.Add(archive.CrcAt(slot));
            }
        }

        desynced.ShouldBe([0x2D581E89u, 0xE4759CDCu], ignoreOrder: true);
    }

    [Test]
    public void Read_AnImageThatIsNotVsif_IsNull()
    {
        byte[] image = Image(TauntCrc, Scene(loose: [], channelled: []));

        BinaryPrimitives.WriteUInt32LittleEndian(image, 0xDEADBEEF);

        SceneImage.Read(image).ShouldBeNull();
    }

    /// <summary>A whole VSIF file around one scene body, laid out as the compiler lays it out.</summary>
    /// <remarks>
    /// Header, then the string offset table, the strings themselves, the CRC-sorted directory and
    /// the bodies. The offsets are absolute from the start of the file, which is what
    /// <c>CSceneImage::String</c> reads: <c>(char *)this + pTable[iString]</c>.
    /// </remarks>
    private static byte[] Image(uint crc, byte[] body)
    {
        string[] pool = Pool;

        int tableAt = 20;
        int stringsAt = tableAt + (pool.Length * 4);

        int[] offsets = new int[pool.Length];
        int running = stringsAt;

        for (int index = 0; index < pool.Length; index++)
        {
            offsets[index] = running;
            running += Encoding.UTF8.GetByteCount(pool[index]) + 1;
        }

        int directoryAt = running;
        int bodyAt = directoryAt + 16;

        byte[] bytes = new byte[bodyAt + body.Length];

        BinaryPrimitives.WriteUInt32LittleEndian(bytes, SceneImageId);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), pool.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), directoryAt);

        for (int index = 0; index < pool.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(tableAt + (index * 4)), offsets[index]);
            Encoding.UTF8.GetBytes(pool[index], bytes.AsSpan(offsets[index]));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(directoryAt), crc);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(directoryAt + 4), bodyAt);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(directoryAt + 8), body.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(directoryAt + 12), 0);

        body.CopyTo(bytes.AsSpan(bodyAt));

        return bytes;
    }

    /// <summary>A compiled scene: the actor-less events, then one actor with one channel.</summary>
    /// <param name="loose">Events belonging to no actor, which the compiler writes first.</param>
    /// <param name="channelled">Events belonging to the single actor's single channel.</param>
    private static byte[] Scene(IReadOnlyList<byte[]> loose, IReadOnlyList<byte[]> channelled)
    {
        List<byte> bytes = [];

        bytes.AddRange(BitConverter.GetBytes(SceneTag));
        bytes.Add(4);                                   // SCENE_BINARY_VERSION
        bytes.AddRange(BitConverter.GetBytes(0x1234u)); // the text version's CRC, which readers skip

        bytes.Add((byte)loose.Count);

        foreach (byte[] one in loose)
        {
            bytes.AddRange(one);
        }

        // One actor is enough: the failure being tested is not reaching the actors at all.
        bytes.Add(channelled.Count > 0 ? (byte)1 : (byte)0);

        if (channelled.Count > 0)
        {
            bytes.AddRange(BitConverter.GetBytes((short)2));   // the actor's name
            bytes.Add(1);                                      // one channel

            bytes.AddRange(BitConverter.GetBytes((short)2));   // the channel's name
            bytes.Add((byte)channelled.Count);

            foreach (byte[] one in channelled)
            {
                bytes.AddRange(one);
            }

            bytes.Add(1);                                      // the channel is active
            bytes.Add(1);                                      // the actor is active
        }

        bytes.Add(0);                                          // the scene ramp, empty
        bytes.Add(0);                                          // m_bIgnorePhonemes

        return [.. bytes];
    }

    /// <summary>An event's common part, up to and including the flex tracks.</summary>
    /// <param name="type">The <c>EVENTTYPE</c> (<c>choreoevent.h:257</c>).</param>
    /// <param name="name">Pool slot of the event's name.</param>
    /// <param name="parameters">Pool slot of the first parameter — the sequence, for a gesture.</param>
    /// <param name="flexSamples">Samples on a single flex track, or zero for no tracks at all.</param>
    /// <param name="rampSamples">
    /// Samples on the event's ramp. Written the way <c>CCurveData::SaveToBuffer</c> writes them:
    /// the count as ONE byte, then every sample — so past 255 the count wraps and the samples do not.
    /// </param>
    /// <param name="parameters2">The pool slot of the second parameter — an expression's setting (B513).</param>
    private static List<byte> Common(
        byte type, short name, short parameters, int flexSamples, int rampSamples = 2, short parameters2 = 0)
    {
        List<byte> bytes =
        [
            type,
            .. BitConverter.GetBytes(name),
            .. BitConverter.GetBytes(0.5f),             // start time
            .. BitConverter.GetBytes(2.5f),             // end time
            .. BitConverter.GetBytes(parameters),
            .. BitConverter.GetBytes(parameters2),
            .. BitConverter.GetBytes((short)0),         // parameters 3
        ];

        // A ramp with samples, so the reader's stride is exercised rather than skipped.
        bytes.Add(unchecked((byte)rampSamples));

        for (int sample = 0; sample < rampSamples; sample++)
        {
            bytes.AddRange(BitConverter.GetBytes(sample * 0.03f));
            bytes.Add((byte)(sample * 255 / Math.Max(1, rampSamples - 1)));
        }

        bytes.Add(0x08);                                // flags: active
        bytes.AddRange(BitConverter.GetBytes(0.0f));    // distance to target

        // One relative tag and one timing tag, then both absolute tag types with one each — every
        // stride the walk has to know, present rather than empty.
        bytes.Add(1);
        bytes.AddRange(BitConverter.GetBytes((short)1));
        bytes.Add(128);

        bytes.Add(1);
        bytes.AddRange(BitConverter.GetBytes((short)1));
        bytes.Add(64);

        for (int kind = 0; kind < 2; kind++)
        {
            bytes.Add(1);
            bytes.AddRange(BitConverter.GetBytes((short)1));
            bytes.AddRange(BitConverter.GetBytes((ushort)2048));
        }

        if (type == 6)
        {
            bytes.AddRange(BitConverter.GetBytes(1.75f));   // the gesture's own duration
        }

        bytes.Add(0);                                   // not using a relative tag

        if (flexSamples <= 0)
        {
            bytes.Add(0);                               // no flex tracks

            return bytes;
        }

        bytes.Add(1);                                   // one flex track
        bytes.AddRange(BitConverter.GetBytes((short)1));
        bytes.Add(0x01);                                // active, not a combo
        bytes.AddRange(BitConverter.GetBytes(0.0f));    // min
        bytes.AddRange(BitConverter.GetBytes(1.0f));    // max
        bytes.AddRange(BitConverter.GetBytes((short)flexSamples));

        for (int sample = 0; sample < flexSamples; sample++)
        {
            bytes.AddRange(BitConverter.GetBytes(sample * 0.1f));
            bytes.Add((byte)sample);
            bytes.AddRange(BitConverter.GetBytes((ushort)1));
        }

        return bytes;
    }

    /// <summary>A <c>GESTURE</c>, whose first parameter is the sequence name.</summary>
    private static byte[] Gesture(short name, short parameters) =>
        [.. Common(6, name, parameters, flexSamples: 0)];

    /// <summary>An <c>EXPRESSION</c> whose ramp holds <paramref name="rampSamples"/> samples.</summary>
    private static byte[] Expression(short name, int rampSamples) =>
        [.. Common(2, name, 0, flexSamples: 3, rampSamples)];

    /// <summary>A <c>FLEXANIMATION</c> carrying tracks, to exercise the sample stride.</summary>
    private static byte[] Flexed(short name, int samples) =>
        [.. Common(10, name, 0, samples)];

    /// <summary>A <c>LOOP</c>, which writes its count after the flex tracks.</summary>
    private static byte[] Loop(short name, sbyte loopCount)
    {
        List<byte> bytes = Common(12, name, 0, flexSamples: 0);

        bytes.Add((byte)loopCount);

        return [.. bytes];
    }

    /// <summary>A <c>SPEAK</c>, which writes a caption type, token and flags after the tracks.</summary>
    private static byte[] Speak(short name, short caption)
    {
        List<byte> bytes = Common(5, name, 0, flexSamples: 0);

        bytes.Add(0);                                   // CC_MASTER
        bytes.AddRange(BitConverter.GetBytes(caption));
        bytes.Add(0);                                   // no combined file, no gender token

        return [.. bytes];
    }
}

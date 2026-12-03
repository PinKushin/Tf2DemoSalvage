using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>
/// Tests for walking the message stream inside a <c>dem_packet</c> payload.
/// </summary>
/// <remarks>
/// The defining constraint: messages are not length-prefixed, so the reader cannot skip a type
/// it does not understand. It must stop and say where. These tests pin that behaviour as much
/// as they pin the decoding, because "stopped cleanly at an unsupported message" and "silently
/// read garbage" look identical from the outside.
/// </remarks>
public sealed class NetMessageReaderTests
{
    [Test]
    public void Read_SingleNetTick_DecodesEveryField()
    {
        byte[] packet = new BitWriter().NetTick(120935, 1500, 42).Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.Count.ShouldBe(1);
        NetTickMessage tick = result.Messages[0].ShouldBeOfType<NetTickMessage>();
        tick.Tick.ShouldBe(120935);
        tick.HostFrameTimeRaw.ShouldBe((ushort)1500);
        tick.HostFrameTimeStdDevRaw.ShouldBe((ushort)42);
    }

    [Test]
    public void Read_NetTick_ConvertsFrameTimeUsingTheSourceScale()
    {
        byte[] packet = new BitWriter().NetTick(1, 1500, 250).Build();

        NetTickMessage tick =
            NetMessageReader.Read(packet).Messages[0].ShouldBeOfType<NetTickMessage>();

        tick.HostFrameTimeStdDevSeconds.ShouldBe(0.0025f, 0.0000001f);

        // Source scales host frame time by 100,000 on the wire.
        tick.HostFrameTimeSeconds.ShouldBe(0.015f, 0.0000001f);
    }

    [Test]
    public void Read_TwoNetTicks_ConsumesExactlySixtyFourBitsEach()
    {
        byte[] packet = new BitWriter().NetTick(5, 1, 2).NetTick(9, 3, 4).Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.Count.ShouldBe(2);
        // 2 x (6-bit type + 64-bit body). An off-by-one here would desynchronise the second
        // message rather than fail outright, which is why the count is asserted too.
        result.BitsConsumed.ShouldBe(2 * (NetMessage.TypeBits + 64));
        ((NetTickMessage)result.Messages[1]).Tick.ShouldBe(9);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Read_SetPauseBeforeASetView_IsOnePausedBit(bool paused)
    {
        // **One bit, as the engine reads it** — SVC_SetPause::ReadFromBuffer (engine.dll 0x1801df5c0) is a single
        // ReadOneBit into m_bPaused, and WriteToBuffer (0x1801e4de0) writes the type and that bit. Laid by hand, not
        // by our writer, so a writer and reader sharing a wrong width cannot agree here; the svc_SetView after it
        // is what a second bit would misalign. Both states, because a reader that kept the bit and dropped its
        // value would pass on one of them.
        byte[] packet = new BitWriter()
            .Write((uint)NetMessageType.SetPause, NetMessage.TypeBits)
            .Write(paused ? 1u : 0u, 1)
            .Write((uint)NetMessageType.SetView, NetMessage.TypeBits)
            .Write(19u, NetMessageReader.SetViewBits)
            .Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.Count.ShouldBe(2);
        result.Messages[0].ShouldBeOfType<SetPauseMessage>().Paused.ShouldBe(paused);
        result.Messages[1].ShouldBeOfType<SetViewMessage>().EntityIndex.ShouldBe(19);
    }

    [Test]
    public void Read_EmptyMessage_HasNoBodyAndDoesNotStopTheStream()
    {
        // net_NOP is pure padding: the six type bits and nothing else.
        byte[] packet = new BitWriter()
            .Message(NetMessageType.Empty)
            .NetTick(7, 0, 0)
            .Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.Count.ShouldBe(2);
        result.StoppedAt.ShouldBeNull();
        ((NetTickMessage)result.Messages[1]).Tick.ShouldBe(7);
    }

    [Test]
    public void Read_EveryDefinedMessageType_IsImplemented()
    {
        // This test was rehomed four times - PacketEntities, TempEntities, SetView, Menu - as
        // each gained support, and has now run out of subjects: every defined type is
        // implemented. So it asserts the property that made it useful rather than naming a
        // victim, and it fails the moment a type is added to the enum without a case.
        //
        // Bodies are garbage, so most of these stop on truncation. That is fine and not what is
        // being checked. What must never appear is the default arm's reason, because an
        // unimplemented type discards the rest of its packet - the defect behind RISKS B13.
        foreach (NetMessageType type in Enum.GetValues<NetMessageType>())
        {
            byte[] packet = new BitWriter().Message(type).Write(0, 32).Build();
            string? reason = NetMessageReader.Read(packet).StopReason;

            if (reason is not null)
            {
                reason.ShouldNotContain("is not decoded yet", Case.Insensitive, type.ToString());
            }
        }
    }

    [Test]
    public void Read_StoppingAtAnUndecodableMessage_ReportsHowFarItGot()
    {
        // The behaviour the test above used to cover, kept against an undefined id since no
        // defined type stops any more. Messages carry no length prefix, so an unknown one
        // cannot be stepped over - the rest of the packet is unreachable, not empty.
        byte[] packet = new BitWriter().NetTick(1, 0, 0).Write(22, NetMessage.TypeBits).Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.Count.ShouldBe(1);
        // Stopping position matters: it is the only way to tell how far into a packet we get.
        result.BitsConsumed.ShouldBe(NetMessage.TypeBits + 64);
        result.StopReason.ShouldNotBeNullOrEmpty();
    }

    [Test]
    public void Read_UndefinedMessageId_StopsRatherThanGuessing()
    {
        // Id 22 is unused at this protocol.
        byte[] packet = new BitWriter().Write(22, NetMessage.TypeBits).Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.ShouldBeEmpty();
        result.StoppedAt.ShouldBeNull();
        result.StopReason.ShouldNotBeNull().ShouldContain("22");
    }

    [Test]
    public void Read_TrailingZeroPadding_ReadsAsNopsAndEndsCleanly()
    {
        // Packets are padded to a byte boundary. net_NOP is message id 0, so trailing zero
        // bits are indistinguishable from a run of NOPs - almost certainly why NOP was given
        // id 0 in the first place. Both readings mean the same thing, namely nothing left to
        // do, so either is correct. What matters is that padding is never reported as damage.
        byte[] packet = new BitWriter().NetTick(3, 0, 0).Write(0, 3).Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.StopReason.ShouldBeNull();
        result.Messages[0].ShouldBeOfType<NetTickMessage>();
        result.Messages.Skip(1).ShouldAllBe(m => m.Type == NetMessageType.Empty);
    }

    [Test]
    public void Read_MessageBodyRunningPastTheEnd_ReportsTruncation()
    {
        // A net_Tick type followed by only half its body.
        byte[] packet = new BitWriter()
            .Message(NetMessageType.NetTick)
            .Write(0, 32)
            .Build();

        NetMessageReadResult result = NetMessageReader.Read(packet);

        result.Messages.ShouldBeEmpty();
        result.StopReason.ShouldNotBeNull().ShouldContain("truncat", Case.Insensitive);
    }

    [Test]
    public void IsComplete_AWholeAndABlockedPacket_IsTrueOnlyWhenTheWholePacketWasRead()
    {
        // Callers branch on this to decide whether a packet's contents can be trusted as
        // exhaustive, so it needs asserting directly rather than inferred from StopReason.
        byte[] whole = new BitWriter().NetTick(1, 0, 0).Build();
        byte[] blocked = new BitWriter()
            .NetTick(1, 0, 0)
            .Message(NetMessageType.Menu)
            .Build();

        NetMessageReader.Read(whole).IsComplete.ShouldBeTrue();
        NetMessageReader.Read(blocked).IsComplete.ShouldBeFalse();
        NetMessageReader.Read([]).IsComplete.ShouldBeTrue();
    }

    [Test]
    public void Read_EmptyPacket_YieldsNothingAndNoComplaint()
    {
        NetMessageReadResult result = NetMessageReader.Read([]);

        result.Messages.ShouldBeEmpty();
        result.StopReason.ShouldBeNull();
        result.BitsConsumed.ShouldBe(0);
    }
    [TestCase(4, "SayText2")]
    [TestCase(2, "HudText")]
    [TestCase(9, "ShowMenu")]
    [TestCase(78, "BuiltObject")]
    [TestCase(82, "HapSetDrag")]
    public void Read_AUserMessage_IsReportedWithItsRegisteredName(int type, string expected)
    {
        // A user message is where TF2 puts most of what a reader wants - damage numbers,
        // announcements, vote results - and every one of them used to appear in a trace as an
        // anonymous skipped message. Naming the type is most of the readability.
        //
        // The ids come from the registration order in tf_usermessages.cpp, read from the SDK
        // rather than recalled. SayText2 at 4 is the cross-check: it was already proven correct
        // against real chat before the table existed.
        //
        // The types here deliberately have no decoded layout. A name is only reported when
        // nothing contradicts it, so a message whose layout refuses its body is now reported by
        // number - which means a shared 16-bit dummy body cannot test naming for a type that has
        // a layout. Those types are anchored in UserMessageNamesTests instead, which checks the
        // table directly rather than through a synthetic packet.
        //
        // Expect to edit this list occasionally, and treat that as the good kind of maintenance:
        // it only changes when a message gains a decoder. CloseCaption sat here until it was
        // implemented, and Damage and Geiger before that. The set of undecoded messages shrinks,
        // so an entry leaving this list is a coverage win rather than a regression.
        BitWriter writer = new();
        writer.Message(NetMessageType.UserMessage)
            .Write((uint)type, 8)
            .Write(16, 11)
            .Write(0xBEEF, 16);
        writer.NetTick(4242, 0, 0);

        NetMessageReadResult result = NetMessageReader.Read(writer.Build());

        UserMessage user = result.Messages.OfType<UserMessage>().ShouldHaveSingleItem();
        user.UserMessageType.ShouldBe(type);
        user.Name.ShouldBe(expected);
        user.BodyBits.ShouldBe(16);

        // The tick behind it: naming a message must not change how many bits it consumes.
        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(4242);
    }
    [TestCase(85)]    // exactly one past the last entry
    [TestCase(200)]   // far past it
    public void Read_AnUnknownUserMessageType_IsReportedWithoutAName(int type)
    {
        // The table is TF2's registration order at one point in its history, so an id past the
        // end is expected on other eras or other games. Reporting the number with no name is
        // honest; inventing one would be worse than saying nothing.
        //
        // 85 is the case that matters. The bound is `type < table.Length`, and 200 satisfies a
        // broken `<=` just as well as a correct `<` — it cannot see an off-by-one at the end of
        // the table. Paired with the id-84 row above, these two pin the boundary exactly.
        //
        // This row read 79 until 2026-08-11, when the haptics block was found registered after
        // the game's 79 messages, extending the modern id space to 0–84. **The assertion was
        // right and the input went stale** — 79 is now SPHapWeapEvent and genuinely has a name.
        // Moving the boundary is the fix; weakening the assertion would have been the wrong one.
        //
        // The named half of the pair is HapMeleeContact at 84, in its own test below rather than
        // in the theory above, because it is registered at *zero* bytes and so cannot share that
        // theory's 16-bit dummy body.
        BitWriter writer = new();
        writer.Message(NetMessageType.UserMessage).Write((uint)type, 8).Write(8, 11).Write(0xAB, 8);

        UserMessage user = NetMessageReader.Read(writer.Build())
            .Messages.OfType<UserMessage>().ShouldHaveSingleItem();

        user.UserMessageType.ShouldBe(type);
        user.Name.ShouldBeNull();
    }

    [Test]
    public void Read_TheLastUserMessageId_IsNamedOnlyWithTheEmptyBodyItsRegistrationDeclares()
    {
        // Id 84 is HapMeleeContact, the last entry in the modern id space, and Valve registers it
        // at zero bytes - the event is that a melee weapon touched something, and there is nothing
        // else to say. So the registered *width* is the whole layout, and it is a real falsifier
        // rather than a formality: it is what lets a candidate be rejected for a message whose
        // contents this project never decodes.
        BitWriter writer = new();
        writer.Message(NetMessageType.UserMessage).Write(84, 8).Write(0, 11);

        UserMessage user = NetMessageReader.Read(writer.Build())
            .Messages.OfType<UserMessage>().ShouldHaveSingleItem();

        user.Name.ShouldBe("HapMeleeContact");
        user.BodyBits.ShouldBe(0);
    }

    [Test]
    public void Read_ChatUserMessages_AreStillDecodedAsChat()
    {
        // The control. SayText2 was decoded before this change and must not regress into a
        // merely-named message - naming the rest is an addition, not a replacement.
        // Body shape copied from ChatMessageTests rather than invented: client index, a flag,
        // then NUL-terminated localisation key, sender and text. An earlier version of this
        // fixture guessed the layout and produced bytes that parsed to nothing.
        byte[] bytes =
        [
            3, 1,
            .. System.Text.Encoding.UTF8.GetBytes("TF_Chat_All"), 0,
            .. System.Text.Encoding.UTF8.GetBytes("Sassy"), 0,
            .. System.Text.Encoding.UTF8.GetBytes("hello"), 0,
        ];

        BitWriter writer = new();
        writer.Message(NetMessageType.UserMessage)
            .Write(4, 8)
            .Write((uint)(bytes.Length * 8), 11);
        foreach (byte b in bytes)
        {
            writer.Write(b, 8);
        }

        NetMessageReadResult result = NetMessageReader.Read(writer.Build());

        result.Messages.OfType<ChatMessage>().ShouldHaveSingleItem();
    }


    [Test]
    public void Read_UnreliableSounds_ReportCountAndLength()
    {
        // svc_Sounds was the single most common skipped message in the corpus - 231 in one 2009
        // demo. Reported by header now, not decoded: the reference implementation keeps the body
        // opaque too, and four of proto_version.h's boundaries are sound-related with no demo
        // between protocols 15 and 24 to exercise them.
        BitWriter writer = new();
        writer.Message(NetMessageType.Sounds)
            .Write(0, 1)                       // not reliable
            .Write(3, 8)                       // three sounds
            .Write(24, 16)                     // 24 bits of body
            .Write(0xABCDEF, 24);
        writer.NetTick(77, 0, 0);

        NetMessageReadResult result = NetMessageReader.Read(writer.Build());

        SoundsMessage sounds = result.Messages.OfType<SoundsMessage>().ShouldHaveSingleItem();
        sounds.IsReliable.ShouldBeFalse();
        sounds.Count.ShouldBe(3);
        sounds.BodyBits.ShouldBe(24);

        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(77);
    }

    [Test]
    public void Read_ReliableSounds_ImplyOneSoundAndAShorterLengthField()
    {
        // The trap in this message: the reliable flag changes *two* fields at once. A reliable
        // message sends no count and an eight-bit length; an unreliable one sends a count byte
        // and a sixteen-bit length. Reading one shape for the other desynchronises the packet,
        // which is why the tick behind it is asserted rather than just the fields.
        BitWriter writer = new();
        writer.Message(NetMessageType.Sounds)
            .Write(1, 1)                       // reliable
            .Write(16, 8)                      // eight-bit length, no count byte
            .Write(0xBEEF, 16);
        writer.NetTick(88, 0, 0);

        NetMessageReadResult result = NetMessageReader.Read(writer.Build());

        SoundsMessage sounds = result.Messages.OfType<SoundsMessage>().ShouldHaveSingleItem();
        sounds.IsReliable.ShouldBeTrue();
        sounds.Count.ShouldBe(1);
        sounds.BodyBits.ShouldBe(16);

        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(88);
    }

}

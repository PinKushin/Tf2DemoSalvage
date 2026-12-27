using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>What of each sound goes through the room, and which preset the room plays (B1020).</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23 (I:) and build 1007 (G:):
///
/// <code>
/// I:0x18002a2de  once, at a channel's start: lo, hi = dsp_mix_min, dsp_mix_max; both times dsp_db_mixdrop when its level is dsp_db_min or less
///                each frame: share = lo + (hi - lo) * clamp(trunc(distance), 0, 1440) / 1440; 0 for a '&gt;' sound
/// G:0x180041fb0  room volumes = v * min(256, trunc(share * 256 * V)) / 256; facing = v * trunc(256 - share * 256) / 256, the share times V
///                first when V, dsp_volume, is below 1; each clamped to 0..255 and made whole
/// G:0x180038860  no share while the room's slot holds nothing and leaves nothing; the slot is dsp_automatic's while dsp_room is 1
/// I:0x18004770e  the room's buffer through its preset; + facing; through the water's; + the '#' sounds
/// I:0x18003fa40  the poll, at each paint: a ConVar unlike the number last applied changes its slot, unless that is still fading. A number with
///                no preset is applied and changes nothing. dsp_slow_cpu makes the room's 0
/// I:0x180039160  a room's change writes dsp_mix_min, _max, dsp_db_min and _mixdrop from the preset
/// I:0x18003fde0  a clear: dsp_automatic 0, every slot made anew at the next paint, with no fade
/// </code>
/// </remarks>
[TestFixture]
public sealed class RoomEffectConformanceTests
{
    /// <summary>2 only delays, by 573 samples; 14 is the water's, by 264, and 3 a room of other limits.</summary>
    private const string Script =
        """
        { 0 LINEAR 0.2 0.7 0 0 80 0.5 { 0 } } { 1 LINEAR 0.2 0.7 0 0 80 0.5 { 0 } }
        { 2 LINEAR 0.25 0.75 0 0.001 80 0.5 { DFR 1.0 1 0.0 } }
        { 3 LINEAR 0.5 1.0 0 0.001 60 0.25 { DFR 1.0 1 0.0 } }
        { 4 LINEAR 0 0 0 0 0 0 { 0 } } { 5 LINEAR 0 0 0.02 0 0 0 { DFR 1.0 1 0.0 } } { 6 LINEAR 0 0 0 0 0 0 { 0 } } { 7 LINEAR 0 0 0 0 0 0 { 0 } }
        { 8 LINEAR 0 0 0 0 0 0 { 0 } } { 9 LINEAR 0 0 0 0 0 0 { 0 } } { 10 LINEAR 0 0 0 0 0 0 { 0 } } { 11 LINEAR 0 0 0 0 0 0 { 0 } }
        { 12 LINEAR 0 0 0 0 0 0 { 0 } } { 13 LINEAR 0 0 0 0 0 0 { 0 } }
        { 14 LINEAR 0.2 0.7 0 0 80 0.5 { DFR 0.5 1 0.0 } }
        """;

    private const int Loud = 25600;

    /// <summary>
    /// Preset 2's limits, from a quarter to three: at 720 of 1,440 units half is in the room, heard 573 samples later. 255 x 128 / 256 is
    /// 127 in each, so 25,600 is 12,700 at once and 12,700 after.
    /// </summary>
    [TestCase(0f, 75, 191, 63)]
    [TestCase(720.9f, 90, 127, 127)]
    [TestCase(1440f, 90, 63, 191)]
    [TestCase(9000f, 90, 63, 191)]
    public void Render_ASoundInARoom_IsSplitByItsDistance(float away, int level, int dry, int wet)
    {
        // At 75 dB, under the preset's 80, both limits are halved: an eighth near.
        (int expectedDry, int expectedWet) = level == 75 ? (223, 31) : (dry, wet);
        using AudioOutput output = In(Effect(2), out _);

        int[] left = Impulse(output, away, level);

        (left[0], left[573]).ShouldBe(((Loud * expectedDry) >> 8, (Loud * expectedWet) >> 8));
        left.Count(static value => value != 0).ShouldBe(2);
    }

    /// <summary>The view entity's own is 12 units away wherever he stands: 0.25 + 0.5 x 12 / 1440 is 65 of 256.</summary>
    [Test]
    public void Render_TheViewEntitysOwnSound_IsAtTheEars()
    {
        using AudioOutput output = In(Effect(2), out _, viewEntity: 1);

        int[] left = Impulse(output, 1440f, 90);

        left[573].ShouldBe((Loud * 64) >> 8);
    }

    [TestCase(">shot.wav", 255, 0)]
    [TestCase("#shot.wav", 255, 0)]
    [TestCase("shot.wav", 63, 191)]
    public void Render_ASoundsCharacter_KeepsItOutOfTheRoom(string name, int dry, int wet)
    {
        using AudioOutput output = In(Effect(2), out _);

        int[] left = Impulse(output, 1440f, 90, name);

        (left[0], left[573]).ShouldBe(((Loud * dry) >> 8, (Loud * wet) >> 8));
    }

    /// <summary>`dsp_volume` 0.5 halves what the room gets and gives the rest back; 2 doubles it to at most all, and takes no more from the dry.</summary>
    [TestCase(0.5f, 159, 95)]
    [TestCase(2f, 63, 255)]
    public void Render_ARoomVolume_ScalesOnlyTheRoomAboveOne(float volume, int dry, int wet)
    {
        RoomEffect effect = Effect(2);
        effect.Volume = volume;
        using AudioOutput output = In(effect, out _);

        int[] left = Impulse(output, 1440f, 90);

        (left[0], left[573]).ShouldBe(((Loud * dry) >> 8, (Loud * wet) >> 8));
    }

    /// <summary>A sound keeps the limits of the room it started in: the preset's, once a change to it has been painted.</summary>
    [Test]
    public void Render_AnotherRoom_ChangesOnlyLaterSounds()
    {
        RoomEffect effect = Effect(2);
        using AudioOutput output = In(effect, out _);
        SoundSample hum = Sound("hum.wav", 256) with { Loops = true };
        output.Play(hum, 1f, 0f, entity: 5, channel: 1, place: Place(1440f, 90)).ShouldNotBe(0);
        effect.Asked = 3;
        _ = output.Render(4096);

        // 256 x 63 >> 8 at once, and the mean of 191 and the silent ear from the room; a second from room 3, whose far limit is all of it.
        Left(output.Render(4))[0].ShouldBe(63 + (191 >> 1));
        output.Play(hum with { Key = "other.wav" }, 1f, 0f, entity: 6, channel: 1, place: Place(1440f, 90)).ShouldNotBe(0);
        Left(output.Render(4))[0].ShouldBe(63 + (191 >> 1), "nothing of it at once");
        _ = output.Render(573);
        Left(output.Render(4))[0].ShouldBe(63 + ((191 + 255) >> 1));
    }

    /// <summary>`dsp_room` 1 is the measured room, and nothing until one is; `dsp_off` and `dsp_slow_cpu` are no room.</summary>
    [TestCase(1, 0, false, false, 255)]
    [TestCase(1, 2, false, false, 63)]
    [TestCase(2, 0, true, false, 255)]
    [TestCase(2, 0, false, true, 255)]
    [TestCase(1, 2, false, true, 255)]
    public void Render_TheRoomAsked_IsWhatTheConVarsSay(int asked, int measured, bool off, bool slow, int dry)
    {
        RoomEffect effect = new(Presets()) { Asked = asked, Automatic = measured, Off = off, SlowCpu = slow };
        using AudioOutput output = In(effect, out _);

        Impulse(output, 1440f, 90)[0].ShouldBe((Loud * dry) >> 8);
    }

    /// <summary>TF2's own soundscapes ask for 137 to 139, which are none: the room stays as it was, and is asked no more.</summary>
    [Test]
    public void Poll_ANumberWithNoPreset_KeepsTheRoom()
    {
        RoomEffect effect = Effect(2);
        using AudioOutput output = In(effect, out _);
        effect.Asked = 137;

        Impulse(output, 1440f, 90)[573].ShouldBe((Loud * 191) >> 8);
    }

    /// <summary>A change waits out the one under way: 1 ms from preset 2 to 3, and only then to 0.</summary>
    [Test]
    public void Poll_AChangeWhileOneFades_Waits()
    {
        RoomEffect effect = Effect(2);
        effect.Poll();
        effect.Asked = 3;
        effect.Poll();
        effect.Asked = 0;
        effect.Poll();
        effect.Limits(90).Far.ShouldBe(1f, "3's own limits still, not yet 0's");
        effect.Dry.ShouldBeFalse();

        for (int block = 0; block < 2; block++)
        {
            effect.Process(new int[200]);
            effect.Poll();
        }

        effect.Process(new int[200]);
        effect.Process(new int[200]);
        effect.Dry.ShouldBeTrue("both changes over");
    }

    /// <summary>The water takes the whole mix, the room's share with it, but not a '#' sound: 264 samples late.</summary>
    [TestCase("shot.wav", 264)]
    [TestCase("#shot.wav", 0)]
    public void Render_UnderWater_PutsAllButMusicThroughIt(string name, int at)
    {
        RoomEffect effect = new(Presets()) { Underwater = true };
        using AudioOutput output = In(effect, out _);

        int[] left = Impulse(output, 0f, 90, name, right: 1f);

        left[at].ShouldBe((Loud * 255) >> 8);
        left.Count(static value => value != 0).ShouldBe(1);
    }

    /// <summary>A seek: what rang is gone, the fixed room is back at once and unfaded, and a measured one is not until it is measured.</summary>
    [Test]
    public void StopAll_InARoom_LeavesItsLinesSilentAndForgetsTheMeasuredOne()
    {
        RoomEffect effect = Effect(2);
        using AudioOutput output = In(effect, out _);
        output.Play(Sound("shot.wav", Loud), 1f, 0f, entity: 1, channel: 1, place: Place(1440f, 90));
        _ = output.Render(4);
        effect.Automatic = 3;

        output.StopAll();

        output.Render(1000).ShouldAllBe(static value => value == 0f);
        effect.Automatic.ShouldBe(0);
        Impulse(output, 1440f, 90)[573].ShouldBe((Loud * 191) >> 8, "no fade");
    }

    /// <summary>
    /// A landing starts a soundscape's loop again under the room it began in, and any other sound under the room of the landing (B1051); with
    /// no place to measure the loop's are the recording's. Once the frame's starts are over, all are the landing's.
    /// </summary>
    [TestCase(5000f, 0.5f)]
    [TestCase(null, 0.9f)]
    public void Land_InAnotherRoom_StartsTheLoopsUnderTheirOwn(float? from, float most)
    {
        RoomEffect effect = Boxes();
        effect.Began = (true, from is { } x ? (x, 0f, 64f) : null);
        effect.Obey(new RoomSettings(false, false, false, 1f), new RecordedRoomConVars { MixMax = 0.9f }, Heard(1, 1));

        effect.Land((0f, 0f, 64f));

        (effect.Limits(90, soundscape: true).Far, effect.Limits(90).Far).ShouldBe((most, 0.7f));
        effect.Poll();
        effect.Limits(90, soundscape: true).Far.ShouldBe(most, "the paint's thread can come before the starts");
        effect.Walk((0f, 0f, 64f));
        effect.Limits(90, soundscape: true).Far.ShouldBe(0.7f, "the frame's end, after them");
    }

    /// <summary>
    /// Whoever wrote a ConVar last has it: a recording as it begins over the watcher's config, the watcher's console after that, and
    /// `dsp_volume` each soundscape that starts. Another recording, which says nothing, gives the watcher his own back.
    /// </summary>
    [Test]
    public void Obey_WhoeverWroteLast_IsObeyed()
    {
        RoomEffect effect = new(Presets());
        RoomSettings slow = new(Off: false, SlowCpu: true, EnhanceStereo: false, Volume: 0.5f);
        RecordedRoomConVars recorded = new() { SlowCpu = false, Volume = 0.25f };

        effect.Obey(slow, default, default);
        (effect.SlowCpu, effect.Volume).ShouldBe((true, 0.5f));
        effect.Obey(slow, recorded, default);
        (effect.SlowCpu, effect.Volume).ShouldBe((false, 0.25f));
        effect.Obey(slow, recorded, Heard(1, 1));
        (effect.SlowCpu, effect.Volume, effect.Asked).ShouldBe((false, 1f, 1));
        effect.Obey(slow with { Volume = 0.75f }, recorded, Heard(1, 1));
        (effect.SlowCpu, effect.Volume).ShouldBe((false, 0.75f));
        effect.Obey(slow with { Volume = 0.75f }, default, Heard(1, 1));
        (effect.SlowCpu, effect.Volume).ShouldBe((true, 0.75f));

        // The room and the player's: his own numbers, a soundscape's, and one that asks for none.
        RoomSettings his = slow with { Volume = 0.75f, Room = 3, Player = 4 };
        effect.Obey(his, default, Heard(1, 1));
        (effect.Asked, effect.Player).ShouldBe((3, 4));
        effect.Obey(his, default, Heard(2, 2) with { Player = 5 });
        (effect.Asked, effect.Player).ShouldBe((2, 5));
        effect.Obey(his, default, Heard(null, 3));
        (effect.Asked, effect.Player).ShouldBe((2, 5));
        effect.Obey(his, new RecordedRoomConVars { Player = 0 }, Heard(null, 3));
        effect.Player.ShouldBe(0);
    }

    /// <summary>
    /// A recording's limits hold while it plays: gone with the next demo, which says none, and there again after a seek back, for which TF2 plays the
    /// demo's opening commands again.
    /// </summary>
    [Test]
    public void Obey_ARecordingsLimits_HoldForItAlone()
    {
        RoomSettings his = new(false, false, false, 1f);
        RecordedRoomConVars recorded = new() { MixMax = 0.9f };
        RoomEffect effect = new(Presets());

        effect.Obey(his, recorded, default);
        effect.Poll();
        effect.Limits(90).Far.ShouldBe(0.9f);

        effect.Asked = 3;
        effect.Poll();
        effect.Limits(90).Far.ShouldBe(1f, "the control: a change of room sets its own");
        effect.Clear();
        effect.Poll();
        effect.Limits(90).Far.ShouldBe(0.9f, "after a seek");

        effect.Obey(his, default, default);
        effect.Limits(90).Far.ShouldBe(1f, "the room's own, with no recording");
        effect.Asked = 0;
        effect.Clear();
        effect.Poll();
        effect.Limits(90).Far.ShouldBe(0.8f, "dsp_mix_max's default, with no room either");
    }

    /// <summary>A room whose line moves by chance moves the same way after each clear, so a seek and a second take of a movie give the same sound (D270).</summary>
    [Test]
    public void Clear_ARoomThatMovesByChance_MovesTheSameAgain()
    {
        RoomEffect effect = new(DspPresets.Read("{ 0 1 0 0 0 0 0 0 {0} } { 1 1 0 0 0 0 0 0 {0} } { 2 1 0 1 0 0 0 1 { MDY DLINEAR 20 0 1 0 0 0 0 100 0.9 1 1 } }"u8)!) { Asked = 2 };
        List<int[]> takes = [];

        for (int take = 0; take < 2; take++)
        {
            effect.Clear();
            effect.Poll();
            int[] block = [.. Enumerable.Range(0, 8000).Select(static at => at * 7919 % 20011)];
            effect.Process(block);
            takes.Add(block);
        }

        takes[1].ShouldBe(takes[0]);
    }

    /// <summary>An output closed takes nothing from the room, which the next one shares.</summary>
    [Test]
    public void Dispose_AnOutput_LeavesTheRoomAlone()
    {
        RoomEffect effect = Effect(1);
        AudioOutput output = In(effect, out _);
        effect.Automatic = 2;

        output.Dispose();

        effect.Automatic.ShouldBe(2);
    }

    private static SoundscapeRoom Heard(int? room, int started) => new(room, Player: null, Volume: 1f, started);

    /// <summary>
    /// `dsp_player` is over everything but music, whatever the listener stands in: 573 samples late. Preset 5 ends by itself after 20 ms, but
    /// waits for its own fade in, 0.1 s, and then the ConVar is what it was.
    /// </summary>
    [TestCase("shot.wav", 573)]
    [TestCase("#shot.wav", 0)]
    public void Render_WithAPresetForThePlayer_PutsAllButMusicThroughItUntilItEnds(string name, int at)
    {
        RoomEffect effect = new(Presets()) { Player = 5 };
        using AudioOutput output = AudioOutput.InMemory(NullLogger.Instance);
        output.HearIn(effect, default, viewEntity: null);

        Impulse(output, 0f, 90, name)[at].ShouldBe((Loud * 255) >> 8);
        _ = output.Render(4);
        effect.Player.ShouldBe(0, "over, as nothing fades it in where it was made");

        effect.Player = 5;
        _ = output.Render(1024);
        effect.Player.ShouldBe(5, "still fading in");
        _ = output.Render(9000);
        effect.Player.ShouldBe(0);
        _ = output.Render(9000);
        Impulse(output, 0f, 90, name)[0].ShouldBe((Loud * 255) >> 8, "as it was before");
    }

    /// <summary>
    /// A skip ahead clears nothing, and has measured the room it lands in on its way: its landing's loops start under the room they began in all
    /// the same, and the room itself stays the landing's.
    /// </summary>
    [TestCase(5000f, 0.5f)]
    [TestCase(null, 0.7f)]
    public void Land_AfterASkipAhead_StartsTheLoopsUnderTheirOwnToo(float? from, float most)
    {
        RoomEffect effect = Boxes();
        effect.Obey(new RoomSettings(false, false, false, 1f), default, Heard(1, 1));
        effect.Land((0f, 0f, 64f));
        int here = effect.Automatic;
        effect.Poll();
        effect.Began = (true, from is { } x ? (x, 0f, 64f) : null);

        effect.Land((0f, 0f, 64f));
        effect.Limits(90, soundscape: true).Far.ShouldBe(0.7f, "the control: no landing");

        effect.Landing = true;
        effect.Land((0f, 0f, 64f));

        (effect.Limits(90, soundscape: true).Far, effect.Limits(90).Far, effect.Automatic).ShouldBe((most, 0.7f, here));
        effect.Landing.ShouldBeFalse();
        effect.Poll();
        effect.Limits(90, soundscape: true).Far.ShouldBe(most, "the paint's thread can come before the starts");
    }

    /// <summary>A skip ahead that lands in the room it left changes no room, so what a recording set over its limits stands, as in playing there (D270).</summary>
    [Test]
    public void Land_AfterASkipAheadInTheSameRoom_KeepsTheRecordedLimit()
    {
        RoomEffect effect = Boxes();
        effect.Obey(new RoomSettings(false, false, false, 1f), default, Heard(1, 1));
        effect.Land((0f, 0f, 64f));
        effect.Obey(new RoomSettings(false, false, false, 1f), new RecordedRoomConVars { MixMax = 0.9f }, Heard(1, 1));
        effect.Walk((10f, 0f, 64f));
        effect.Poll();
        effect.Limits(90).Far.ShouldBe(0.9f, "the control: playing on");

        effect.Automatic.ShouldBeGreaterThan(0, "the control: a room was measured");

        effect.Landing = true;
        effect.Land((10f, 0f, 64f));

        effect.Limits(90).Far.ShouldBe(0.9f);
    }

    /// <summary>
    /// A limit the recording set once he was in a room stands there after a seek, back or ahead, as it does in playing there (D270), and not in another room,
    /// whose own were set over it as he came in.
    /// </summary>
    [TestCase(true, 0f, 0.9f)]
    [TestCase(false, 0f, 0.9f)]
    [TestCase(true, 5000f, 0.7f)]
    [TestCase(false, 5000f, 0.7f)]
    public void Land_WhereTheRecordingSetALimit_KeepsItInThatRoomAlone(bool back, float setAt, float most)
    {
        RoomEffect effect = Boxes();
        RecordedRoomConVars set = new() { MixMax = 0.9f };
        effect.Obey(new RoomSettings(false, false, false, 1f), set, Heard(1, 1));
        effect.Set = (set, (setAt, 0f, 64f));
        effect.Land((5000f, 0f, 64f));
        effect.Poll();

        if (back)
        {
            effect.Clear();
        }
        else
        {
            effect.Landing = true;
        }

        effect.Land((0f, 0f, 64f));

        effect.Limits(90).Far.ShouldBe(most);
    }

    /// <summary>
    /// What a jump's landing starts has the limits of the room it lands in, whichever way it went (B1020 review 3), from the first start on: the
    /// paint that fades the room itself in comes after the frame's starts. From the small room, 0.7, to the large, 0.5, and the other way.
    /// </summary>
    [TestCase(false, 5000f, 0.5f)]
    [TestCase(true, 5000f, 0.5f)]
    [TestCase(false, 0f, 0.7f)]
    [TestCase(true, 0f, 0.7f)]
    public void Land_InAnotherRoomThanTheLast_StartsWithTheLandingsLimits(bool back, float to, float most)
    {
        RoomEffect effect = Boxes();
        effect.Obey(new RoomSettings(false, false, false, 1f), default, Heard(1, 1));
        float from = to > 0f ? 0f : 5000f;
        effect.Land((from, 0f, 64f));
        effect.Poll();
        effect.Limits(90).Far.ShouldNotBe(most, "the control: the room left");

        if (back)
        {
            effect.Clear();
        }
        else
        {
            effect.Landing = true;
        }

        effect.Land((to, 0f, 64f));

        effect.Limits(90).Far.ShouldBe(most);
    }

    /// <summary>One ConVar a recording sets changes one: the others stay as the measured room left them.</summary>
    [Test]
    public void Obey_OneRecordedLimitInAMeasuredRoom_LeavesTheOthers()
    {
        RoomEffect effect = Boxes();
        effect.Obey(new RoomSettings(false, false, false, 1f), default, Heard(1, 1));
        effect.Land((5000f, 0f, 64f));
        (effect.Limits(90).Near, effect.Limits(90).Far).ShouldBe((0.1f, 0.5f), "the control: the large room's own");

        effect.Obey(new RoomSettings(false, false, false, 1f), new RecordedRoomConVars { MixMin = 0.3f }, Heard(1, 1));

        (effect.Limits(90).Near, effect.Limits(90).Far).ShouldBe((0.3f, 0.5f));
    }

    /// <summary>
    /// The same on the device, where a seek silences everything in the middle of its frame: half of the loop goes through the room it began in,
    /// where 0.7 of any other sound goes through the landing's. In one ear, so the room gives it back halved.
    /// </summary>
    [TestCase(SoundscapeSystem.SoundscapeEntity, 12700 + 6350)]
    [TestCase(9, 7500 + 8900)]
    public void SilenceAll_ASeekToAnotherRoom_StartsEachSoundUnderItsOwn(int entity, int heard)
    {
        RoomEffect effect = Boxes();
        effect.Obey(new RoomSettings(false, false, false, 1f), default, Heard(1, 1));
        using AudioOutput output = AudioOutput.InMemory(NullLogger.Instance);
        output.HearIn(effect, (0f, 0f, 64f), viewEntity: null);
        _ = output.Render(9000);
        effect.Began = (true, (5000f, 0f, 64f));

        ((IAudioSink)output).SilenceAll();
        output.Play(Sound("shot.wav", Loud), 1f, 0f, entity: entity, channel: 1, place: Place(9000f, 90)).ShouldNotBe(0);

        Left(output.Render(4))[0].ShouldBe(heard);
    }

    /// <summary>
    /// Two boxes, 100 across at the origin and 2,000 at x = 5,000, in a file whose rooms do nothing but take their share: 0.7 of a far sound in
    /// the small one, made from template 102, and 0.5 in the large, from 103.
    /// </summary>
    private static RoomEffect Boxes()
    {
        StringBuilder script = new();

        for (int number = 0; number < 136; number++)
        {
            script.Append("{ ").Append(number).Append(number == 103 ? " 1 0.1 0.5 0 0 80 1 {0} }" : " 1 0.1 0.7 0 0 80 1 {0} }");
        }

        return new RoomEffect(DspPresets.Read(Encoding.UTF8.GetBytes(script.ToString()))!)
        {
            Level = static (start, end, _) =>
            {
                float side = start.X > 2500f ? 1000f : 50f;
                System.Numerics.Vector3 middle = new(start.X > 2500f ? 5000f : 0f, 0f, 100f);
                float nearest = 1f;

                for (int axis = 0; axis < 3; axis++)
                {
                    float along = end[axis] - start[axis];
                    float wall = middle[axis] + (Math.Sign(along) * (axis == 2 ? 100f : side));
                    float at = (wall - start[axis]) / along;
                    nearest = at is >= 0f && at < nearest ? at : nearest;
                }

                return new RoomHit(nearest, Solid: false, Sky: false, 0.5f);
            },
        };
    }

    /// <summary>
    /// What starts before any room is found keeps the recording's limits: all of a far sound at 1, a quarter dry at 0.75. And a recording
    /// whose `dsp_water` is 0 has no water.
    /// </summary>
    [TestCase(null, 255 - 191, 191)]
    [TestCase(1f, 0, 255)]
    public void Render_WithARecordingsLimits_StartsByThem(float? most, int dry, int wet)
    {
        RoomEffect effect = Effect(2);
        using AudioOutput output = In(effect, out _);
        effect.Obey(new RoomSettings(false, false, false, 1f), new RecordedRoomConVars { MixMax = most, Water = 0 }, Heard(2, 1));
        effect.Underwater = true;
        _ = output.Render(9000);

        int[] left = Impulse(output, 1440f, 90);

        (left[0], left[573]).ShouldBe(((Loud * (dry == 0 ? 0 : dry - 1)) >> 8, (Loud * wet) >> 8));
    }

    private static DspPresets Presets() => DspPresets.Read(Encoding.UTF8.GetBytes(Script))!;

    private static RoomEffect Effect(int room) => new(Presets()) { Asked = room };

    /// <summary>An output whose room has faded in, its limits set by a change and not by the slots' making.</summary>
    private static AudioOutput In(RoomEffect effect, out AudioOutput output, int? viewEntity = null)
    {
        output = AudioOutput.InMemory(NullLogger.Instance);
        (int asked, int measured) = (effect.Asked, effect.Automatic);
        (effect.Asked, effect.Automatic) = (0, 0);
        output.HearIn(effect, default, viewEntity);
        _ = output.Render(4);
        (effect.Asked, effect.Automatic) = (asked, measured);
        _ = output.Render(9000);

        return output;
    }

    private static SoundPlace Place(float away, int level) =>
        new((away, 0f, 0f), default, false) { Mix = new MixSource("shot.wav", null, level) };

    private static SoundSample Sound(string name, params short[] samples) =>
        new(44100, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = samples, Key = name };

    /// <summary>One loud sample in the left ear, or both, and the left ear of the next 1,000. Alone in one ear, the room halves it: it hears the mean.</summary>
    private static int[] Impulse(AudioOutput output, float away, int level, string name = "shot.wav", float right = 1f)
    {
        output.Play(Sound(name, Loud), 1f, right, entity: 1, channel: 1, place: Place(away, level)).ShouldNotBe(0);
        return Left(output.Render(1000));
    }

    private static int[] Left(float[] mix) => [.. mix.Where(static (_, at) => at % 2 == 0).Select(static value => (int)(value * 32768f))];
}

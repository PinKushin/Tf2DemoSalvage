using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Demo voice reaching a sink as the engine's voice channels play it.</summary>
/// <remarks>
/// **The sound** (engine.dll x64 <c>VoiceSE_StartChannel</c>, <c>FUN_18005a670</c>): <c>StartSoundParams_t</c> with
/// <c>entchannel = index + 8</c>, <c>fvol = 1.0</c>, <c>pitch = 100</c>, and
///
/// <code>
/// if ( bProximity == 1 ) { params.soundlevel = 0x50; params.soundsource = speaker entity; }   // SNDLVL_80dB
/// else                   { params.soundlevel = 0x3c; params.soundsource = view entity;    }   // SNDLVL_60dB
/// </code>
///
/// **The timing is the buffer's.** <c>Voice_Idle</c> (FUN_180058090) is called with the host frame time
/// (<c>_Host_RunFrame_Client</c> at 1801a59c6 loads it before the call), so the pad drains on demo time and a pause
/// holds it. The buffer holds only what has arrived, so a stalled demo plays out what arrived and then starves the
/// channel; the next packet assigns a fresh one behind a fresh pad (FUN_180057350).
/// </remarks>
public sealed class VoicePresenterConformanceTests
{
    private const int View = 1;

    private static readonly (float X, float Y, float Z) Origin = (0f, 0f, 0f);

    /// <summary>The listener's right vector: −Y, so a speaker at −Y is to the right.</summary>
    private static readonly (float X, float Y, float Z) Ears = (0f, -1f, 0f);

    [Test]
    public void Update_CrossingASpurtsStart_PlaysItCentredAtFullVolumeFromTheViewEntity()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        (played.Entity, played.Channel, played.Gain, played.Pitch).ShouldBe((View, 8, 1f, 1f));
        played.Left.ShouldBe(played.Right, "a non-proximity voice is sourced at the view entity");
    }

    /// <remarks>
    /// `SND_Spatialize` (engine.dll FUN_180029440) re-spatialises a voice channel every frame as any other (B731): a
    /// proximity voice joins the followed channels at its speaker, by its handle and at 80 dB, so a speaker who walks to
    /// the other side is heard there. A non-proximity voice is at the ears, which no turn moves, and is not followed.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Update_ASpurtStarting_IsFollowedOnlyWhenProximity(bool proximity, int followed)
    {
        Recording sink = new();
        ActiveLoops loops = new();
        VoicePresenter presenter = Presenter(Spurt(proximity));
        presenter.Loops = loops;

        Step(presenter, sink, 10, 0d);
        presenter.Update(sink, 17, jumped: false, Origin, Ears, 0.1d, View, entity => entity == 3 ? (0f, -1000f, 0f, 0f) : null);

        sink.Played.ShouldHaveSingleItem("the control: the spurt started");
        loops.Count.ShouldBe(followed);

        if (proximity)
        {
            loops.Follow(entity => entity == 3 ? (0f, 1000f, 0f, 0f) : null);
            (int voice, float left, float right) = loops.PansAt(Origin, Ears).ShouldHaveSingleItem();
            voice.ShouldBe(7);
            left.ShouldBeGreaterThan(right, "walked round to the listener's left");
            loops.GainsAt(0f, 0f, 0f, 1f).ShouldHaveSingleItem().Gain.ShouldBe(SoundGain.AtDistance(80, 1000f));
        }
    }

    /// <remarks>
    /// A non-proximity voice is the view entity's sound (`VoiceSE_StartChannel`), 12 units ahead, and `SND_Spatialize`
    /// asks for the view entity's model radius (`soundsource != 0`, FUN_180029440): 12 inside a 49 radius is weight 1, and
    /// at weight 1 the view entity's ears are summed, 0.9 + 0.9 (FUN_180027560). With no radius known it is the forward
    /// share alone, 1 − 0x3eb52100 (the headphone law's 45° rear term), as `ActiveLoops` gives the same entity's sound.
    /// Before B731 this start panned from a zero direction, 0.9 in each ear, neither.
    /// </remarks>
    [TestCase(49f, true)]
    [TestCase(0f, false)]
    public void Update_ANonProximitySpurt_IsTheViewEntitysSoundInsideItsRadius(float radius, bool inside)
    {
        float share = inside ? 1.8f : 1f - BitConverter.Int32BitsToSingle(0x3eb52100);
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 10, 0d);
        presenter.Update(sink, 17, jumped: false, Origin, Ears, 0.1d, View, entity => entity == View ? (500f, 500f, 0f, radius) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        played.Left.ShouldBe(share, 1e-5f);
        played.Right.ShouldBe(share, 1e-5f);
    }

    /// <remarks>
    /// The start is spatialised as each later pass is (B731): the speaker where the client puts it, with its model radius
    /// (`SND_Spatialize`'s mono weight inside it), so the pan the voice starts at is the one the followed channel holds and
    /// the first re-pan does not step. 1000 units off inside a 2000 radius is mono, 0.9 in each ear; with no radius it is
    /// all in the right ear.
    /// </remarks>
    [TestCase(2000f)]
    [TestCase(0f)]
    public void Update_AProximitySpurtStarting_StartsAtThePanItIsFollowedAt(float radius)
    {
        Recording sink = new();
        ActiveLoops loops = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: true));
        presenter.Loops = loops;

        Step(presenter, sink, 10, 0d);
        presenter.Update(sink, 17, jumped: false, Origin, Ears, 0.1d, View, entity => entity == 3 ? (0f, -1000f, 0f, radius) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        (_, float left, float right) = loops.PansAt(Origin, Ears).ShouldHaveSingleItem();
        (played.Left, played.Right).ShouldBe((left, right));
        (left < right).ShouldBe(radius == 0f, "the control: the radius decides the pan");
    }

    /// <remarks>
    /// A voice channel is a dynamic channel the steal weighs (engine.dll FUN_18002a480, B730): from the local player
    /// (`source == player slot + 1`, FUN_180018f30's +0x48 check) another source's start passes it over.
    /// </remarks>
    [TestCase(View, true)]
    [TestCase(5, false)]
    public void Update_TheViewEntitysSpurt_TellsTheStealWhetherItIsTheLocalPlayers(int localPlayer, bool fromLocalPlayer)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        presenter.LocalPlayer = localPlayer;
        presenter.VoiceSteal = 1;

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);

        SoundPlace place = sink.Places.ShouldHaveSingleItem();
        (place.FromLocalPlayer, place.VoiceSteal, place.Origin).ShouldBe((fromLocalPlayer, (int?)1, ((float, float, float)?)Origin));
    }

    [Test]
    public void Update_AProximitySpurt_IsAttenuatedAt80DecibelsFromTheSpeaker()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: true));

        Step(presenter, sink, 10, 0d);
        presenter.Update(sink, 17, jumped: false, Origin, Ears, 0.1d, View, entity => entity == 3 ? (0f, -1000f, 0f, 0f) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        (played.Entity, played.Gain).ShouldBe((3, SoundGain.AtDistance(80, 1000f)));
        played.Right.ShouldBeGreaterThan(played.Left, "the speaker stands to the listener's right");
    }

    /// <remarks>
    /// A voice channel pans by the device's law as any channel does (B724): a speaker 45° to the front right is 0.35/0.875
    /// on headphones and the right speaker alone on two.
    /// </remarks>
    [TestCase(true, 0.35002905f, 0.875f)]
    [TestCase(false, 0f, 1f)]
    public void Update_AProximitySpurtAheadRight_IsPannedByTheDevicesLaw(bool headphones, float left, float right)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: true));
        presenter.Headphones = headphones;

        Step(presenter, sink, 10, 0d);
        presenter.Update(sink, 17, jumped: false, Origin, Ears, 0.1d, View, entity => entity == 3 ? (100f, -100f, 0f, 0f) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        played.Left.ShouldBe(left, 1e-6f);
        played.Right.ShouldBe(right, 1e-6f);
    }

    /// <summary>
    /// **A jump into a spurt's pad lands the playthrough's channel** (D270, above Valve; B876 review 10, GLM F1 — before it,
    /// `demo_gototick`'s reload: the next packet behind a fresh pad): jumped to 11, the channel is the one playing assigned at
    /// the spurt's start, both packets from tick 16, so stepped to 17 it sounds one tick (120 samples) in. The control: played
    /// through, the same channel starts at 16 with all 3,200 samples.
    /// </summary>
    [Test]
    public void Update_AJumpIntoASpurtsPad_LandsThePlaythroughsChannel()
    {
        Recording played = new();
        VoicePresenter playing = Presenter(Spurt(proximity: false));

        for (int tick = 10; tick <= 16; tick++)
        {
            Step(playing, played, tick, (tick - 10) * 0.015d);
        }

        played.Played.ShouldHaveSingleItem().Sample.FrameCount.ShouldBe(3200, "the control: both packets from the start");

        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        presenter.Update(sink, 11, jumped: true, Origin, Ears, 0d, View, Nowhere);
        sink.Played.ShouldBeEmpty("the pad has not drained");

        Step(presenter, sink, 17, 0.1d);

        sink.Played.ShouldHaveSingleItem().Sample.FrameCount.ShouldBe(3080, "the playthrough's channel, a tick in");
    }

    /// <summary>
    /// **A jump past a played-out spurt starts nothing; one into it speaks** (D270): the spurt from 16 holds 0.4 s, 26.7 ticks,
    /// so jumped to 42 the playthrough is still sounding it — speaking, a tick before its end — and jumped to 43 it has played
    /// out, nothing decoded again and nobody speaking. The control is the first jump's speaker.
    /// </summary>
    [TestCase(42, true)]
    [TestCase(43, false)]
    public void Update_AJumpNearASpurtsEnd_SpeaksOnlyWhileThePlaythroughSoundsIt(int tick, bool speaking)
    {
        Recording sink = new();
        List<int> decodedFrom = [];
        VoicePresenter presenter = new()
        {
            Plan = [Spurt(proximity: false)],
            Decoders = _ => new Counting(decodedFrom),
            Renderer = render => Task.FromResult(render()),
        };

        presenter.Update(sink, tick, jumped: true, Origin, Ears, 0d, View, Nowhere);

        presenter.Speaking.Contains(3).ShouldBe(speaking);
        sink.Played.Count.ShouldBe(speaking ? 1 : 0);

        presenter.Dispose();
        decodedFrom.Count.ShouldBe(speaking ? 1 : 0, "a spurt played out is not decoded again");
    }

    /// <summary>Stalled at 17, the packets of ticks 10–17 have arrived, 1.6 s, so 1.0 s into the stall it still plays.</summary>
    [Test]
    public void Update_APauseShorterThanWhatArrived_LeavesTheVoicePlaying()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        StallUntil(presenter, sink, 17, 0.1d, 1.1d);

        sink.Silenced.ShouldBeEmpty();
    }

    /// <summary>One long frame — a map load — is not a long read: the mixer advances at most <c>snd_mixahead</c> a pass.</summary>
    [Test]
    public void Update_OneLongHitch_DoesNotStarveTheVoice()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        Step(presenter, sink, 17, 5d);

        sink.Silenced.ShouldBeEmpty();
    }

    [Test]
    public void Update_APauseLongerThanWhatArrived_SilencesTheVoice()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        StallUntil(presenter, sink, 17, 0.1d, 1.8d);

        sink.Silenced.ShouldBe([(View, 8)]);
    }

    /// <summary>
    /// The mixer fades the last <c>voice_fadeouttime</c> (0.1 s) of what is buffered (FUN_180057dc0): 50 ms before the
    /// 1.4 s that arrived by tick 16 (packets of ticks 10–16) runs out, the voice is faded to half. The fade is in the
    /// samples, so it is the sink's fade and not the channel's gain, which ramps (B724).
    /// </summary>
    [Test]
    public void Update_CloseToRunningDry_FadesTheVoice()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 16, 0.1d);
        StallUntil(presenter, sink, 16, 0.1d, 1.45d);

        sink.VoiceFades[^1].Voice.ShouldBe(7);
        sink.VoiceFades[^1].Fade.ShouldBe(0.5f, 1e-3f);
        sink.VoiceGains.ShouldBeEmpty("the channel's volume is not touched by the fade");
    }

    /// <summary>The pad drains on demo time: paused before it drains, the spurt still starts when the demo reaches it.</summary>
    [Test]
    public void Update_ASpurtWhosePadIsDrainingAcrossAPause_StillStartsWhole()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 12, 0.03d);
        Step(presenter, sink, 12, 5d);
        Step(presenter, sink, 16, 5.1d);

        sink.Played.ShouldHaveSingleItem().Sample.FrameCount.ShouldBe(3200);
    }

    /// <summary>
    /// **Slow playback starves, as the engine's does.** Packets of one tick's audio (120 samples, 15 ms) arrive one per
    /// tick; at a quarter speed a tick takes 60 ms of the mixer's real time, so the buffer runs dry and the channel ends.
    /// </summary>
    [Test]
    public void Update_PlayingAtAQuarterSpeed_Starves()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 40, samples: 120));

        for (int tick = 10; tick <= 40; tick++)
        {
            Step(presenter, sink, tick, (tick - 10) * 0.06d);
        }

        sink.Silenced.ShouldNotBeEmpty();
    }

    /// <summary>The control: the same packets at the recording's own speed arrive as fast as they play, and never starve.</summary>
    [Test]
    public void Update_PlayingAtFullSpeed_NeverStarves()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 40, samples: 120));

        for (int tick = 10; tick <= 40; tick++)
        {
            Step(presenter, sink, tick, (tick - 10) * 0.015d);
        }

        sink.Silenced.ShouldBeEmpty();
    }

    /// <summary>
    /// Two jumps into one spurt's pad land the one channel playing assigned at its start, decoded once from its first packet
    /// (D270; before it each jump's reload started a fresh decoder at the next packet, 3 then 1).
    /// </summary>
    [Test]
    public void Update_TwoJumpsIntoOneSpurtsPad_DecodeItOnceFromItsFirstPacket()
    {
        Recording sink = new();
        List<int> decodedFrom = [];
        VoicePresenter presenter = new()
        {
            Plan = [Spurt(proximity: false, packets: 3)],
            Decoders = _ => new Counting(decodedFrom),
            Renderer = render => Task.FromResult(render()),
        };

        presenter.Update(sink, 10, jumped: true, Origin, Ears, 0d, View, Nowhere);
        presenter.Update(sink, 12, jumped: true, Origin, Ears, 0.03d, View, Nowhere);

        presenter.Dispose();

        decodedFrom.ShouldBe([3], "one start, the playthrough's, fed all three packets");
    }

    [Test]
    public void Update_AStepBackWithoutAJump_SilencesBeforeResuming()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        Step(presenter, sink, 16, 0.11d);

        sink.Silenced.ShouldBe([(View, 8)]);
    }

    /// <summary>A step past the start starts part-way in: the mixer would have read <c>(20 - 16) × 0.015 × 8000 = 480</c>.</summary>
    [Test]
    public void Update_AStepThatOvershootsTheStart_SkipsWhatTheMixerHadRead()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 20, 0.15d);

        sink.Played.ShouldHaveSingleItem().Sample.FrameCount.ShouldBe(3200 - 480);
    }

    /// <summary>A decode that finishes while the demo is paused past its pad starts then, as the engine's buffered start would.</summary>
    [Test]
    public void Update_ADecodeFinishingWhilePausedPastThePad_StartsThen()
    {
        Recording sink = new();
        TaskCompletionSource<SoundSample> decode = new();
        Func<SoundSample>? render = null;
        VoicePresenter presenter = new()
        {
            Plan = [Spurt(proximity: false)],
            Decoders = _ => new Steady(),
            Renderer = work => { render = work; return decode.Task; },
        };

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        sink.Played.ShouldBeEmpty("still decoding");

        decode.SetResult(render!());
        Step(presenter, sink, 17, 0.2d);

        sink.Played.Count.ShouldBe(1);
    }

    [Test]
    public void Update_WithVoiceDisabled_PlaysNothing()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        presenter.Enabled = false;

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);

        sink.Played.ShouldBeEmpty();
    }

    [Test]
    public void Update_AtVoiceScaleZero_SilencesEverythingAfterTheSecondBlock()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        presenter.Scale = 0f;

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);

        float[] samples = sink.Played.ShouldHaveSingleItem().Sample.Samples.ToArray();
        samples[0].ShouldBeGreaterThan(0f, "Reset's gain is 1.0 for the first block");
        samples.Skip(256).ShouldAllBe(sample => sample == 0f);
    }

    /// <summary>
    /// The overdrive (B549) counts a channel from <c>Voice_AssignChannel</c> — the first packet's arrival, so through the pad —
    /// until <c>Voice_Idle</c> frees it, and is stepped by the host frame time: 7 ticks of 0.015 s, and nothing while stalled.
    /// </summary>
    [Test]
    public void Update_ASpurtFromArrivalThroughItsEnd_IsOneAssignedChannelOnDemoTime()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 9, 0d);
        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        Step(presenter, sink, 17, 0.2d);

        sink.Idles.Select(idle => idle.Assigned).ShouldBe([0, 1, 1, 1], "nothing yet, the pad, playing, still playing");
        sink.Idles[2].FrameTime.ShouldBe(7 * 0.015f, 1e-6f);
        sink.Idles[3].FrameTime.ShouldBe(0f, "a stalled tick is no host time");

        // Two packets, 0.4 s, all arrived: it plays out on the mixer's clock and the channel is free.
        StallUntil(presenter, sink, 17, 0.2d, 0.6d);
        sink.Idles[^1].Assigned.ShouldBe(0);
    }

    /// <summary>
    /// `VoiceStatus( ent, 1 )` when the sound starts, not when the channel is assigned, and 0 when it is freed (B549): the
    /// speaker is entity 3, though a non-proximity voice plays from the view entity.
    /// </summary>
    [Test]
    public void Update_ASpurtThroughItsEnd_IsTheSpeakerSpeakingOnlyWhileItSounds()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        Step(presenter, sink, 10, 0d);
        presenter.Speaking.ShouldBeEmpty("in the pad: assigned, not yet speaking");

        Step(presenter, sink, 17, 0.1d);
        presenter.Speaking.ToArray().ShouldBe([3]);

        StallUntil(presenter, sink, 17, 0.1d, 0.6d);
        presenter.Speaking.ShouldBeEmpty("played out: freed");
    }

    /// <summary>A demo replaced (a new plan) speaks for nobody until a pass of its own, not for the old demo's speakers.</summary>
    [Test]
    public void Plan_Replaced_LeavesNoSpeaker()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        presenter.Speaking.ToArray().ShouldBe([3], "the control: speaking");

        presenter.Plan = [];

        presenter.Speaking.ShouldBeEmpty();
    }

    /// <summary>
    /// A plan withdrawn while a spurt sounds (a `cl_voice_filter` change, B549) silences what it started: the setter alone
    /// forgets it, and the new plan's resume would start it again over the old one still on the device.
    /// </summary>
    [Test]
    public void Withdraw_WhileASpurtPlays_SilencesItAndLeavesNoPlan()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        sink.Silenced.ShouldBeEmpty("the control: nothing silenced yet");

        presenter.Withdraw(sink);

        sink.Silenced.ShouldBe([(View, 8)]);
        presenter.Plan.ShouldBeEmpty();
    }

    [Test]
    public void Update_WithVoiceDisabled_HasNoSpeaker()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        presenter.Speaking.ToArray().ShouldBe([3], "the control: speaking");

        presenter.Enabled = false;
        Step(presenter, sink, 18, 0.12d);

        presenter.Speaking.ShouldBeEmpty();
    }

    [Test]
    public void Update_AJumpAhead_IsNoHostTime()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        Step(presenter, sink, 10, 0d);
        presenter.Update(sink, 15, jumped: true, Origin, Ears, 0.05d, View, Nowhere);
        Step(presenter, sink, 16, 0.07d);

        sink.Idles[1].FrameTime.ShouldBe(0f, "a jump is one frame, not the five ticks it skipped");
        sink.Idles[2].FrameTime.ShouldBe(0.015f, 1e-6f, "the control: a step after it is one tick");
    }

    [Test]
    public void Update_AStarvedSpurt_HoldsNoChannel()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        StallUntil(presenter, sink, 17, 0.1d, 1.8d);

        sink.Silenced.ShouldBe([(View, 8)], "the control: starved");
        sink.Idles[^1].Assigned.ShouldBe(0);
    }

    [Test]
    public void Update_WithVoiceDisabled_IdlesTheOverdriveDisabled()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        presenter.Enabled = false;

        Step(presenter, sink, 10, 0d);

        sink.Idles.ShouldBe([(0, 0f, false)]);
    }

    /// <summary>
    /// A <c>svc_VoiceInit</c> mid-demo calls <c>Voice_Init</c>, which calls <c>Voice_Deinit</c> (FUN_180057510) first: every
    /// channel ends at once, including what was buffered and not yet heard (B549 item 5).
    /// </summary>
    [TestCase(19, true)]
    [TestCase(30, false)]
    public void Update_CrossingAMidDemoInit_SilencesThePlayingVoiceAtOnce(int initTick, bool silenced)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12) with { EndTick = initTick });

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        sink.Played.ShouldHaveSingleItem("the control: playing");

        Step(presenter, sink, 19, 0.13d);

        (sink.Silenced.Count == 1).ShouldBe(silenced);
        sink.Idles[^1].Assigned.ShouldBe(silenced ? 0 : 1);
    }

    [Test]
    public void Update_AnInitDuringThePad_StartsNothing()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false) with { EndTick = 12 });

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 12, 0.03d);
        Step(presenter, sink, 17, 0.1d);

        sink.Played.ShouldBeEmpty();
    }

    /// <summary>One pass reading past both the spurt's packets and the init that ends it: it never starts.</summary>
    [Test]
    public void Update_APassReadingPastTheInit_StartsNothing()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false) with { EndTick = 19 });

        Step(presenter, sink, 9, 0d);
        Step(presenter, sink, 25, 0.1d);

        sink.Played.ShouldBeEmpty();
        sink.Idles[^1].Assigned.ShouldBe(0);
    }

    /// <summary>A skip ahead keeps what plays (B550), but not across an init: <c>Voice_Deinit</c> ran inside the skip.</summary>
    [TestCase(19, 1)]
    [TestCase(40, 0)]
    public void Update_ASkipAheadOverTheInit_SilencesThePlayingVoice(int initTick, int silenced)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12) with { EndTick = initTick });

        Step(presenter, sink, 10, 0d);
        Step(presenter, sink, 17, 0.1d);
        presenter.Update(sink, 30, jumped: true, Origin, Ears, 0.12d, View, Nowhere, stopped: false);

        sink.Silenced.Count.ShouldBe(silenced);
    }

    /// <summary>
    /// Voice the landed host heard is assigned as it arrives (D283 group C, voice step 2): `ProcessVoiceData` (engine.dll x64
    /// `0x1801fa0d0`) assigns the channel and adds the packet as it is read, and `Voice_Idle` (`0x180058090`), after the
    /// frame's packets, counts the pad down from that same frame, so a 0.1 s pad at 15 ms frames starts on the seventh
    /// frame, 16. With no host the plan's spurt plays at its own start (the control); with one, a paused frame adds
    /// nothing, and the plan's copy is not played beside it.
    /// </summary>
    [Test]
    public void Update_VoiceTheHostHeard_AssignsAsItArrives()
    {
        int[] ticks = [9, 10, 10, 11, 12, 13, 14, 15, 16, 17];
        Recording planned = new();
        VoicePresenter withoutHost = Presenter(Spurt(proximity: false));
        int plannedAt = -1;
        foreach (int tick in ticks)
        {
            Step(withoutHost, planned, tick, tick * 0.015d);
            plannedAt = plannedAt < 0 && planned.Played.Count > 0 ? tick : plannedAt;
        }

        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        heard.Add(new SceneVoice(10, 2, false, new byte[280], Init: 0));
        heard.Add(new SceneVoice(11, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter hosted = Presenter(Spurt(proximity: false));
        List<string> frames = [];
        foreach (int tick in ticks)
        {
            hosted.Update(sink, tick, jumped: false, Origin, Ears, tick * 0.015d, View, Nowhere, heard: heard);
            frames.Add($"{tick}:{hosted.Channels.Assignments}:{hosted.Channels.Arrived(0)}:{sink.Played.Count}");
        }

        planned.Played.ShouldHaveSingleItem("the control: with no host, the plan's spurt starts once");
        plannedAt.ShouldBe(16, "the plan's own start, the assigning tick plus six");
        frames.ShouldBe(["9:0:0:0", "10:1:1600:0", "10:1:1600:0", "11:1:3200:0", "12:1:3200:0", "13:1:3200:0", "14:1:3200:0", "15:1:3200:0", "16:1:3200:1", "17:1:3200:1"]);
        (sink.Played[0].Entity, sink.Played[0].Channel).ShouldBe((View, 8));
    }

    /// <summary>`cl_voice_filter` drops a heard packet whose speaker's name lacks it before any channel is assigned (`0x1801fa0d0`).</summary>
    /// <param name="speaker">The speaker's name.</param>
    /// <param name="assigned">The channels assigned.</param>
    [TestCase("alice", 0)]
    [TestCase("bobby", 1)]
    public void Update_AHeardPacketTheFilterDrops_AssignsNothing(string speaker, int assigned)
    {
        HudHeard heard = Heard(new SceneVoice(10, 2, false, new byte[280], Init: 0, Speaker: speaker));
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        presenter.Filter = "bob";

        HostRun(presenter, new Recording(), heard, 9, 10);

        presenter.Channels.Assignments.ShouldBe(assigned);
    }

    /// <summary>
    /// `ProcessVoiceInit` (`0x1801fa2b0`) runs as the init is read, whatever follows it: `Voice_Init` deinits and the voice
    /// sounding ends on that frame, with no packet after it, or with only one `cl_voice_filter` drops.
    /// </summary>
    /// <param name="filteredAfter">Whether a filtered packet follows the init.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Update_AnInitReadMidSpeech_EndsTheChannelOnItsFrame(bool filteredAfter)
    {
        HudHeard heard = Heard(
            new SceneVoice(10, 2, false, new byte[280], Init: 0, Speaker: "bob"),
            new SceneVoice(11, 2, false, new byte[280], Init: 0, Speaker: "bob"));
        heard.Add(new SceneVoiceInit(18, "vaudio_speex", 4, null));
        if (filteredAfter)
        {
            heard.Add(new SceneVoice(18, 4, false, new byte[280], Init: 1, Speaker: "carol"));
        }

        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));
        presenter.Filter = "bob";

        HostRun(presenter, sink, heard, 9, 17);
        (sink.Played.Count, sink.Silenced.Count).ShouldBe((1, 0), "the control: playing before the init");
        HostRun(presenter, sink, heard, 18, 18);

        (sink.Silenced.Count, presenter.Channels.InUse).ShouldBe((1, 0));
    }

    /// <summary>
    /// The mixer empties a heard channel's ring, `Voice_Idle` frees it on that frame and the free ends its sound
    /// (`0x1800578c0`): two 0.2 s packets started at 16 are read by the mixer 0.4 s later.
    /// </summary>
    [Test]
    public void Update_AHeardChannelReadEmpty_IsFreedAndSilenced()
    {
        HudHeard heard = Heard(new SceneVoice(10, 2, false, new byte[280], Init: 0), new SceneVoice(11, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        int freed = HostRunUntil(presenter, sink, heard, 9, 100, () => sink.Silenced.Count > 0);

        // The mixer's clock starts at the first pass, tick 9: the start at 16 is 0.105 s on it, and 0.505 s is past tick 42.
        freed.ShouldBe(43);
        (sink.Played.Count, presenter.Channels.InUse).ShouldBe((1, 0));
    }

    /// <summary>
    /// A channel holding a packet the plan has no samples for (no plan spurt, a refused codec, a failed decode) still starts
    /// at its pad's end and is read empty by the mixer, so `Voice_Idle` frees it rather than holding it, and the overdrive,
    /// forever: one 0.2 s packet assigned at 10 starts at 16 (0.105 s on the mixer) and is read by 0.305 s, past tick 29.
    /// </summary>
    [Test]
    public void Update_AHeardPacketThePlanLacks_FreesItsChannelWhenRead()
    {
        HudHeard heard = Heard(new SceneVoice(10, 4, false, new byte[280], Init: 0));
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        HostRun(presenter, new Recording(), heard, 9, 16);
        int held = presenter.Channels.InUse;
        int freed = HostRunUntil(presenter, new Recording(), heard, 17, 100, () => presenter.Channels.InUse == 0, from: 0.12d);

        (held, freed).ShouldBe((1, 30));
    }

    /// <summary>A sixth heard speaker finds no free channel (`Voice_AssignChannel`): five are in use, and the overdrive counts five.</summary>
    [Test]
    public void Update_ASixthHeardSpeaker_HoldsNoChannel()
    {
        HudHeard heard = Heard([.. Enumerable.Range(2, 6).Select(client => new SceneVoice(10, client, false, new byte[280], Init: 0))]);
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        HostRun(presenter, sink, heard, 9, 10);

        (presenter.Channels.Assignments, presenter.Channels.InUse, sink.Idles[^1].Assigned).ShouldBe((5, 5, 5));
    }

    /// <summary>
    /// A jump into a spurt resumes the plan's voice and holds its channel (group G's fallback); the host frames after it run
    /// the init already in force without a fresh `Voice_Init`, so the speaker's next packets land on the held channel rather
    /// than on a second one, and the plan voice frees it when it plays out.
    /// </summary>
    [Test]
    public void Update_HostFramesAfterAResume_KeepTheHeldChannel()
    {
        HudHeard heard = Heard([.. Enumerable.Range(10, 12).Select(tick => new SceneVoice(tick, 2, false, new byte[280], Init: 0))]);
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));

        presenter.Update(sink, 17, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);
        HostRun(presenter, sink, heard, 18, 21, from: 0.02d);
        (presenter.Channels.Assignments, presenter.Channels.EntityOf(0), sink.Played.Count).ShouldBe((0, 3, 1));
        int freed = HostRunUntil(presenter, sink, heard, 22, 400, () => presenter.Channels.InUse == 0, from: 0.08d);

        // 2.4 s from the run's start, which the jump to 17 placed 0.015 s before the mixer's 0: read by 2.385 s on it, at
        // 0.02 s on 18 and 15 ms a tick after, past tick 175.
        freed.ShouldBe(176);
        sink.Played.Count.ShouldBe(1);
    }

    /// <summary>
    /// A plan frame (the host not landed) queued the spurt at its first packet; the host frame after it takes up the
    /// plan's channel, so its next packet does not assign a second channel and start the run twice.
    /// </summary>
    [Test]
    public void Update_AHostFrameAfterAPlanFrame_StartsTheRunOnce()
    {
        HudHeard heard = Heard(new SceneVoice(10, 2, false, new byte[280], Init: 0), new SceneVoice(11, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        HostRun(presenter, sink, null, 9, 10);
        HostRun(presenter, sink, heard, 11, 20, from: 0.03d);

        (sink.Played.Count, presenter.Channels.Assignments).ShouldBe((1, 0));
    }

    /// <summary>
    /// `ProcessVoiceData` (`0x1801fa0d0`) adds every packet as it is read, whichever of our paths supplies the samples: a
    /// packet read on a frame the host does not cover reaches the channel too, so the mixer reads its 0.2 s before the
    /// ring runs dry. Started at 16, 0.119 s on a mixer at 17 ms a tick, three packets last to 0.719 s, past tick 51; two
    /// would have starved it past tick 39.
    /// </summary>
    [Test]
    public void Update_APacketReadOnAPlanFrame_ReachesTheChannel()
    {
        HudHeard heard = Heard(
            new SceneVoice(10, 2, false, new byte[280], Init: 0),
            new SceneVoice(11, 2, false, new byte[280], Init: 0),
            new SceneVoice(12, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 3));

        HostRun(presenter, sink, heard, 9, 11, perTick: 0.017d);
        HostRun(presenter, sink, null, 12, 12, from: 0.051d, perTick: 0.017d);
        int freed = HostRunUntil(presenter, sink, heard, 13, 100, () => sink.Silenced.Count > 0, from: 0.068d, perTick: 0.017d);

        (presenter.Channels.Assignments, freed).ShouldBe((1, 52));
    }

    /// <summary>
    /// A plan frame queued a run on a channel another heard speaker already holds in the records, so the host frame after
    /// it cannot hold that channel for it; the run's next packet assigns another channel, but the run in hand is not started
    /// a second time.
    /// </summary>
    [Test]
    public void Update_APlanRunWhoseChannelTheRecordsHold_StartsOnce()
    {
        HudHeard heard = Heard(
            new SceneVoice(9, 4, false, new byte[280], Init: 0),
            new SceneVoice(10, 2, false, new byte[280], Init: 0),
            new SceneVoice(11, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        HostRun(presenter, sink, heard, 8, 9);
        HostRun(presenter, sink, null, 10, 10, from: 0.03d);
        HostRun(presenter, sink, heard, 11, 20, from: 0.045d);

        (presenter.Channels.EntityOf(0), presenter.Channels.EntityOf(1), sink.Played.Count).ShouldBe((5, 3, 1));
    }

    /// <summary>
    /// A plan voice starved on a host frame, and the host's records took its speaker's next packet; a plan frame after it
    /// does not queue that packet's run again from the plan's starved list, long after it arrived.
    /// </summary>
    [Test]
    public void Update_APlanFrameAfterAStarveTheHostTookUp_QueuesNothingAgain()
    {
        HudHeard heard = Heard([.. Enumerable.Range(10, 12).Select(tick => new SceneVoice(tick, 2, false, new byte[280], Init: 0))]);
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false, packets: 12));
        presenter.Update(sink, 17, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

        // Paused on 17 while the mixer reads the 1.6 s that arrived by then, 0.1 s a pass: the plan voice starves.
        double wall = 0d;
        for (int pass = 0; pass < 17; pass++)
        {
            wall += 0.1d;
            presenter.Update(sink, 17, jumped: false, Origin, Ears, wall, View, Nowhere, heard: heard);
        }

        sink.Silenced.Count.ShouldBe(1, "the control: starved");
        HostRun(presenter, sink, heard, 18, 25, from: wall + 0.015d);
        int hosted = sink.Played.Count;
        presenter.Update(sink, 26, jumped: false, Origin, Ears, wall + 0.135d, View, Nowhere);

        (hosted, sink.Played.Count).ShouldBe((2, 2), "the host's records re-armed the speaker at 18 and started it at 24");
    }

    /// <summary>
    /// The plan opened a new run where the records still hold the speaker's channel: the run starts at once, and the mixer
    /// reads its ring from that start, so it starves by the new run's own 0.2 s, not by every sample since the first run.
    /// </summary>
    [Test]
    public void Update_ANewRunOnAHeldChannel_StarvesByItsOwnLength()
    {
        VoiceSpurt[] plan = [.. VoicePlan.Build(
            [new VoiceArrival(10, 3, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>()),
             new VoiceArrival(11, 3, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>()),
             new VoiceArrival(43, 3, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>())],
            0.015f)];
        plan.Length.ShouldBe(2, "the control: the plan closed the first run before 43");
        HudHeard heard = Heard(
            new SceneVoice(10, 2, false, new byte[280], Init: 0),
            new SceneVoice(11, 2, false, new byte[280], Init: 0),
            new SceneVoice(43, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = new() { Plan = plan, Decoders = _ => new Steady(), Renderer = render => Task.FromResult(render()) };

        // The mixer at half speed, so the first run's ring is not read empty by 43.
        int freed = HostRunUntil(presenter, sink, heard, 9, 200, () => sink.Silenced.Count > 0, perTick: 0.0075d);

        sink.Played.Count.ShouldBe(2, "the control: the new run started");
        freed.ShouldBe(70, "0.2 s from 43 at 7.5 ms a tick on the mixer");
    }

    /// <summary>A frame the host no longer covers (its span forgotten) is the plan's: the spurt plays at its own start, and no channel is assigned.</summary>
    [Test]
    public void Update_AFrameTheHostNoLongerCovers_FallsBackToThePlan()
    {
        HudHeard heard = Heard();
        heard.Forget(30);
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        int started = HostRunUntil(presenter, sink, heard, 9, 30, () => sink.Played.Count > 0);

        (started, presenter.Channels.Assignments).ShouldBe((16, 0));
    }

    /// <summary>
    /// A jump back across a mid-demo init runs the inits again from the first (`ProcessVoiceInit` as each is read): the
    /// deinit at 20 that the host read going forward is not in force at 12, so a packet at 13 is assigned.
    /// </summary>
    [Test]
    public void Update_AJumpBackAcrossAnInit_RunsTheInitInForceAtTheTick()
    {
        HudHeard heard = Heard(new SceneVoice(13, 4, false, new byte[280], Init: 0));
        heard.Add(new SceneVoiceInit(20, string.Empty, 4, null));
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        HostRun(presenter, new Recording(), heard, 9, 30);
        int forward = presenter.Channels.InUse;
        presenter.Update(new Recording(), 12, jumped: true, Origin, Ears, 0.5d, View, Nowhere, heard: heard);
        HostRun(presenter, new Recording(), heard, 13, 13, from: 0.515d);

        // Channel 0 is held for entity 3's plan voice, which the jump queued.
        (forward, presenter.Channels.ChannelOf(5)).ShouldBe((0, 1), "the control: the deinit at 20 ended it going forward");
    }

    /// <summary>
    /// An init `Voice_Init` refuses (`0x180058700`) ends nothing on a host frame: the records keep the channel and its voice
    /// plays on, whatever end the plan carries.
    /// </summary>
    [Test]
    public void Update_ARefusedInitOnAHostFrame_LeavesTheChanneledVoice()
    {
        HudHeard heard = Heard(new SceneVoice(10, 2, false, new byte[280], Init: 0), new SceneVoice(11, 2, false, new byte[280], Init: 0));
        heard.Add(new SceneVoiceInit(18, "vaudio_miles", 4, null));
        Recording sink = new();
        VoicePresenter presenter = Presenter(EndingAt(18));

        HostRun(presenter, sink, heard, 9, 17);
        sink.Played.Count.ShouldBe(1, "the control: playing before the init");
        HostRun(presenter, sink, heard, 18, 19, from: 0.135d);

        (sink.Silenced.Count, presenter.Channels.InUse).ShouldBe((0, 1));
    }

    /// <summary>A plan voice an init ends gives back the channel it held: the records hold nothing after it.</summary>
    [Test]
    public void Update_APlanVoiceAnInitEnds_FreesItsHeldChannel()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(EndingAt(20));

        HostRun(presenter, sink, null, 9, 19);
        int held = presenter.Channels.InUse;
        HostRun(presenter, sink, null, 20, 20, from: 0.165d);

        (held, sink.Silenced.Count, presenter.Channels.InUse).ShouldBe((1, 1, 0));
    }

    /// <summary>
    /// The ponytail restart empties the channel's pad, so a start queued on it still waiting for the pad would never be
    /// promoted: it is dropped with the restart, and nothing is left queued. (Left in, it lasted until the channel's free,
    /// measured at 26.)
    /// </summary>
    [Test]
    public void Update_ARestartOverAStartStillInItsPad_LeavesNothingQueued()
    {
        VoiceSpurt first = Spurt(proximity: false);
        VoiceSpurt second = VoicePlan.Build(
            [new VoiceArrival(12, 3, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>())], 0.015f).ShouldHaveSingleItem();
        HudHeard heard = Heard(
            new SceneVoice(10, 2, false, new byte[280], Init: 0),
            new SceneVoice(11, 2, false, new byte[280], Init: 0),
            new SceneVoice(12, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = new() { Plan = [first, second], Decoders = _ => new Steady(), Renderer = render => Task.FromResult(render()) };

        HostRun(presenter, sink, heard, 9, 13);

        (sink.Played.Count, presenter.PendingCount).ShouldBe((1, 0));
    }

    /// <summary>
    /// A plan voice that has played out is gone with its channel: an init after it has nothing to silence. Two 0.2 s packets
    /// started at 16 are read by 0.505 s on the mixer, past tick 42; the init is at 60.
    /// </summary>
    [Test]
    public void Update_APlanVoicePlayedOut_LeavesNothingForALaterInit()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(EndingAt(60));

        HostRun(presenter, sink, null, 9, 61);

        (sink.Played.Count, sink.Silenced.Count, presenter.Channels.InUse).ShouldBe((1, 0, 0));
    }

    /// <summary>
    /// A plan start whose channel the records still give another speaker (the mixer slower than the demo) starts on the
    /// channel its own packet was given (`Voice_AssignChannel`), not over the other's sound: entity 5 on channel 0 still
    /// sounds at 30 when entity 3's run, the plan's channel 0 again, arrives.
    /// </summary>
    [Test]
    public void Update_APlanStartOnAChannelTheRecordsGaveAnother_TakesItsOwn()
    {
        VoiceSpurt[] plan = [.. VoicePlan.Build(
            [new VoiceArrival(5, 5, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>()),
             new VoiceArrival(30, 3, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>())],
            0.015f)];
        plan.Select(spurt => spurt.Channel).ShouldBe([0, 0], "the control: the plan gives both channel 0");
        HudHeard heard = Heard(new SceneVoice(5, 4, false, new byte[280], Init: 0), new SceneVoice(30, 2, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = new() { Plan = plan, Decoders = _ => new Steady(), Renderer = render => Task.FromResult(render()) };

        HostRun(presenter, sink, heard, 4, 12, perTick: 0.0075d);
        // Entity 5 started at 11, 0.0525 s on the mixer, and is read empty by 0.2525 s, at 38: run to 37.
        HostRun(presenter, sink, null, 13, 37, from: 0.0675d, perTick: 0.0075d);

        sink.Played.Select(played => played.Channel).ShouldBe([VoicePlan.EngineChannel(0), VoicePlan.EngineChannel(1)]);
        sink.Silenced.ShouldBeEmpty();
    }

    /// <summary>
    /// `Voice_AssignChannel` runs before the decode (`0x1801fa0d0`), so a packet a known codec frames as nothing still takes
    /// a channel, holds it through the pad and starts: `Voice_Idle` reports `VoiceStatus( ent, 1 )` at the crossing, so the
    /// speaker is speaking with nothing to hear, until the first read frees it.
    /// </summary>
    [Test]
    public void Update_APacketAKnownCodecFramesAsNothing_AssignsAndSpeaks()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "steam", 4, null));
        heard.Add(new SceneVoice(10, 4, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter(Spurt(proximity: false));

        HostRun(presenter, sink, heard, 9, 10);
        int assigned = presenter.Channels.Assignments;
        int started = HostRunUntil(presenter, sink, heard, 11, 30, () => presenter.Speaking.Contains(5), from: 0.015d);

        (assigned, started, sink.Played.Count).ShouldBe((1, 16, 0));
    }

    /// <summary>The <see cref="Spurt"/>, ended by an init at <paramref name="tick"/>.</summary>
    private static VoiceSpurt EndingAt(int tick) =>
        VoicePlan.Build(
            [.. Enumerable.Range(0, 2).Select(i =>
                new VoiceArrival(10 + i, 3, false, new VoiceFraming(VoiceKind.Speex, 8000, 1600), Array.Empty<byte>()))],
            0.015f,
            [0, tick]).ShouldHaveSingleItem();

    /// <summary>A host that heard the given packets, after a Speex init at tick 0.</summary>
    private static HudHeard Heard(params SceneVoice[] voice)
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        foreach (SceneVoice packet in voice)
        {
            heard.Add(packet);
        }

        return heard;
    }

    /// <summary>Plays ticks <paramref name="first"/> to <paramref name="last"/>, one a pass, the mixer at 15 ms a tick from <paramref name="from"/>.</summary>
    private static void HostRun(
        VoicePresenter presenter, Recording sink, HudHeard? heard, int first, int last, double from = 0d, double perTick = 0.015d) =>
        HostRunUntil(presenter, sink, heard, first, last, () => false, from: from, perTick: perTick);

    /// <summary>Plays ticks until <paramref name="until"/> holds; the tick it first held on, or -1.</summary>
    private static int HostRunUntil(
        VoicePresenter presenter, Recording sink, HudHeard? heard, int first, int last, Func<bool> until, double from = 0d, double perTick = 0.015d)
    {
        for (int tick = first; tick <= last; tick++)
        {
            presenter.Update(sink, tick, jumped: false, Origin, Ears, from + ((tick - first) * perTick), View, Nowhere, heard: heard);

            if (until())
            {
                return tick;
            }
        }

        return -1;
    }

    /// <summary>Holds a tick from one wall time to another in 50 ms frames, as a paused viewer keeps drawing.</summary>
    private static void StallUntil(VoicePresenter presenter, Recording sink, int tick, double from, double until)
    {
        for (int frame = 1; from + (frame * 0.05d) <= until + 1e-9; frame++)
        {
            Step(presenter, sink, tick, from + (frame * 0.05d));
        }
    }

    private static void Step(VoicePresenter presenter, Recording sink, int tick, double now) =>
        presenter.Update(sink, tick, jumped: false, Origin, Ears, now, View, Nowhere);

    private static (float X, float Y, float Z, float Radius)? Nowhere(int entity) => null;

    private static VoicePresenter Presenter(VoiceSpurt spurt) => new() { Plan = [spurt], Decoders = _ => new Steady(), Renderer = render => Task.FromResult(render()) };

    /// <summary>1600-sample packets (0.2 s at 8 kHz) from entity 3, one a tick from tick 10: starts at 16.</summary>
    private static VoiceSpurt Spurt(bool proximity, int packets = 2, int samples = 1600) =>
        VoicePlan.Build(
            [.. Enumerable.Range(0, packets).Select(i =>
                new VoiceArrival(10 + i, 3, proximity, new VoiceFraming(VoiceKind.Speex, 8000, samples), Array.Empty<byte>()))],
            0.015f).ShouldHaveSingleItem();

    /// <summary>Records how many packets each fresh decoder was fed.</summary>
    private sealed class Counting(List<int> fed) : IVoiceStreamDecoder
    {
        private int _packets;

        public int Decode(ReadOnlySpan<byte> body, Span<short> into)
        {
            _packets++;
            into.Fill(1000);
            return 0;
        }

        public void Dispose() => fed.Add(_packets);
    }

    private sealed class Steady : IVoiceStreamDecoder
    {
        public int Decode(ReadOnlySpan<byte> body, Span<short> into)
        {
            into.Fill(1000);
            return 0;
        }

        public void Dispose()
        {
            // Nothing native to release.
        }
    }

    private sealed class Recording : IAudioSink
    {
        public sealed record Play(SoundSample Sample, float Left, float Right, float Gain, float Pitch, int Entity, int Channel);

        public List<Play> Played { get; } = [];

        public List<(int Entity, int Channel)> Silenced { get; } = [];

        public float MasterGain { get; set; } = 1f;

        int IAudioSink.Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel)
        {
            Played.Add(new Play(sample, leftPan, rightPan, gain, pitch, entity, channel));
            return 7;
        }

        /// <summary>Where each start said it was heard from, for the channel steal (B730).</summary>
        public List<SoundPlace> Places { get; } = [];

        int IAudioSink.PlayAt(
            SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel, SoundPlace place)
        {
            Places.Add(place);
            return ((IAudioSink)this).Play(sample, leftPan, rightPan, gain, pitch, entity, channel);
        }

        public bool SetGain(int entity, int channel, float gain) => false;

        public List<(int Voice, float Gain)> VoiceGains { get; } = [];

        public bool SetVoiceGain(int voice, float gain)
        {
            VoiceGains.Add((voice, gain));
            return true;
        }

        public List<(int Voice, float Fade)> VoiceFades { get; } = [];

        public bool SetVoiceFade(int voice, float fade)
        {
            VoiceFades.Add((voice, fade));
            return true;
        }

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetPitch(int entity, int channel, float pitch) => false;

        public List<(int Assigned, float FrameTime, bool Enabled)> Idles { get; } = [];

        public void VoiceIdle(VoiceOverdriving overdriving, int assigned, float frameTime, bool enabled = true) =>
            Idles.Add((assigned, frameTime, enabled));

        public void SilenceAll() => Silenced.Add((-1, -1));

        public int Reclaim() => 0;

        public void Silence(int entity, int channel) => Silenced.Add((entity, channel));

        public int Silence(int entity, int channel, SoundSample sample)
        {
            Silenced.Add((entity, channel));
            return 0;
        }
    }
}

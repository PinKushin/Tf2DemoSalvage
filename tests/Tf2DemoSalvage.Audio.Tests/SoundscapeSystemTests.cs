using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// Choosing, fading and stopping the map's ambience.
/// </summary>
/// <remarks>
/// **None of this could be asserted before the move**, and that is its point rather than the line
/// count (B188, B184). It lived in <c>MainForm</c>, so reaching it meant an STA, a device and the
/// desktop lock — and it talked to a concrete <see cref="AudioOutput"/>, so even extracted it would
/// have needed a sound card. <see cref="IAudioSink"/> is what closes that.
///
/// Valve's arrangement is the same shape: <c>C_SoundscapeSystem</c> decides what should be playing
/// and calls through the <c>IEngineSound</c> interface rather than the mixer itself.
///
/// Choosing is tested in <c>SoundscapePlacementsTests</c> on hand-written entity lumps (B217); the
/// <c>Update</c> tests below build a one-soundscape map the same way.
/// </remarks>
public sealed class SoundscapeSystemTests
{
    [Test]
    public void Update_WithNoPlacementsRead_PlaysNothing()
    {
        // A map with no `env_soundscape` entities, or none read yet — which is every frame before
        // the first map load, and every frame on a machine with no TF2. Silence rather than a
        // throw: a viewer with no map still pumps frames.
        Sink sink = new();

        System().Update(sink, Origin, Right, now: 1d);

        sink.Played.ShouldBeEmpty();
        sink.Silenced.ShouldBeEmpty();
    }

    [Test]
    public void Clear_WithNothingLoaded_IsSafe()
    {
        // **This is the seek path, and leaving it out was a silent bug.** `StopAll` deletes every
        // source, but the voice keys survived it — so the system saw them as already playing and
        // only ever called SetGain on sources that no longer existed. The map's room tone died at
        // the first seek and never came back, with nothing reported anywhere.
        //
        // A seek can happen before any map is read, so this must not depend on one.
        Should.NotThrow(() => System().Clear());
    }

    [Test]
    public void GainOf_AnUnpositionedVoice_IsItsVolumeWhereverTheListenerStands()
    {
        // **Room tone rather than a thing in the room.** A soundscape sound with no position plays
        // AT the listener, so the distance is zero by construction and a falloff would be
        // meaningless. Two very different listener positions, because one cannot tell "ignores
        // distance" from "happened to be zero away".
        SoundscapeVoice voice = new(1, "ambient/indoors.wav", 0.5f, 100, Position: null, SoundLevel: 75);

        SoundscapeSystem.GainOf(voice, (0f, 0f, 0f), 1f).ShouldBe(127f / 255f, "a channel's volume is in whole 255ths");
        SoundscapeSystem.GainOf(voice, (4000f, 3000f, 500f), 1f).ShouldBe(127f / 255f);
    }

    [Test]
    public void GainOf_APositionedVoice_IsQuieterFurtherAway()
    {
        // **The control for the pair.** A voice placed at a target IS a source in the world, so the
        // same volume must reach the listener quieter from further off — and two distances are
        // needed, because a single one cannot separate "attenuates" from "returns some constant".
        SoundscapeVoice voice = new(
            1,
            "ambient/generator.wav",
            1f,
            100,
            Position: (1000f, 0f, 0f),
            SoundLevel: 70);

        float near = SoundscapeSystem.GainOf(voice, (900f, 0f, 0f), 1f);
        float far = SoundscapeSystem.GainOf(voice, (0f, 0f, 0f), 1f);

        near.ShouldBeGreaterThan(far);
        far.ShouldBeGreaterThan(0f, "attenuation is a falloff, not a cutoff");
    }

    /// <remarks>
    /// **The whole path on a synthetic map** (B217): a soundscape placed in range, whose catalog entry loops one wave, starts
    /// that wave once on the soundscape's own entity and only re-gains it afterwards. These were all uncovered on the mutation
    /// box, whose only system tests never loaded a placement.
    /// </remarks>
    [Test]
    public void Update_ASoundscapeInRange_StartsItsLoopOnceAndThenOnlyRegainsIt()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true);

        system.Update(sink, Origin, Right, now: 1d);
        system.Update(sink, Origin, Right, now: 1.5d);
        system.Update(sink, Origin, Right, now: 2d);

        sink.Played.ShouldHaveSingleItem().Entity.ShouldBe(SoundscapeSystem.SoundscapeEntity);
        sink.Regained.ShouldBeGreaterThan(0, "a playing loop is re-gained, not restarted");
    }

    /// <remarks>
    /// An unpositioned loop is `EmitAmbientSound` (c_soundscape.cpp:1161), engine.dll FUN_180017150: a static sound at
    /// soundlevel 0, so its mono weight is 1 and the headphone law gives each ear 0.9 (B724, SpeakerPan).
    /// </remarks>
    [Test]
    public void Update_AnUnpositionedLoop_StartsAtPointNineInEachEar()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true);

        system.Update(sink, Origin, Right, now: 1d);

        sink.Pans.ShouldHaveSingleItem().ShouldBe((0.9f, 0.9f));
    }

    /// <remarks>
    /// The same loop named with `#` is dry (mask 4 of +0x13c with no distance multiplier), and FUN_180027560 writes the
    /// ears' sum into both, at its start and at every re-pan after (B724, `LocalChannelConformanceTests`).
    /// </remarks>
    [Test]
    public void Update_AnUnpositionedDryLoop_IsSummedInBothEarsAtItsStartAndEachPass()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true, wave: "#ambient/room.wav");

        system.Update(sink, Origin, Right, now: 1d);
        system.Update(sink, Origin, Right, now: 1.5d);

        (float left, float right) = sink.Pans.ShouldHaveSingleItem();
        left.ShouldBe(1.8f, 1e-6f);
        right.ShouldBe(1.8f, 1e-6f);
        sink.Repanned[^1].Left.ShouldBe(1.8f, 1e-6f, "the trait is kept from the start, not lost at the re-pan");
    }

    /// <remarks>
    /// `SND_Spatialize` (engine.dll FUN_180029440) re-pans every channel every frame (B731): a positioned loop 100 units
    /// along the listener's right is in the right ear, and after the listener turns round it is in the left. A world
    /// source asks for no model radius (`soundsource != 0`), so its mono weight (0 at soundlevel 75, a mono wave) holds.
    /// </remarks>
    [Test]
    public void Update_APositionedLoopAfterTheListenerTurns_IsRepannedToTheOtherEar()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true, positioned: true);

        system.Update(sink, Origin, Right, now: 1d);
        system.Update(sink, Origin, (-1f, 0f, 0f), now: 1.05d);

        (float startedLeft, float startedRight) = sink.Pans.ShouldHaveSingleItem();
        startedRight.ShouldBeGreaterThan(startedLeft, "the control: it started to the right");
        (int voice, float left, float right) = sink.Repanned.ShouldHaveSingleItem();
        voice.ShouldBe(1);
        (left, right).ShouldBe((startedRight, startedLeft), "turned round, the ears swap");
    }

    /// <remarks>
    /// A loop the map puts somewhere is behind its walls as any sound is, and is asked again as it plays (B1039). Room tone is nowhere, and a
    /// wave that does not loop is asked once, whatever the script calls it.
    /// </remarks>
    [TestCase(true, true, 0.3935489f)]
    [TestCase(false, true, 1f)]
    [TestCase(true, false, 1f)]
    public void Update_ALoopAWallComesBetween_IsTurnedDownWhereItHasAPlace(bool positioned, bool repeats, float share)
    {
        Sink sink = new();
        ActiveLoops loops = new();
        bool walled = false;
        loops.Walls.Trace = (_, _) => (walled ? 0.5f : 1f, false);
        SoundscapeSystem system = Playing(opens: true, positioned: positioned, loops: loops, repeats: repeats);
        system.Update(sink, Origin, Right, now: 1d);
        system.Update(sink, Origin, Right, now: 100d);
        float whole = sink.Gains[^1];
        whole.ShouldBeGreaterThan(0.4f, "the control: it is faded in and near");

        walled = true;
        loops.Walls.BeginFrame(1f);
        system.Update(sink, Origin, Right, now: 101d);

        sink.Gains[^1].ShouldBe(whole * share, 0.00001f);
    }

    /// <remarks>
    /// Where a loop stands is what its share of the room goes by (B1020): the map's middle for one with no place
    /// (`EmitAmbientSound`, engine.dll of 2026-12-23, 0x1800171b0), so heard from (150, 200, 0) it is 250 away.
    /// </remarks>
    [TestCase(false, 250f)]
    [TestCase(true, 206.1553f)]
    public void Update_ALoop_IsAsFarAwayAsItsPlaceOrTheMapsMiddle(bool positioned, float away)
    {
        Sink sink = new();

        Playing(opens: true, positioned: positioned).Update(sink, (150f, 200f, 0f), Right, now: 1d);

        SoundPlace place = sink.Places.ShouldHaveSingleItem();
        global::System.MathF.Sqrt(place.DistanceSquared(place.Origin)).ShouldBe(away, 0.01f);
    }

    /// <remarks>A loop ends only when told to (B731): one the sink no longer has is forgotten at its re-pan and started again.</remarks>
    [Test]
    public void Update_ALoopWhoseVoiceIsGone_IsStartedAgain()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true);

        system.Update(sink, Origin, Right, now: 1d);
        sink.Gone.Add(1);
        system.Update(sink, Origin, Right, now: 1.05d);
        system.Update(sink, Origin, Right, now: 1.1d);

        sink.Played.Count.ShouldBe(2);
    }

    [Test]
    public void Update_AWaveThatWillNotOpen_IsNotAskedForAgain()
    {
        Sink sink = new();
        int asked = 0;
        SoundscapeSystem system = Playing(opens: false, onAsk: () => asked++);

        system.Update(sink, Origin, Right, now: 1d);
        system.Update(sink, Origin, Right, now: 2d);

        sink.Played.ShouldBeEmpty();
        asked.ShouldBe(1);
    }

    /// <remarks>
    /// **A loop whose wave is still loading starts when it arrives** (finding 90): the engine keeps the channel and leaves it
    /// out of each pass's mix until its mixer is ready (engine.dll FUN_18003f2c0, mixer slot +0x60), so it is late, not lost.
    /// </remarks>
    [Test]
    public void Update_AWaveStillLoading_StartsTheLoopOnceItArrives()
    {
        Sink sink = new();
        bool arrived = false;
        SoundscapeSystem system = Playing(opens: true);
        SoundscapeSystem loading = new(
            new ActiveLoops(),
            _ => arrived ? new SoundSample(44100, 1, new float[441]) : null,
            NullLogger.Instance)
        {
            Catalog = system.Catalog,
            Placements = system.Placements,
            Loading = _ => !arrived,
        };

        loading.Update(sink, Origin, Right, now: 1d);
        sink.Played.ShouldBeEmpty("still loading");

        arrived = true;
        loading.Update(sink, Origin, Right, now: 1.5d);
        loading.Update(sink, Origin, Right, now: 2d);

        sink.Played.ShouldHaveSingleItem();
    }

    [Test]
    public void Update_AfterLevelShutdown_PlaysNothingNew()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true);

        system.LevelShutdownPreEntity();
        system.Update(sink, Origin, Right, now: 1d);

        sink.Played.ShouldBeEmpty();
        system.Placements.ShouldBeNull();
    }

    [Test]
    public void Update_AListenerOutOfEveryRadius_StartsNothing()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true);

        system.Update(sink, (0f, 0f, 9000f), Right, now: 1d);
        system.Update(sink, (0f, 0f, 9000f), Right, now: 2d);

        sink.Played.ShouldBeEmpty();
    }

    /// <remarks>
    /// **The trigger's touch reaches the mixer** (B483): a triggerable 9,000 units off with a 1-unit radius cannot win the
    /// contest, so only its trigger can make it current. Touching starts its loop; the control, the same map with no
    /// touch test supplied, starts nothing.
    /// </remarks>
    [Test]
    public void Update_InsideATriggerOfAFarTriggerable_StartsItsLoop()
    {
        Sink touched = new();
        Sink control = new();

        SoundscapeSystem system = Triggered();
        system.Inside = (_, _) => true;
        system.Update(touched, Origin, Right, now: 1d);

        Triggered().Update(control, Origin, Right, now: 1d);

        touched.Played.ShouldHaveSingleItem();
        control.Played.ShouldBeEmpty();
    }

    /// <summary>
    /// Params that name no entity start nothing and so revert nothing (`c_soundscape.cpp:562`): what the last soundscape set
    /// stands, for a free camera out of its last trigger. A reload forgets it, as it does every loop (B1019).
    /// </summary>
    [Test]
    public void MixerName_AfterTheListenerLeavesItsLastTrigger_KeepsThatSoundscapes()
    {
        Sink sink = new();
        SoundscapeSystem system = Triggered();
        bool inside = true;
        system.Inside = (_, _) => inside;
        system.MixerName(null).ShouldBe("Default_Mix", "the control: in none yet");

        system.Update(sink, Origin, Right, now: 1d);
        system.MixerName(null).ShouldBe("Lab_Mix");

        inside = false;
        system.Update(sink, Origin, Right, now: 2d);
        system.Current.ShouldBeNull("the control: out of it");
        system.MixerName(null).ShouldBe("Lab_Mix");

        system.Clear();
        system.MixerName(null).ShouldBe("Default_Mix");
    }

    /// <remarks>
    /// **Through the recorder's eyes the client hears its networked params, not a simulation.**
    /// <c>C_SoundscapeSystem::UpdateAudioParams</c> (<c>c_soundscape.cpp:555-576</c>) copies <c>m_audio</c> when the
    /// index or the entity changed and starts the soundscape only for <c>entIndex &gt; 0</c> and a valid index. Here the
    /// listener stands inside the radius of `test.room`, which the contest would choose — and the recorded params name
    /// no entity, so nothing starts. Then they name entity 3, index 0, slot 0 at (5, 6, 7), heard from 9,000 units
    /// up where the contest reaches nothing: it starts, as that placement.
    /// </remarks>
    [Test]
    public void Update_WithRecordedParams_PlaysThemInsteadOfTheContest()
    {
        Sink sink = new();
        SoundscapeSystem system = Playing(opens: true);
        (float X, float Y, float Z)?[] slots = [(5f, 6f, 7f), null, null, null, null, null, null, null];

        system.Update(sink, Origin, Right, now: 1d, recorded: new SceneSoundscape(0, 0, slots, 0));

        sink.Played.ShouldBeEmpty("entIndex 0 starts nothing, whatever the contest would choose");
        system.Current.ShouldBeNull();

        system.Update(sink, (0f, 0f, 9000f), Right, now: 1.05d, recorded: new SceneSoundscape(0, 1, slots, 3));

        sink.Played.ShouldHaveSingleItem();
        SoundscapePlacement current = system.Current.ShouldNotBeNull();
        current.Id.ShouldBe(2, "entity 3 is the third soundscape the server listed, id 2 here");
        current.Index.ShouldBe(0);
        current.Positions[0].ShouldBe((5f, 6f, 7f));
    }

    /// <remarks>A slot whose <c>localBits</c> bit is clear is unused (<c>c_soundscape.cpp:797-804</c>), whatever it holds.</remarks>
    [Test]
    public void Recorded_ASlotWithItsBitClear_IsNoPosition()
    {
        (float X, float Y, float Z)?[] slots = [(1f, 2f, 3f), (4f, 5f, 6f), null, null, null, null, null, null];

        SoundscapePlacement placed = SoundscapeSystem.Recorded(new SceneSoundscape(4, 0b10, slots, 7), catalog: null)
            .ShouldNotBeNull();

        placed.Positions[0].ShouldBeNull();
        placed.Positions[1].ShouldBe((4f, 5f, 6f));
        placed.Id.ShouldBe(6);
        placed.Index.ShouldBe(4);
    }

    private static SoundscapeSystem Triggered()
    {
        SoundscapeSystem system = Playing(opens: true);

        system.Placements = SoundscapePlacements.From(
            Tf2DemoSalvage.Content.Bsp.BspEntities.Parse(global::System.Text.Encoding.UTF8.GetBytes(
                "{\n\"classname\" \"env_soundscape_triggerable\"\n\"targetname\" \"far\"\n\"soundscape\" \"test.room\"\n" +
                "\"origin\" \"9000 0 0\"\n\"radius\" \"1\"\n}\n" +
                "{\n\"classname\" \"trigger_soundscape\"\n\"model\" \"*1\"\n\"soundscape\" \"far\"\n}\n")),
            system.Catalog!,
            models:
            [
                new(default, default, default, 0, 0, 0),
                new(default, default, default, 7, 0, 0),
            ]);

        return system;
    }

    /// <param name="opens">Whether the wave opens.</param>
    /// <param name="onAsk">Called each time the wave is asked for.</param>
    /// <param name="positioned">Whether the loop plays at `position0`, an `info_target` 100 units along +X.</param>
    /// <param name="wave">The loop's wave, sound characters included.</param>
    /// <param name="loops">The channels it shares, a test's own to reach their walls.</param>
    /// <param name="repeats">Whether the wave itself loops.</param>
    private static SoundscapeSystem Playing(
        bool opens, global::System.Action? onAsk = null, bool positioned = false, string wave = "ambient/room.wav", ActiveLoops? loops = null,
        bool repeats = true)
    {
        string position = positioned ? "        \"position\"    \"0\"\n" : string.Empty;
        SoundscapeCatalog catalog = SoundscapeCatalog.Load(path => path switch
        {
            "scripts/soundscapes_manifest.txt" => global::System.Text.Encoding.UTF8.GetBytes(
                "\"soundscapes_manifest\"\n{\n    \"file\"    \"scripts/soundscapes_test.txt\"\n}\n"),
            "scripts/soundscapes_test.txt" => global::System.Text.Encoding.UTF8.GetBytes(
                "\"test.room\"\n{\n    \"soundmixer\"    \"Lab_Mix\"\n    \"playlooping\"\n    {\n        \"volume\"    \"0.5\"\n" + position +
                "        \"wave\"    \"" + wave + "\"\n    }\n}\n"),
            _ => null,
        });

        SoundscapePlacements placements = SoundscapePlacements.From(
            Tf2DemoSalvage.Content.Bsp.BspEntities.Parse(global::System.Text.Encoding.UTF8.GetBytes(
                "{\n\"classname\" \"env_soundscape\"\n\"soundscape\" \"test.room\"\n\"origin\" \"0 0 0\"\n\"radius\" \"500\"\n" +
                "\"position0\" \"hum\"\n}\n" +
                "{\n\"classname\" \"info_target\"\n\"targetname\" \"hum\"\n\"origin\" \"100 0 0\"\n}\n")),
            catalog);

        return new SoundscapeSystem(
            loops ?? new ActiveLoops(),
            _ =>
            {
                onAsk?.Invoke();
                return opens ? new SoundSample(44100, 1, new float[441], Loops: repeats) : null;
            },
            NullLogger.Instance)
        {
            Catalog = catalog,
            Placements = placements,
        };
    }

    private static readonly (float X, float Y, float Z) Origin = (0f, 0f, 0f);
    private static readonly (float X, float Y, float Z) Right = (1f, 0f, 0f);

    private static SoundscapeSystem System() =>
        new(new ActiveLoops(), _ => null, NullLogger.Instance);

    /// <summary>A sink that records rather than making a sound.</summary>
    /// <remarks>
    /// The whole reason <see cref="IAudioSink"/> exists: three methods is all this system uses, so
    /// a stand-in is nine lines rather than an OpenAL device.
    /// </remarks>
    private sealed class Sink : IAudioSink
    {
        public float MasterGain { get; set; } = 1f;

        public List<(int Entity, int Channel)> Played { get; } = [];

        public List<(int Entity, int Channel)> Silenced { get; } = [];

        public int Play(
            SoundSample sample,
            float leftPan,
            float rightPan,
            float gain,
            float pitch,
            int entity,
            int channel)
        {
            Played.Add((entity, channel));
            Pans.Add((leftPan, rightPan));
            return Played.Count;
        }

        public List<SoundPlace> Places { get; } = [];

        public int PlayAt(
            SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel, SoundPlace place)
        {
            Places.Add(place);
            return Play(sample, leftPan, rightPan, gain * (place.Walls ?? 1f), pitch, entity, channel);
        }

        public List<(float Left, float Right)> Pans { get; } = [];

        /// <summary>Every re-pan of a playing voice, by handle.</summary>
        public List<(int Voice, float Left, float Right)> Repanned { get; } = [];

        /// <summary>Voices the sink no longer has, so a re-pan of one answers false.</summary>
        public HashSet<int> Gone { get; } = [];

        public bool SetVoicePan(int voice, float leftPan, float rightPan)
        {
            Repanned.Add((voice, leftPan, rightPan));
            return !Gone.Contains(voice);
        }

        public bool SetVoiceGain(int voice, float gain) => false;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public int Regained => Gains.Count;

        public List<float> Gains { get; } = [];

        public bool SetGain(int entity, int channel, float gain)
        {
            Gains.Add(gain);
            return true;
        }

        public bool SetPitch(int entity, int channel, float pitch) => true;

        public void Silence(int entity, int channel) => Silenced.Add((entity, channel));

        public int Silence(int entity, int channel, SoundSample sample)
        {
            Silenced.Add((entity, channel));
            return 0;
        }

        public void SilenceAll() => Silenced.Add((AllEntities, AllChannels));

        public int Reclaim() => 0;

        /// <summary>Marks a SilenceAll in <see cref="Silenced"/>, so a seek is distinguishable.</summary>
        public const int AllEntities = int.MinValue;

        /// <summary>The channel half of that marker.</summary>
        public const int AllChannels = int.MinValue;
    }
}

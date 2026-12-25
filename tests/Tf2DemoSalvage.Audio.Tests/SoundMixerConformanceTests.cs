using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>TF2's mix groups, <c>scripts/soundmixers.txt</c>, as the engine reads and applies them (B1019).</summary>
/// <remarks>
/// **Decompiled, the mix read in disassembly**, x64 engine.dll build 1007. The mixer is closed, so the names are ours:
///
/// <code>
/// 0x1800260a0  the load: tokens to the first '{', then rows of eleven to '}', at most 80; then mixers of (group, value)
///              pairs, at most 32, every value -1 until set. A name keeps 31 characters.
/// 0x180025280  group ids, by first row. A LATER row of a name already numbered keeps id -1.
/// 0x180027350  a sound's directory rows: those whose directory is in its name ('\' made '/'), any case; the first eight.
/// 0x180025e40  a channel's groups, once, at its start: rows in order whose directory (one of those eight, or none),
///              class (a substring of the source entity's client class name), channel, minimum and maximum soundlevel all
///              hold, the first eight. An id of -1 takes one of the eight places.
/// 0x18002a10e  the mix, each spatialize: the groups in order, -1 skipped; a running minimum of their ducks; the first
///              with a value in the mixer gives value * minimum; none gives the minimum.
/// 0x1800268a0  the choice, each paint: any case; a name no mixer has keeps the last.
/// 0x180026940  the ducking, at most every 0.1 s of the host's clock
/// </code>
/// </remarks>
[TestFixture]
public sealed class SoundMixerConformanceTests
{
    /// <summary>Rows in the script's own order of columns: name, directory, class, channel, min, max, priority, is ducked, causes, to, threshold.</summary>
    private const string Rules =
        """
        // a comment { with braces }
        "GROUPRULES"
        {
            "Hits"    "impact_bullet"  ""       ""            ""     ""    "50" "0" "0" "100" "40"
            "Suit"    "fvox/"          "Player" ""            ""     ""    "50" "0" "0" "100" "40" // trailing
            "Fixed"   ""               ""       "CHAN_STATIC" ""     "60"  "50" "0" "0" "100" "40"
            "Ambient" "ambient/"       ""       ""            ""     ""    "20" "1" "0" "60"  "40"
            "Dialog"  "vo/"            ""       ""            ""     ""    "60" "0" "1" "100" "20"
            "Dialog"  "combined/"      ""       ""            ""     ""    "60" "0" "1" "100" "20"
            "Weapons" "weapon"         ""       ""            "120"  ""    "50" "0" "0" "100" "40"
            "All"     ""               ""       ""            ""     ""    "50" "0" "0" "100" "40"
        }
        "Default_Mix"
        {
            "Hits"     "0.67"
            "Suit"     ".56"
            "Fixed"    "0.5"
            "Weapons"  "0.79"
            "Nobody"   "0.3"
            "All"      "0.72"
        }
        "FreezeCam_Only" { "Dialog" "0.72" "All" "0.01" }
        "No_All" { "Weapons" "0.9" }
        """;

    /// <summary>TF2's own times: attack 0.5 s, release 2.5 s.</summary>
    private static readonly SpeechDucking Engine = SpeechDucking.Engine;

    /// <summary>A mixer over a script, <see cref="Rules"/> by default.</summary>
    internal static SoundMixer Mixer(string script = Rules) => SoundMixer.Read(Encoding.UTF8.GetBytes(script)).ShouldNotBeNull();

    private static float Of(SoundMixer mixer, string name, string? owner = null, int channel = 0, int soundLevel = 75) =>
        mixer.Of(mixer.GroupsOf(new MixSource(name, owner, soundLevel), channel));

    [TestCase(")physics/concrete/impact_bullet1.wav", null, 0, 75, 0.67f, TestName = "Of_ASoundADirectoryRowNames_IsThatGroups")]
    [TestCase("Physics\\IMPACT_BULLET1.wav", null, 0, 75, 0.67f, TestName = "Of_ANameInAnotherCase_StillMatches")]
    [TestCase("misc\\fvox\\bell.wav", "CTFPlayer", 0, 75, 0.56f, TestName = "Of_ABackslashInTheName_IsMadeASlash")]
    [TestCase("fvox/bell.wav", null, 0, 75, 0.72f, TestName = "Of_AClassRowWithNoEntity_DoesNotMatch")]
    [TestCase("fvox/bell.wav", "CObjectSentrygun", 0, 75, 0.72f, TestName = "Of_AClassRowAndAnotherClass_DoesNotMatch")]
    [TestCase("weapons/shot.wav", "CTFPlayer", 1, 120, 0.79f, TestName = "Of_AtTheMinimumSoundLevel_Matches")]
    [TestCase("weapons/shot.wav", "CTFPlayer", 1, 119, 0.72f, TestName = "Of_BelowTheMinimumSoundLevel_DoesNotMatch")]
    [TestCase("weapons/shot.wav", "CTFPlayer", 1, 256 + 120, 0.79f, TestName = "Of_ACompatibilitySoundLevel_Is256Less")]
    [TestCase("doors/hum.wav", null, 6, 60, 0.5f, TestName = "Of_OnTheRowsChannelAtItsMaximum_Matches")]
    [TestCase("doors/hum.wav", null, 6, 61, 0.72f, TestName = "Of_AboveTheMaximumSoundLevel_DoesNotMatch")]
    [TestCase("doors/hum.wav", null, 5, 60, 0.72f, TestName = "Of_OnAnotherChannel_DoesNotMatch")]
    public void Of_AChannelARowMatches_IsThatGroupsValue(string name, string? owner, int channel, int soundLevel, float expected) =>
        Of(Mixer(), name, owner, channel, soundLevel).ShouldBe(expected);

    /// <summary>`Default_Mix` is chosen from the first, so nothing sounds unmixed.</summary>
    [Test]
    public void Choose_ByName_TakesTheMixerInAnyCaseAndKeepsTheLastForAnUnknownOne()
    {
        SoundMixer mixer = Mixer();
        Of(mixer, "doors/hum.wav").ShouldBe(0.72f);

        mixer.Choose("freezecam_only");
        Of(mixer, "doors/hum.wav").ShouldBe(0.01f);
        Of(mixer, "vo/hello.mp3").ShouldBe(0.72f);

        mixer.Choose("Menu_Only");
        Of(mixer, "doors/hum.wav").ShouldBe(0.01f, "0x1800268a0 returns with the last still chosen");
    }

    /// <summary>A group the mixer gives nothing is passed over, and a sound none of whose groups has a value plays at its duck, 1.</summary>
    [Test]
    public void Of_ASoundNoGroupOfWhichHasAValue_IsOne()
    {
        SoundMixer mixer = Mixer();
        mixer.Choose("No_All");

        Of(mixer, "doors/hum.wav").ShouldBe(1f);
        Of(mixer, "weapons/shot.wav", soundLevel: 130).ShouldBe(0.9f);
    }

    /// <summary>Zero is a value, not unset: `0.0 &lt;= value`.</summary>
    [Test]
    public void Of_AGroupAtZero_IsSilent() =>
        Of(Mixer("\"R\" { \"All\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" } \"Default_Mix\" { \"All\" \"0\" }"), "a.wav").ShouldBe(0f);

    /// <summary>
    /// The second row of a name has no id (0x180025280 leaves -1), so a sound only it matches is not in the group: in the
    /// shipped script `physics/` for "Player", `ui/` for "UI" and `combined/` for "Dialog".
    /// </summary>
    [Test]
    public void GroupsOf_TheSecondRowOfAName_GivesNoGroup()
    {
        SoundMixer mixer = Mixer();
        mixer.Choose("FreezeCam_Only");

        Of(mixer, "vo/hello.mp3").ShouldBe(0.72f, "the control: the first row's");
        Of(mixer, "combined/hello.mp3").ShouldBe(0.01f);
    }

    /// <summary>Eight places a channel: the ninth row that matches is never on it.</summary>
    [Test]
    public void GroupsOf_NineRowsThatMatch_KeepsTheFirstEight()
    {
        static string Script(int before) =>
            "\"R\" {" + string.Concat(Enumerable.Range(0, before).Select(static row => $"\"g{row}\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\"\n")) +
            "\"All\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" } \"Default_Mix\" { \"All\" \"0.5\" }";

        Of(Mixer(Script(7)), "a.wav").ShouldBe(0.5f);
        Of(Mixer(Script(8)), "a.wav").ShouldBe(1f);
    }

    /// <summary>Eight directory rows a sound, though the class of an earlier one refuses it (0x180027350 asks the name alone).</summary>
    [Test]
    public void GroupsOf_ADirectoryPastTheSoundsEight_DoesNotMatch()
    {
        static string Script(int before) =>
            "\"R\" {" + string.Concat(Enumerable.Range(0, before).Select(static row => $"\"g{row}\" \"a\" \"NPC\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\"\n")) +
            "\"Last\" \"a\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" } \"Default_Mix\" { \"Last\" \"0.5\" }";

        Of(Mixer(Script(7)), "a.wav").ShouldBe(0.5f);
        Of(Mixer(Script(8)), "a.wav").ShouldBe(1f);
    }

    [TestCase("", TestName = "Read_AnEmptyFile_IsNull")]
    [TestCase("\"GROUPRULES\" { \"All\" \"\" \"\"", TestName = "Read_AFileCutInARow_IsNull")]
    [TestCase("\"GROUPRULES\" { }", TestName = "Read_NoMixer_IsNull")]
    [TestCase("\"R\" { \"All\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" } \"Default_Mix\" { \"All\"", TestName = "Read_AFileCutInAMixer_IsNull")]
    public void Read_ABrokenScript_IsNull(string script) => SoundMixer.Read(Encoding.UTF8.GetBytes(script)).ShouldBeNull();

    /// <summary>TF2 stops with an error; the viewer plays on, everything at 1 (docs/ABOVE-VALVE.md).</summary>
    [Test]
    public void Load_NoScript_IsNull()
    {
        List<string> asked = [];

        SoundMixer.Load(path => { asked.Add(path); return null; }, NullLogger.Instance).ShouldBeNull();
        asked.ShouldBe(["scripts/soundmixers.txt"]);
        SoundMixer.Load(static _ => Encoding.UTF8.GetBytes(Rules), NullLogger.Instance).ShouldNotBeNull();
    }

    /// <summary>One channel's groups and its last volume, as a paint reads it.</summary>
    private static (int[] Groups, float Volume)[] Channel(SoundMixer mixer, string name, float volume) =>
        [(mixer.GroupsOf(new MixSource(name, null, 75), 0), volume)];

    /// <summary>A paint a second of the host's clock after the last, so one that steps the ducking.</summary>
    private static void Step(SoundMixer mixer, (int[] Groups, float Volume)[] channels, float speechDuck = 1f)
    {
        mixer.HostTime += 1f;
        mixer.Paint(Engine, speechDuck, channels);
    }

    /// <summary>
    /// A voice line ducks the ambience: 0x180026940 sums what each causing group plays at, and a ducked group of lower
    /// priority eases to its share, `(1 - 0.6) * (0.1 / 0.5)` = 0.08 each tenth of a second down and `(1 - 0.6) * (0.1 / 2.5)`
    /// = 0.016 back up.
    /// </summary>
    [Test]
    public void Paint_AVoiceLineOverItsThreshold_EasesTheAmbienceToItsShareAndBack()
    {
        SoundMixer mixer = Mixer();
        (int[] Groups, float Volume)[] hum = Channel(mixer, "ambient/hum.wav", 0.5f);
        (int[] Groups, float Volume)[] talking = [.. hum, .. Channel(mixer, "vo/hello.mp3", 0.21f)];

        Step(mixer, talking);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.92f, 1e-5f);
        Of(mixer, "vo/hello.mp3").ShouldBe(0.72f, "nothing ducks what is not ducked");

        for (int tenth = 0; tenth < 9; tenth++)
        {
            Step(mixer, talking);
        }

        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.6f, 1e-5f, "it stops at its share");

        Step(mixer, hum);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.616f, 1e-5f);

        mixer.Settle();
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f);
    }

    /// <summary>The threshold is strict (`threshold &lt; total`), and is the script's integer times 0.01 as a float.</summary>
    [Test]
    public void Paint_AVoiceLineAtItsThreshold_DucksNothing()
    {
        SoundMixer mixer = Mixer();
        (int[] Groups, float Volume)[] at = [.. Channel(mixer, "ambient/hum.wav", 0.5f), .. Channel(mixer, "vo/hello.mp3", 20 * 0.01f)];

        Step(mixer, at);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f);
    }

    /// <summary>With no ducked group sounding nothing moves, not even back.</summary>
    [Test]
    public void Paint_WithNoDuckedGroupSounding_LeavesEveryDuckWhereItWas()
    {
        SoundMixer mixer = Mixer();
        (int[] Groups, float Volume)[] line = Channel(mixer, "vo/hello.mp3", 0.5f);

        Step(mixer, [.. Channel(mixer, "ambient/hum.wav", 0.5f), .. line]);
        float ducked = Of(mixer, "ambient/hum.wav");
        ducked.ShouldBeLessThan(0.72f);

        Step(mixer, Channel(mixer, "ambient/hum.wav", 0f));
        Of(mixer, "ambient/hum.wav").ShouldBe(ducked, "a channel at 0 is not sounding");
    }

    /// <summary>
    /// At most every 0.1 s of the host's clock, however many frames: `|host_time - last| &lt; 0.1` returns. So none while
    /// playback is paused, when that clock stands still, and one at once after a seek back, which moves it.
    /// </summary>
    [Test]
    public void Paint_ByTheHostsClock_StepsOncePerTenthAndNeverWhileItStands()
    {
        SoundMixer mixer = Mixer();
        (int[] Groups, float Volume)[] talking = [.. Channel(mixer, "ambient/hum.wav", 0.5f), .. Channel(mixer, "vo/hello.mp3", 0.5f)];
        Step(mixer, talking);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.92f, 1e-5f);

        for (int frame = 0; frame < 100; frame++)
        {
            mixer.Paint(Engine, 1f, talking);
        }

        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.92f, 1e-5f, "paused");

        mixer.HostTime += 0.06f;
        mixer.Paint(Engine, 1f, talking);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.92f, 1e-5f);

        mixer.HostTime += 0.06f;
        mixer.Paint(Engine, 1f, talking);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.84f, 1e-5f);

        mixer.HostTime -= 0.5f;
        mixer.Paint(Engine, 1f, talking);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f * 0.76f, 1e-5f);
    }

    /// <summary>`priority &lt; other's`, strictly: a causing group of the ducked one's own priority leaves it alone.</summary>
    [TestCase("20", 0.5f)]
    [TestCase("21", 0.46f)]
    public void Paint_ByPriority_DucksOnlyTheLower(string causing, float expected)
    {
        SoundMixer mixer = Mixer(
            "\"R\" { \"Low\" \"hum\" \"\" \"\" \"\" \"\" \"20\" \"1\" \"0\" \"60\" \"40\" "
            + $"\"High\" \"vo\" \"\" \"\" \"\" \"\" \"{causing}\" \"0\" \"1\" \"100\" \"20\" }}"
            + " \"Default_Mix\" { \"Low\" \"0.5\" }");

        Step(mixer, [.. Channel(mixer, "hum.wav", 0.5f), .. Channel(mixer, "vo.wav", 0.5f)]);

        Of(mixer, "hum.wav").ShouldBe(expected, 1e-5f);
    }

    /// <summary>
    /// At the 80th row the loop breaks without reading its '}' (`0x4f &lt; count`), which is then the name of the first mixer:
    /// "Default_Mix" is read as a group of it, its '{' as that group's value, and its values as the brace's. So no mixer is
    /// called "Default_Mix", none is chosen, and everything plays at 1: TF2's own mistake, kept.
    /// </summary>
    [TestCase(79, 0.5f)]
    [TestCase(80, 1f)]
    public void Read_ATableOfEightyRows_TakesItsClosingBraceAsAMixersName(int rows, float expected)
    {
        string script = "\"R\" {" + string.Concat(Enumerable.Range(0, rows - 1).Select(static row => $"\"g{row}\" \"none{row}\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\"\n")) +
            "\"All\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" } \"Default_Mix\" { \"All\" \"0.5\" } \"Other\" { \"All\" \"0.25\" }";
        SoundMixer mixer = Mixer(script);

        Of(mixer, "a.wav").ShouldBe(expected);
        mixer.Choose("}");
        Of(mixer, "a.wav").ShouldBe(0.5f, "at 79 no mixer has that name and the default stands; at 80 it holds the default's values");
        mixer.Choose("Other");
        Of(mixer, "a.wav").ShouldBe(0.25f, "the mixers after it are read as ever");
    }

    /// <summary>31 characters of a name are kept, of a directory's as of a group's, and a mixer's value is matched to the kept one.</summary>
    [Test]
    public void Read_ANameOverThirtyOneCharacters_IsCutThere()
    {
        string cut = new('a', 31);
        SoundMixer mixer = Mixer(
            $"\"R\" {{ \"Long\" \"{cut}b\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" }} \"Default_Mix\" {{ \"Long\" \"0.5\" }} \"{cut}c\" {{ \"Long\" \"0.25\" }}");

        Of(mixer, cut + "z.wav").ShouldBe(0.5f, "the row asks for the first 31");
        Of(mixer, cut[1..] + "z.wav").ShouldBe(1f);
        mixer.Choose(cut);
        Of(mixer, cut + "z.wav").ShouldBe(0.25f);
    }

    /// <summary>A channel name the loader has not leaves the field as the table was zeroed: `CHAN_AUTO`, not any.</summary>
    [Test]
    public void Read_AnUnknownChannelName_IsChannelZero()
    {
        SoundMixer mixer = Mixer("\"R\" { \"G\" \"\" \"\" \"CHAN_STREAM\" \"\" \"\" \"\" \"\" \"\" \"\" \"\" } \"Default_Mix\" { \"G\" \"0.5\" }");

        Of(mixer, "a.wav", channel: 0).ShouldBe(0.5f);
        Of(mixer, "a.wav", channel: 5).ShouldBe(1f);
    }

    /// <summary>`snd_disable_mixer_duck` is read by the mix itself, which then takes every duck as 1 at once, and stops the steps.</summary>
    [Test]
    public void Of_WithTheMixersDuckOff_MixesAtOneAndStepsNothing()
    {
        SoundMixer mixer = Mixer();
        (int[] Groups, float Volume)[] talking = [.. Channel(mixer, "ambient/hum.wav", 0.5f), .. Channel(mixer, "vo/hello.mp3", 0.5f)];
        Step(mixer, talking);
        float ducked = Of(mixer, "ambient/hum.wav");
        ducked.ShouldBeLessThan(0.72f);

        mixer.DuckingOff = true;
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f, "with no paint between");

        Step(mixer, talking);
        mixer.DuckingOff = false;
        Of(mixer, "ambient/hum.wav").ShouldBe(ducked, "the duck stayed where it was");
    }

    /// <summary>While the speech ducker (B719) is down this one aims at 1, so nothing is ducked twice (`1.0 &lt;= duck`).</summary>
    [Test]
    public void Paint_WhileSpeechDucks_AimsAtOne()
    {
        SoundMixer mixer = Mixer();
        (int[] Groups, float Volume)[] talking = [.. Channel(mixer, "ambient/hum.wav", 0.5f), .. Channel(mixer, "vo/hello.mp3", 0.5f)];

        Step(mixer, talking, speechDuck: 0.99f);
        Of(mixer, "ambient/hum.wav").ShouldBe(0.72f);
    }
}

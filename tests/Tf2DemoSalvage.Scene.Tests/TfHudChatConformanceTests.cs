using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudChat` over `CBaseHudChat` (game/client/tf/tf_hud_chat.cpp, hud_basechat.cpp): messages into the history.</summary>
/// <remarks>
/// The local player is 1, RED. Player 2 "Blue" is BLU. `TF_Chat_All` is TF's own: the name in the player's colour, then
/// the text in the normal one. The chat scheme's name colours are distinct so each range can be told apart.
/// </remarks>
public sealed class TfHudChatConformanceTests
{
    private const string BlueName = "10 20 30 255";
    private const string Yellow = "40 50 60 255";

    [Test]
    public void SayText2_APlayersChat_WritesTheLineWithTheNameInTheirTeamColour()
    {
        TfHudChat chat = Built();

        chat.HandleUserMessage(SayText2(2, true, "TF_Chat_All", "Blue", "hi"), State());

        chat.History.Text.ShouldBe("\nBlue :  hi");
        Painted(chat).ShouldBe([("Blue", "10 20 30 255"), (" :  hi", "40 50 60 255")]);
    }

    /// <summary>One the recorder never was near has his team's color too: the chat asks `g_PR` (tf_hud_chat.cpp:320, B1321).</summary>
    [Test]
    public void SayText2_OfOneTheRecorderNeverSaw_IsInHisTeamsColor()
    {
        TfHudChat chat = Built();
        HudState state = State();

        chat.HandleUserMessage(
            SayText2(2, true, "TF_Chat_All", "Blue", "hi"),
            state with { Players = [state.Players![0]], ScoreboardPlayers = [new SceneScoreboardPlayer(2) { Connected = true, Team = 3 }] });

        Painted(chat)[0].ShouldBe(("Blue", "10 20 30 255"));
    }

    /// <summary>A win panel hides all of "mid", and the chat is of that group on an Xbox 360 only (tf_hud_chat.cpp:176-178, seen in TF2, B1324).</summary>
    [Test]
    public void ShouldDraw_UnderAWinPanel_Stays()
    {
        TfHudChat chat = Built();
        HudViewport viewport = HudViewport.Of(chat).ShouldNotBeNull();

        viewport.HideRenderGroup("mid", true);
        HudVisibility.ShouldDraw(State(), chat).ShouldBeTrue();
        viewport.HideRenderGroup("global", true);
        HudVisibility.ShouldDraw(State(), chat).ShouldBeFalse("the control");
    }

    /// <summary>The line that sizes the history asks for a "ChatFont" out of proportion, which TF2's own scheme has not, and is as tall as "Default" then: *measured* in TF2 (B1330).</summary>
    [TestCase("only", 13)]
    [TestCase("0", 14)]
    public void ApplySchemeSettings_TheLineThatSizesTheHistory_FallsBackToTheDefaultFont(string proportional, int tall)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes($$"""
                Scheme { Colors { } Borders { } Fonts {
                    Default { isproportional only 1 { name "Verdana" tall 13 yres "600 767" } }
                    ChatFont { isproportional "{{proportional}}" 1 { name "Verdana" tall 14 yres "600 767" } }
                } }
                """),
            "scheme.res",
            static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiFontManager manager = new(new FakeGdi());
        VguiSchemeFonts fonts = VguiSchemeFonts.Load(scheme, manager, static _ => null, "english", 720);
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 720), scheme.Find("Fonts")!, 1280, 720, "english", fonts) { Surface = new TextRecorder() };
        TfHudChatLine line = new(new HudViewport { Wide = 1280, Tall = 720, Context = context }, "ChatLine1");

        line.PerformApplySchemeSettings(context);

        line.TextFont.ShouldBeSameAs(fonts.GetFont(tall == 13 ? "Default" : "ChatFont", proportional: tall == 13));
        line.TextFont.ShouldNotBeNull();
    }

    /// <summary>`scripts/voicecommands.txt` as the game ships it, cut to two menus.</summary>
    private const string VoiceMenus = """
        "voicemenus"
        {
            "menu_1" { "item_1" { "subtitle" "#Voice_Menu_Medic" } }
            "menu_2" { "item_1" { "menu_label" "#Voice_Menu_Help" } "item_2" { "subtitle" "plain words" } }
        }
        """;

    private static SceneUserMessage Spoken(int client, int menu, int item) =>
        new(0, 25, (byte[])[(byte)client, (byte)menu, (byte)item]) { Name = SceneUserMessage.VoiceSubtitle };

    /// <summary>`MsgFunc_VoiceSubtitle` (hud_basechat.cpp:958-1017): "%c(%s) %s%c: %s", the prefix and the name in his color.</summary>
    [TestCase(0, 0, "MEDIC!")]
    [TestCase(1, 1, "plain words")]
    [TestCase(1, 0, "")]
    [TestCase(7, 0, "")]
    public void VoiceSubtitle_ALineOfAMenu_IsWrittenWithWhoSaidIt(int menu, int item, string words)
    {
        TfHudChat chat = Built();

        chat.HandleUserMessage(Spoken(2, menu, item), State());

        chat.History.Text.ShouldBe($"\n(Voice) Blue: {words}");
        Painted(chat).ShouldBe([("(Voice) Blue", BlueName), ($": {words}", Yellow)]);
    }

    [Test]
    public void VoiceSubtitle_WithTextMessagesOff_IsNotWritten()
    {
        TfHudChat chat = Built();
        HudState state = State();

        chat.HandleUserMessage(Spoken(2, 0, 0), state with { ConVars = state.ConVars with { Client = static name => name == "cl_showtextmsg" ? "0" : null } });

        chat.History.Text.ShouldBe(string.Empty);
    }

    /// <summary>An enemy spy in our colors speaks as the one he is dressed as (tf_hud_chat.cpp:325-333, :366-394); one of ours does not.</summary>
    [TestCase(3, "Mate", "70 80 90 255")]
    [TestCase(2, "Blue", "70 80 90 255")]
    public void VoiceSubtitle_ASpyDressedAsOurs_SpeaksAsHisDisguiseToHisEnemies(int team, string name, string color)
    {
        TfHudChat chat = Built();
        HudState state = State();
        ScenePlayer spy = new(2, 0f, 0f, 0f, team, 125, 8, Conditions: new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0), DisguiseTeam: 2)
        {
            DisguiseTarget = 3,
        };

        chat.HandleUserMessage(
            Spoken(2, 0, 0),
            state with { Players = [state.Players![0], spy], Names = new Dictionary<int, string> { [1] = "Me", [2] = "Blue", [3] = "Mate" } });

        Painted(chat)[0].ShouldBe(($"(Voice) {name}", color));
    }

    [Test]
    public void Prints_AVoiceSubtitle_IsChatAndAnotherNamedMessageIsNot()
    {
        TfHudChat.Prints(Spoken(2, 0, 0)).ShouldBeTrue();
        TfHudChat.Prints(Spoken(2, 0, 0) with { Name = SceneUserMessage.MvmVictory }).ShouldBeFalse();
    }

    [Test]
    public void SayText2_AColorCodeInTheChatText_IsTakenOutAndItsDigitsStay()
    {
        // `FilterColoredChat` (hud_basechat.cpp:161, 2026-12 SDK, B1372) drops the codes and nothing else; 7 is `COLOR_HEXCODE`.
        TfHudChat chat = Built();

        chat.HandleUserMessage(SayText2(2, true, "TF_Chat_All", "Blue", "a\u0003b\u0007FF0000c"), State());

        chat.History.Text.ShouldBe("\nBlue :  abFF0000c");
    }

    [Test]
    public void SayText_FromTheServer_IsInTheNormalColour()
    {
        TfHudChat chat = Built();

        chat.HandleUserMessage(Message(SceneUserMessage.SayText, [0], "server says", [1]), State());

        (chat.History.Text, Painted(chat).Single().Colour).ShouldBe(("\nserver says", Yellow));
    }

    [Test]
    public void TextMsg_ATalkMessage_LocalisesAndSubstitutes()
    {
        // HUD_PRINTTALK is 3; the string and up to four parameters, each looked up.
        TfHudChat chat = Built();

        chat.HandleUserMessage(Message(SceneUserMessage.TextMsg, [3], "#game_joined", "Blue", string.Empty, string.Empty, string.Empty), State());

        chat.History.Text.ShouldBe("\nBlue joined");
    }

    /// <summary>`cl_showtextmsg 0` (`hud_basechat.cpp:893`): no text message is read at all.</summary>
    [Test]
    public void TextMsg_WithTextMessagesOff_IsNotWritten()
    {
        TfHudChat chat = Built();
        HudState state = State();

        chat.HandleUserMessage(
            Message(SceneUserMessage.TextMsg, [3], "#game_joined", "Blue", string.Empty, string.Empty, string.Empty),
            state with { ConVars = state.ConVars with { Client = static name => name == "cl_showtextmsg" ? "0" : null } });

        chat.History.Text.ShouldBe(string.Empty);
    }

    /// <summary>A line of a voice menu said before a seek stands where playing would have left it (D270).</summary>
    [Test]
    public void Restore_AVoiceLine_IsInTheHistory()
    {
        TfHudChat chat = Built();

        chat.Restore([Spoken(2, 0, 0)], [], State());

        chat.History.Text.ShouldBe("\n(Voice) Blue: MEDIC!");
    }

    [Test]
    public void TextMsg_ACentrePrint_IsNotChat()
    {
        TfHudChat chat = Built();

        List<(string? Text, float Until)> printed = [];
        chat.CenterPrint = (text, until) => printed.Add((text, until));
        HudState state = State() with { CurTime = 10f };

        chat.HandleUserMessage(Message(SceneUserMessage.TextMsg, [4], "#game_joined", "Blue\n", string.Empty, string.Empty, string.Empty), state);
        chat.HandleUserMessage(Message(SceneUserMessage.TextMsg, [2], "for the console", string.Empty, string.Empty, string.Empty, string.Empty), state);

        chat.History.Text.ShouldBe(string.Empty);
        printed.ShouldBe([("Blue joined", 15f)]);
    }

    [Test]
    public void ChatPrintf_AnEmptyMessage_WritesNothing()
    {
        TfHudChat chat = Built();

        chat.HandleUserMessage(SayText2(2, true, "\u0001", string.Empty, string.Empty), State());

        chat.History.Text.ShouldBe(string.Empty);
    }

    [Test]
    public void SayText2_WantsToChat_PlaysHudChatMessage()
    {
        TfHudChat chat = Built();
        List<string> sounds = [];

        chat.SoundEmitter = sounds.Add;
        chat.HandleUserMessage(SayText2(2, true, "TF_Chat_All", "Blue", "hi"), State());

        sounds.ShouldBe(["HudChat.Message"]);
    }

    [Test]
    public void SayText2_AServerString_PlaysNoSound()
    {
        // `wantsToChat` false: only the `ChatPrintf`/sound pair inside that branch runs (hud_basechat.cpp:858).
        TfHudChat chat = Built();
        List<string> sounds = [];

        chat.SoundEmitter = sounds.Add;
        chat.HandleUserMessage(Message(SceneUserMessage.SayText2, [2, 0], "#game_joined", "Blue", string.Empty, string.Empty, string.Empty), State());

        sounds.ShouldBeEmpty();
    }

    [Test]
    public void SayText_APlayersLine_PlaysHudChatMessage()
    {
        TfHudChat chat = Built();
        List<string> sounds = [];

        chat.SoundEmitter = sounds.Add;
        chat.HandleUserMessage(Message(SceneUserMessage.SayText, [2], "hi", [1]), State());

        sounds.ShouldBe(["HudChat.Message"]);
    }

    [Test]
    public void HltvChat_TheEvent_IsTheLocalPlayersSourceTvLine()
    {
        TfHudChat chat = Built();
        SceneGameEvent said = new(0, "hltv_chat", new Dictionary<string, object?> { ["text"] = "caster" }, new Dictionary<int, PlayerInfo>()) { Read = 0 };

        chat.HandleGameEvent(said, State());

        chat.History.Text.ShouldBe("\n(SourceTV) caster");
    }

    [Test]
    public void InsertFade_AfterTheSaytextTime_TheLineFadesOut()
    {
        // `hud_saytext_time` 12, faded over the last `CHAT_HISTORY_IDLE_FADE_TIME` 2.5 of it, on the wall clock.
        TfHudChat chat = Built();

        chat.HandleUserMessage(SayText2(2, true, "TF_Chat_All", "Blue", "hi"), State());
        Clock = 100 + 13;

        Painted(chat).ShouldBeEmpty();
    }

    /// <summary>
    /// **A restored history draws its next line where a history that lived on does** (D270, above Valve; B1012): thirty lines
    /// one at a time, each laid out, and all faded, against a chat that showed something else and is handed the same thirty
    /// at once. The line said next is drawn at one height in both, below the first row; nothing else is drawn, nothing sounds.
    /// </summary>
    [Test]
    public void Restore_LinesSaidBefore_DrawTheNextLineWhereTheyWouldHave()
    {
        SceneUserMessage[] said = [.. Enumerable.Range(0, 30).Select(static at => SayText2(2, true, "TF_Chat_All", "Blue", $"line {at}"))];
        SceneUserMessage next = SayText2(2, true, "TF_Chat_All", "Blue", "next");
        SceneGameEvent cast = new(0, "hltv_chat", new Dictionary<string, object?> { ["text"] = "caster" }, new Dictionary<int, PlayerInfo>()) { Read = 0 };
        TfHudChat lived = Built();

        lived.HandleGameEvent(cast, State());

        foreach (SceneUserMessage message in said)
        {
            lived.HandleUserMessage(message, State());
            lived.History.Think();
        }

        Clock = 200;
        lived.HandleUserMessage(next, State());

        List<string> expected = Glyphs(lived);
        List<string> sounds = [];
        TfHudChat restored = Built();

        restored.SoundEmitter = sounds.Add;
        restored.HandleUserMessage(SayText2(2, true, "TF_Chat_All", "Blue", "from the future"), State());
        sounds.Clear();
        restored.Restore(said, [cast], State());

        sounds.ShouldBeEmpty();

        restored.HandleUserMessage(next, State());

        Glyphs(restored).ShouldBe(expected);
        restored.History.Text.ShouldBe(lived.History.Text);
        sounds.ShouldBe(["HudChat.Message"], "the control: the line said after it sounds");
        string.Concat(expected.Select(static glyph => glyph[0])).ShouldBe("Blue :  next", "the control: nothing else is drawn");
        int.Parse(expected[0].Split(',')[1], System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBeGreaterThan(100, "the control: a full page puts it at the bottom");

        static List<string> Glyphs(TfHudChat chat)
        {
            TextRecorder surface = new();

            chat.History.Think();
            chat.History.Paint(surface, null!);

            return surface.Glyphs;
        }
    }

    private static double Clock { get; set; } = 100;

    internal static HudState State() =>
        new(true, true, 0, 125, true, CurTime: 5f, Team: 2, LocalIndex: 1,
            Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 125, 1), new ScenePlayer(2, 0f, 0f, 0f, 3, 125, 1)],
            Names: new Dictionary<int, string> { [1] = "Me", [2] = "Blue" });

    private static SceneUserMessage SayText2(int client, bool wantsToChat, params string[] strings) =>
        Message(SceneUserMessage.SayText2, [(byte)client, (byte)(wantsToChat ? 1 : 0)], strings);

    private static SceneUserMessage Message(int type, byte[] head, params string[] strings)
    {
        List<byte> body = [.. head];

        foreach (string text in strings)
        {
            body.AddRange(Encoding.UTF8.GetBytes(text));
            body.Add(0);
        }

        return new SceneUserMessage(0, type, body.ToArray());
    }

    private static SceneUserMessage Message(int type, byte[] head, string text, byte[] tail) =>
        new(0, type, (byte[])[.. head, .. Encoding.UTF8.GetBytes(text), 0, .. tail]);

    /// <summary>Each run the history draws, and the colour it is drawn in.</summary>
    internal static List<(string Text, string Colour)> Painted(TfHudChat chat)
    {
        TextRecorder surface = new();

        chat.History.Think();
        chat.History.Paint(surface, null!);

        return [.. surface.Runs];
    }

    /// <param name="words">More of the game's strings.</param>
    /// <param name="items">The item schema.</param>
    internal static TfHudChat Built(IReadOnlyDictionary<string, string>? words = null, ItemSchema? items = null)
    {
        Clock = 100;

        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes($$"""
                Scheme
                {
                    Colors { }
                    BaseSettings { "TFColors.ChatTextBlue" "{{BlueName}}" "TFColors.ChatTextRed" "70 80 90 255" "TFColors.ChatTextYellow" "{{Yellow}}" "QualityColorUnique" "1 2 3 255" "ItemRarityRare" "4 5 6 255" }
                    Borders { }
                    Fonts { }
                }
                """),
            "scheme.res",
            _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);
        Dictionary<string, string> strings = new(System.StringComparer.OrdinalIgnoreCase)
        {
            ["TF_Chat_All"] = "\u0003%s1\u0001 :  %s2",
            ["game_joined"] = "%s1 joined",
            ["Voice"] = "Voice",
            ["Voice_Menu_Medic"] = "MEDIC!",
        };

        foreach ((string token, string word) in words ?? new Dictionary<string, string>())
        {
            strings[token] = word;
        }

        VguiContext context = new(colours, VguiBorders.Load(scheme, colours, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Localize = token => strings.GetValueOrDefault(token.TrimStart('#')),
            Read = static path => path == "scripts/voicecommands.txt" ? Encoding.UTF8.GetBytes(VoiceMenus) : null,
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context, Items = items };
        TfHudChat chat = new(viewport) { Wide = 280, Tall = 120 };

        chat.PerformApplySchemeSettings(context);
        chat.History.Clock = () => Clock;
        chat.History.TextFont = new VguiFontAmalgam();
        chat.History.Surface = new TextRecorder();
        (chat.History.Wide, chat.History.Tall) = (260, 200);
        return chat;
    }
}

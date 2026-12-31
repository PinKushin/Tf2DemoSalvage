using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>What a `HudMsg` says (message.cpp:817-866): where, in what colors, how it comes and goes, and the words.</summary>
/// <param name="X">From 0 at the left to 1, below 0 from the right, -1 in the middle.</param>
/// <param name="Y">The same from the top.</param>
/// <param name="First">`r1`, `g1` and `b1`: the words' color.</param>
/// <param name="Second">`r2`, `g2` and `b2`: a letter's as it is written, in effect 2.</param>
/// <param name="Effect">0 fades in and out, 1 is the same, 2 is written out a letter at a time.</param>
/// <param name="FadeIn">Seconds; a letter's, in effect 2.</param>
/// <param name="FadeOut">Seconds.</param>
/// <param name="Hold">Seconds.</param>
/// <param name="Write">`fxtime`: how long a letter keeps the second color.</param>
/// <param name="Text">The words.</param>
/// <param name="Bytes">`strlen` of them.</param>
public sealed record HudTextMessage(
    float X, float Y, (byte Red, byte Green, byte Blue) First, (byte Red, byte Green, byte Blue) Second, int Effect,
    float FadeIn, float FadeOut, float Hold, float Write, string Text, int Bytes)
{
    private const int HeadBytes = 34, TextBytes = 511;

    /// <summary>`MsgFunc_HudMsg` (:817): the channel, and what is said on it. A field the body ends in or before is 0, as `bf_read` answers.</summary>
    /// <param name="body">The message's body.</param>
    /// <returns>Both.</returns>
    public static (int Channel, HudTextMessage Message) Read(ReadOnlySpan<byte> body)
    {
        ReadOnlySpan<byte> words = body[Math.Min(body.Length, HeadBytes)..];
        int end = words.IndexOf((byte)0);
        words = words[..Math.Min(end < 0 ? words.Length : end, TextBytes)];

        return (Byte(body, 0) % HudMessageSlots.Channels, new HudTextMessage(
            Float(body, 1), Float(body, 5), (Byte(body, 9), Byte(body, 10), Byte(body, 11)), (Byte(body, 13), Byte(body, 14), Byte(body, 15)), Byte(body, 17),
            Float(body, 18), Float(body, 22), Float(body, 26), Float(body, 30), Encoding.UTF8.GetString(words), words.Length));

        static byte Byte(ReadOnlySpan<byte> bytes, int at) => at < bytes.Length ? bytes[at] : (byte)0;

        static float Float(ReadOnlySpan<byte> bytes, int at) => at + sizeof(float) <= bytes.Length ? BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]) : 0f;
    }

    /// <summary>`endTime` of `Paint` (:669-684); 0 for a kind the client does not know.</summary>
    /// <param name="start">When it was said.</param>
    /// <returns>Until when it is up.</returns>
    public float Ends(float start) => Effect switch
    {
        0 or 1 => start + FadeIn + FadeOut + Hold,
        2 => start + (FadeIn * Bytes) + FadeOut + Hold,
        _ => 0f,
    };
}

/// <summary>`CHudMessage`'s sixteen places, `m_pMessages` and `m_startTime` (message.cpp:135-136), and the six channels a `HudMsg` writes to.</summary>
/// <remarks>
/// **A channel is one text, whichever places show it** (`TextMessageGet`): a message on it changes the words of the one that is up, and is shown a second time over
/// it, from its own start. Nothing takes the first away: the engine's own six have no `pClearMessage` (engine.dll `0x1804741a0`).
/// </remarks>
public sealed class HudMessageSlots
{
    /// <summary>`MAX_NETMESSAGE` (:39).</summary>
    public const int Channels = 6;

    /// <summary>`maxHUDMessages` (:46).</summary>
    private const int Places = 16;

    private readonly HudTextMessage?[] _channels = new HudTextMessage?[Channels];
    private readonly (int Channel, float Start)?[] _places = new (int, float)?[Places];

    /// <summary>Whether any place is taken.</summary>
    public bool Any => Array.Exists(_places, static place => place is not null);

    /// <summary>What is up: each message with when it began, in the order of the places.</summary>
    public IEnumerable<(HudTextMessage Message, float Start)> Up
    {
        get
        {
            foreach ((int Channel, float Start)? place in _places)
            {
                if (place is { } taken && _channels[taken.Channel] is { } message)
                {
                    yield return (message, taken.Start);
                }
            }
        }
    }

    /// <summary>`MsgFunc_HudMsg` (:817) and `MessageAdd` (:721): the first free place, or none.</summary>
    /// <param name="body">The message's body.</param>
    /// <param name="now">`gpGlobals->curtime`.</param>
    /// <remarks>
    /// *Interpolated*: what is over gives its place back here too, where TF2 waits for the next `Paint`; a seek's pre-roll paints nothing, and its places would fill.
    /// </remarks>
    public void Hear(ReadOnlySpan<byte> body, float now)
    {
        Step(now);
        (int channel, HudTextMessage message) = HudTextMessage.Read(body);
        _channels[channel] = message;
        int free = Array.FindIndex(_places, static place => place is null);

        if (free >= 0)
        {
            _places[free] = (channel, now);
        }
    }

    /// <summary>`Paint` (:686-702): what is over gives its place back, and so does what has no number for its time.</summary>
    /// <param name="now">`gpGlobals->curtime`.</param>
    public void Step(float now)
    {
        for (int at = 0; at < _places.Length; at++)
        {
            bool stays = _places[at] is { } taken && _channels[taken.Channel] is { } message && now <= message.Ends(taken.Start);

            if (!stays)
            {
                _places[at] = null;
            }
        }
    }

    /// <summary>`Reset` (:232), or another's state (D270).</summary>
    /// <param name="other">The other, or null for none up.</param>
    public void Take(HudMessageSlots? other)
    {
        for (int at = 0; at < _channels.Length; at++)
        {
            _channels[at] = other?._channels[at];
        }

        for (int at = 0; at < _places.Length; at++)
        {
            _places[at] = other?._places[at];
        }
    }
}

/// <summary>`CHudMessage` (message.cpp): what a server or a map writes on the screen where it likes, B1309.</summary>
/// <remarks>
/// *Not here*: `HudText`, a line of `scripts/titles.txt` by its name, and `GameTitle`, Half-Life 2's; of the 81 demos looked through none has either. The
/// box behind such a line is only theirs.
/// </remarks>
public sealed class TfHudMessage : VguiPanel, IHudElement
{
    /// <summary>`MAX_TEXTMESSAGE_CHARS` (:42): how many letters, lines and changes of font a frame draws, and no more.</summary>
    private const int MostCharacters = 2048;

    private VguiFontAmalgam? _font;

    /// <summary>`CHudMessage( pElementName )` (:183).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudMessage(HudViewport viewport)
        : base(viewport, "HudMessage") => PaintBackgroundEnabled = false;

    /// <summary>What is up.</summary>
    public HudMessageSlots Slots { get; } = new();

    /// <inheritdoc/>
    public override string ClassName => "CHudMessage";

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:601).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => Slots.Any && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;

        // `g_hFontTrebuchet24` (hud.cpp:495).
        _font = context.GetFont("CenterPrintText", proportional: true);
    }

    /// <summary>`MsgFunc_HudMsg` (:817), after which it is up in this same frame (:769).</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state when it came.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);

        Slots.Hear(message.Body.Span, state.CurTime);
        Visible = ShouldDraw(state);
    }

    /// <inheritdoc/>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        if (_font is not { } font || HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        float now = viewport.State.CurTime;
        int room = MostCharacters;
        Slots.Step(now);
        surface.DrawSetTextFont(font);

        foreach ((HudTextMessage message, float start) in Slots.Up)
        {
            Scan(surface, font, message, now - start, context, ref room);
        }
    }

    /// <summary>`MessageDrawScan` (:463) with `MessageScanStart` (:411), one message at one moment of its life.</summary>
    private static void Scan(IVguiSurface surface, VguiFontAmalgam font, HudTextMessage message, float time, VguiContext context, ref int room)
    {
        // "strip off any trailing newlines" (:476), for the lookup alone.
        string key = message.Text.Length > 0 && char.IsControl(message.Text[^1]) ? message.Text[..^1] : message.Text;
        string text = context.Localize?.Invoke(key.StartsWith('#') ? key[1..] : key) ?? message.Text;
        string[] lines = text.Split('\n');
        int widest = 0;

        foreach (string line in lines)
        {
            widest = Math.Max(widest, Width(line));
        }

        int fontTall = surface.GetFontTall(font), y = YPosition(message.Y, lines.Length * fontTall, context.ScreenTall);
        bool written = message.Effect == 2;
        float fadeStart = (written ? message.FadeIn * text.Length : message.FadeIn) + message.Hold;
        int fade = Fade();
        float letterTime = 0f;

        foreach (string line in lines)
        {
            int x = XPosition(message.X, Width(line), widest, context.ScreenWide);

            // `SetPosition` takes a place of the list, and so does each letter (:913-966).
            room--;

            foreach (char letter in line)
            {
                (int red, int green, int blue) = Color();

                if (room-- <= 0)
                {
                    return;
                }

                if (letter > ' ')
                {
                    surface.DrawSetTextColor(((byte)red, (byte)green, (byte)blue, (byte)(255 - fade)));
                    surface.DrawSetTextPos(x, y);
                    surface.DrawUnicodeChar(letter);
                }

                (int before, int wide, int after) = surface.GetCharAbcWide(font, letter);
                x += before + wide + after;
            }

            y += fontTall;
        }

        // `SetDefaultFont` (:595).
        room--;

        int Width(string line)
        {
            int width = 0;

            foreach (char letter in line)
            {
                width += surface.GetCharacterWidth(font, letter);
            }

            return width;
        }

        // `m_parms.fadeBlend` (:414-447): 0 is all there and 255 all gone. What is written out does not fade in, nor go with no time to go in.
        int Fade()
        {
            double gone = 0d;

            if (!written && time < message.FadeIn)
            {
                gone = (message.FadeIn - time) * (1.0 / message.FadeIn) * 255;
            }
            else if (time > fadeStart && message.FadeOut > 0f)
            {
                gone = (time - fadeStart) / message.FadeOut * 255;
            }
            else if (time > fadeStart && !written)
            {
                gone = 255d;
            }

            return Math.Clamp((int)gone, 0, 255);
        }

        // `MessageScanNextChar` (:329). A letter not yet written is black, which the font, being added, does not show.
        (int Red, int Green, int Blue) Color()
        {
            if (!written)
            {
                return Blend(message.First, default, fade);
            }

            letterTime += message.FadeIn;

            if (letterTime > time)
            {
                return default;
            }

            if (time > fadeStart)
            {
                return Blend(message.First, default, fade);
            }

            float since = time - letterTime;

            return since > message.Write ? Blend(message.First, default, 0) : Blend(message.First, message.Second, (int)(255 - ((since * (1.0 / message.Write) * 255.0) + 0.5)));
        }
    }

    /// <summary>`((src * (255-blend)) + (dest * blend)) >> 8` (:383-385): never quite the color asked for.</summary>
    private static (int Red, int Green, int Blue) Blend((byte Red, byte Green, byte Blue) from, (byte Red, byte Green, byte Blue) to, int blend)
    {
        int share = Math.Clamp(blend, 0, 255);

        return (Mix(from.Red, to.Red), Mix(from.Green, to.Green), Mix(from.Blue, to.Blue));

        int Mix(int one, int other) => ((one * (255 - share)) + (other * share)) >> 8;
    }

    /// <summary>`XPosition` (:275).</summary>
    private static int XPosition(float x, int width, int widest, int screen)
    {
        int place = x switch
        {
            -1f => (screen - width) / 2,
            < 0f => (int)(((1.0 + x) * screen) - widest),
            _ => (int)(x * screen),
        };

        return place + width > screen ? screen - width : Math.Max(place, 0);
    }

    /// <summary>`YPosition` (:303).</summary>
    private static int YPosition(float y, int height, int screen)
    {
        int place = y switch
        {
            -1f => (int)((screen - height) * 0.5),
            < 0f => (int)(((1.0 + y) * screen) - height),
            _ => (int)(y * screen),
        };

        return place + height > screen ? screen - height : Math.Max(place, 0);
    }
}

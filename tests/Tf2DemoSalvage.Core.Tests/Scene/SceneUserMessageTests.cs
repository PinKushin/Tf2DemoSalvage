using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The user messages `CBaseHudChat` hooks — `SayText`, `SayText2`, `TextMsg` — kept with their bodies, in stream order.</summary>
public sealed class SceneUserMessageTests
{
    [Test]
    public void UserMessages_ChatAndText_AreKeptVerbatimInOrder()
    {
        byte[] sayText2 = [1, 1, .. "TF_Chat_All\0"u8, .. "Blue\0"u8, .. "hi\0"u8, 0, 0];
        byte[] textMsg = [3, .. "#game_msg\0"u8, 0, 0, 0, 0];
        byte[] sayText = [0, .. "server\0"u8, 1];

        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoWithMessages(
            new UserMessage(ChatMessage.SayText2Type, "SayText2", sayText2.Length * 8, Body: sayText2),
            new UserMessage(SceneUserMessage.TextMsg, "TextMsg", textMsg.Length * 8, Body: textMsg),
            new UserMessage(SceneUserMessage.SayText, "SayText", sayText.Length * 8, Body: sayText),
            new UserMessage(0, "Geiger", 8, Body: new byte[] { 0 }), new UserMessage(6, SceneUserMessage.ResetHud, 8, Body: new byte[] { 0 }),
            new UserMessage(19, SceneUserMessage.HintText, 8, Body: new byte[] { 0 }), new UserMessage(20, SceneUserMessage.KeyHintText, 8, Body: new byte[] { 0 }),
            new UserMessage(9, SceneUserMessage.ShowMenu, 8, Body: new byte[] { 0 })));

        played.UserMessages.Select(static message => message.Name).Where(static name => name is not null).ShouldBe(
            [SceneUserMessage.ResetHud, SceneUserMessage.HintText, SceneUserMessage.KeyHintText, SceneUserMessage.ShowMenu], "what else the HUD hears by name (B1309)");
        played.UserMessages.Where(static message => message.Name is null).Select(message => (message.Tick, message.Type, System.Convert.ToHexString(message.Body.Span)))
            .ShouldBe(
            [
                (10, SceneUserMessage.SayText2, System.Convert.ToHexString(sayText2)),
                (10, SceneUserMessage.TextMsg, System.Convert.ToHexString(textMsg)),
                (10, SceneUserMessage.SayText, System.Convert.ToHexString(sayText)),
            ]);
        played.UserMessages.Count.ShouldBe(7, "none is kept that the HUD has no use for");
    }

    /// <summary>
    /// `Damage` as `MsgFunc_Damage` reads it (tf_hud_damageindicator.cpp:281-314, B1309): a clear bit is no place, and an axis not sent is 0, so a place of
    /// none is 0 0 0, the camera's own.
    /// </summary>
    [TestCase(false, false, null)]
    [TestCase(true, false, 0f)]
    [TestCase(true, true, -100f)]
    public void UserMessages_Damage_SaysHowMuchAndFromWhere(bool placed, bool sentX, float? x)
    {
        BitWriter body = new BitWriter().Write(45, 16).Write(0x40, 32).WriteBit(placed);

        if (placed)
        {
            body.WriteBit(sentX).WriteBit(false).WriteBit(false);
        }

        if (sentX)
        {
            // A `BitCoord`: whole, no fraction, negative, 99 + 1.
            body.WriteBit(true).WriteBit(false).WriteBit(true).Write(99, 14);
        }

        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoWithMessages(new UserMessage(18, "Damage", body.BitCount, Body: body.Build())));
        SceneUserMessage kept = played.UserMessages.ShouldHaveSingleItem();

        kept.Name.ShouldBe(SceneUserMessage.DamageName);
        SceneDamage damage = kept.Damage.ShouldNotBeNull();
        (damage.Amount, damage.From).ShouldBe((45, x is { } from ? new System.Numerics.Vector3(from, 0f, 0f) : null));
    }

    /// <summary>Through protocol 14 the message has no bit that says a place follows, and always has one, so its 49 bits with no axis are 0 0 0 (B1309).</summary>
    [TestCase(14, true)]
    [TestCase(15, false)]
    public void Of_AShortDamage_HasAPlaceOnlyInAnOldDemo(int protocol, bool placed) =>
        SceneDamage.Of([new("damage", 45)], bits: 49, protocol, curTime: 2f)
            .ShouldBe(new SceneDamage(45, placed ? default(System.Numerics.Vector3) : null, 2f));

    [Test]
    public void UserMessages_PlayerPickupWeapon_IsKeptByItsRegisteredName()
    {
        // `USER_MESSAGE( PlayerPickupWeapon )` (clientmode_tf.cpp:2469) fires `localplayer_pickup_weapon`; id 75 in today's
        // table, so it is matched by the name the reader gives the id, not by a number that moves between eras.
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoWithMessages(
            new UserMessage(75, "PlayerPickupWeapon", 0, Body: System.Array.Empty<byte>())));

        SceneUserMessage kept = played.UserMessages.ShouldHaveSingleItem();
        (kept.Tick, kept.Type, kept.Name).ShouldBe((10, 75, SceneUserMessage.PlayerPickupWeapon));
    }
}

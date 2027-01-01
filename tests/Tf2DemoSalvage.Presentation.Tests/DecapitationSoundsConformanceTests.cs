using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A decapitated corpse's `TFPlayer.Decapitated` (B762), sounded from the host's build (D283).</summary>
/// <remarks>
/// **Read from published source.** `C_TFRagdoll::OnDataChanged`, when it creates a ragdoll rather than gibs, follows
/// `CreateTFHeadGib` with `EmitSound( "TFPlayer.Decapitated" )` when `IsDecapitation()` (`c_tf_player.cpp:1239-1245`):
/// from the ragdoll entity, in the data-changed phase of the frame that builds the corpse.
/// </remarks>
public sealed class DecapitationSoundsConformanceTests
{
    private static readonly Dictionary<string, SoundScriptEntry> Scripts = new()
    {
        [DecapitationSounds.Name] = new SoundScriptEntry(
            DecapitationSounds.Name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["player/flow.wav"]),
    };

    [Test]
    public void For_ADecapitatedCorpseTheHostBuilt_EmitsTheSoundFromItInItsFrame()
    {
        SceneSound sound = DecapitationSounds.For([Corpse(20) with { BuiltTick = 302 }], Scripts).ShouldHaveSingleItem();

        (sound.Name, sound.Tick, sound.EntityIndex, sound.Script).ShouldBe(("player/flow.wav", 302, 77, DecapitationSounds.Name));
        (sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((1f, 2f, 3f));
        DecapitationSounds.For([Corpse(20) with { BuiltTick = 302, Stood = (4f, 5f, 6f) }], Scripts).ShouldHaveSingleItem().OriginX
            .ShouldBe(4f, "where he was drawn (B1094)");
        sound.Order.ShouldBe(new ClientSoundOrder(ClientSoundPhase.DataChanged, 0, 0));
    }

    /// <remarks>
    /// The controls: an ordinary kill is not a decapitation; a gibbed corpse takes the `CreateTFGibs` branch, which has no
    /// sound (`:1235-1237`); a placeholder, made and released inside one frame, never reaches `OnDataChanged`.
    /// </remarks>
    [Test]
    public void For_AnOrdinaryGibbedOrNeverBuiltCorpse_IsSilent()
    {
        SceneRagdoll built = Corpse(20) with { BuiltTick = 305 };

        DecapitationSounds.For(
            [Corpse(null) with { BuiltTick = 305 }, built with { Gib = true }, built with { LastTick = built.FirstTick - 1 }, Corpse(20)], Scripts)
            .ShouldBeEmpty();
    }

    /// <summary>What `CreateTFRagdoll` sounds first, in its order (`c_tf_player.cpp:730-740`, `:934-939`), and none of it on one in pieces (B1338).</summary>
    [Test]
    public void For_ACorpseOfGoldIceOrShocked_EmitsEachInTheEnginesOrder()
    {
        Dictionary<string, SoundScriptEntry> scripts = DecapitationSounds.Precached.ToDictionary(
            static name => name, static name => new SoundScriptEntry(name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), [name + ".wav"]));
        SceneRagdoll plain = Corpse(null) with { BuiltTick = 302 };

        Of(plain with { Gold = true, Ice = true, Electrocuted = true, DamageCustom = 20 })
            .ShouldBe(["Saxxy.TurnGold", "Icicle.TurnToIce", "TFPlayer.MedicChargedDeath", "TFPlayer.Decapitated"]);
        Of(plain with { DamageCustom = 35 }).ShouldBe(["Saxxy.TurnGold"], "an old demo's golden wrench");
        Of(plain).ShouldBeEmpty();
        Of(plain with { Gold = true, Gib = true }).ShouldBeEmpty();
        Of(plain with { Gold = true, Gib = true, Bombinomicon = true }).ShouldBe(["Bombinomicon.Explode"]);
        Of(plain with { Bombinomicon = true }).ShouldBeEmpty("it has not blown up");

        // Where it lay when it did, in the thinks of that frame (`c_tf_player.cpp:1097-1099`, B1305).
        SceneSound blast = DecapitationSounds.For(
            [plain with { Gib = true, Bombinomicon = true, BlownFrom = 0 }], scripts, blasts: new Dictionary<int, Vector3> { [0] = new(7f, 8f, 9f) }).ShouldHaveSingleItem();
        (blast.OriginX, blast.OriginY, blast.OriginZ, blast.Order.Phase).ShouldBe((7f, 8f, 9f, ClientSoundPhase.Simulate));

        // One in pieces at once: its entity was never put anywhere.
        SceneSound nowhere = DecapitationSounds.For(
            [plain with { Gib = true, Bombinomicon = true }], scripts, blasts: new Dictionary<int, Vector3> { [0] = new(7f, 8f, 9f) }).ShouldHaveSingleItem();
        (nowhere.OriginX, nowhere.OriginY, nowhere.OriginZ, nowhere.Order.Phase).ShouldBe((0f, 0f, 0f, ClientSoundPhase.DataChanged));

        IEnumerable<string?> Of(SceneRagdoll corpse) => DecapitationSounds.For([corpse], scripts).Select(static sound => sound.Script);
    }

    /// <summary>The corpses before `from` were sounded in the frames that built them.</summary>
    [Test]
    public void For_CorpsesAlreadySounded_AreNotSoundedAgain()
    {
        SceneRagdoll corpse = Corpse(20);

        DecapitationSounds.For([corpse with { BuiltTick = 300 }, corpse with { BuiltTick = 301 }], Scripts, from: 1)
            .Select(static sound => sound.Tick).ShouldBe([301]);
    }

    /// <summary>A decapitated corpse made at tick 300, built, with no build frame yet.</summary>
    internal static SceneRagdoll Corpse(int? damageCustom) =>
        new(77, 1, 5, 2, 1f, 2f, 3f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false, FirstTick: 300,
            LastTick: 400, DamageCustom: damageCustom);
}

using System.Collections.Generic;
using System.Linq;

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
    public void Between_ADecapitatedCorpseBuiltInTheSpan_EmitsTheSoundFromItInItsFrame()
    {
        SceneSound sound = DecapitationSounds.Between([Corpse(20) with { BuiltTick = 302 }], 300, 310, Scripts).ShouldHaveSingleItem();

        (sound.Name, sound.Tick, sound.EntityIndex, sound.Script).ShouldBe(("player/flow.wav", 302, 77, DecapitationSounds.Name));
        (sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((1f, 2f, 3f));
        sound.Order.ShouldBe(new ClientSoundOrder(ClientSoundPhase.DataChanged, 0, 0));
    }

    /// <remarks>
    /// The controls: an ordinary kill is not a decapitation; a gibbed corpse takes the `CreateTFGibs` branch, which has no
    /// sound (`:1235-1237`); a placeholder, made and released inside one frame, never reaches `OnDataChanged`.
    /// </remarks>
    [Test]
    public void Between_AnOrdinaryGibbedOrNeverBuiltCorpse_IsSilent()
    {
        SceneRagdoll built = Corpse(20) with { BuiltTick = 305 };

        DecapitationSounds.Between(
            [Corpse(null) with { BuiltTick = 305 }, built with { Gib = true }, built with { LastTick = built.FirstTick - 1 }], 300, 310, Scripts)
            .ShouldBeEmpty();
    }

    /// <summary>Only the frames of (after, through]: one built at <c>after</c> was sounded already, one past <c>through</c> is not yet.</summary>
    [Test]
    public void Between_CorpsesBuiltAroundTheSpan_SoundsOnlyThoseInIt()
    {
        SceneRagdoll corpse = Corpse(20);

        IReadOnlyList<SceneSound> sounds = DecapitationSounds.Between(
            [corpse with { BuiltTick = 300 }, corpse with { BuiltTick = 301 }, corpse with { BuiltTick = 310 }, corpse with { BuiltTick = 311 }],
            300, 310, Scripts);

        sounds.Select(static sound => sound.Tick).ShouldBe([301, 310]);
    }

    /// <summary>A corpse on the timeline's path carries no build frame, and the host's span holds none of it.</summary>
    [Test]
    public void Between_ACorpseWithNoBuildFrame_IsSilent()
    {
        DecapitationSounds.Between([Corpse(20)], int.MinValue, int.MaxValue, Scripts).ShouldBeEmpty();
    }

    /// <summary>A decapitated corpse made at tick 300, built, with no build frame yet.</summary>
    internal static SceneRagdoll Corpse(int? damageCustom) =>
        new(77, 1, 5, 2, 1f, 2f, 3f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false, FirstTick: 300,
            LastTick: 400, DamageCustom: damageCustom);
}

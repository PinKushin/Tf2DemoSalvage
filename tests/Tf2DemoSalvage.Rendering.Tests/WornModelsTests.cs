using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// Which models may never be baked, because something else places them.
/// </summary>
/// <remarks>
/// **This suite exists because its absence shipped B119.** A bone-merged model that gets baked keeps
/// its own matrices while the caller applies the WEARER's transform, so it draws at the wearer's
/// origin — the player's feet for a cosmetic, and the CAMERA for a viewmodel, where a fourteen-unit
/// knife against a near plane of one vanishes completely.
///
/// Every step of that is silent. The model packs, uploads, instances and draws; `Merge` returns at
/// its first guard without logging; the poser reports `asked for 3, produced 3`. It was found by
/// looking at the screen and by nothing else.
///
/// **The rule had no seam.** It lived inside a private method on a <c>Form</c>, so asserting it meant
/// opening a window, so it was never asserted. Extracting <see cref="WornModels"/> was the actual
/// work of fixing it; these tests are the point of doing that. Which entity models are attached is
/// the look-ahead's, and its tests are <c>ItemLookAheadTests</c> (D283 group G 3c).
/// </remarks>
public sealed class WornModelsTests
{
    /// <summary>A model the viewer builds itself and hangs off the viewmodel.</summary>
    private const string HeldWeapon = "models/weapons/c_models/c_knife/c_knife.mdl";

    [Test]
    public void From_AWeaponHeldInFirstPerson_IsWorn()
    {
        // **The regression, and the whole reason this file exists.** The first-person weapon is
        // created by the CLIENT — `econ_entity.cpp:1153`, `InitializeAsClientEntity` — so no demo
        // carries it and no entity in it names it. A rule built from the demo alone is
        // therefore right about every model the demo describes and blind to this one, which is
        // exactly the shape B119 took: correct-looking code, silent failure, empty hand.
        HashSet<string> worn = WornModels.From([], [HeldWeapon]);

        worn.ShouldContain(HeldWeapon);
    }

    [Test]
    public void From_AnAttachedModel_IsWorn()
    {
        // A cosmetic the look-ahead saw hang off its wearer. The control: nothing attached, nothing worn.
        CarriedItems items = [];
        items.Wear("models/player/items/spy/spy_hat.mdl");

        (WornModels.From(items, []).Contains("models/player/items/spy/spy_hat.mdl"), WornModels.From([], []).Count)
            .ShouldBe((true, 0));
    }

    [Test]
    public void From_TheSameModelWornAndHeld_IsListedOnce()
    {
        // Both sources can name one model — a spy's knife is a held weapon and, on another player,
        // a bone-merged prop. It is a set, so `PropModels` is asked for it once.
        CarriedItems items = [];
        items.Wear(HeldWeapon);

        WornModels.From(items, [HeldWeapon]).Count.ShouldBe(1);
    }

    [Test]
    public void From_APathDifferingOnlyInCase_IsListedOnce()
    {
        // Model paths are compared without case everywhere else here, and the precache is not
        // consistent about it. Two spellings would load the same file twice and — worse — a lookup
        // elsewhere could find the set does not contain the spelling it holds.
        WornModels.From([], [HeldWeapon, HeldWeapon.ToUpperInvariant()]).Count.ShouldBe(1);
    }

    [Test]
    public void From_AnEmptyWeaponPath_IsNotWorn()
    {
        // A weapon whose model never resolved arrives as an empty string, and asking the loader for
        // "" reports a missing model on every demo in the corpus.
        WornModels.From([], [string.Empty]).ShouldBeEmpty();
    }
}

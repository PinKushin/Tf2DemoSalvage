namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary><c>GetBloomAmount</c>, `viewpostprocess.cpp:1421-1468` (B514).</summary>
/// <remarks>
/// <c>currentBloomAmount = GetCurrentBloomScale() * rate + ( 1 - rate ) * currentBloomAmount</c>, rate
/// <c>mat_bloomamount_rate</c> 0.05, from a static of one; the goal is the controller's scale when it set one, else
/// <c>mat_bloomscale</c> 1; zero when bloom is off, with the static untouched.
/// </remarks>
public sealed class BloomAmountConformanceTests
{
    [Test]
    public void Next_TheMapsHalfScale_WalksFivePercentOfTheGapPerFrame()
    {
        BloomAmount bloom = new();

        bloom.Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f).ShouldBe(0.975f, 1e-6f);
        bloom.Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f).ShouldBe(0.95125f, 1e-6f);
        bloom.Settled.ShouldBeFalse();
    }

    [Test]
    public void Next_AfterTwoHundredFrames_IsSettledAtTheGoal()
    {
        BloomAmount bloom = new();
        float amount = 0f;

        for (int frame = 0; frame < 200; frame++)
        {
            amount = bloom.Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f);
        }

        amount.ShouldBe(0.5f, 0.002f);
        bloom.Settled.ShouldBeTrue();
    }

    [Test]
    public void Next_NoControllerScale_IsTheCvarsOne()
    {
        BloomAmount bloom = new();

        bloom.Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: false, custom: 0.5f).ShouldBe(1f);
        bloom.Settled.ShouldBeTrue();
    }

    /// <remarks>
    /// `viewpostprocess.cpp:1460-1463`: under `HDR_TYPE_NONE` — `mat_hdr_level 1` — the amount is multiplied by
    /// `mat_non_hdr_bloom_scalefactor`, ".3" (`:66`), after the walk, so the static still walks the unscaled amount.
    /// </remarks>
    [Test]
    public void Next_UnderNoHdr_IsScaledByTheNonHdrFactorAndTheStaticIsNot()
    {
        BloomAmount bloom = new();

        bloom.Next(enabled: true, Content.Bsp.HdrType.None, useCustom: true, custom: 0.5f).ShouldBe(0.975f * 0.3f, 1e-6f);
        bloom.Current.ShouldBe(0.975f, 1e-6f);
    }

    [Test]
    public void Next_UnderIntegerHdr_IsUnscaled() =>
        new BloomAmount().Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: false, custom: 0f).ShouldBe(1f);

    /// <remarks>Off returns zero and leaves the static where it was, so turning it back on resumes the walk.</remarks>
    [Test]
    public void Next_Disabled_IsZeroAndKeepsTheStatic()
    {
        BloomAmount bloom = new();

        bloom.Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f);
        bloom.Next(enabled: false, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f).ShouldBe(0f);
        bloom.Current.ShouldBe(0.975f, 1e-6f);
    }

    /// <summary>
    /// D279, above Valve (B915): while the viewer is paused the amount does not walk, however many frames are drawn, and
    /// the frame counts as settled — nothing it shows will move. The control is the same frames unheld, which walk.
    /// </summary>
    [Test]
    public void Next_HeldForTenFrames_KeepsTheAmountAndIsSettled()
    {
        BloomAmount held = new();
        BloomAmount walking = new();

        for (int frame = 0; frame < 10; frame++)
        {
            held.Next(new BloomHold(Held: true, Landing: 0, Amount: 0f), enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f).ShouldBe(1f);
            walking.Next(new BloomHold(Held: false, Landing: 0, Amount: 0f), enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f);
        }

        walking.Current.ShouldBe(0.5f + (0.5f * System.MathF.Pow(0.95f, 10)), 1e-5f, "the control: unheld, it walks");
        held.Current.ShouldBe(1f);
        held.Settled.ShouldBeTrue();
    }

    /// <summary>
    /// A paused seek lands on the playthrough's amount (D270): a hold carrying a new landing sets it, once — a later frame of
    /// the same landing keeps it — and a held frame under no HDR is scaled as a walked one is.
    /// </summary>
    [Test]
    public void Next_HeldWithANewLanding_TakesTheLandingsAmountOnce()
    {
        BloomAmount bloom = new();

        bloom.Next(new BloomHold(Held: true, Landing: 1, Amount: 0.6f), enabled: true, Content.Bsp.HdrType.None, useCustom: true, custom: 0.5f).ShouldBe(0.6f * 0.3f, 1e-6f);
        bloom.Next(enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f);
        bloom.Next(new BloomHold(Held: true, Landing: 1, Amount: 0.6f), enabled: true, Content.Bsp.HdrType.IntegerHdr, useCustom: true, custom: 0.5f).ShouldBe(0.595f, 1e-6f);
    }

    /// <summary>
    /// The playthrough's amount at a tick (D270): one frame a tick, from the static's one, toward each tick's goal. Two ticks
    /// at 0.5 from a demo's first tick are 0.975 then 0.95125, as two drawn frames are; a tick past the walk's reach starts
    /// from its reach, where any start is within 2e-7 of the goal.
    /// </summary>
    [Test]
    public void Walked_TwoTicksFromTheFirst_IsTwoFramesWalk()
    {
        BloomAmount.Walked(static _ => new Core.Scene.SceneTonemap(false, 0f, false, 0f, true, 0.5f), 100, 101).ShouldBe(0.95125f, 1e-6f);
        BloomAmount.Walked(static tick => new Core.Scene.SceneTonemap(false, 0f, false, 0f, tick > 101, 0.5f), 100, 102).ShouldBe(0.975f, 1e-6f);
        BloomAmount.Walked(static _ => new Core.Scene.SceneTonemap(false, 0f, false, 0f, true, 0.5f), 0, 100_000).ShouldBe(0.5f, 1e-6f);
    }
}

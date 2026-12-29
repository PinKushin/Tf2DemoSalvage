using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CalcViewModelBobHelper` (`tf_weaponbase.cpp:4713-4796`, B525), and which viewmodels the host steps it for (B1216).</summary>
/// <remarks>
/// <code>
/// if ( ( !gpGlobals->frametime ) || ( player == NULL ) ) return 0.0f; // just use old value
/// speed = clamp( Length2D( velocity ), last − ( now − lastTime ) · 320, last + ( now − lastTime ) · 320 ), then ±320
/// bobTime += ( now − lastTime ) · speed / 320
/// cycle = bobTime − (int)( bobTime / 0.8 ) · 0.8,  over 0.8;        below ½: π · cycle / ½, else π + π · ( cycle − ½ ) / ½
/// vertical = clamp( speed · 0.005 · ( 0.3 + 0.7 · sin( cycle ) ), −7, 4 )
/// cycle = bobTime − (int)( bobTime / 0.8 · 2 ) · 0.8 · 2,  over 1.6;  the same two halves
/// lateral  = clamp( speed · 0.005 · ( 0.3 + 0.7 · sin( cycle ) ), −7, 4 )
/// </code>
/// **The lateral cycle's arithmetic is Valve's as written**: `bobTime / cycle * 2` is twice the quotient, not the quotient by twice
/// the cycle, so the "cycle" it leaves is negative for any bob time past 0.4, and the sine does not care.
/// </remarks>
public sealed class ViewModelBobConformanceTests
{
    private const int Recorder = 1;
    private const int Other = 2;
    private const int Gun = 9;
    private const int ViewModel = 60;

    /// <remarks>
    /// Ten seconds at full speed from a fresh state: bob time 10; the vertical cycle is exactly half way (sine of π,
    /// nothing), the lateral one lands on a sine of one. Faster than 320 is no more.
    /// </remarks>
    [TestCase(320f)]
    [TestCase(520f)]
    public void Step_TenSecondsAtFullSpeed_IsTheHelpersArithmetic(float speed)
    {
        ViewModelBob bob = default(ViewModelBob).Step(speed, curtime: 10f);

        bob.Vertical.ShouldBe(0.48f, 0.001f);
        bob.Lateral.ShouldBe(1.6f, 0.001f);
    }

    /// <remarks>The speed may change by 320 a second and no faster: half a second after standing still it is 160.</remarks>
    [Test]
    public void Step_ASuddenSprint_IsSlewedAt320ASecond()
    {
        ViewModelBob bob = default(ViewModelBob).Step(speed: 0f, curtime: 10f).Step(speed: 320f, curtime: 10.5f);

        bob.Vertical.ShouldBe(0.7574f, 0.001f);
        bob.Lateral.ShouldBe(0.7056f, 0.001f);
    }

    /// <remarks>
    /// The weapon's bob is at the speed of the weapon's owner (`tf_weaponbase.cpp:4830`), whoever the viewmodel names: watching another through his
    /// eyes, his. The recorder goes 200 along and 500 up; the other stands.
    /// </remarks>
    [TestCase(Recorder, 200f)]
    [TestCase(Other, 0f)]
    public void BobViewModels_WithAWeapon_StepsAtItsOwnersSpeed(int owner, float speed)
    {
        (ClientEntityList list, ClientEntity viewModel) = Walking(owner);

        list.BobViewModels(At(10f), frameTime: 0.015f, isSourceTv: false);

        viewModel.Bob.ShouldBe(default(ViewModelBob).Step(speed, 10f));
    }

    /// <remarks>
    /// `if ( pWeapon != NULL )` guards the weapon's bob (`baseviewmodel_shared.cpp:393-395`); the off hand's own needs a model
    /// (`tf_viewmodel.cpp:77`) and takes the caller's speed, the local player's or, on SourceTV, the watched one's.
    /// </remarks>
    [TestCase(0, "v.mdl", false, false, TestName = "BobViewModels_AnEmptyHand_StandsStill")]
    [TestCase(1, "v.mdl", false, true, TestName = "BobViewModels_AnOffHandWithNoWeapon_StepsAtTheLocalPlayersSpeed")]
    [TestCase(1, null, false, false, TestName = "BobViewModels_AnOffHandWithNoModel_StandsStill")]
    [TestCase(1, "v.mdl", true, true, TestName = "BobViewModels_AnOffHandOnSourceTv_StepsAtItsOwnersSpeed")]
    public void BobViewModels_WithNoWeapon_StepsTheOffHandAlone(int slot, string? model, bool isSourceTv, bool steps)
    {
        (ClientEntityList list, ClientEntity viewModel) = Walking(Recorder);
        viewModel.ViewModelSlot = slot;
        viewModel.ModelPath = model;
        viewModel.ViewModelWeapon = null;

        // On SourceTV the local player is the relay's, who is nobody: the viewmodel names its owner.
        list.LocalPlayer = isSourceTv ? Other : Recorder;
        viewModel.ViewModelOwner = isSourceTv ? Recorder : null;
        float speed = isSourceTv ? 0f : 200f;

        list.BobViewModels(At(10f), frameTime: 0.015f, isSourceTv);

        viewModel.Bob.ShouldBe(steps ? default(ViewModelBob).Step(speed, 10f) : default);
    }

    /// <remarks>`SetUpViews` asks nothing of the player's life (`view.cpp:767`); SourceTV's camera leaves a dead man's eyes (`hltvcamera.cpp:307-312`).</remarks>
    [TestCase(false, 0.015f, false, true, TestName = "BobViewModels_ADeadRecorder_StepsOn")]
    [TestCase(true, 0.015f, false, false, TestName = "BobViewModels_ADeadPlayerOnSourceTv_StandsStill")]
    [TestCase(false, 0f, false, false, TestName = "BobViewModels_AFrameThatStandsStill_KeepsTheOldValues")]
    [TestCase(false, 0.015f, true, false, TestName = "BobViewModels_ADormantViewmodel_StandsStill")]
    public void BobViewModels_ByLifeFrameAndDormancy_StepsOrNot(bool isSourceTv, float frameTime, bool dormant, bool steps)
    {
        (ClientEntityList list, ClientEntity viewModel) = Walking(Recorder);
        list.Get(Recorder)!.LifeState = 2;
        viewModel.IsDormant = dormant;

        list.BobViewModels(At(10f), frameTime, isSourceTv);

        viewModel.Bob.ShouldBe(steps ? default(ViewModelBob).Step(200f, 10f) : default);
    }

    private static ClientFrameClock At(float curtime) => new(curtime, 0.1f, curtime);

    /// <summary>The recorder at 200 along and 500 up, another player standing, and a viewmodel with the weapon of one of them.</summary>
    private static (ClientEntityList List, ClientEntity ViewModel) Walking(int weaponOwner)
    {
        ClientEntityList list = new(_ => false) { LocalPlayer = Recorder };
        ClientEntity recorder = list.Create(Recorder, animating: true);
        recorder.IsPlayer = true;
        recorder.AbsVelocity = new System.Numerics.Vector3(120f, -160f, 500f);
        list.Create(Other, animating: true).IsPlayer = true;
        list.Create(Gun, animating: true).WeaponOwner = weaponOwner;
        ClientEntity viewModel = list.Create(ViewModel, animating: true);
        viewModel.AlwaysInterpolate = true;
        viewModel.ViewModelWeapon = Gun;
        viewModel.IsDormant = false;

        return (list, viewModel);
    }
}

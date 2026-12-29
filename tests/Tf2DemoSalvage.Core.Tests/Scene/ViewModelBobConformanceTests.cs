using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CalcViewModelBobHelper` (`tf_weaponbase.cpp:4713-4788`, B525), and which viewmodels the host steps it for (B1216).</summary>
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
    /// nothing), the lateral one lands on a sine of one.
    /// </remarks>
    [Test]
    public void Step_TenSecondsAtFullSpeed_IsTheHelpersArithmetic()
    {
        ViewModelBob bob = default(ViewModelBob).Step(speed: 320f, curtime: 10f);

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

    /// <summary>The recorder's viewmodel, which a player's own demo leaves without an owner, and SourceTV's, which names him.</summary>
    [TestCase(null, true, true)]
    [TestCase(null, false, false)]
    [TestCase(Recorder, false, true)]
    [TestCase(Other, false, false, TestName = "BobViewModels_AnOwnerTheClientDoesNotHold_StandsStill")]
    public void BobViewModels_ByOwner_StepsHisSpeed(int? owner, bool ownerless, bool steps)
    {
        (ClientEntityList list, ClientEntity viewModel, _) = Walking();
        viewModel.ViewModelOwner = owner;

        list.BobViewModels(At(10f), frameTime: 0.015f, ownerless);

        viewModel.Bob.ShouldBe(steps ? default(ViewModelBob).Step(320f, 10f) : default);
    }

    /// <remarks>
    /// `if ( pWeapon != NULL )` guards the weapon's bob (`baseviewmodel_shared.cpp:395`); the off hand's own needs none
    /// (`tf_viewmodel.cpp:77`). A dead man's view is not his eyes (`c_baseplayer.cpp`, `CalcView`).
    /// </remarks>
    [TestCase(0, true, 0, 0.015f, true)]
    [TestCase(0, false, 0, 0.015f, false, TestName = "BobViewModels_AnEmptyHand_StandsStill")]
    [TestCase(1, false, 0, 0.015f, true, TestName = "BobViewModels_AnOffHandWithNoWeapon_Steps")]
    [TestCase(0, true, 1, 0.015f, false, TestName = "BobViewModels_ADeadOwner_StandsStill")]
    [TestCase(0, true, 0, 0f, false, TestName = "BobViewModels_AFrameThatStandsStill_KeepsTheOldValues")]
    public void BobViewModels_ByWhatTheEngineAsks_StepsOrNot(int slot, bool armed, int lifeState, float frameTime, bool steps)
    {
        (ClientEntityList list, ClientEntity viewModel, ClientEntity recorder) = Walking();
        viewModel.ViewModelSlot = slot;
        viewModel.ViewModelWeapon = armed ? Gun : null;
        recorder.LifeState = lifeState;

        list.BobViewModels(At(10f), frameTime, ownerless: true);

        viewModel.Bob.ShouldBe(steps ? default(ViewModelBob).Step(320f, 10f) : default);
    }

    private static ClientFrameClock At(float curtime) => new(curtime, 0.1f, curtime);

    /// <summary>The recorder at full speed, up as well as along, with his weapon's viewmodel.</summary>
    private static (ClientEntityList List, ClientEntity ViewModel, ClientEntity Recorder) Walking()
    {
        ClientEntityList list = new(_ => false) { LocalPlayer = Recorder };
        ClientEntity recorder = list.Create(Recorder, animating: true);
        recorder.IsPlayer = true;
        recorder.AbsVelocity = new System.Numerics.Vector3(192f, -256f, 500f);
        ClientEntity viewModel = list.Create(ViewModel, animating: true);
        viewModel.AlwaysInterpolate = true;
        viewModel.ViewModelWeapon = Gun;
        viewModel.IsDormant = false;

        return (list, viewModel, recorder);
    }
}

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `ConVarRef` (src/public/tier1/convar.h:506-590, src/tier1/convar.cpp:1243-1297) as the HUD reads it: the value in
/// force, Valve's declared default when nothing sent one, and `s_EmptyConVar`'s "0" for a name nobody registers.
/// </summary>
public sealed class HudConVarsConformanceTests
{
    [Test]
    public void GetString_AbsentVar_IsTheSdkDefault() =>
        // mp_tournament_redteamname, "RED" (tf_gamerules.cpp:782).
        default(HudConVars).GetString("mp_tournament_redteamname").ShouldBe("RED");

    [Test]
    public void GetBool_AbsentVarDefaultingToOne_IsTrue() =>
        // training_can_pickup_sentry, "1" (tf_gamerules.cpp:699) — a default of "0" would read false.
        default(HudConVars).GetBool("training_can_pickup_sentry").ShouldBeTrue();

    [Test]
    public void GetString_ReplicatedValue_WinsOverTheDefault() =>
        new HudConVars(name => name == "mp_tournament_redteamname" ? "Cats" : null)
            .GetString("mp_tournament_redteamname").ShouldBe("Cats");

    [Test]
    public void GetString_UnregisteredName_IsTheEmptyConVarsZero() =>
        // `CEmptyConVar() : ConVar( "", "0" )` (convar.cpp:1246).
        default(HudConVars).GetString("no_such_var_anywhere").ShouldBe("0");

    [Test]
    public void GetInt_FractionalValue_TruncatesTheFloat() =>
        // `m_nValue = ( int )( fNewValue )` (convar.cpp:802).
        new HudConVars(_ => "3.9").GetInt("mp_winlimit").ShouldBe(3);

    [Test]
    public void GetFloat_NonNumericValue_IsZero() =>
        // `( float )atof( value )` (convar.cpp:792) — atof of text with no number is 0.
        new HudConVars(_ => "abc").GetFloat("mp_winlimit").ShouldBe(0f);

    [Test]
    public void GetFloat_LeadingNumberThenText_IsTheLeadingNumber() =>
        new HudConVars(_ => " 3.5abc").GetFloat("mp_winlimit").ShouldBe(3.5f, "atof reads the leading number (convar.cpp:792)");

    [Test]
    public void GetInt_ClientVarSetByTheWatchersConfig_IsTheConfigsValue() =>
        new HudConVars(_ => "99", Client: name => name == "tf_hud_target_id_alpha" ? "40" : null)
            .GetInt("tf_hud_target_id_alpha").ShouldBe(40, "a client var is the watcher's; the demo does not set it");

    /// <summary>A set outside the declared bounds holds the bound, `"%f"` of it (convar.cpp:791-797); one within them is as written (tf_hud_account.cpp:82-100).</summary>
    [TestCase("hud_combattext_batching_window", "5", "2.000000")]
    [TestCase("hud_combattext_batching_window", "0", "0.100000")]
    [TestCase("hud_combattext_batching_window", "0.50", "0.50")]
    [TestCase("tf_dingaling_volume", "3", "1.000000")]
    [TestCase("tf_dingaling_lasthit_pitchmaxdmg", "0", "1.000000")]
    [TestCase("tf_dingaling_pitchmindmg", "999", "255.000000")]
    [TestCase("tf_dingalingaling_repeat_delay", "-1", "0.000000")]
    [TestCase("tf_dingalingaling_repeat_delay", "900", "900")]
    [TestCase("tf_dingalingaling_effect", "40", "8.000000")]
    public void GetString_ClientVarSetOutsideItsBounds_IsTheBound(string name, string set, string held) =>
        new HudConVars(null, Client: _ => set).GetString(name).ShouldBe(held);

    [Test]
    public void GetInt_ClientVarTheConfigNeverSet_IsTheSdkDefault() =>
        new HudConVars(_ => "99", Client: _ => null).GetInt("tf_hud_target_id_alpha").ShouldBe(100);

    [Test]
    public void GetBool_ReplicatedVarSetByTheWatchersConfig_IsTheServersValue() =>
        new HudConVars(_ => "0", Client: _ => "1").GetBool("mp_tournament")
            .ShouldBeFalse("FCVAR_REPLICATED: the server's value is enforced on the client");

    /// <remarks>
    /// **`nan` is true** (B823 review 1, Fable): `( int )( fNewValue )` is MSVC's `cvttss2si`, `0x80000000` for a NaN, and
    /// `!!` of that is true; C#'s `(int)float.NaN` is 0.
    /// </remarks>
    [TestCase("nan", true, int.MinValue)]
    [TestCase("0x10", true, 16)]
    [TestCase("1 2", true, 1)]
    public void GetBool_AValueAtofReads_IsItsTruncatedInt(string value, bool expected, int asInt)
    {
        HudConVars convars = new(_ => value);

        convars.GetInt("mp_tournament").ShouldBe(asInt);
        convars.GetBool("mp_tournament").ShouldBe(expected);
    }

    [Test]
    public void GetBool_HalfValue_IsFalse() =>
        // `GetBool() { return !!GetInt(); }` (convar.h:520): 0.5 truncates to 0.
        new HudConVars(_ => "0.5").GetBool("mp_tournament").ShouldBeFalse();
}

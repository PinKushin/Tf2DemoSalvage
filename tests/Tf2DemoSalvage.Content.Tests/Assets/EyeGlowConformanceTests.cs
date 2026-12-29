using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>The system a kill streak puts in a player's eyes, by `c_tf_player.cpp:10523-10573` (B1056).</summary>
public sealed class EyeGlowConformanceTests
{
    private static readonly ItemSchema Items = ItemSchema.Read(Encoding.UTF8.GetBytes(
        """
        "items_game"
        {
            "attribute_controlled_attached_particles"
            {
                "killstreak_eyeglows"
                {
                    "2001" { "system" "killstreak_eyeglow_1_teamcolor_red" }
                    "2002" { "system" "killstreak_t1_lvl1" }
                    "22002" { "system" "killstreak_t1_lvl2" }
                    "2003" { "system" "test_teamcolor_red" }
                    "2004" { "system" "test_teamcolor_blue" }
                    "2005" { "system" "alone_teamcolor_red" }
                    "2006" { "system" "mixed_TeamColor_Red" }
                    "2007" { "system" "mixed_teamcolor_blue" }
                }
            }
        }
        """));

    [TestCase(2002, 5, 2, "killstreak_t1_lvl1")]
    [TestCase(2002, 9, 3, "killstreak_t1_lvl1")]
    [TestCase(2002, 10, 2, "killstreak_t1_lvl2", TestName = "EyeGlow_FromTenKills_IsTwentyThousandAbove")]
    [TestCase(2003, 10, 2, null, TestName = "EyeGlow_TenKillsOfOneWithNoBrighter_IsNone")]
    [TestCase(2003, 5, 2, "test_teamcolor_red")]
    [TestCase(2003, 5, 3, "test_teamcolor_blue")]
    [TestCase(2004, 5, 2, "test_teamcolor_red")]
    [TestCase(2005, 5, 3, null, TestName = "EyeGlow_ATeamsWithNoOtherTeams_IsNone")]
    [TestCase(2006, 5, 3, "mixed_teamcolor_blue", TestName = "EyeGlow_ATeamsNameInAnotherCase_IsReplaced")] // `V_StrSubst`, `bCaseSensitive=false` (`strtools.h:794`)
    [TestCase(2001, 5, 2, null, TestName = "EyeGlow_TierZero_IsNone")]
    [TestCase(22002, 5, 2, null, TestName = "EyeGlow_PastTheBrighterOnesOffset_IsNone")]
    [TestCase(0, 5, 2, null)]
    public void EyeGlow_AnEffectAStreakAndATeam_IsItsSystem(int effect, int count, int team, string? system) =>
        Items.EyeGlow(effect, count, team).ShouldBe(system);
}

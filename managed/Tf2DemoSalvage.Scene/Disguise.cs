using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Which class and skin a player is DRAWN as, once a spy's disguise is taken into account.
/// </summary>
/// <remarks>
/// **This project had never read a disguise field.** The string "Disguise" appeared zero times in
/// the managed tree while the owner's recording carries `m_nDisguiseClass`, `m_nDisguiseTeam`,
/// `m_iDisguiseBody`, `m_hDisguiseTarget`, `m_hDisguiseWeapon` and `m_iDisguiseHealth` — measured,
/// not assumed. The symptom reached the owner as *"a spy looked like a blue spy and a red demo at
/// the same time"*.
///
/// **Two engine functions, and both branch on the same two things** — the condition and whose side
/// you are on:
///
/// - `C_TFPlayer::ValidateModelIndex`, `c_tf_player.cpp:8990`, picks the MODEL.
/// - `C_TFPlayer::GetSkin`, `c_tf_player.cpp:7790`, picks the SKIN.
///
/// Both open with the dispenser disguise (<see cref="DrawnAsDispenser"/>, built once B768 measured the ground entity a
/// client holds for another player).
///
/// **`IsEnemyPlayer()` is the axis the whole feature turns on** (`c_tf_player.cpp:5384`). It
/// compares against the LOCAL player's team, which in a point-of-view recording is the recorder's.
/// A friendly spy keeps their own model and their own team's skin and gains only a mask offset —
/// which is how their team can see who is disguised. An implementation without it hides every
/// friendly spy behind their disguise, the opposite of what the game does.
///
/// **What is NOT implemented, named with citations rather than omitted**, because a divergence
/// nobody wrote down is the shape of every bug this file exists to fix:
///
/// - **Halloween ghost mode**, the third model branch, is <c>PlayerProps.ModelFor</c>'s (B767).
/// - **`m_iDisguiseBody`**, carried by the recording and changing a disguise's appearance beyond class and team.
/// - **`m_hDisguiseWeapon`**, the weapon a disguise appears to hold. Carried, unread; the spy will
///   hold their own weapon.
/// </remarks>
public static class Disguise
{
    /// <summary><c>TF_CLASS_SPY</c>, <c>tf_shareddefs.h:214</c>.</summary>
    public const int SpyClass = 8;

    /// <summary><c>TF_FIRST_NORMAL_CLASS</c>, <c>tf_shareddefs.h:198</c> — undefined plus one.</summary>
    private const int FirstNormalClass = 1;

    /// <summary>What the mask offset starts at, before the per-class stride.</summary>
    /// <remarks>
    /// Skins 0 and 1 are the two teams and 2 and 3 are their invulnerable forms, so the mask
    /// families begin at 4 — `nSkin += 4 + ( ( class - TF_FIRST_NORMAL_CLASS ) * 2 )`. The stride is
    /// two because each masked class has a RED and a BLU family of its own.
    /// </remarks>
    private const int FirstMaskSkin = 4;

    /// <summary>How many skin families each masked class occupies: one per team.</summary>
    private const int MaskStride = 2;

    /// <summary>Which class this player is drawn as.</summary>
    /// <param name="player">The player, with their conditions and disguise already decoded.</param>
    /// <returns>The disguise's class to an enemy, otherwise their own.</returns>
    /// <remarks>
    /// The second branch of `ValidateModelIndex`:
    /// <c>else if ( m_Shared.InCond( TF_COND_DISGUISED ) &amp;&amp; IsEnemyPlayer() )</c>, which takes
    /// the model from `GetPlayerClassData( GetDisguiseClass() )`.
    ///
    /// **The condition is checked, not merely the field.** A spy's disguise class holds whoever they
    /// last impersonated after the disguise drops, so reading it unconditionally would draw them as
    /// that person for the rest of the round.
    /// </remarks>
    public static int? VisibleClass(ScenePlayer player) =>
        IsDisguisedToUs(player) && player.DisguiseClass is { } disguised
            ? disguised
            : player.PlayerClass;

    /// <summary>Which skin family this player is drawn in.</summary>
    /// <param name="player">The player, with their conditions and disguise already decoded.</param>
    /// <returns>The skin index, mask offset included.</returns>
    /// <remarks>
    /// `GetSkin`'s steps 2 to 6. The visible TEAM becomes the disguise team for an enemy, RED
    /// maps to 0 and BLU to 1, an übercharge adds 2 and takes the mask away (B776, <see cref="ShowsInvulnerable"/>),
    /// the zombie adds its offset, and then the mask offset applies — from the DISGUISE class for a
    /// teammate, and from the MASK class for an enemy who is disguised as a spy.
    ///
    /// **The two mask branches are exclusive and asymmetric, which is the part worth stating.** A
    /// teammate always sees the mask; an enemy sees it only when the disguise is itself a spy —
    /// because that is the case where the model being drawn HAS mask families to offset into.
    /// </remarks>
    /// <param name="viewerHalloweenVision">`IsLocalPlayerUsingVisionFilterFlags( TF_VISION_FILTER_HALLOWEEN )` for the recorder.</param>
    /// <param name="curTime">`gpGlobals->curtime` on the server clock, which `TF_COND_INVULNERABLE_HIDE_UNLESS_DAMAGED` compares against.</param>
    public static int VisibleSkin(ScenePlayer player, bool viewerHalloweenVision = false, float curTime = 0f)
    {
        // "Allow server plugins to override": `if ( m_bForcedSkin ) return m_nForcedSkin;` (c_tf_player.cpp:7791-7792).
        if (player.ForcedSkin is { } forced)
        {
            return forced;
        }

        // `iVisibleTeam`: the team opposite his own as a dispenser (`:7798-7801`), else the disguise's to an enemy.
        int team = player.Team ?? SceneTeams.Red;
        if (DrawnAsDispenser(player))
        {
            team = SceneTeams.Opposite(player.Team);
        }
        else if (IsDisguisedToUs(player) && player.DisguiseTeam is { } disguiseTeam)
        {
            team = disguiseTeam;
        }

        int skin = PlayerSkin.ForTeam(team);

        // "3 and 4 are invulnerable": `nSkin += 2; bCheckSpyMask = false;` (c_tf_player.cpp:7827-7833), B776.
        bool checkSpyMask = true;
        if (ShowsInvulnerable(player, curTime))
        {
            skin += InvulnerableSkinOffset;
            checkSpyMask = false;
        }

        // `if ( BRenderAsZombie() ) AdjustSkinIndexForZombie( iClass, nSkin )`, the disguise's class when disguised, and
        // "no spy masks for zombies" (c_tf_player.cpp:7836-7847).
        if (RendersAsZombie(player, viewerHalloweenVision))
        {
            int? zombieClass = player.Conditions.Has(PlayerConditions.Disguised) ? player.DisguiseClass : player.PlayerClass;

            return PlayerSkin.AdjustSkinIndexForZombie(zombieClass, skin);
        }

        if (!checkSpyMask || !player.Conditions.Has(PlayerConditions.Disguised))
        {
            return skin;
        }

        // `if ( !IsEnemyPlayer() ) nSkin += 4 + ( ( GetDisguiseClass() - TF_FIRST_NORMAL_CLASS ) * 2 )`
        if (!player.IsEnemy && player.DisguiseClass is { } worn)
        {
            return skin + Mask(worn);
        }

        // `else if ( m_Shared.GetDisguiseClass() == TF_CLASS_SPY )` — and then the MASK class, which
        // `GetDisguiseMask` reads from `m_nMaskClass` (`tf_player_shared.h:375`). A spy impersonating
        // a spy wears somebody else's mask, and this is the only place that field is read.
        if (player.IsEnemy &&
            player.DisguiseClass == SpyClass &&
            player.DisguiseMaskClass is { } mask)
        {
            return skin + Mask(mask);
        }

        return skin;
    }

    /// <summary>Skins 2 and 3 are RED's and BLU's invulnerable families, two past the team's.</summary>
    private const int InvulnerableSkinOffset = 2;

    /// <summary>How long after damage a hidden-unless-damaged übercharge shows: `+ 2.0f` (c_tf_player.cpp:7829).</summary>
    private const float ShownAfterDamageSeconds = 2f;

    /// <summary>`InitInvulnerableMaterial`'s two (c_tf_player.cpp:5034-5041), as an override names one.</summary>
    public const string InvulnerableRed = "models/effects/invulnfx_red.vmt", InvulnerableBlue = "models/effects/invulnfx_blue.vmt";

    /// <summary>The material an invulnerable player's weapon, wearables and view model are forced to, or null (B994).</summary>
    /// <param name="owner">Whose they are.</param>
    /// <param name="curTime">`gpGlobals->curtime`, as <see cref="VisibleSkin"/> takes it.</param>
    /// <param name="viewModel">Whether a view model is drawn, which asks `IsInvulnerable()` alone (c_tf_player.cpp:8441-8447).</param>
    /// <returns>The material of the team he is seen as.</returns>
    /// <remarks>`CTFWeaponBase::InternalDrawModel` (tf_weaponbase.cpp:3284-3303), `CTFWearable::InternalDrawModel` (tf_item_wearable.cpp:298-311).</remarks>
    public static string? InvulnerableMaterial(ScenePlayer owner, float curTime, bool viewModel)
    {
        if (!(viewModel ? owner.Conditions.IsInvulnerable : ShowsInvulnerable(owner, curTime)))
        {
            return null;
        }

        return (IsDisguisedToUs(owner) ? owner.DisguiseTeam : owner.Team) switch
        {
            SceneTeams.Red => InvulnerableRed,
            SceneTeams.Blu => InvulnerableBlue,
            _ => null,
        };
    }

    /// <summary>`GetSkin`'s invulnerable test (c_tf_player.cpp:7828-7829).</summary>
    /// <param name="player">The player drawn.</param>
    /// <param name="curTime">`gpGlobals->curtime`, on the server clock `m_flMvMLastDamageTime` is stamped with.</param>
    /// <returns>Whether he draws in the invulnerable skin.</returns>
    /// <remarks>
    /// `m_Shared.IsInvulnerable() &amp;&amp; ( !InCond( TF_COND_INVULNERABLE_HIDE_UNLESS_DAMAGED ) || curtime &lt;
    /// GetLastDamageTimeMvMOnly() + 2.0f )`. The hide condition gates every invulnerability while it is set, whichever
    /// condition made him invulnerable. A last damage time the demo never sent is the client's 0.
    /// </remarks>
    private static bool ShowsInvulnerable(ScenePlayer player, float curTime) =>
        player.Conditions.IsInvulnerable
        && (!player.Conditions.Has(PlayerConditions.InvulnerableHideUnlessDamaged)
            || curTime < (player.LastDamageTimeMvMOnly ?? 0f) + ShownAfterDamageSeconds);

    /// <summary>`C_TFPlayer::BRenderAsZombie` (c_tf_player.cpp:7751-7779).</summary>
    /// <param name="player">The player drawn.</param>
    /// <param name="viewerHalloweenVision">Whether the local player — the recorder — has Halloween vision.</param>
    /// <returns>Whether the player draws in a zombie skin.</returns>
    public static bool RendersAsZombie(ScenePlayer player, bool viewerHalloweenVision)
    {
        if (!viewerHalloweenVision)
        {
            return false;
        }

        if (player.Conditions.Has(PlayerConditions.Disguised))
        {
            // Teammates see the mask, and so does anyone looking at an enemy disguised as a spy (:7765-7771).
            if (!player.IsEnemy || player.DisguiseClass == SpyClass)
            {
                return false;
            }

            return player.DisguiseSkinOverride == 1;
        }

        return player.PlayerSkinOverride == 1;
    }

    /// <summary>The body part TF2 shows a disguised spy's mask on.</summary>
    /// <remarks>
    /// The literal string `C_TFPlayer::SetModelPointer` looks for — `m_iSpyMaskBodygroup =
    /// FindBodygroupByName( "spyMask" )`, `c_tf_player.cpp:5371` — and only for a spy-class player.
    /// Measured on the shipped `models/player/spy.mdl`: part 1 of 2, named `spyMask`, place 1, two
    /// alternatives, and the mask mesh is alternative **1**. So at `m_nBody = 0` it does not draw.
    /// </remarks>
    public const string MaskBodygroup = "spyMask";

    /// <summary>Whether this player's mask mesh is shown.</summary>
    /// <param name="player">The player, with their conditions and disguise already decoded.</param>
    /// <returns>Whether the <c>spyMask</c> body part shows its second alternative.</returns>
    /// <remarks>
    /// **The BODY half of the mask, which is a separate mechanism from the SKIN half and was
    /// missing.** `GetSkin` picks WHICH mask is painted; this decides whether the mask mesh is drawn
    /// at all. Implementing only the skin puts a soldier's mask texture on a mesh nobody draws, and
    /// the symptom the owner reported is exactly that: *"is not wearing the mask"*.
    ///
    /// The tail of `C_TFPlayer::ValidateModelIndex`, `c_tf_player.cpp:9024`:
    ///
    /// <code>
    ///   if ( m_iSpyMaskBodygroup &gt; -1 &amp;&amp; GetModelPtr() != NULL &amp;&amp; IsPlayerClass( TF_CLASS_SPY ) )
    ///   {
    ///       if ( InCond( TF_COND_DISGUISED ) || InCond( TF_COND_DISGUISED_AS_DISPENSER ) )
    ///       {
    ///           if ( !IsEnemyPlayer() || ( GetDisguiseClass() == TF_CLASS_SPY ) )
    ///               SetBodygroup( m_iSpyMaskBodygroup, 1 );
    ///       }
    ///       else
    ///           SetBodygroup( m_iSpyMaskBodygroup, 0 );
    ///   }
    /// </code>
    ///
    /// **Its two cases are the same two `GetSkin` adds an offset for**, which is what makes the two
    /// halves one mechanism: a teammate always sees the mask, and an enemy sees it only when the
    /// disguise is itself a spy. Having one without the other is guaranteed to be wrong somewhere.
    ///
    /// **The dispenser condition is `InCond` alone here**, where the dispenser MODEL branch also needs `FL_DUCKING`
    /// and a held ground entity (<see cref="DrawnAsDispenser"/>).
    ///
    /// **`IsPlayerClass( TF_CLASS_SPY )` is checked**, not merely implied by the condition. Only the
    /// spy's model has the part, and asking any other model for it is how a body number gets set on
    /// a part that means something else entirely.
    /// </remarks>
    public static bool WearsMask(ScenePlayer player) =>
        player.PlayerClass == SpyClass
        && (player.Conditions.Has(PlayerConditions.Disguised)
            || player.Conditions.Has(PlayerConditions.DisguisedAsDispenser))
        && (!player.IsEnemy || player.DisguiseClass == SpyClass);

    /// <summary>The skin offset for one masked class.</summary>
    private static int Mask(int playerClass) =>
        FirstMaskSkin + ((playerClass - FirstNormalClass) * MaskStride);

    /// <summary>Whether this player's disguise is one WE are meant to be fooled by.</summary>
    /// <remarks>
    /// Both engine branches spell it <c>InCond( TF_COND_DISGUISED ) &amp;&amp; IsEnemyPlayer()</c>,
    /// and keeping the pair in one place is what stops the model and the skin ever disagreeing about
    /// whether somebody is disguised — which would draw a demoman in a spy's skin.
    /// </remarks>
    internal static bool IsDisguisedToUs(ScenePlayer player) =>
        player.Conditions.Has(PlayerConditions.Disguised) && player.IsEnemy;

    /// <summary>The model a dispenser-disguised enemy is drawn as (`c_tf_player.cpp:8992`, `DISPENSER_MODEL`).</summary>
    public const string DispenserModel = ScenePlayer.DispenserModel;

    /// <summary>Whether this player is drawn as a dispenser: the first branch of both engine functions.</summary>
    /// <param name="player">The player, with his conditions, flags and held ground entity decoded.</param>
    /// <returns>Whether `ValidateModelIndex` and `GetSkin` take their dispenser branch.</returns>
    /// <remarks>The rule and its citations: <see cref="ScenePlayer.IsDrawnAsDispenser"/>.</remarks>
    public static bool DrawnAsDispenser(ScenePlayer player) =>
        ScenePlayer.IsDrawnAsDispenser(player.Conditions, player.IsEnemy, player.Flags, player.GroundEntity);
}

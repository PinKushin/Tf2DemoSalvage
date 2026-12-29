namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The light in the eyes of Mann vs. Machine's robots: `C_TFPlayer::UpdateMVMEyeGlowEffect` (`c_tf_player.cpp:10612-10650`, B1102).</summary>
/// <remarks>
/// <code>
/// asked:  OnDataChanged, its skill or most health changed → on (:4441-4452)     ClientPlayerRespawn → on (:7990)
///         then a Spy who takes a disguise → off, who drops it → on (:4591-4611)      his corpse made → off (:1230)
/// does:   not Mann vs. Machine, or not of the robots' team → nothing
///         StopParticlesNamed( "bot_eye_glow", bForceRemoveInstantly );  on → one at each eye, control point 1 its color
/// </code>
/// Each ask is of a change, so a disguised Spy whose skill changes is lit again. `Spawn` asks too (`:4106`), before he has a team.
/// *Interpolated*: a change of model or of `m_bIsMiniBoss` asks where TF2 asks at a change of most health, which comes with them and is the
/// player resource's to say; and his death, where TF2 asks as his corpse is made, a feigned one's too.
/// </remarks>
public sealed class RobotEyes
{
    /// <summary>The system.</summary>
    public const string System = "bot_eye_glow";

    /// <summary>`PATTACH_POINT_FOLLOW`.</summary>
    private const int PointFollow = 4;

    /// <summary>`TF_CLASS_SPY`.</summary>
    private const int Spy = 8;

    /// <summary>A robot of skill 2 and up, "hard" and "expert", and any other; as sent to control point 1, 0 to 255.</summary>
    private static readonly (float X, float Y, float Z) Hard = (255f, 180f, 36f), Easy = (0f, 240f, 255f);

    /// <summary>`m_nOldBotSkill`, with what stands for `m_nOldMaxHealth`, and the spawn counter.</summary>
    private (int Skill, bool Giant, string? Model, int Spawn)? _old;

    /// <summary>`m_bDisguised`.</summary>
    private bool _disguised;
    private bool _dead;

    /// <summary>`m_pMVMEyeGlowEffect`: each eye's place in the client's created effects.</summary>
    private int? _first;
    private int? _second;

    /// <summary>What his data's change asked for, before his think.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">The player.</param>
    internal void Think(ClientEntityList list, ClientEntity player)
    {
        (int, bool, string?, int) now = (player.BotSkill, player.IsMiniBoss, player.LoadedModelPath, player.SpawnCounter);
        bool disguised = player.SharedConditions.Has(PlayerConditions.Disguised);
        bool dead = player.LifeState != 0;
        bool? lit = null;

        if (_old != now)
        {
            // One first seen in a disguise is put out by it and lit by his next update, his old skill being −1 (`:3963`).
            _disguised = _old is null ? disguised : _disguised;
            lit = true;
        }

        if (_disguised != disguised && player.PlayerClass == Spy)
        {
            lit = !disguised;
        }

        if (dead && (!_dead || lit is true))
        {
            lit = false;
        }

        (_old, _disguised, _dead) = (now, disguised, dead);

        // `TF_TEAM_PVE_INVADERS` is BLU.
        if (lit is not { } on || player.Team != SceneTeams.Blu)
        {
            return;
        }

        Stop(list, player, ref _first);
        Stop(list, player, ref _second);

        if (on)
        {
            _first = Create(list, player, player.IsMiniBoss ? "eye_boss_1" : "eye_1");
            _second = Create(list, player, player.IsMiniBoss ? "eye_boss_2" : "eye_2");
        }
    }

    /// <summary>Made whoever watches (`:10633`): what his own eyes see of it is the system's to say.</summary>
    private static int? Create(ClientEntityList list, ClientEntity player, string eye)
    {
        (float, float, float) color = player.BotSkill >= 2 ? Hard : Easy;
        return player.Model?.LookupAttachment?.Invoke(eye) is > 0 and int at
            ? list.Particles.Create(player.Index, System, PointFollow, at, list.FrameTick, whoeverWatches: true, color: color)
            : null;
    }

    private static void Stop(ClientEntityList list, ClientEntity player, ref int? eye)
    {
        if (eye is { } held)
        {
            list.Particles.DestroyCreated(player.Index, held, list.FrameTick);
            eye = null;
        }
    }
}

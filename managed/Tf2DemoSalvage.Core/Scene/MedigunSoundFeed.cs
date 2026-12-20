using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a medigun did to one of its sound patches (<see cref="ClientMedigun"/>).</summary>
public enum MedigunSoundAct
{
    /// <summary>`m_pHealSound = SoundCreate( …, GetHealSound() )`, played (`tf_weapon_medigun.cpp:2326-2327`).</summary>
    HealStart = 0,

    /// <summary>`SoundDestroy( m_pHealSound )` (`:2040`).</summary>
    HealStop = 1,

    /// <summary>`m_pDetachSound = SoundCreate( …, GetDetachSound() )`, played (`:2060-2061`).</summary>
    DetachStart = 2,

    /// <summary>`SoundDestroy( m_pDetachSound )` (`:2067`).</summary>
    DetachStop = 3,

    /// <summary>`m_pDisruptSound = SoundCreate( …, "WeaponMedigun.HealingDisrupt" )`, played (`:2213-2215`).</summary>
    DisruptStart = 4,

    /// <summary>`SoundDestroy( m_pDisruptSound )` (`:2219`, `:2078`).</summary>
    DisruptStop = 5,

    /// <summary>`pLocalPlayer->EmitSound( "WeaponMedigun_Vaccinator.Toggle" )`, the local medic's resist change (`:2203`).</summary>
    Toggle = 6,
}

/// <summary>
/// One medigun sound act, with what the script and the entity it sounds from are chosen by. A stop is its start's act
/// with its own <see cref="Tick"/>, <see cref="Act"/> and <see cref="Phase"/>: `SoundDestroy` ends the patch `SoundCreate`
/// made, whatever has changed since.
/// </summary>
/// <param name="Tick">The playback tick of the frame that did it.</param>
/// <param name="StartTick">The playback tick of the frame that started the patch: its own for a start.</param>
/// <param name="Medigun">The medigun's entity index, which a patch sounds from unless the local player is the target.</param>
/// <param name="Act">What was done.</param>
/// <param name="Phase">Where in the frame: a removal in the packet's parse, `OnDataChanged`, or `ClientThink`.</param>
/// <param name="Item">The medigun's item definition, whose `set_weapon_mode` is `GetMedigunType`; null for none.</param>
/// <param name="Owner">The medic (`m_hOwnerEntity`), where the sound is placed; null for none.</param>
/// <param name="LocalIsOwner">
/// The local player is the medic (`pLocalPlayer == pFiringPlayer`) and the patch has the target its script asks for
/// (`:1117`, `:1147`).
/// </param>
/// <param name="LocalIsTarget">
/// The local player is the patch's target: `m_hHealingTarget` for a heal (`:2320`), and `m_hHealingTarget`, else
/// `m_hLastHealingTarget`, for a detach's entity (`:2046-2056`).
/// </param>
/// <param name="LocalWasTarget">For a detach's script, the local player is `m_hHealingTarget` or `m_hLastHealingTarget` (`:1153`).</param>
/// <param name="Local">The local player's entity index, which a patch sounds from when he is its target.</param>
/// <param name="At">Where the medic stood at the start; the medigun's own origin when it has none.</param>
/// <param name="LocalAt">Where the local player stood at the start.</param>
public readonly record struct SceneMedigunSound(
    int Tick,
    int StartTick,
    int Medigun,
    MedigunSoundAct Act,
    ClientSoundPhase Phase,
    int? Item,
    int? Owner,
    bool LocalIsOwner,
    bool LocalIsTarget,
    bool LocalWasTarget,
    int Local,
    (float X, float Y, float Z) At,
    (float X, float Y, float Z) LocalAt);

/// <summary>Every medigun sound act the host's mediguns did, in the order done (D283).</summary>
public sealed class MedigunSoundFeed
{
    private readonly List<SceneMedigunSound> _sounds = [];

    /// <summary>Every act, in order.</summary>
    public IReadOnlyList<SceneMedigunSound> All => _sounds;

    /// <summary>Records an act.</summary>
    /// <param name="sound">The act.</param>
    internal void Add(SceneMedigunSound sound) => _sounds.Add(sound);
}

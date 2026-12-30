using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_ObjectDispenser`'s beams to those it heals, and their hum (`c_obj_dispenser.cpp:91-290`, B1308): an engineer's, a payload cart's, a locker's.</summary>
/// <remarks>
/// <code>
/// receive        any element or the length of healing_array → m_bUpdateHealingTargets
/// OnDataChanged  that → UpdateEffects()
/// UpdateEffects  each beam whose target is healed no more → StopEmission
///                each target with none, that the client has, no cloaked player:
///                  dispenser_heal_red or, for any other team, _blue  at heal_origin;  a dispenser with no model of its own: on its origin,
///                  50 up for Player Destruction's;  point 1 follows the target's origin, 50 up
///                  Building_Dispenser.Heal stopped and begun again
///                nobody to heal → the sound stopped
/// destructor     StopSound
/// </code>
/// *Not built*: a fully invisible dispenser or builder ends every beam (`:122-126`); nothing of TF2's cloaks either.
/// </remarks>
public sealed class ClientDispenser
{
    /// <summary>`CObjectDispenser`'s own subclasses, each with `DT_ObjectDispenser` in its table.</summary>
    private const string Cart = "CObjectCartDispenser", PlayerDestruction = "CPlayerDestructionDispenser", RobotDestruction = "CRobotDispenser";

    /// <summary>The marks are in the name on the wire: `SendPropArray2` makes text of an argument that is text already (`#arrayName`, `dt_send.h:795`).</summary>
    internal const string HealingArray = "DT_ObjectDispenser.\"healing_array\"";

    /// <summary>`Building_Dispenser.Heal`.</summary>
    private const string Hum = "Building_Dispenser.Heal";

    /// <summary>`OF_DOESNT_HAVE_A_MODEL`, `OF_PLAYER_DESTRUCTION` (`tf_shareddefs.h:1529-1530`).</summary>
    private const int NoModel = 0x04, OnPlayer = 0x08;

    /// <summary>`PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>`Vector( 0, 0, 50 )`: a player's chest.</summary>
    private const float Chest = 50f;

    /// <summary>Both beams, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = ["dispenser_heal_red", "dispenser_heal_blue"];

    /// <summary>`m_hHealingTargets` as last received.</summary>
    private int[] _handles = [];

    /// <summary>The same by entity, those the client has.</summary>
    private readonly List<int> _targets = [];

    /// <summary>`m_hHealingTargetEffects`: each target with its beam's place in the feed, or null for one that could not be made.</summary>
    private readonly List<(int Target, int? Beam)> _beams = [];

    private SoundPatch? _hum;
    private int _flags;
    private bool _update;

    /// <summary>`GetMetalAmmoCount()`, `m_iAmmoMetal`: what its gauge shows (<see cref="ClientVguiScreen"/>).</summary>
    public int Metal { get; private set; }

    /// <summary>Whether a class is a dispenser.</summary>
    /// <param name="className">The networked class name, or null.</param>
    /// <returns>True for `CObjectDispenser` and what derives from it.</returns>
    public static bool Is(string? className) => className is SceneBuilding.DispenserClass or Cart or PlayerDestruction or RobotDestruction;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    /// <param name="table">The entity table its handles resolve in.</param>
    /// <param name="sent">Whether the packet carried `healing_array`.</param>
    internal void Receive(EntityState state, EntityStateTable table, bool sent)
    {
        _flags = state.Integer("DT_BaseObject.m_fObjectFlags") ?? 0;
        Metal = state.Integer("DT_ObjectDispenser.m_iAmmoMetal") ?? 0;

        if (!sent)
        {
            return;
        }

        _handles = state.WholeElements(HealingArray);
        _targets.Clear();
        _update = true;

        foreach (int handle in _handles)
        {
            if (table.Resolve(handle) is { } target)
            {
                _targets.Add(target);
            }
        }
    }

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="dispenser">The dispenser.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity dispenser)
    {
        if (!_update)
        {
            return;
        }

        _update = false;

        for (int at = _beams.Count - 1; at >= 0; at--)
        {
            if (!_targets.Contains(_beams[at].Target))
            {
                if (_beams[at].Beam is { } ended)
                {
                    list.Particles.StopCreated(dispenser.Index, ended, list.FrameTick);
                }

                _beams.RemoveAt(at);
            }
        }

        foreach (int target in _targets)
        {
            if (list.Get(target) is not { } healed || _beams.Exists(beam => beam.Target == target) ||
                (healed.IsPlayer && (healed.Conditions.IsStealthed || healed.Conditions.Has(PlayerConditions.StealthedBlink))))
            {
                continue;
            }

            _beams.Add((target, Beam(list, dispenser, target)));

            // "Start the sound over again every time we start a new beam."
            list.WeaponSounds.Destroy(ref _hum, ClientSoundPhase.DataChanged);
            _hum = list.WeaponSounds.Play(dispenser.Index, slot: null, list.FrameTick, ClientSoundPhase.DataChanged, script: Hum);
        }

        if (_handles.Length == 0)
        {
            list.WeaponSounds.Destroy(ref _hum, ClientSoundPhase.DataChanged);
        }
    }

    /// <summary>The destructor's `StopSound`; the beams go with the entity.</summary>
    /// <param name="list">The client's entities.</param>
    internal void Removed(ClientEntityList list) => list.WeaponSounds.Destroy(ref _hum, ClientSoundPhase.DataChanged);

    private int? Beam(ClientEntityList list, ClientEntity dispenser, int target)
    {
        string system = Systems[dispenser.Team == SceneTeams.Red ? 0 : 1];

        if ((_flags & NoModel) != 0)
        {
            return Create(AbsOriginFollow, -1, (_flags & OnPlayer) != 0 ? Chest : 0f);
        }

        return dispenser.Model?.LookupAttachment?.Invoke("heal_origin") is > 0 and int at ? Create(PointFollow, at, 0f) : null;

        int Create(int attach, int attachment, float raised) => list.Particles.Create(
            dispenser.Index, system, attach, attachment, list.FrameTick, points: [(1, target)], whoeverWatches: true, raised: raised, pointsRaised: Chest);
    }
}

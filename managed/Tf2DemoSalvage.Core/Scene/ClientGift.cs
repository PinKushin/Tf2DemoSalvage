using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A Halloween gift, which is one player's: `C_HalloweenGiftPickup` (`entity_halloween_pickup.cpp:703-750`, B1400).</summary>
/// <remarks>
/// <code>
/// ShouldDraw                       only to the local player whose it is
/// OnDataChanged, any but the first the local player's own sound as it becomes his, and as one that was his is nobody's any more
/// </code>
/// *Not here*: the notice that comes with each, which TF2 shows in no demo (`CNotificationQueuePanel`).
/// </remarks>
public sealed class ClientGift
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CHalloweenGiftPickup";

    private int? _target, _before;

    /// <summary>Its sounds, for the level's precache: one for him, and his gone.</summary>
    public static IReadOnlyList<string> Scripts { get; } = ["sf15.Merasmus.Gargoyle.Spawn", "sf15.Merasmus.Gargoyle.Gone"];

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state) => _target = EntityState.Slot(state.Integer("DT_CHalloweenGiftPickup.m_hTargetPlayer"));

    /// <summary>Whether the local player is not whom it is for.</summary>
    /// <param name="local">The local player's entity index.</param>
    /// <returns>Whether it is not drawn.</returns>
    internal bool IsForAnotherThan(int local) => _target != local;

    /// <summary>`OnDataChanged`, after its base's: only `DATA_UPDATE_DATATABLE_CHANGED`, which the first is not.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(ClientEntityList list, bool created)
    {
        if (created || list.PlayerAt(list.LocalPlayer) is not { } local)
        {
            return;
        }

        if (_before is null && _target == local.Index)
        {
            Sound(Scripts[0]);
        }
        else if (_target is null && _before == local.Index)
        {
            Sound(Scripts[1]);
        }

        _before = _target;

        void Sound(string script) =>
            list.AddOwnSound(new OwnSound(local.Index, string.Empty, script) { FromWeapon = true, Phase = ClientSoundPhase.DataChanged });
    }
}

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A TF weapon's client model state, which `UpdateModelIndex` and `OnDataChanged` read and write (B873; D295): the
/// timeline's <see cref="ScenePropTrack"/> and the host's <see cref="ClientEntity"/>, so <see cref="TfWeaponModels"/> runs
/// one rule for both while both exist (D293). Goes with the timeline (D283 step 4), leaving the entity's own members.
/// </summary>
internal interface IWeaponModelState
{
    /// <summary>The model pointer the client holds: `SetModelPointer`'s, null before any.</summary>
    public string? HeldModel { get; set; }

    /// <summary>The client's `m_nModelIndex` as a model, apart from the pointer an override sets.</summary>
    public string? ClientModelIndex { get; set; }

    /// <summary>`m_iCachedModelIndex` as a model: null while 0, "" for -1.</summary>
    public string? CachedWorldModel { get; set; }

    /// <summary>The `m_iViewModelIndex` a builder's creation set, "" for -1; null for none.</summary>
    public string? CreatedViewModel { get; set; }
}

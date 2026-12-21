namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A player's TF_COND_CRITBOOSTED_DEMO_CHARGE added or removed on the client (B906): `OnAddDemoCharge` or
/// `OnRemoveDemoCharge` (`tf_player_shared.cpp:3397-3403`, `:6922-6928`), each of which stops `DemoCharge.ChargeCritOn`
/// and emits `…On` or `…Off` from the player.
/// </summary>
/// <param name="Tick">The tick of the packet, or the deletion, that added or removed it.</param>
/// <param name="Entity">The player's entity.</param>
/// <param name="Added">True for an add, false for a remove.</param>
/// <param name="At">
/// Where the player's record had him then: the sound's origin, which a deleted player has nowhere else (review).
/// </param>
public readonly record struct ChargeCritEdge(int Tick, int Entity, bool Added, (float X, float Y, float Z) At = default);

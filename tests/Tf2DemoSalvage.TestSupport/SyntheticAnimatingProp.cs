using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>A demo of one animating prop whose updates set its model, pose parameters, cycle and sequence parity (B870).</summary>
/// <remarks>
/// Shared by the model-reset conformance tests and the window check's wiring test, which both need an update that SETS a
/// model — the moment `OnNewModel` runs in the engine.
/// </remarks>
internal static class SyntheticAnimatingProp
{
    /// <summary>The prop's slot.</summary>
    public const int EntityIndex = 7;

    private const int ClassId = 0;

    /// <summary>One update per frame: tick, model precache index (into <paramref name="models"/>), pose, cycle, parity.</summary>
    /// <param name="models">The model precache table; index 0 is the engine's "no model" and should be empty.</param>
    /// <param name="frames">The updates; the first creates the entity.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models, params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag: null, frames);

    /// <summary>The same, each update also stating an animation time <paramref name="animationLag"/> ticks before it.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">
    /// How far `m_flAnimTime` trails the packet tick, encoded as `SendProxy_AnimTime` does — an offset from the entity's
    /// network base (`EntityState.NetworkBase`); null sends no animation time, so it is the arrival.
    /// </param>
    /// <param name="frames">The updates; the first creates the entity.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag, kinds: null, frames);

    /// <summary>The same, each update of the kind given: an `Enter`, a `Delta` or a `Leave` (B871).</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">How far `m_flAnimTime` trails the packet tick; null for none.</param>
    /// <param name="kinds">One per frame; null for `Enter` first and `Delta` after. A `Leave` carries no properties.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag, kinds, fullPackets: null, clientSideAnimated: false, frames);

    /// <summary>The same, each update stating `m_bClientSideAnimation` 1 (B876 review 3).</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSideAnimated">Whether every update states the entity client-side animated.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        bool clientSideAnimated,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag: null, kinds: null, fullPackets: null, clientSideAnimated, frames);

    /// <summary>The same, with the frames whose packet is full (non-delta) named; the first always is.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">How far `m_flAnimTime` trails the packet tick; null for none.</param>
    /// <param name="kinds">One per frame; null for `Enter` first and `Delta` after.</param>
    /// <param name="fullPackets">The indices of the frames sent in a full packet besides the first; null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        IReadOnlySet<int>? fullPackets,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag, kinds, fullPackets, clientSideAnimated: false, frames);

    /// <summary>The general form.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">How far `m_flAnimTime` trails the packet tick; null for none.</param>
    /// <param name="kinds">One per frame; null for `Enter` first and `Delta` after.</param>
    /// <param name="fullPackets">The indices of the frames sent in a full packet besides the first; null for none.</param>
    /// <param name="clientSideAnimated">Whether every update states `m_bClientSideAnimation` 1.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        IReadOnlySet<int>? fullPackets,
        bool clientSideAnimated,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag, kinds, fullPackets, clientSideAnimated ? [.. frames.Select(_ => (bool?)true)] : null, null, frames);

    /// <summary>
    /// The same, each update stating `m_bClientSideAnimation` and `m_flPlaybackRate` as given (B876 review 3, item 8): a
    /// flip to client-side animation, or a rate change mid-sequence. Every update carries `m_flAnimTime` on its own tick,
    /// so each latches the cycle's history as a real server-animated entity's does.
    /// </summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<float?> rates,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates, frames);

    /// <summary>
    /// The same entity as a TF weapon of an item (B873): its class reaches `DT_TFWeaponBase` and every update states
    /// `m_iItemDefinitionIndex`, so the client sets its own model over the wire's.
    /// </summary>
    /// <param name="models">The model precache table; a frame's model index 0 is a weapon whose wire names no model.</param>
    /// <param name="item">The item definition index every update states.</param>
    /// <param name="frames">The updates; the first creates the entity.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] WeaponDemo(
        IReadOnlyList<string> models, int item, params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Weapon(models, new TfWeaponSpec { Item = item }, frames);

    /// <summary>The same weapon, owned by a player of the class given, created in the first packet.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="item">The item definition index every update states.</param>
    /// <param name="ownerClass">The owner's `m_iClass`.</param>
    /// <param name="frames">The updates; the first creates both entities.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] OwnedWeaponDemo(
        IReadOnlyList<string> models,
        int item,
        int ownerClass,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Weapon(models, new TfWeaponSpec { Item = item, OwnerClass = ownerClass }, frames);

    /// <summary>A TF weapon as <paramref name="weapon"/> describes it (B873).</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="weapon">The weapon's class, item, owner, viewmodel and the recording's point of view.</param>
    /// <param name="frames">The updates; the first creates the weapon (and its owner, when it has one).</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Weapon(
        IReadOnlyList<string> models,
        TfWeaponSpec weapon,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(
            models, animationLag: null, weapon.Kinds, weapon.FullPackets, clientSide: null, rates: null, frames, weapon: weapon,
            effects: weapon.Effects, unlisted: weapon.Unlisted);

    /// <summary>
    /// The same, except that an update stating the entity client-side animated carries no `m_flAnimTime`, as a real server
    /// sends it: `SendProxy_ClientSideAnimation` sends no time for such an entity (<c>baseentity.cpp:148-157</c>; B876
    /// review 4, item 5(a)).
    /// </summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] ServerFaithfulDemo(
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<float?> rates,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates, frames, timeOnlyServerSide: true);

    /// <summary>
    /// <see cref="ServerFaithfulDemo(IReadOnlyList{string}, IReadOnlyList{bool?}, IReadOnlyList{float?}, ValueTuple{int, int, float[], float?, int?}[])"/>
    /// with each update also stating `m_bClientSideFrameReset` (B876 session 5f): a change of the stated bit is the toggle
    /// `ResetClientsideFrame` answers (<c>c_baseanimating.cpp:5021-5028</c>).
    /// </summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frameResets">One per frame: the reset bit stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] ServerFaithfulDemo(
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<float?> rates,
        IReadOnlyList<bool?> frameResets,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates, frames, timeOnlyServerSide: true, frameResets);

    /// <summary>
    /// <see cref="ServerFaithfulDemo(IReadOnlyList{string}, IReadOnlyList{bool?}, IReadOnlyList{float?}, IReadOnlyList{bool?}, ValueTuple{int, int, float[], float?, int?}[])"/>
    /// with each update also stating `m_nSequence` (B876, the skip grid's item 5(d)).
    /// </summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frameResets">One per frame: the reset bit stated, or null for none.</param>
    /// <param name="sequences">One per frame: the sequence stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] ServerFaithfulDemo(
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<float?> rates,
        IReadOnlyList<bool?> frameResets,
        IReadOnlyList<int?> sequences,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates, frames, timeOnlyServerSide: true, frameResets, sequences: sequences);

    /// <summary>
    /// The prop as <see cref="Demo(IReadOnlyList{string}, IReadOnlyList{bool?}, IReadOnlyList{float?}, ValueTuple{int, int, float[], float?, int?}[])"/>
    /// writes it, preceded by <paramref name="emptyPacketsBefore"/> empty packets, one a tick up to the first frame's: they
    /// count toward the skip grid's read loops (B876, the grid step), so a fixture can end the first loop at its creating
    /// update and a cold seek past it runs the client's clock from there.
    /// </summary>
    /// <param name="emptyPacketsBefore">How many empty packets precede the first frame.</param>
    /// <param name="animationLag">How far `m_flAnimTime` trails the packet tick; null for none.</param>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none; null for a demo that never states it.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] PaddedDemo(
        int emptyPacketsBefore,
        int? animationLag,
        IReadOnlyList<string> models,
        IReadOnlyList<bool?>? clientSide,
        IReadOnlyList<float?>? rates,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag, kinds: null, fullPackets: null, clientSide, rates, frames, emptyPacketsBefore: emptyPacketsBefore);

    /// <summary>
    /// <see cref="PaddedDemo"/> as <see cref="ServerFaithfulDemo(IReadOnlyList{string}, IReadOnlyList{bool?}, IReadOnlyList{float?}, ValueTuple{int, int, float[], float?, int?}[])"/>
    /// writes it: an update stating the entity client-side animated carries no `m_flAnimTime`.
    /// </summary>
    /// <param name="emptyPacketsBefore">How many empty packets precede the first frame.</param>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] PaddedServerFaithfulDemo(
        int emptyPacketsBefore,
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<float?> rates,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates, frames, timeOnlyServerSide: true, emptyPacketsBefore: emptyPacketsBefore);

    /// <summary>
    /// The same server-animated prop, each update stating `m_fEffects` as given (B876 item 3): an update stating
    /// `EF_NODRAW` latches without listing the entity (<c>c_baseentity.cpp:2832-2835</c>).
    /// </summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="effects">One per frame: the effects stated, or null for none.</param>
    /// <param name="animationTicks">One per frame: the tick `m_flAnimTime` and `m_flSimulationTime` state, or null for the packet's own.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] EffectsDemo(
        IReadOnlyList<string> models,
        IReadOnlyList<int?> effects,
        IReadOnlyList<int?> animationTicks,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide: null, rates: null, frames, effects: effects, animationTicks: animationTicks);

    /// <summary>
    /// The prop with one overlay element whose weight each update states (B876 item 3): the decoded half of the overlay
    /// latch, through the demo, with `m_bClientSideAnimation` stated on every update.
    /// </summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSideAnimated">Whether every update states the entity client-side animated.</param>
    /// <param name="weights">One per frame: the overlay's weight, or null to send no overlay field.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] OverlayDemo(
        IReadOnlyList<string> models,
        bool clientSideAnimated,
        IReadOnlyList<float?> weights,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(
            models,
            animationLag: 0,
            kinds: null,
            fullPackets: null,
            [.. frames.Select(_ => (bool?)clientSideAnimated)],
            rates: null,
            frames,
            timeOnlyServerSide: true,
            overlayWeights: weights);

    /// <summary>
    /// <see cref="ServerFaithfulDemo(IReadOnlyList{string}, IReadOnlyList{bool?}, IReadOnlyList{float?}, IReadOnlyList{bool?}, IReadOnlyList{int?}, ValueTuple{int, int, float[], float?, int?}[])"/>
    /// with each packet's `net_Tick` carrying <paramref name="serverTick"/> of its demo tick (B876 item 5(e)): a jump past
    /// the drift limit slams the client's clock (`ClientClock.Note`), so curtime parts from the demo's tick.
    /// </summary>
    /// <param name="serverTick">The server tick each packet's `net_Tick` carries, by its demo tick.</param>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="rates">One per frame: the rate stated, or null for none.</param>
    /// <param name="frameResets">One per frame: the reset bit stated, or null for none.</param>
    /// <param name="sequences">One per frame: the sequence stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] SlammedDemo(
        Func<int, int> serverTick,
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<float?> rates,
        IReadOnlyList<bool?> frameResets,
        IReadOnlyList<int?> sequences,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates, frames, timeOnlyServerSide: true, frameResets, sequences: sequences, serverTick: serverTick);

    /// <summary>The slammed demo with each server-animated update's `m_flAnimTime` stated (D270: a networked time ahead of the playthrough's curtime).</summary>
    /// <param name="serverTick">The server tick each packet's `net_Tick` carries, by its demo tick.</param>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="animationTicks">One per frame: the tick `m_flAnimTime` states, or null for the packet's own.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] AnimTimedDemo(
        Func<int, int> serverTick,
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        IReadOnlyList<int?> animationTicks,
        (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates: null, frames, timeOnlyServerSide: true, animationTicks: animationTicks, serverTick: serverTick);

    /// <summary>
    /// <see cref="SlammedDemo"/> preceded by <paramref name="emptyPacketsBefore"/> empty packets, each carrying its own
    /// `net_Tick`, so the client's clock can slam before the entity is created (B876 review 5, B6).
    /// </summary>
    /// <param name="emptyPacketsBefore">How many empty packets precede the first frame, one a tick.</param>
    /// <param name="serverTick">The server tick each packet's `net_Tick` carries, by its demo tick.</param>
    /// <param name="models">The model precache table.</param>
    /// <param name="clientSide">One per frame: the flag stated, or null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] PaddedSlammedDemo(
        int emptyPacketsBefore,
        Func<int, int> serverTick,
        IReadOnlyList<string> models,
        IReadOnlyList<bool?> clientSide,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(
            models, animationLag: 0, kinds: null, fullPackets: null, clientSide, rates: null, frames, timeOnlyServerSide: true,
            emptyPacketsBefore: emptyPacketsBefore, serverTick: serverTick);

    /// <summary>
    /// A server-animated prop with one overlay element whose weight each update states, its clock and con vars given
    /// (B920 round 7): the simulation and animation times are the server tick, encoded against that tick's base.
    /// </summary>
    /// <param name="serverTick">The server tick each packet's `net_Tick` carries, by its demo tick.</param>
    /// <param name="conVars">Con vars each sent after the frame at their tick.</param>
    /// <param name="weights">One per frame: the overlay's weight, or null to send no overlay field.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] SteppedOverlayDemo(
        Func<int, int> serverTick,
        (int Tick, SetConVarMessage Message)[] conVars,
        IReadOnlyList<float?> weights,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(
            ["", "models/buildables/teleporter.mdl"],
            animationLag: 0,
            kinds: null,
            fullPackets: null,
            [.. frames.Select(_ => (bool?)false)],
            rates: null,
            frames,
            animationTicks: [.. frames.Select(frame => (int?)serverTick(frame.Tick))],
            overlayWeights: weights,
            serverTick: serverTick,
            conVars: conVars);

    /// <summary>
    /// A generated prop for the checkpoint window sweep (B920 round 9): every frame names its server tick, its
    /// simulation and animation time, the origin's X, the cycle, the overlay's weight or length, the bone controller,
    /// and whether the packet lists the prop at all (one that does not carries `net_Tick` alone).
    /// </summary>
    /// <param name="conVars">Con vars each sent after the frame at their tick.</param>
    /// <param name="frames">The frames; the first must list the prop, which it creates.</param>
    /// <param name="after">Other messages each sent after the frame at their tick: `svc_SetPause` (round 10).</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] SweptDemo(
        (int Tick, SetConVarMessage Message)[] conVars, IReadOnlyList<SweptFrame> frames,
        (int Tick, INetMessage Message)[]? after = null)
    {
        ArgumentNullException.ThrowIfNull(frames);

        Dictionary<int, int> serverTicks = frames.ToDictionary(frame => frame.Tick, frame => frame.ServerTick);

        return Build(
            ["", SweptModel],
            animationLag: 0,
            kinds: [.. frames.Select((frame, index) => index == 0 ? EntityUpdateType.Enter : frame.Kind)],
            fullPackets: null,
            [.. frames.Select(_ => (bool?)false)],
            rates: null,
            [.. frames.Select(frame => (frame.Tick, 1, Array.Empty<float>(), frame.Cycle, (int?)null))],
            animationTicks: [.. frames.Select(frame => (int?)frame.Simulated)],
            overlayWeights: [.. frames.Select(frame => frame.Weight)],
            serverTick: tick => serverTicks.TryGetValue(tick, out int server) ? server : tick,
            conVars: conVars,
            origins: [.. frames.Select(frame => frame.X)],
            controllers: [.. frames.Select(frame => frame.Controller)],
            overlayLengths: [.. frames.Select(frame => frame.OverlayLength)],
            unlisted: [.. frames.Select(frame => !frame.Listed)],
            after: after);
    }

    /// <summary>The model <see cref="SweptDemo"/> sets, whose facts a sweep hands the build.</summary>
    public const string SweptModel = "models/buildables/teleporter.mdl";

    private const string OverlayTable = "DT_Animationlayer";

    private const string ControllerTable = "m_flEncodedController";

    private static byte[] Build(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        IReadOnlySet<int>? fullPackets,
        IReadOnlyList<bool?>? clientSide,
        IReadOnlyList<float?>? rates,
        (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames,
        bool timeOnlyServerSide = false,
        IReadOnlyList<bool?>? frameResets = null,
        TfWeaponSpec? weapon = null,
        IReadOnlyList<int?>? effects = null,
        IReadOnlyList<int?>? animationTicks = null,
        IReadOnlyList<float?>? overlayWeights = null,
        IReadOnlyList<int?>? sequences = null,
        int emptyPacketsBefore = 0,
        Func<int, int>? serverTick = null,
        (int Tick, SetConVarMessage Message)[]? conVars = null,
        IReadOnlyList<float?>? origins = null,
        IReadOnlyList<float?>? controllers = null,
        IReadOnlyList<int?>? overlayLengths = null,
        IReadOnlyList<bool>? unlisted = null,
        (int Tick, INetMessage Message)[]? after = null)
    {
        // Any demo that states the flag states the interval too, so a flip's server-animated half runs on TF2's clock.
        bool clientSideAnimated = clientSide is not null;

        if (kinds is not null && kinds.Count != frames.Length)
        {
            throw new ArgumentException($"{kinds.Count} kinds for {frames.Length} frames; give one per frame", nameof(kinds));
        }

        DemoSchema schema = Schema();

        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        int classId = ClassId;

        if (weapon is not null)
        {
            classId = WeaponClassIdOf(weapon.ClassName);
        }

        // A recording made from a player slot is a POV demo whose local player is that slot: its `svc_ServerInfo` says so.
        // A client-side-animated prop's clock is demo time, so its demo states TF2's tick interval in `svc_ServerInfo` too
        // (B876 review 3); the others keep the interval-less header every earlier test was written against.
        ServerInfoMessage? serverInfo = clientSideAnimated ? ServerInfo(0, schema, sourceTv: true) : null;

        // A weapon demo that names no recorder is SourceTV's, whose own spectator is the local player: without one
        // `C_TFWeaponBase::GetWorldModelIndex` is 0 (`tf_weaponbase.cpp:3609`).
        if (weapon is not null)
        {
            serverInfo = weapon.RecorderSlot is { } recorder
                ? ServerInfo(recorder, schema, weapon.SourceTv)
                : ServerInfo(WatcherSlot - 1, schema, sourceTv: true);
        }

        List<INetMessage> signon = [SyntheticDemo.StringTable(ModelPrecache.TableName, [.. models], maxEntries: 32)];

        if (serverInfo is not null)
        {
            signon.Insert(0, serverInfo);
        }

        // The weapon class's instance baseline, which every `Enter` decodes from before its delta (B245). **Every other class
        // gets an empty one**, as a real table holds one per class: once the table exists, an `Enter` of a class without one
        // is the engine's fatal `GetClassBaseline` and is refused (B880 review 9, `EntityDecoder.LacksBuffer`).
        if (weapon?.Baseline is { } baseline)
        {
            IReadOnlyList<FlatProperty> baselineFlat = decoder.FlattenedFor(classId);
            List<DecodedProperty> baselineProperties = [.. baseline.Select(pair => Property(baselineFlat, pair.Key, PropertyValue.FromInt(pair.Value)))];

            baselineProperties.Sort((left, right) => left.Index.CompareTo(right.Index));
            signon.Add(SyntheticDemo.StringTable(
                "instancebaseline",
                [.. Enumerable.Range(0, schema.ServerClasses.Count).Select(id => (
                    id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    (IReadOnlyList<byte>)EntityDecoder.EncodeProperties(id == classId ? baselineProperties : [])))]));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, [.. signon]),
            SyntheticDemo.DataTables(schema),
        ];

        for (int empty = frames[0].Tick - emptyPacketsBefore; empty < frames[0].Tick; empty++)
        {
            // A slammed demo's empty packets carry its `net_Tick` too, so the clock can slam before the entity exists.
            INetMessage[] tickOnly = serverTick is null ? [] : [new NetTickMessage(serverTick(empty), 0, 0)];

            commands.Add(serverInfo is not null
                ? SyntheticDemo.PacketAfter(serverInfo, empty, tickOnly)
                : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, empty, tickOnly));
        }

        for (int index = 0; index < frames.Length; index++)
        {
            (int tick, int modelIndex, float[] pose, float? cycle, int? parity) = frames[index];

            IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(classId);

            List<DecodedProperty> properties =
            [
                Property(flat, "m_nModelIndex", PropertyValue.FromInt(modelIndex)),
                Property(flat, "m_vecOrigin", PropertyValue.FromVectorXY(origins?[index] ?? 64f, 0f)),
                Property(flat, "m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
            ];

            if (controllers?[index] is { } controller)
            {
                properties.Add(Property(flat, "000", PropertyValue.FromFloat(controller), ControllerTable));
            }

            // A weight states the length 1 itself, below.
            if (overlayLengths?[index] is { } overlayLength && overlayWeights?[index] is null)
            {
                properties.Add(Property(flat, "lengthprop15", PropertyValue.FromInt(overlayLength)));
            }

            for (int parameter = 0; parameter < pose.Length; parameter++)
            {
                properties.Add(Property(flat, $"{parameter:000}", PropertyValue.FromFloat(pose[parameter])));
            }

            if (animationLag is { } lag && !(timeOnlyServerSide && clientSide?[index] == true))
            {
                // Beside a simulation time on the packet tick, as a real entity sends both: the decode carries the
                // animation time onto the demo's axis through the simulation time's base.
                // Against the server tick `net_Tick` carries when the demo states con vars (B920 round 7), whose
                // fixture steps that clock back; the earlier demos keep the base they were written against.
                int based = conVars is null ? tick : serverTick?.Invoke(tick) ?? tick;
                int networkBase = EntityState.NetworkBase(based, EntityIndex);
                int animated = animationTicks?[index] ?? tick - lag;
                properties.Add(Property(flat, "m_flAnimTime", PropertyValue.FromInt((animated - networkBase) & 0xff)));
                properties.Add(Property(flat, "m_flSimulationTime", PropertyValue.FromInt(((animationTicks?[index] ?? tick) - networkBase) & 0xff)));
            }

            // **A TF weapon is client-side animated** (B873 review 16, Sonnet): the SERVER's `CBaseCombatWeapon` constructor
            // calls `UseClientSideAnimation()` under TF_DLL (`basecombatweapon_shared.cpp:99-100`), and
            // `SendProxy_ClientSideAnimation` then drops `serveranimdata` (`baseanimating.cpp:260`) — so the wire carries
            // `m_bClientSideAnimation` 1 and no `m_flCycle` (*measured*, `entity-census`, etf2l-12030 STV: `CTFScatterGun`,
            // `CTFRocketLauncher`, `CTFMinigun`). A cycle a test hands a weapon frame is refused rather than dropped.
            if (weapon is not null)
            {
                if (cycle is not null)
                {
                    throw new ArgumentException("a TF weapon sends no m_flCycle: pass null", nameof(frames));
                }

                properties.Add(Property(flat, "m_bClientSideAnimation", PropertyValue.FromInt(1)));
            }
            else if (cycle is { } stated)
            {
                properties.Add(Property(flat, "m_flCycle", PropertyValue.FromFloat(stated)));
            }

            if (parity is { } counter)
            {
                properties.Add(Property(flat, "m_nNewSequenceParity", PropertyValue.FromInt(counter)));
            }

            if (weapon is null && clientSide?[index] is { } flag)
            {
                properties.Add(Property(flat, "m_bClientSideAnimation", PropertyValue.FromInt(flag ? 1 : 0)));
            }

            if (overlayWeights?[index] is { } overlayWeight)
            {
                // One element: sequence 1, cycle 0.3, order 0, as `LayerLatchConformanceTests`' stated prop.
                properties.Add(Property(flat, "lengthprop15", PropertyValue.FromInt(1)));
                properties.Add(Property(flat, "m_nSequence", PropertyValue.FromInt(1), OverlayTable));
                properties.Add(Property(flat, "m_flCycle", PropertyValue.FromFloat(0.3f), OverlayTable));
                properties.Add(Property(flat, "m_flWeight", PropertyValue.FromFloat(overlayWeight), OverlayTable));
                properties.Add(Property(flat, "m_nOrder", PropertyValue.FromInt(0), OverlayTable));
            }

            if (effects?[index] is { } flags)
            {
                properties.Add(Property(flat, "m_fEffects", PropertyValue.FromInt(flags)));
            }

            if (frameResets?[index] is { } toggle)
            {
                properties.Add(Property(flat, "m_bClientSideFrameReset", PropertyValue.FromInt(toggle ? 1 : 0)));
            }

            if (rates?[index] is { } rate)
            {
                properties.Add(Property(flat, "m_flPlaybackRate", PropertyValue.FromFloat(rate)));
            }

            if (sequences?[index] is { } sequence)
            {
                properties.Add(Property(flat, "m_nSequence", PropertyValue.FromInt(sequence)));
            }

            if (weapon is not null && classId != ClassId)
            {
                AddWeapon(flat, properties, weapon, index);
            }

            if (weapon?.Overrides?.Invoke(index) is { } overrides)
            {
                for (int mode = 0; mode < overrides.Count; mode++)
                {
                    properties.Add(Property(flat, $"{mode:000}", PropertyValue.FromInt(overrides[mode]), "m_nModelIndexOverrides"));
                }
            }

            properties.Sort((left, right) => left.Index.CompareTo(right.Index));

            EntityUpdateType kind = kinds?[index] ?? (index == (weapon?.WeaponFromFrame ?? 0) ? EntityUpdateType.Enter : EntityUpdateType.Delta);

            DecodedEntity prop = new(
                EntityIndex,
                classId,
                SerialNumber: kind == EntityUpdateType.Enter ? 3 : 0,
                kind,
                kind == EntityUpdateType.Leave ? [] : properties);

            bool isDelta = index > 0 && fullPackets?.Contains(index) != true;

            // In ascending slot order: the game rules, the watcher, the owner, the disguise weapon, the weapon. Each exists
            // from the first packet on; a full packet restates all of them, as the engine's does.
            List<DecodedEntity> updated = [];
            EntityUpdateType restated = isDelta ? EntityUpdateType.Delta : EntityUpdateType.Enter;

            if (weapon?.GameRules == true && (index == 0 || !isDelta))
            {
                updated.Add(new DecodedEntity(
                    GameRulesIndex,
                    GameRulesClassId,
                    1,
                    EntityUpdateType.Enter,
                    [
                        Property(decoder.FlattenedFor(GameRulesClassId), "m_nMapHolidayType", PropertyValue.FromInt(weapon.MapHolidayType?.Invoke(index) ?? 0)),
                        Property(
                            decoder.FlattenedFor(GameRulesClassId), "m_bPlayingMannVsMachine", PropertyValue.FromInt(weapon.MannVsMachine ? 1 : 0)),
                    ]));
            }
            else if (weapon?.GameRules == true && weapon.MapHolidayType?.Invoke(index) is { } holidayType)
            {
                updated.Add(new DecodedEntity(
                    GameRulesIndex,
                    GameRulesClassId,
                    0,
                    EntityUpdateType.Delta,
                    [Property(decoder.FlattenedFor(GameRulesClassId), "m_nMapHolidayType", PropertyValue.FromInt(holidayType))]));
            }

            if (weapon is not null && Watching(decoder, weapon, index, isDelta) is { } watcher)
            {
                updated.Add(watcher);
            }

            if (weapon?.OwnerClass is { } playerClass)
            {
                if (index == 0 || !isDelta || index == weapon.OwnerRemadeAt)
                {
                    updated.Add(Owner(decoder, playerClass, weapon, index) with
                    {
                        SerialNumber = index == weapon.OwnerRemadeAt ? OwnerSerial + 1 : OwnerSerial,
                    });
                }
                else if (OwnerUpdate(decoder, weapon, index) is { } ownerUpdate)
                {
                    updated.Add(ownerUpdate);
                }
            }

            if (weapon?.DisguiseWeapon is { } disguise && (index == 0 || !isDelta))
            {
                int disguiseIndex = weapon.DisguiseWeaponAt ?? DisguiseWeaponIndex;
                IReadOnlyList<FlatProperty> disguiseFlat = decoder.FlattenedFor(WeaponClassIdOf(disguise.ClassName));
                List<DecodedProperty> disguiseProperties =
                [
                    Property(disguiseFlat, "m_iItemDefinitionIndex", PropertyValue.FromInt(disguise.Item)),
                    Property(disguiseFlat, "m_hOwner", PropertyValue.FromInt((OwnerSerial << EdictBits) | OwnerIndex)),
                    Property(disguiseFlat, "m_hOwnerEntity", PropertyValue.FromInt((OwnerSerial << EdictBits) | OwnerIndex)),
                    Property(disguiseFlat, "m_bDisguiseWeapon", PropertyValue.FromInt(1)),
                ];

                disguiseProperties.Sort((left, right) => left.Index.CompareTo(right.Index));
                updated.Add(new DecodedEntity(
                    disguiseIndex, WeaponClassIdOf(disguise.ClassName), DisguiseSerial, EntityUpdateType.Enter, disguiseProperties));
            }

            if (weapon?.OwnedItem is { } ownedItem && (index == weapon.OwnedItemFromFrame || (index > weapon.OwnedItemFromFrame && !isDelta)))
            {
                IReadOnlyList<FlatProperty> itemFlat = decoder.FlattenedFor(WeaponClassId);
                List<DecodedProperty> itemProperties =
                [
                    Property(itemFlat, "m_iItemDefinitionIndex", PropertyValue.FromInt(ownedItem.Item)),
                    Property(itemFlat, "m_hOwnerEntity", PropertyValue.FromInt((1 << EdictBits) | ownedItem.Owner)),
                    Property(itemFlat, "m_iReapplyProvisionParity", PropertyValue.FromInt(weapon.OwnedItemParity)),
                ];

                itemProperties.Sort((left, right) => left.Index.CompareTo(right.Index));
                updated.Add(new DecodedEntity(weapon.OwnedItemAt ?? OwnedItemIndex, WeaponClassId, 1, EntityUpdateType.Enter, itemProperties));
            }

            foreach (ExtraItem extra in weapon?.ExtraItems ?? [])
            {
                if (index < extra.FromFrame || extra.Frames(index) is not { } said)
                {
                    continue;
                }

                if (said.Deleted)
                {
                    // Leaves the PVS and is deleted, in the update's own header bits.
                    updated.Add(new DecodedEntity(extra.Index, WeaponClassId, 0, EntityUpdateType.Delete, []));
                    continue;
                }

                IReadOnlyList<FlatProperty> itemFlat = decoder.FlattenedFor(WeaponClassId);
                List<DecodedProperty> itemProperties =
                [
                    Property(itemFlat, "m_hOwnerEntity", PropertyValue.FromInt(said.Owner is { } owner ? (1 << EdictBits) | owner : InvalidHandle)),
                    Property(itemFlat, "m_iReapplyProvisionParity", PropertyValue.FromInt(said.Parity)),
                ];

                // Definition 0, the stock Bat, is what a zeroed baseline holds: a delta never states it (B873 review 6).
                if ((said.Definition ?? extra.Item) is int definition and not 0)
                {
                    itemProperties.Add(Property(itemFlat, "m_iItemDefinitionIndex", PropertyValue.FromInt(definition)));
                }

                if (said.State is { } itemState)
                {
                    itemProperties.Add(Property(itemFlat, "m_iState", PropertyValue.FromInt(itemState)));
                }

                if (said.WeaponOwner && said.Owner is { } weaponOwner)
                {
                    itemProperties.Add(Property(itemFlat, "m_hOwner", PropertyValue.FromInt((1 << EdictBits) | weaponOwner)));
                }

                if (said.DisguiseWeapon)
                {
                    itemProperties.Add(Property(itemFlat, "m_bDisguiseWeapon", PropertyValue.FromInt(1)));
                }

                itemProperties.Sort((left, right) => left.Index.CompareTo(right.Index));
                bool enters = index == extra.FromFrame || !isDelta || said.Enters;
                updated.Add(new DecodedEntity(
                    extra.Index, WeaponClassId, enters ? said.Serial : 0, enters ? EntityUpdateType.Enter : EntityUpdateType.Delta, itemProperties));
            }

            if (kind == EntityUpdateType.Delta && restated == EntityUpdateType.Enter)
            {
                prop = prop with { UpdateType = EntityUpdateType.Enter, SerialNumber = 3 };
            }

            if (index >= (weapon?.WeaponFromFrame ?? 0) && unlisted?[index] != true)
            {
                updated.Add(prop);
            }

            // A packet lists its entities in ascending index, whichever the fixture made first.
            updated.Sort((left, right) => left.EntityIndex.CompareTo(right.EntityIndex));

            byte[] body = decoder.EncodeEntities([.. updated], [], isDelta, 0, out int bits);

            PacketEntitiesMessage entities = new(
                MaxEntries: 64,
                IsDelta: isDelta,
                DeltaFromTick: isDelta ? frames[index - 1].Tick : null,
                BaselineIndex: false,
                UpdatedEntries: updated.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body);

            // A tick-encoded time decodes against the SERVER tick, which `net_Tick` carries (`EntityState.NoteTickEncodedTimes`).
            // Without one the client's clock stands still.
            List<INetMessage> messages = [new NetTickMessage(serverTick?.Invoke(tick) ?? tick, 0, 0), entities];

            // A model precached mid-recording: the whole table restated with it appended, before this frame's entities.
            if (weapon?.PrecachedAt is { } added && added.Frame == index)
            {
                messages.Insert(0, SyntheticDemo.UpdateTable(
                    0, [.. models.Append(added.Name).Select(name => (name, (IReadOnlyList<byte>)[]))], maxEntries: 32));
            }

            if (weapon?.GameEventAt is { } fired && fired.Frame == index)
            {
                // Declared in its own packet: a packet's writer knows only the events its own messages declared.
                messages.Add(new GameEventListMessage([new GameEventDefinition(GameEventId, fired.Name, [])]));
                messages.Add(new GameEventMessage(GameEventId, fired.Name, new Dictionary<string, object?>()));
            }

            commands.Add(serverInfo is not null
                ? SyntheticDemo.PacketAfter(serverInfo, tick, [.. messages])
                : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, [.. messages]));

            IEnumerable<INetMessage> sentAfter = (conVars ?? []).Where(set => set.Tick == tick)
                .Select(set => (INetMessage)set.Message)
                .Concat((after ?? []).Where(sent => sent.Tick == tick).Select(sent => sent.Message));

            foreach (INetMessage message in sentAfter)
            {
                commands.Add(serverInfo is not null
                    ? SyntheticDemo.PacketAfter(serverInfo, tick, message)
                    : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, message));
            }

            if (weapon?.EmptyPacketAfter?.Contains(index) == true)
            {
                commands.Add(serverInfo is not null
                    ? SyntheticDemo.PacketAfter(serverInfo, tick + 1)
                    : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick + 1));
            }
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>The weapon's own properties at frame <paramref name="index"/>.</summary>
    private static void AddWeapon(
        IReadOnlyList<FlatProperty> flat, List<DecodedProperty> properties, TfWeaponSpec weapon, int index)
    {
        if (weapon.Item is { } definition && index >= weapon.ItemFromFrame)
        {
            properties.Add(Property(flat, "m_iItemDefinitionIndex", PropertyValue.FromInt(definition)));
        }

        if (weapon.OwnerClass is not null && index >= weapon.OwnerFromFrame)
        {
            // A weapon's `m_hOwner`; a class without one (a wearable, an ammo pack) is owned through `m_hOwnerEntity`
            // (B873 review 7, item 7).
            properties.Add(Property(
                flat,
                flat.Any(entry => entry.Property.Name == "m_hOwner") ? "m_hOwner" : "m_hOwnerEntity",
                PropertyValue.FromInt(((weapon.OwnerHandleSerial ?? OwnerSerial) << EdictBits) | OwnerIndex)));
        }

        if ((weapon.ViewModelIndexFrames is { } viewmodels ? viewmodels[index] : weapon.ViewModelIndex) is { } viewmodel)
        {
            properties.Add(Property(flat, "m_iViewModelIndex", PropertyValue.FromInt(viewmodel)));
        }

        if ((weapon.SequenceFrames is { } sequences ? sequences[index] : weapon.Sequence) is { } sequence)
        {
            properties.Add(Property(flat, "m_nSequence", PropertyValue.FromInt(sequence)));
        }

        if (weapon.ItemInitialized is { } initialized)
        {
            properties.Add(Property(flat, "m_bInitialized", PropertyValue.FromInt(initialized ? 1 : 0)));
        }

        if (weapon.WireAttribute is { } attribute && index >= weapon.WireAttributeFromFrame)
        {
            properties.Add(Property(flat, "lengthprop20", PropertyValue.FromInt(1)));
            properties.Add(Property(flat, "m_iAttributeDefinitionIndex", PropertyValue.FromInt(attribute.Definition)));
            properties.Add(Property(flat, "m_iRawValue32", PropertyValue.FromInt(BitConverter.SingleToInt32Bits(attribute.Value))));
        }

        if (weapon.DetonatedFromFrame is { } detonated)
        {
            properties.Add(Property(flat, "m_iDetonated", PropertyValue.FromInt(index >= detonated ? 1 : 0)));
        }

        if (weapon.WorldModelIndex is { } world)
        {
            properties.Add(Property(flat, "m_iWorldModelIndex", PropertyValue.FromInt(world)));
        }

        if ((weapon.StateFrames?[index] ?? weapon.State) is { } weaponState)
        {
            properties.Add(Property(flat, "m_iState", PropertyValue.FromInt(weaponState)));
        }

        if (weapon.Parity is { } parity)
        {
            properties.Add(Property(flat, "m_iReapplyProvisionParity", PropertyValue.FromInt(parity)));
        }
    }

    /// <summary>`INVALID_EHANDLE_INDEX` as a 21-bit handle carries it.</summary>
    private const int InvalidHandle = 0x1FFFFF;

    /// <summary>
    /// The owner's creating update, or its restatement in a full packet: its class, team and observer mode when given,
    /// and whatever <see cref="TfWeaponSpec.OwnerFrames"/> states at this frame.
    /// </summary>
    private static DecodedEntity Owner(EntityDecoder decoder, int playerClass, TfWeaponSpec weapon, int index)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PlayerClassId);
        Dictionary<string, int> stated = new(StringComparer.Ordinal) { ["m_iClass"] = playerClass };

        if (weapon.OwnerObserverMode is { } mode)
        {
            stated["m_iObserverMode"] = mode;
        }

        if (weapon.OwnerTeam is { } number)
        {
            stated["m_iTeamNum"] = number;
        }

        foreach ((string name, int value) in weapon.OwnerFrames?.Invoke(index) ?? new Dictionary<string, int>())
        {
            stated[name] = value;
        }

        return new DecodedEntity(OwnerIndex, PlayerClassId, OwnerSerial, EntityUpdateType.Enter, Properties(flat, stated));
    }

    /// <summary>The owner's later update: a changed observer mode and whatever this frame states; null for none.</summary>
    private static DecodedEntity? OwnerUpdate(EntityDecoder decoder, TfWeaponSpec weapon, int index)
    {
        Dictionary<string, int> stated = new(StringComparer.Ordinal);

        if (weapon.OwnerObserverModeChange is { } change && change.Frame == index)
        {
            stated["m_iObserverMode"] = change.Mode;
        }

        foreach ((string name, int value) in weapon.OwnerFrames?.Invoke(index) ?? new Dictionary<string, int>())
        {
            stated[name] = value;
        }

        return stated.Count == 0
            ? null
            : new DecodedEntity(OwnerIndex, PlayerClassId, 0, EntityUpdateType.Delta, Properties(decoder.FlattenedFor(PlayerClassId), stated));
    }

    /// <summary>
    /// The watcher at this frame: a spectator watching the owner `OBS_MODE_IN_EYE` with a target carrying
    /// <see cref="TfWeaponSpec.WatcherTargetSerial"/>, or one stating <see cref="TfWeaponSpec.WatcherFrames"/>; null for
    /// none.
    /// </summary>
    private static DecodedEntity? Watching(EntityDecoder decoder, TfWeaponSpec weapon, int index, bool isDelta)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PlayerClassId);
        Dictionary<string, int> stated = new(StringComparer.Ordinal);

        if (weapon.WatcherTargetSerial is { } targetSerial && (index == 0 || !isDelta))
        {
            stated["m_iObserverMode"] = ObserverModes.InEye;
            stated["m_hObserverTarget"] = (targetSerial << EdictBits) | OwnerIndex;
        }

        foreach ((string name, int value) in weapon.WatcherFrames?.Invoke(index) ?? new Dictionary<string, int>())
        {
            stated[name] = value;
        }

        bool enters = index == 0 || !isDelta;

        // SourceTV's own spectator, `TEAM_SPECTATOR`.
        if (enters && weapon.RecorderSlot is null)
        {
            stated.TryAdd("m_iTeamNum", 1);
        }

        if (stated.Count == 0 && !(enters && weapon.WatcherFrames is not null))
        {
            return null;
        }

        return new DecodedEntity(
            WatcherIndex,
            PlayerClassId,
            enters ? WatcherSerial : 0,
            enters ? EntityUpdateType.Enter : EntityUpdateType.Delta,
            Properties(flat, stated));
    }

    /// <summary>Named values as decoded properties, in the schema's order.</summary>
    private static List<DecodedProperty> Properties(IReadOnlyList<FlatProperty> flat, Dictionary<string, int> stated)
    {
        List<DecodedProperty> properties = [];

        foreach ((string name, int value) in stated)
        {
            // `table.name` names an element of an array table, whose own name ("000") several tables share.
            int dot = name.IndexOf('.', StringComparison.Ordinal);

            properties.Add(dot > 0
                ? Property(flat, name[(dot + 1)..], PropertyValue.FromInt(value), name[..dot])
                : Property(flat, name, PropertyValue.FromInt(value)));
        }

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return properties;
    }

    /// <summary>The class id a weapon class name is encoded with; every weapon class shares one send table.</summary>
    private static int WeaponClassIdOf(string className) => className switch
    {
        DynamicPropClass => ClassId,
        StickBombClass => StickBombClassId,
        FlameThrowerClass => FlameThrowerClassId,
        RevengeShotgunClass => RevengeShotgunClassId,
        BuilderClass => BuilderClassId,
        SapperClass => SapperClassId,
        FlameBallClass => FlameBallClassId,
        AmmoPackClass => AmmoPackClassId,
        WearableClass => WearableClassId,
        _ => WeaponClassId,
    };

    /// <summary>A POV recording's server info, its local player at <paramref name="playerSlot"/>.</summary>
    private static ServerInfoMessage ServerInfo(int playerSlot, DemoSchema schema, bool sourceTv) => new(
        NetworkProtocol: SyntheticDemo.DefaultProtocol,
        ServerCount: 1,
        IsSourceTv: sourceTv,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: (ushort)schema.ServerClasses.Count,
        MapHash: new byte[16],
        PlayerSlot: (byte)playerSlot,
        MaxPlayers: 24,
        IntervalPerTick: 0.015f,
        Platform: 'w',
        GameDirectory: "tf",
        Map: "synthetic",
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    private static DecodedProperty Property(IReadOnlyList<FlatProperty> flat, string name, PropertyValue value, string? table = null)
    {
        for (int candidate = 0; candidate < flat.Count; candidate++)
        {
            if (string.Equals(flat[candidate].Property.Name, name, StringComparison.Ordinal)
                && (table is null || string.Equals(flat[candidate].OwnerTable, table, StringComparison.Ordinal)))
            {
                return new DecodedProperty(candidate, flat[candidate], value);
            }
        }

        throw new InvalidOperationException($"the fixture schema declares no {name}");
    }

    /// <summary>
    /// One animating prop class: a model index, a position, two pose parameters, a cycle and a parity; and a weapon class
    /// with the same, whose chain reaches `DT_BaseCombatWeapon` and its item (B873).
    /// </summary>
    private static DemoSchema Schema() => new(
        [
            new SendTable("DT_BaseEntity", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "m_hOwnerEntity", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.Int, "m_flSimulationTime", 1, string.Empty, 0f, 0f, 8, 0),
                new SendProperty(SendPropType.VectorXY, "m_vecOrigin", 1, string.Empty, -16384f, 16384f, 32, 0),
                new SendProperty(SendPropType.Float, "m_vecOrigin[2]", 1, string.Empty, -16384f, 16384f, 32, 0),
                new SendProperty(SendPropType.Int, "m_fEffects", 1, string.Empty, 0f, 0f, 10, 0),
            ]),
            new SendTable("m_flPoseParameter", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Float, "000", 1, string.Empty, 0f, 1f, 32, 0),
                new SendProperty(SendPropType.Float, "001", 1, string.Empty, 0f, 1f, 32, 0),
            ]),
            new SendTable("DT_AnimTimeMustBeFirst", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_flAnimTime", 1, string.Empty, 0f, 0f, 8, 0),
            ]),
            new SendTable("DT_BaseAnimating", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_nSequence", 1, string.Empty, 0f, 0f, 9, 0),
                new SendProperty(SendPropType.Int, "m_nNewSequenceParity", 1, string.Empty, 0f, 0f, 3, 0),
                new SendProperty(SendPropType.Int, "m_bClientSideAnimation", 1, string.Empty, 0f, 0f, 1, 0),
                new SendProperty(SendPropType.Int, "m_bClientSideFrameReset", 1, string.Empty, 0f, 0f, 1, 0),

                // Sent at 32 bits over a synthetic range, so a stated rate decodes within the quantization the tests allow.
                new SendProperty(SendPropType.Float, "m_flPlaybackRate", 1, string.Empty, -4f, 12f, 32, 0),
            ]),
            new SendTable("DT_ServerAnimationData", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Float, "m_flCycle", 1, string.Empty, 0f, 1f, 32, 0),
            ]),
            // One overlay element in the real nested shape (`DT_OverlayVars`, `c_baseanimatingoverlay.cpp`; B876 item 3).
            new SendTable("DT_Animationlayer", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_nSequence", 1, string.Empty, 0f, 0f, 11, 0),
                new SendProperty(SendPropType.Float, "m_flCycle", 1, string.Empty, 0f, 1f, 32, 0),
                new SendProperty(SendPropType.Float, "m_flWeight", 1, string.Empty, 0f, 1f, 32, 0),
                new SendProperty(SendPropType.Int, "m_nOrder", 1, string.Empty, 0f, 0f, 5, 0),
                new SendProperty(SendPropType.Float, "m_flPrevCycle", 1, string.Empty, 0f, 1f, 32, 0),
            ]),
            new SendTable("_LPT_m_AnimOverlay_15", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "lengthprop15", 1, string.Empty, 0f, 0f, 4, 0),
            ]),
            new SendTable("_ST_m_AnimOverlay_15", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.DataTable, "lengthproxy", 1, "_LPT_m_AnimOverlay_15", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "000", 1, "DT_Animationlayer", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_OverlayVars", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.DataTable, "m_AnimOverlay", 1, "_ST_m_AnimOverlay_15", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_DynamicProp", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_nModelIndexOverrides", 1, "m_nModelIndexOverrides", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "overlay_vars", 1, "DT_OverlayVars", 0f, 0f, 0, 0),

                // Last, so no earlier property's index moves (B920 round 9's sweep).
                new SendProperty(SendPropType.DataTable, ControllerTable, 1, ControllerTable, 0f, 0f, 0, 0),
            ]),
            new SendTable(ControllerTable, NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Float, "000", 1, string.Empty, 0f, 1f, 32, 0),
            ]),
            // One element of the item's own attribute list, in the real nested shape (`SendPropUtlVectorDataTable`, B234).
            new SendTable("DT_ScriptCreatedAttribute", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iAttributeDefinitionIndex", 1, string.Empty, 0f, 0f, 16, 0),
                new SendProperty(SendPropType.Int, "m_iRawValue32", 1, string.Empty, 0f, 0f, 32, 0),
            ]),
            new SendTable("_LPT_m_Attributes_20", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "lengthprop20", 1, string.Empty, 0f, 0f, 5, 0),
            ]),
            new SendTable("_ST_m_Attributes_20", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.DataTable, "lengthproxy", 1, "_LPT_m_Attributes_20", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "000", 1, "DT_ScriptCreatedAttribute", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_AttributeList", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.DataTable, "m_Attributes", 1, "_ST_m_Attributes_20", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_ScriptCreatedItem", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iItemDefinitionIndex", 1, string.Empty, 0f, 0f, 16, 0),
                new SendProperty(SendPropType.Int, "m_bInitialized", 1, string.Empty, 0f, 0f, 1, 0),
                new SendProperty(SendPropType.DataTable, "m_AttributeList", 1, "DT_AttributeList", 0f, 0f, 0, 0),
            ]),
            // An econ entity's `CAttributeContainer` parity, under the table its real items key it by: `DT_AttributeContainer`
            // (`attribute_manager.cpp:62-74`; z1800's trace, every `m_hOuter` of a `CTFWearable` or TF weapon, B873 review 6
            // item 1). Review 5 named it `DT_AttributeManager`, which only a PLAYER's container is keyed by on the wire.
            new SendTable("DT_AttributeContainer", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iReapplyProvisionParity", 1, string.Empty, 0f, 0f, 3, 0),
            ]),
            // `m_nModelIndexOverrides`, one element per `VISION_MODE_*` (`MAX_VISION_MODES` 4), keyed as the real trace keys it.
            new SendTable("m_nModelIndexOverrides", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "000", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "001", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "002", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "003", 1, string.Empty, 0f, 0f, 13, 0),
            ]),
            new SendTable("DT_BaseCombatWeapon", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_hOwner", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.Int, "m_iViewModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "m_iWorldModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "m_iState", 1, string.Empty, 0f, 0f, 3, 0),
                new SendProperty(SendPropType.DataTable, "item", 1, "DT_ScriptCreatedItem", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_AttributeManager", 1, "DT_AttributeContainer", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_nModelIndexOverrides", 1, "m_nModelIndexOverrides", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_TFWeaponBase", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.DataTable, "combatweapon", 1, "DT_BaseCombatWeapon", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.Int, "m_bDisguiseWeapon", 1, string.Empty, 0f, 0f, 1, 0),
            ]),
            new SendTable("DT_WeaponMedigun", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "tfweapon", 1, "DT_TFWeaponBase", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_TFWeaponStickBomb", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "tfweapon", 1, "DT_TFWeaponBase", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.Int, "m_iDetonated", 1, string.Empty, 0f, 0f, 1, 0),
            ]),
            new SendTable("DT_TFPlayerClassShared", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iClass", 1, string.Empty, 0f, 0f, 4, 0),
            ]),
            new SendTable("DT_BasePlayer", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iObserverMode", 1, string.Empty, 0f, 0f, 3, 0),
                new SendProperty(SendPropType.Int, "m_hObserverTarget", 1, string.Empty, 0f, 0f, 21, 0),
            ]),
            new SendTable("DT_BaseCombatCharacter", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iTeamNum", 1, string.Empty, 0f, 0f, 6, 0),
                // `m_hActiveWeapon` and two elements of `m_hMyWeapons` (B873 review 6, item 9); a test names an element
                // `m_hMyWeapons.000`, its table and name.
                new SendProperty(SendPropType.Int, "m_hActiveWeapon", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.DataTable, "m_hMyWeapons", 1, "m_hMyWeapons", 0f, 0f, 0, 0),
            ]),
            new SendTable("m_hMyWeapons", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "000", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.Int, "001", 1, string.Empty, 0f, 0f, 21, 0),
            ]),
            new SendTable("DT_TFPlayerShared", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_nPlayerCond", 1, string.Empty, 0f, 0f, 32, 0),
                new SendProperty(SendPropType.Int, "m_iTauntIndex", 1, string.Empty, 0f, 0f, 8, 0),
                new SendProperty(SendPropType.Int, "m_hDisguiseWeapon", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.Int, "m_nDisguiseClass", 1, string.Empty, 0f, 0f, 4, 0),
                new SendProperty(SendPropType.Int, "m_nDisguiseTeam", 1, string.Empty, 0f, 0f, 3, 0),
            ]),
            new SendTable("DT_TFPlayer", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "bcc", 1, "DT_BaseCombatCharacter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseplayer", 1, "DT_BasePlayer", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_PlayerClass", 1, "DT_TFPlayerClassShared", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_Shared", 1, "DT_TFPlayerShared", 0f, 0f, 0, 0),

                // `m_nActiveTauntSlot` is signed: `LOADOUT_POSITION_INVALID` is -1.
                new SendProperty(SendPropType.Int, "m_nActiveTauntSlot", 0, string.Empty, 0f, 0f, 8, 0),
                // A plain signed `SendPropInt`: "no taunt item" is -1 on the wire (measured on z1800, B873 review 4).
                new SendProperty(SendPropType.Int, "m_iTauntItemDefIndex", 0, string.Empty, 0f, 0f, 32, 0),

                // The player's own `CAttributeManager`, keyed `DT_AttributeManager` (`c_tf_player.cpp:3809`; B873 review 10, item 6).
                new SendProperty(SendPropType.DataTable, "m_AttributeManager", 1, "DT_AttributeManager", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_AttributeManager", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iReapplyProvisionParity", 1, string.Empty, 0f, 0f, 3, 0),
            ]),
            new SendTable("DT_TFGameRules", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Int, "m_nMapHolidayType", 1, string.Empty, 0f, 0f, 4, 0),
                new SendProperty(SendPropType.Int, "m_bPlayingMannVsMachine", 1, string.Empty, 0f, 0f, 1, 0),
            ]),
            // `CTFAmmoPack` and `CTFWearable`, the prop's fields beneath their own tables (B873 review 6, item 4): what
            // matters is the table name the build recognises their `ValidateModelIndex` by.
            new SendTable("DT_AmmoPack", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "baseclass", 1, "DT_DynamicProp", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_TFWearable", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "baseclass", 1, "DT_DynamicProp", 0f, 0f, 0, 0),
            ]),
        ],
        [
            new ServerClass(ClassId, "CDynamicProp", "DT_DynamicProp"),
            new ServerClass(WeaponClassId, "CWeaponMedigun", "DT_WeaponMedigun"),
            new ServerClass(PlayerClassId, "CTFPlayer", "DT_TFPlayer"),
            new ServerClass(StickBombClassId, StickBombClass, "DT_TFWeaponStickBomb"),
            new ServerClass(FlameThrowerClassId, FlameThrowerClass, "DT_WeaponMedigun"),
            new ServerClass(RevengeShotgunClassId, RevengeShotgunClass, "DT_WeaponMedigun"),
            new ServerClass(BuilderClassId, BuilderClass, "DT_WeaponMedigun"),
            new ServerClass(SapperClassId, SapperClass, "DT_WeaponMedigun"),
            new ServerClass(GameRulesClassId, "CTFGameRulesProxy", "DT_TFGameRules"),
            new ServerClass(FlameBallClassId, FlameBallClass, "DT_WeaponMedigun"),
            new ServerClass(AmmoPackClassId, AmmoPackClass, "DT_AmmoPack"),
            new ServerClass(WearableClassId, WearableClass, "DT_TFWearable"),
        ]);

    /// <summary>`CDynamicProp`: a <see cref="TfWeaponSpec"/> naming it builds the plain prop, its weapon fields ignored.</summary>
    public const string DynamicPropClass = "CDynamicProp";

    /// <summary>`CTFAmmoPack`: the plain prop under `DT_AmmoPack` (B873 review 6, item 4).</summary>
    public const string AmmoPackClass = "CTFAmmoPack";

    /// <summary>`CTFWearable`: the plain prop under `DT_TFWearable` (B873 review 6, item 4).</summary>
    public const string WearableClass = "CTFWearable";

    private const int AmmoPackClassId = 10;

    private const int WearableClassId = 11;

    /// <summary>`CTFWeaponFlameBall`, `CTFFlameThrower`'s one subclass (B873 review 4, item 10).</summary>
    public const string FlameBallClass = "CTFWeaponFlameBall";

    private const int FlameBallClassId = 9;

    /// <summary>`CTFFlameThrower`, `CTFShotgun_Revenge`, `CTFWeaponBuilder`, `CTFWeaponSapper` (B873 review 3).</summary>
    public const string FlameThrowerClass = "CTFFlameThrower";

    public const string RevengeShotgunClass = "CTFShotgun_Revenge";

    public const string BuilderClass = "CTFWeaponBuilder";

    public const string SapperClass = "CTFWeaponSapper";

    private const int FlameThrowerClassId = 4;

    private const int RevengeShotgunClassId = 5;

    private const int BuilderClassId = 6;

    private const int SapperClassId = 7;

    private const int GameRulesClassId = 8;

    /// <summary>The game rules proxy's slot, below every player.</summary>
    private const int GameRulesIndex = 1;

    /// <summary>The one game event's id in <see cref="TfWeaponSpec.GameEventAt"/>'s declaration.</summary>
    private const int GameEventId = 1;

    /// <summary>The disguise weapon's slot, between the owner and the weapon.</summary>
    public const int DisguiseWeaponIndex = 5;

    private const int DisguiseSerial = 1;

    /// <summary>A plain item another player owns (the recorder's vision item), between the owner and the weapon.</summary>
    public const int OwnedItemIndex = 6;

    /// <summary>The weapon's class (B873).</summary>
    private const int WeaponClassId = 1;

    /// <summary>The weapon owner's class, a player that states only `m_iClass`.</summary>
    private const int PlayerClassId = 2;

    /// <summary>The Ullapool Caber's class, whose world model is hard-coded (B873).</summary>
    private const int StickBombClassId = 3;

    /// <summary>`CTFStickBomb`'s server class name.</summary>
    public const string StickBombClass = "CTFStickBomb";

    /// <summary>The owner's slot, below the weapon's so it is encoded first.</summary>
    private const int OwnerIndex = 3;

    /// <summary>The owner's serial, which its handle carries above `MAX_EDICT_BITS`.</summary>
    private const int OwnerSerial = 1;

    /// <summary><c>MAX_EDICT_BITS</c>.</summary>
    private const int EdictBits = 11;

    /// <summary>The owner's slot, as a test names it.</summary>
    public const int OwnerSlot = OwnerIndex;

    /// <summary>The spectator watching the owner in-eye, below the owner so it is encoded first.</summary>
    private const int WatcherIndex = 2;

    private const int WatcherSerial = 1;

    /// <summary>The watcher's slot, as a test names it: a POV demo recorded by it has local player slot one less.</summary>
    public const int WatcherSlot = WatcherIndex;

    /// <summary>The owner's serial, as a test names it.</summary>
    public const int OwnerSerialNumber = OwnerSerial;
}

/// <summary>What <see cref="SyntheticAnimatingProp.Weapon"/> builds (B873).</summary>
internal sealed record TfWeaponSpec
{
    /// <summary>The server class: `CWeaponMedigun`, or <see cref="SyntheticAnimatingProp.StickBombClass"/>.</summary>
    public string ClassName { get; init; } = "CWeaponMedigun";

    /// <summary>The item definition index, or null for a weapon that states none.</summary>
    public int? Item { get; init; }

    /// <summary>The first frame that states the item.</summary>
    public int ItemFromFrame { get; init; }

    /// <summary>The owner's `m_iClass`, or null for no owner.</summary>
    public int? OwnerClass { get; init; }

    /// <summary>The first frame whose `m_hOwner` names the owner.</summary>
    public int OwnerFromFrame { get; init; }

    /// <summary>The serial `m_hOwner` carries; null for the owner's own, another for a stale handle.</summary>
    public int? OwnerHandleSerial { get; init; }

    /// <summary>The owner's `m_iObserverMode`, or null for unsent.</summary>
    public int? OwnerObserverMode { get; init; }

    /// <summary>The recording's local player slot — `svc_ServerInfo`'s — or null for SourceTV's own spectator.</summary>
    public int? RecorderSlot { get; init; }

    /// <summary>`m_iViewModelIndex` every frame states, or null.</summary>
    public int? ViewModelIndex { get; init; }

    /// <summary>`m_nSequence` every frame states, or null.</summary>
    public int? Sequence { get; init; }

    /// <summary>The first frame whose `m_iDetonated` is 1 (0 before), or null to send none.</summary>
    public int? DetonatedFromFrame { get; init; }

    /// <summary>The owner's `m_iTeamNum`, or null for unsent.</summary>
    public int? OwnerTeam { get; init; }

    /// <summary>The frame at which the owner's `m_iObserverMode` becomes the mode given, or null for never.</summary>
    public (int Frame, int Mode)? OwnerObserverModeChange { get; init; }

    /// <summary>
    /// The serial a spectator's `m_hObserverTarget` carries as it watches the owner in-eye, from the first packet; null for
    /// no spectator. <see cref="SyntheticAnimatingProp.OwnerSerialNumber"/> is the owner's own.
    /// </summary>
    public int? WatcherTargetSerial { get; init; }

    /// <summary>`m_iWorldModelIndex` every frame states, or null.</summary>
    public int? WorldModelIndex { get; init; }

    /// <summary>What the owner states at each frame beyond the above (conditions, taunt, disguise), by property name.</summary>
    public Func<int, IReadOnlyDictionary<string, int>?>? OwnerFrames { get; init; }

    /// <summary>What the watcher (slot <see cref="SyntheticAnimatingProp.WatcherSlot"/>) states at each frame; null for none.</summary>
    public Func<int, IReadOnlyDictionary<string, int>?>? WatcherFrames { get; init; }

    /// <summary>The item view's `m_bInitialized` every frame states, or null to send none.</summary>
    public bool? ItemInitialized { get; init; }

    /// <summary>The frames sent in a full packet besides the first; null for none.</summary>
    public IReadOnlySet<int>? FullPackets { get; init; }

    /// <summary>The frame the owner is remade at as a new object, its serial one more; null for never (B873 review 10).</summary>
    public int? OwnerRemadeAt { get; init; }

    /// <summary>Each frame's `m_iState`, null where unsent; overrides <see cref="State"/>.</summary>
    public IReadOnlyList<int?>? StateFrames { get; init; }

    /// <summary>Each frame's `m_nSequence`, null where unsent; overrides <see cref="Sequence"/>.</summary>
    public IReadOnlyList<int?>? SequenceFrames { get; init; }

    /// <summary>Each frame's `m_iViewModelIndex`, null where unsent; overrides <see cref="ViewModelIndex"/>.</summary>
    public IReadOnlyList<int?>? ViewModelIndexFrames { get; init; }

    /// <summary>Whether a game rules proxy exists from the first packet: `GameRules()` is not null.</summary>
    public bool GameRules { get; init; }

    /// <summary>The owner's disguise weapon, created at slot <see cref="SyntheticAnimatingProp.DisguiseWeaponIndex"/>.</summary>
    public (string ClassName, int Item)? DisguiseWeapon { get; init; }

    /// <summary>An item whose `m_hOwnerEntity` is the entity <c>Owner</c>, at slot <see cref="SyntheticAnimatingProp.OwnedItemIndex"/>.</summary>
    public (int Item, int Owner)? OwnedItem { get; init; }

    /// <summary>One attribute in the item's own networked list every frame states; null for none.</summary>
    public (int Definition, float Value)? WireAttribute { get; init; }

    /// <summary>The first frame that states <see cref="WireAttribute"/>; the frames before it send none.</summary>
    public int WireAttributeFromFrame { get; init; }

    /// <summary>Whether the recording's `svc_ServerInfo` says SourceTV.</summary>
    public bool SourceTv { get; init; }

    /// <summary>A model the precache gains at a frame, appended to the table.</summary>
    public (int Frame, string Name)? PrecachedAt { get; init; }

    /// <summary>The disguise weapon's slot; null for <see cref="SyntheticAnimatingProp.DisguiseWeaponIndex"/>, below the weapon.</summary>
    public int? DisguiseWeaponAt { get; init; }

    /// <summary>The owned item's slot; null for <see cref="SyntheticAnimatingProp.OwnedItemIndex"/>, below the weapon.</summary>
    public int? OwnedItemAt { get; init; }

    /// <summary>The frame the owned item enters at.</summary>
    public int OwnedItemFromFrame { get; init; }

    /// <summary>The frame the weapon enters at; frames before it do not list it.</summary>
    public int WeaponFromFrame { get; init; }

    /// <summary>The weapon's update kind per frame; null for `Enter` at <see cref="WeaponFromFrame"/> and `Delta` after.</summary>
    public IReadOnlyList<EntityUpdateType>? Kinds { get; init; }

    /// <summary>Each frame's `m_fEffects`, null where unsent; null for a weapon that never states it.</summary>
    public IReadOnlyList<int?>? Effects { get; init; }

    /// <summary>Whether each frame's packet leaves the weapon out; null for a weapon in every packet.</summary>
    public IReadOnlyList<bool>? Unlisted { get; init; }

    /// <summary>The weapon class's instance baseline, property by name; null for none.</summary>
    public IReadOnlyDictionary<string, int>? Baseline { get; init; }

    /// <summary>The <see cref="OwnedItem"/>'s `m_iReapplyProvisionParity` as it enters; 1, the server's first `ProvideTo`.</summary>
    public int OwnedItemParity { get; init; } = 1;

    /// <summary>More items, each at its own slot, stating an owner and a parity at the frames it names (B873 review 5).</summary>
    public IReadOnlyList<ExtraItem>? ExtraItems { get; init; }

    /// <summary>The entity's `m_nModelIndexOverrides` per frame, by `VISION_MODE_*`; null for a frame that states none.</summary>
    public Func<int, IReadOnlyList<int>?>? Overrides { get; init; }

    /// <summary>The weapon's `m_iState` every frame states, or null.</summary>
    public int? State { get; init; }

    /// <summary>The weapon's own `m_iReapplyProvisionParity` every frame states, or null.</summary>
    public int? Parity { get; init; }

    /// <summary>Whether the game rules say `m_bPlayingMannVsMachine`.</summary>
    public bool MannVsMachine { get; init; }

    /// <summary>
    /// The frames followed by a packet with no messages, one tick later: a `ReadPacket` the skip counts that runs no
    /// `PostDataUpdate` (B873 review 12, item 4).
    /// </summary>
    public IReadOnlySet<int>? EmptyPacketAfter { get; init; }

    /// <summary>
    /// The game rules' `m_nMapHolidayType` a frame states, or null for none (B873 review 13c): a later frame's change is a
    /// delta of the game rules alone. Needs <see cref="GameRules"/>.
    /// </summary>
    public Func<int, int?>? MapHolidayType { get; init; }

    /// <summary>
    /// A game event fired in a frame's packet, after its entities, with no fields, declared just before it (B873 review 13c).
    /// </summary>
    public (int Frame, string Name)? GameEventAt { get; init; }
}

/// <summary>An item at <paramref name="Index"/>, entering at <paramref name="FromFrame"/> (B873 review 5, item 3).</summary>
/// <param name="Index">Its slot.</param>
/// <param name="Item">Its definition.</param>
/// <param name="FromFrame">The frame it enters at.</param>
/// <param name="Frames">What it states at a frame; null for no update then.</param>
internal sealed record ExtraItem(int Index, int Item, int FromFrame, Func<int, ExtraItemFrame?> Frames);

/// <summary>One update of an <see cref="ExtraItem"/>.</summary>
/// <param name="Owner">The slot `m_hOwnerEntity` names, serial 1; null for the invalid handle.</param>
/// <param name="Parity">`m_iReapplyProvisionParity`.</param>
/// <param name="Deleted">Whether the item is deleted at this frame instead.</param>
/// <param name="State">`m_iState`, or null to send none.</param>
/// <param name="DisguiseWeapon">`m_bDisguiseWeapon` 1, or false to send none.</param>
/// <param name="Enters">Whether this update is an `Enter`, as after a delete; the first frame's always is.</param>
/// <param name="Serial">The serial an `Enter` states: 1 unless a test remakes the slot as a new object (B873 review 7, S2).</param>
/// <param name="WeaponOwner">Whether `m_hOwner` names <paramref name="Owner"/> too, as a weapon's `GetPlayerOwner` reads it.</param>
/// <param name="Definition">The definition this update states instead of the item's: its attributes changed (review 9).</param>
internal sealed record ExtraItemFrame(
    int? Owner,
    int Parity,
    bool Deleted = false,
    int? State = null,
    bool DisguiseWeapon = false,
    bool Enters = false,
    int Serial = 1,
    bool WeaponOwner = false,
    int? Definition = null);

/// <summary>One frame of <see cref="SyntheticAnimatingProp.SweptDemo"/> (B920 round 9).</summary>
/// <param name="Tick">The demo tick.</param>
/// <param name="ServerTick">The server tick `net_Tick` carries.</param>
/// <param name="Simulated">The simulation and animation time, as a server tick.</param>
/// <param name="X">The origin's X.</param>
/// <param name="Cycle">The cycle, or null for none sent.</param>
/// <param name="Weight">Overlay element 0's weight (the length 1), or null for no overlay field.</param>
/// <param name="OverlayLength">
/// The overlay's length when no weight is sent, or null for none: 0 ends the element's life.
/// </param>
/// <param name="Controller">Bone controller 0, or null for none sent.</param>
/// <param name="Listed">Whether the packet lists the prop.</param>
/// <param name="Kind">How a listing lists it: a delta, or leaving and entering the PVS (round 10).</param>
internal sealed record SweptFrame(
    int Tick, int ServerTick, int Simulated, float X, float? Cycle, float? Weight, int? OverlayLength,
    float? Controller, bool Listed, EntityUpdateType Kind = EntityUpdateType.Delta);

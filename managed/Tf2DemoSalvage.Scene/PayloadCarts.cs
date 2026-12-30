using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which cart each payload train of a map has, for a demo whose server never said (B1292, above Valve).</summary>
/// <remarks>
/// `CTeamTrainWatcher::m_hGlowEnt` names what to outline, and a demo older than that property names nothing. The server finds it in the map
/// (`FindGlowEntity`, team_train_watcher.cpp:763-820), so the same search is made here:
/// <code>
/// the first phys_constraint with the train at one end → what is named at its other end
/// else the first prop_dynamic whose parent is the train
/// else the train itself
/// </code>
/// The demo has no names, so the thing is known in it by its model; where there are several, the one the train carries, else the one nearest it.
/// A hidden or absent cart has no outline by what an outline asks of any entity, as in a demo of today (the owner's rule, B1292).
/// </remarks>
public sealed class PayloadCarts
{
    /// <summary>A watcher's team, the model of its train and that of its cart; null for a train that is its own cart.</summary>
    private readonly record struct Cart(int Team, string Train, string? Model);

    private readonly Cart[] _carts;

    private PayloadCarts(Cart[] carts) => _carts = carts;

    /// <summary>The map's carts.</summary>
    /// <param name="entities">The map's entities, in its order.</param>
    /// <returns>Them; none for a map without payload.</returns>
    public static PayloadCarts Of(IReadOnlyList<BspEntity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);

        List<Cart> carts = [];

        foreach (BspEntity watcher in entities.Where(static entity => entity.ClassName == "team_train_watcher"))
        {
            string name = Key(watcher, "train");

            // The first of that name, and only if it is a train (:842).
            if (Named(entities, name) is not { ClassName: "func_tracktrain" } train || Key(train, "model") is not { Length: > 0 } brush)
            {
                continue;
            }

            // One without a model is found all the same, and has no outline.
            string? model = (Tied(entities, name) ?? Hung(entities, name)) is { } found ? Slashes(Key(found, "model")) : null;

            // Blue unless the map says (:324).
            Cart cart = new(int.TryParse(Key(watcher, "TeamNum"), out int team) && team != 0 ? team : SceneTeams.Blu, brush, model);

            // A map of stages has a watcher for each, of one train.
            if (!carts.Contains(cart))
            {
                carts.Add(cart);
            }
        }

        return new PayloadCarts([.. carts]);
    }

    /// <summary>The cart of a watcher.</summary>
    /// <param name="watcher">The watcher, as the demo has it.</param>
    /// <param name="table">What the client holds of each entity.</param>
    /// <param name="modelName">A model index's name.</param>
    /// <returns>Its entity; null where the map or the demo has none.</returns>
    public int? For(EntityState watcher, EntityStateTable table, Func<int, string?> modelName)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(modelName);

        int team = watcher.Integer("DT_BaseEntity.m_iTeamNum") ?? 0;
        int own = Array.FindIndex(_carts, cart => cart.Team == team);

        // Where the map has one train, a watcher whose team an input changed is still that train's.
        if (own < 0 && _carts.Length != 1)
        {
            return null;
        }

        Cart cart = _carts[Math.Max(own, 0)];
        EntityState? train = table.All.FirstOrDefault(entity => entity.ClassName == SchemaClasses.TrainClass && Has(entity, cart.Train));

        if (cart.Model is not { } model)
        {
            return train?.EntityIndex;
        }

        // The two prop classes and the multiplayer's; the name first, since a model index is read by a key built for each asking.
        return table.All.Where(entity => entity.ClassName?.Contains("Prop", StringComparison.Ordinal) == true && Has(entity, model))
            .MinBy(entity => (IsCarried(entity) ? 0 : 1, Away(entity, train)))?.EntityIndex;

        // What the train carries sends its place on it and not in the world, so nothing is told by where that is.
        bool IsCarried(EntityState entity) => train is not null && table.Resolve(entity.Integer("DT_BaseEntity.moveparent")) == train.EntityIndex;

        bool Has(EntityState entity, string name) =>
            entity.ModelIndex() is { } index && modelName(index) is { } held && string.Equals(Slashes(held), name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What is at the other end of the first constraint on the train (:771-789).</summary>
    private static BspEntity? Tied(IReadOnlyList<BspEntity> entities, string train)
    {
        BspEntity? tie = entities.FirstOrDefault(entity => entity.ClassName == "phys_constraint" && (Is(entity, "attach1", train) || Is(entity, "attach2", train)));

        if (tie is null)
        {
            return null;
        }

        return Named(entities, Key(tie, Is(tie, "attach1", train) ? "attach2" : "attach1"));
    }

    /// <summary>The first prop the train carries (:791-806).</summary>
    /// <remarks>Its spawn renames `prop_dynamic_override` (props.cpp:1900). A parent's name may have an attachment behind a comma.</remarks>
    private static BspEntity? Hung(IReadOnlyList<BspEntity> entities, string train) => entities.FirstOrDefault(entity =>
        entity.ClassName is "prop_dynamic" or "prop_dynamic_override" or "dynamic_prop"
        && string.Equals(Key(entity, "parentname").Split(',')[0], train, StringComparison.OrdinalIgnoreCase));

    private static float Away(EntityState entity, EntityState? train)
    {
        if (entity.Origin() is not { } at || train?.Origin() is not { } from)
        {
            return float.MaxValue;
        }

        (float x, float y, float z) = (at.X - from.X, at.Y - from.Y, at.Z - from.Z);
        return (x * x) + (y * y) + (z * z);
    }

    private static BspEntity? Named(IReadOnlyList<BspEntity> entities, string name) =>
        name.Length == 0 ? null : entities.FirstOrDefault(entity => Is(entity, "targetname", name));

    private static bool Is(BspEntity entity, string key, string value) => string.Equals(Key(entity, key), value, StringComparison.OrdinalIgnoreCase);

    private static string Key(BspEntity entity, string key) => entity.TryGetValue(key, out string value) ? value : string.Empty;

    private static string Slashes(string path) => path.Replace('\\', '/');
}

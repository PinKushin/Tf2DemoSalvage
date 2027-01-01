using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The banners on soldiers' backs: `CTFBuffItem::CreateBanner` (`tf_weapon_buff_item.cpp:278-346`) and `C_TFBuffBanner`
/// (`c_tf_buff_banner.cpp`), B1397.
/// </summary>
/// <remarks>
/// <code>
/// deploy_buff_banner       his own pack's, if it has none out and he lives: a model of its own, by `set_buff_type`, merged onto him;
///                          it ends 10 seconds on, or by `mod_buff_duration`
/// CreateTFRagdoll          moved to his corpse (c_tf_player.cpp:870), and the pack has none out
/// ClientThink              past its end, or its pack or whom it is on gone → gone
/// NotifyShouldTransmit     the pack goes out of sight → gone; one put out while it is so stays
/// ClientPlayerRespawn      a new `m_iSpawnCounter` → gone (:4543, :7984)
/// </code>
/// *Above Valve*: one blown in the recorder's own first person is hidden for its whole life (`C_BaseAnimating::NotifyBoneAttached`,
/// c_baseanimating.cpp:6627-6635; c_tf_buff_banner.cpp:92), also as his view leaves his eyes. Here it is seen whenever he is.
/// *Not here*: the parachute's, which is one of these too, kept up without an end, and which B463 draws from the pack's own model.
/// </remarks>
public sealed class BuffBanners
{
    /// <summary>The server class of the pack.</summary>
    private const string PackClass = "CTFBuffItem";

    /// <summary>`BannerModels`, by `GetBuffType() - 1`.</summary>
    private static readonly string[] Models =
    [
        "models/weapons/c_models/c_buffbanner/c_buffbanner.mdl",
        "models/workshop/weapons/c_models/c_battalion_buffbanner/c_battalion_buffbanner.mdl",
        "models/workshop_partner/weapons/c_models/c_shogun_warbanner/c_shogun_warbanner.mdl",
    ];

    /// <summary>Where their entity indices start, after the sentries' shields' and before the shells' first.</summary>
    private const int FirstEntityIndex = SentryShields.FirstEntityIndex + SentryShields.Slots;

    /// <summary>How many entities a pack can be, and how many banners are made before an index is used again.</summary>
    private const int Packs = 2048, Slots = 16;

    private readonly List<Banner> _out = [];
    private int _made;
    private int _corpses;

    /// <summary>How many there are.</summary>
    public int Count => _out.Count;

    /// <summary>`CTFBuffItem::FireGameEvent`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="player">`buff_owner`.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Deployed(ClientEntityList list, ClientEntity player, float curtime)
    {
        if (player.LifeState != 0)
        {
            return;
        }

        foreach (ClientEntity pack in list.All)
        {
            if (pack.ClassName != PackClass || pack.WeaponOwner != player.Index || _out.Exists(one => one.Held && one.Pack == pack.Index))
            {
                continue;
            }

            if (list.WeaponAttribute(pack, "set_buff_type") is int type && type >= 1 && type <= Models.Length)
            {
                _out.Add(new Banner
                {
                    Pack = pack.Index,
                    Item = pack.Item?.DefinitionIndex,
                    Player = player.Index,
                    Spawn = player.SpawnCounter,
                    OutOfSight = pack.IsDormant,
                    Model = Models[type - 1],
                    Entity = FirstEntityIndex + pack.Index + (Packs * (_made++ % Slots)),
                    Made = list.FrameTick,
                    Ends = curtime + list.PlayerHook(player, "mod_buff_duration", 10f),
                });
            }
        }
    }

    /// <summary>`MoveBoneAttachments`, of each corpse made since it was last asked.</summary>
    /// <param name="corpses">The host's dead.</param>
    internal void CorpsesMade(IReadOnlyList<SceneRagdoll> corpses)
    {
        for (; _corpses < corpses.Count; _corpses++)
        {
            SceneRagdoll corpse = corpses[_corpses];

            if (corpse.Gib || corpse.PlayerIndex is null || corpse.LastTick < corpse.FirstTick)
            {
                continue;
            }

            foreach (Banner banner in _out)
            {
                if (banner.Corpse is null && banner.Player == corpse.PlayerIndex)
                {
                    banner.Corpse = _corpses;
                    banner.Held = false;
                }
            }
        }
    }

    /// <summary>`ClientThink` of each.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="corpses">The host's dead.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="tick">The frame's tick.</param>
    internal void Think(ClientEntityList list, IReadOnlyList<SceneRagdoll> corpses, float curtime, int tick) =>
        _out.RemoveAll(banner =>
        {
            ClientEntity? pack = list.Get(banner.Pack);

            // The pack's entity itself, and not another in its slot.
            if (pack?.ClassName != PackClass || pack.Item?.DefinitionIndex != banner.Item || curtime > banner.Ends)
            {
                return true;
            }

            // One that goes out of sight takes its own banner, and not one it has let go of.
            bool left = pack.IsDormant && !banner.OutOfSight;
            banner.OutOfSight = pack.IsDormant;

            if (left && banner.Held)
            {
                return true;
            }

            if (banner.Corpse is { } on)
            {
                return corpses[on].LastTick < tick;
            }

            return list.PlayerAt(banner.Player) is not { } player || player.SpawnCounter != banner.Spawn;
        });

    /// <summary>Adds each to a frame's props, on him or on his corpse.</summary>
    /// <param name="firstCorpse">The index the host's first corpse is drawn under.</param>
    /// <param name="into">The frame's props.</param>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
    public void Fill(int firstCorpse, ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        foreach (Banner banner in _out)
        {
            int on = banner.Corpse is { } corpse ? firstCorpse + corpse : banner.Player;

            into.Add(new SceneProp(
                banner.Entity, banner.Model, SceneModelKind.Studio, new ScenePose(), AttachedTo: on, BoneMerged: true, OwnedBy: on, FirstTick: banner.Made)
            {
                Follows = true,
            });
        }
    }

    /// <summary>One `C_TFBuffBanner`.</summary>
    private sealed class Banner
    {
        /// <summary>`m_hBuffItem`, and what tells it from another in its slot.</summary>
        public required int Pack { get; init; }

        public required int? Item { get; init; }

        public required int Player { get; init; }

        public required string Model { get; init; }

        public required int Entity { get; init; }

        public required int Made { get; init; }

        /// <summary>`m_flDetachTime`.</summary>
        public required float Ends { get; init; }

        /// <summary>Whether it is its pack's `m_hBannerEntity`.</summary>
        public bool Held { get; set; } = true;

        /// <summary>The place in the host's list of the corpse it is on; null for one on him.</summary>
        public int? Corpse { get; set; }

        /// <summary>His `m_iSpawnCounter` as it was put out.</summary>
        public required int Spawn { get; init; }

        /// <summary>Whether its pack was dormant at its last think.</summary>
        public required bool OutOfSight { get; set; }
    }
}

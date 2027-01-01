using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A duck of the End of the Line update as it falls from someone: `C_BonusDuckPickup` (`entity_halloween_pickup.cpp:564-597`, B1400).</summary>
/// <remarks>
/// <code>
/// OnDataChanged, created in sight    a special one: superrare_beams1, 10 up, and duck_collect_trail_special_red or _blue, by its team, blue for any but red
///                                    any other:     duck_collect_trail_red or _blue
///                                    Duck.Quack
/// destructor                         StopEmission of the glow alone                          (:327-338)
/// </code>
/// </remarks>
public sealed class ClientDuck
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CBonusDuckPickup";

    /// <summary>`BONUS_DUCK_CREATED_SOUND`.</summary>
    public const string Quack = "Duck.Quack";

    /// <summary>`PATTACH_ABSORIGIN_FOLLOW`.</summary>
    private const int AbsOriginFollow = 1;

    private const string Glow = "superrare_beams1", Red = "duck_collect_trail_red", Blue = "duck_collect_trail_blue";
    private const string SpecialRed = "duck_collect_trail_special_red", SpecialBlue = "duck_collect_trail_special_blue";

    private bool _special;
    private int? _glow;

    /// <summary>The systems it makes, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = [Glow, Red, Blue, SpecialRed, SpecialBlue];

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state) => _special = state.Integer("DT_CBonusDuckPickup.m_bSpecial") is > 0;

    /// <summary>`OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="duck">The duck.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity duck, bool created)
    {
        if (!created || duck.IsDormant)
        {
            return;
        }

        bool red = duck.Team == SceneTeams.Red;

        if (_special)
        {
            _glow = Start(Glow, 10f);
            Start(red ? SpecialRed : SpecialBlue);
        }
        else
        {
            Start(red ? Red : Blue);
        }

        list.AddOwnSound(new OwnSound(duck.Index, string.Empty, Quack) { FromWeapon = true, Phase = ClientSoundPhase.DataChanged });

        int Start(string system, float up = 0f) => list.Particles.Create(duck.Index, system, AbsOriginFollow, -1, list.FrameTick, whoeverWatches: true, raised: up);
    }

    /// <summary>The destructor.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="duck">The duck.</param>
    internal void Removed(ClientEntityList list, ClientEntity duck)
    {
        if (_glow is { } glow)
        {
            list.Particles.StopCreated(duck.Index, glow, list.FrameTick);
            _glow = null;
        }
    }
}

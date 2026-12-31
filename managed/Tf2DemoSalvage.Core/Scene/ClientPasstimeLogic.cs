namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_TFPasstimeLogic::UpdateBeams` (`c_tf_passtime_logic.cpp:135-178`, B1349): a beam from the ball to each who runs with its carrier.</summary>
/// <remarks>
/// <code>
/// nobody carries it                        StopEmission of each
/// not of the pack, the carrier, or dead    StopEmissionAndDestroyImmediately
/// else                                     passtime_beam on the ball, its point 1 the player's, 16 up
/// </code>
/// </remarks>
public sealed class ClientPasstimeLogic
{
    /// <summary>`PATTACH_ABSORIGIN_FOLLOW`, and `MAX_PLAYERS_ARRAY_SAFE`.</summary>
    private const int AbsOriginFollow = 1, Slots = 102;

    /// <summary>What it makes, which a map loads whether or not the demo's table lists it.</summary>
    public const string Beam = "passtime_beam";

    private readonly int?[] _beams = new int?[Slots];
    private readonly bool[] _pack = new bool[Slots];
    private static readonly string[] Members = MemberNames();
    private int? _ball;

    /// <summary>One for the logic, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <returns>It.</returns>
    internal static ClientPasstimeLogic? For(string? className) => className == "CTFPasstimeLogic" ? new ClientPasstimeLogic() : null;

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    /// <param name="table">The entity table, for the ball's handle.</param>
    internal void Receive(EntityState state, EntityStateTable table)
    {
        _ball = table.Resolve(state.Integer("DT_TFPasstimeLogic.m_hBall"));

        for (int player = 0; player < Slots; player++)
        {
            _pack[player] = state.Integer(Members[player]) is > 0;
        }
    }

    /// <summary>`ClientThink`'s last part.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="resolve">A handle's entity.</param>
    internal void Think(ClientEntityList list, System.Func<int?, int?> resolve)
    {
        if (_ball is not { } ball || list.Get(ball) is not { } held)
        {
            return;
        }

        int? carrier = resolve(held.BallCarrier);

        for (int player = 1; player < Slots; player++)
        {
            bool runs = _pack[player] && player != carrier && list.Get(player) is { IsPlayer: true, LifeState: 0 };

            if (carrier is not null && runs)
            {
                _beams[player] ??= list.Particles.Create(
                    ball, Beam, AbsOriginFollow, -1, list.FrameTick, points: [(1, player)], whoeverWatches: true, pointsRaised: 16f);
            }
            else if (_beams[player] is { } beam)
            {
                _beams[player] = null;

                if (carrier is null)
                {
                    list.Particles.StopCreated(ball, beam, list.FrameTick);
                }
                else
                {
                    list.Particles.DestroyCreated(ball, beam, list.FrameTick);
                }
            }
        }
    }

    private static string[] MemberNames()
    {
        string[] names = new string[Slots];

        for (int player = 0; player < Slots; player++)
        {
            names[player] = "m_bPlayerIsPackMember." + player.ToString("000", System.Globalization.CultureInfo.InvariantCulture);
        }

        return names;
    }
}

using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A `Damage` user message, as `CHudDamageIndicator::MsgFunc_Damage` reads it (tf_hud_damageindicator.cpp:281-314), B1309.</summary>
/// <param name="Amount">`iScale`.</param>
/// <param name="From">Where from, 0 0 0 for nowhere; null where the message says it has none, which shows no mark.</param>
/// <param name="CurTime">`gpGlobals->curtime` as it was read.</param>
public readonly record struct SceneDamage(int Amount, Vector3? From, float CurTime)
{
    /// <summary>The length of one that ends at the bit that says no place follows.</summary>
    private const int Placeless = 49;

    /// <summary>The last protocol whose message has no such bit, and always a place.</summary>
    private const int AlwaysPlaced = 14;

    /// <summary>Of the message's fields.</summary>
    /// <param name="fields">Them; an axis that is 0 is not among them.</param>
    /// <param name="bits">The body's length.</param>
    /// <param name="protocol">The network protocol.</param>
    /// <param name="curTime">The time it is read at.</param>
    /// <returns>It.</returns>
    internal static SceneDamage Of(IReadOnlyList<KeyValuePair<string, object?>> fields, int bits, int protocol, float curTime)
    {
        int amount = 0;
        Vector3 from = default;

        foreach ((string name, object? value) in fields)
        {
            switch (name, value)
            {
                case ("damage", int damage):
                    amount = (short)damage;
                    break;
                case ("x", float x):
                    from.X = x;
                    break;
                case ("y", float y):
                    from.Y = y;
                    break;
                case ("z", float z):
                    from.Z = z;
                    break;
                default:
                    break;
            }
        }

        return new SceneDamage(amount, bits > Placeless || protocol <= AlwaysPlaced ? from : null, curTime);
    }
}

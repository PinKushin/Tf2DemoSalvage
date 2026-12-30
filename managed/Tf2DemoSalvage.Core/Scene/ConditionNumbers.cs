using System;
using System.Linq;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`ETFCond` as a demo has it and as TF2 has it now (tf_shareddefs.h:688-719, B1301).</summary>
/// <remarks>
/// Being healed, burning and what heals faster with it stood last, and until July 2010 each new condition came in before them:
/// <code>
///                                  bits   healed  burning  overhealed  jarate  bleeding
/// October 2007                      12      10      11
/// March 2008                        13      11      12
/// September to November 2008        15      13      14
/// July 2009                         20      16      17        18        19
/// January to April 2010             23      19      20        21        22
/// May and June 2010                 25      20      21        22        23       24
/// from July 2010                    26      21      22        23        24       25
/// </code>
/// *Read* in `CTFPlayerShared::OnConditionAdded` and `OnConditionRemoved` of the clients of 2007, March 2008, July 2009 and July 2010: those before the healed one have
/// today's numbers in each. *Measured*: `m_nNumHealers` rises with the healed one in the others, and ten matches of 2008 beside their copies rewritten for today's TF2 have
/// 13 and 14 where those have 21 and 22. *Interpolated*: jarate in the first half of 2010 and bleeding in May and June, by the width and the order on both sides.
/// **The width of `m_nPlayerCond` tells which**, a bit for each there was; the protocol is 15 on both sides of three of these. No demo at hand has another width below 26, and
/// one that had is left as it is.
/// </remarks>
public static class ConditionNumbers
{
    /// <summary>`TF_COND_HEALTH_BUFF`, the first of those that moved.</summary>
    public const int Healed = 21;

    /// <summary>A demo's number of `TF_COND_HEALTH_BUFF`.</summary>
    /// <param name="schema">Its schema.</param>
    /// <returns>It; today's for a demo with today's.</returns>
    public static int HealedOf(DemoSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        return schema.FindTable("DT_TFPlayerShared")?.Properties.FirstOrDefault(static property => property.Name == "m_nPlayerCond").BitCount switch
        {
            12 => 10,
            13 => 11,
            15 => 13,
            20 => 16,
            23 => 19,
            25 => 20,
            _ => Healed,
        };
    }

    /// <summary>`m_nPlayerCond` as TF2 has it now.</summary>
    /// <param name="sent">The bits as sent.</param>
    /// <param name="healed">The demo's number of `TF_COND_HEALTH_BUFF`.</param>
    /// <returns>Today's bits.</returns>
    public static int Now(int sent, int healed)
    {
        int before = (1 << healed) - 1;

        return (sent & before) | ((sent & ~before) << (Healed - healed));
    }
}

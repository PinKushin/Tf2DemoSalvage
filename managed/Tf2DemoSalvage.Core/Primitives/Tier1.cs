using System;

namespace Tf2DemoSalvage.Core.Primitives;

/// <summary>Valve's own text numbers (`tier1/strtools.cpp`), which are not the C runtime's (<see cref="CStdlib"/>).</summary>
public static class Tier1
{
    /// <summary>
    /// `V_atoi`, `Q_atoi` (`strtools.cpp:477-543`, `:598-601`): a sign, then `0x` and hex digits, a quote and the character after it, or decimal
    /// digits. No space is passed over, and past 32 bits the value keeps its low ones, where `atoi` stops at the largest.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The value; 0 where there is none.</returns>
    public static int Atoi(ReadOnlySpan<char> text)
    {
        long sign = text is ['-', ..] ? -1 : 1;
        ReadOnlySpan<char> rest = text is ['-' or '+', ..] ? text[1..] : text;

        if (rest is ['\'', ..])
        {
            // `str[1]` is a `char`, which is signed, and the terminator where nothing follows.
            return (int)(sign * (rest.Length > 1 ? unchecked((sbyte)rest[1]) : 0));
        }

        bool hex = rest is ['0', 'x' or 'X', ..];
        long value = 0;

        foreach (char digit in hex ? rest[2..] : rest)
        {
            if (hex ? !char.IsAsciiHexDigit(digit) : !char.IsAsciiDigit(digit))
            {
                break;
            }

            value = unchecked((value * (hex ? 16 : 10)) + (char.IsAsciiDigit(digit) ? digit - '0' : (digit | 0x20) - 'a' + 10));
        }

        return unchecked((int)(value * sign));
    }
}

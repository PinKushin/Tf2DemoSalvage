using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_PointWorldText` (`c_point_worldtext.cpp`): a line of text hung in the world, a map's or a script's `point_worldtext` (B1201).</summary>
/// <remarks>What it was last sent; how that is laid out and drawn is <c>WorldTextDraw</c>'s, in the scene.</remarks>
public sealed class ClientWorldText
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CPointWorldText";

    /// <summary>How many fonts it chooses among, `ARRAYSIZE( g_mapfonts )` (`:527-543`).</summary>
    public const int Fonts = 13;

    internal const string Table = "DT_PointWorldText";

    private string _said = string.Empty;

    /// <summary>`m_szText`, a letter to a byte: the engine knows no other.</summary>
    public ReadOnlyMemory<byte> Text { get; private set; }

    /// <summary>`m_flTextSize`: how tall a letter's cell is, in units.</summary>
    public float Size { get; private set; } = 10f;

    /// <summary>`m_flTextSpacingX` and `m_flTextSpacingY`, in texels of the font.</summary>
    public (float X, float Y) Spacing { get; private set; }

    /// <summary>`m_colTextColor`.</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) Color { get; private set; } = (255, 255, 255, 255);

    /// <summary>`m_nOrientation`: 1 faces the view, 2 faces it upright, any other is the entity's own.</summary>
    public int Orientation { get; private set; }

    /// <summary>`m_nFont`, held to those there are (`SetFont`, `:711-716`).</summary>
    public int Font { get; private set; }

    /// <summary>`m_bRainbow`.</summary>
    public bool Rainbow { get; private set; }

    /// <summary>The font an entity's state names, as <see cref="Font"/>.</summary>
    /// <param name="state">The entity.</param>
    internal static int FontOf(EntityState state) => Math.Clamp(Integer(state, "m_nFont", 0), 0, Fonts - 1);

    /// <summary>The receive. What never came is as the constructor left it (`:599-615`).</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        string said = state.Text($"{Table}.m_szText") ?? string.Empty;

        if (!string.Equals(said, _said, StringComparison.Ordinal))
        {
            _said = said;
            Text = Utf8Escaped.GetBytes(said);
        }

        uint color = unchecked((uint)Integer(state, "m_colTextColor", -1));

        Color = ((byte)color, (byte)(color >> 8), (byte)(color >> 16), (byte)(color >> 24));
        Size = Number(state, "m_flTextSize", 10f);
        Spacing = (Number(state, "m_flTextSpacingX", 0f), Number(state, "m_flTextSpacingY", 0f));
        Orientation = Integer(state, "m_nOrientation", 0);
        Font = FontOf(state);
        Rainbow = Integer(state, "m_bRainbow", 0) != 0;
    }

    private static float Number(EntityState state, string name, float made) => state.Number($"{Table}.{name}") ?? made;

    private static int Integer(EntityState state, string name, int made) => state.Integer($"{Table}.{name}") ?? made;
}

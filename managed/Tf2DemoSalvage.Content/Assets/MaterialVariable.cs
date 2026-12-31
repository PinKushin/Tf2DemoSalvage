using System;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>`MaterialVarType_t` (imaterialvar.h:36), the ones a `.vmt` value or a proxy makes.</summary>
public enum MaterialVarType
{
    /// <summary>`STRING`: text that is neither a number nor a vector; it reads as `atof` of itself.</summary>
    Text,

    /// <summary>`FLOAT`: a number with a point.</summary>
    Number,

    /// <summary>`INT`: a whole number.</summary>
    Whole,

    /// <summary>`[ … ]`, or `{ … }` over 255.</summary>
    Vector,

    /// <summary>A texture's transform.</summary>
    Matrix,
}

/// <summary>What the material system makes of one `.vmt` value.</summary>
/// <param name="Type">Its type, which decides how a proxy reckons with it.</param>
/// <param name="X">The first component, which is also its value as a number.</param>
/// <param name="Y">The second.</param>
/// <param name="Z">The third.</param>
/// <param name="W">The fourth.</param>
/// <param name="Size">`VectorSize()`: how many components a vector was written with; 4 for the rest.</param>
/// <remarks>
/// *Read in disassembly* (TF2 x64 <c>materialsystem.dll</c>, <c>0x180005fd0</c>): the type `KeyValues` gave the text comes first
/// (<c>KeyValues.cpp:2519-2572</c>: read whole by `strtol` an int, by `strtod` a float), so `0` and `0.0` are different variables;
/// then a transform (`center … translate …`), then a vector, and a string at the end.
/// </remarks>
public readonly record struct MaterialVariable(MaterialVarType Type, float X, float Y, float Z, float W, int Size = 4)
{
    /// <summary>Reads a value.</summary>
    /// <param name="text">The value as written.</param>
    /// <returns>The variable, or null where the engine makes none: no text, or a vector of nothing.</returns>
    public static MaterialVariable? Of(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        int whole = VmtMaterial.LeadingIntegerEnd(text);
        float number = (float)VmtMaterial.LeadingDouble(text, out int read);

        if (whole == text.Length && long.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out long integer) && (int)integer == integer)
        {
            return new MaterialVariable(MaterialVarType.Whole, integer, integer, integer, integer);
        }

        // A whole number too large for an `int` is text to the loader (`bOverflow`, KeyValues.cpp:2526).
        if (read == text.Length && whole < text.Length)
        {
            return new MaterialVariable(MaterialVarType.Number, number, number, number, number);
        }

        // `sscanf( " center %f %f scale %f %f rotate %f translate %f %f" )` has to find all seven. Its rows are
        // `MaterialProxies.TextureTransformFrom`'s, the reader of the same words. *Not here*: sixteen numbers in brackets.
        if (text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries) is ["center", _, _, "scale", _, _, "rotate", _, "translate", _, _, ..])
        {
            return new MaterialVariable(MaterialVarType.Matrix, 0f, 0f, 0f, 0f);
        }

        if (VmtMaterial.Components(text, out int count) is not { } value)
        {
            return null;
        }

        (MaterialVarType type, int size) = count == 0 ? (MaterialVarType.Text, 4) : (MaterialVarType.Vector, count);

        return new MaterialVariable(type, value.X, value.Y, value.Z, value.W, size);
    }
}

using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>What the client's proxies ask of the game when a HUD picture is drawn; a HUD hands them no entity (B1326).</summary>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="FrameTime">`gpGlobals->frametime`.</param>
/// <param name="Center">The local player's `WorldSpaceCenter()`; null for no local player.</param>
/// <param name="Velocity">His `GetLocalVelocity()`.</param>
/// <param name="WaterLod">`view->GetWaterLODParams`.</param>
public readonly record struct VguiMaterialWorld(
    float CurTime, float FrameTime, Vector3? Center, Vector3 Velocity, (float Start, float End) WaterLod);

/// <summary>How `UnlitGeneric` draws a HUD picture as its variables stand.</summary>
/// <param name="Modulation">`$color` × `$color2` in linear light, and `$alpha`.</param>
/// <param name="Frame">`$frame`.</param>
/// <param name="Transform">`$basetexturetransform`; null for none.</param>
/// <param name="VertexColor">`$vertexcolor`: whether the panel's own color reaches it.</param>
/// <param name="VertexAlpha">`$vertexalpha`: whether the panel's alpha does.</param>
public readonly record struct VguiMaterialLook(Vector4 Modulation, int Frame, TextureTransform? Transform, bool VertexColor, bool VertexAlpha)
{
    /// <summary>Drawn as the panel says and no more.</summary>
    public static VguiMaterialLook Plain { get; } = new(Vector4.One, 0, null, true, true);
}

/// <summary>
/// One HUD material's variables and the proxies that write them, run each time it is drawn (`IMaterial::CallBindProxy`), the variables kept
/// from draw to draw (B1326).
/// </summary>
/// <remarks>
/// The proxies are `mathproxy.cpp`'s, `functionproxy.cpp`'s, `proxyplayer.cpp`'s, `matrixproxy.cpp`'s, `timematerialproxy.cpp`'s,
/// `WaterLODMaterialProxy.cpp`'s, `texturescrollmaterialproxy.cpp`'s and `baseanimatedtextureproxy.cpp`'s, in the file's order. One that names a
/// variable the material has not is dropped ("proxy "%s" unable to initialize!"). Those that read the entity drawn do nothing here, a HUD having
/// none (`EntityRandom`, `PlayerProximity`, `PlayerTeamMatch`, `PlayerView`, `EntitySpeed`).
///
/// **A whole number is another type than one with a point**, and a proxy reckons in the type of what it writes to: 7 / 2 into `$x 0` is 3, and
/// into `$x 0.0` 3.5. The first such write makes the variable a float for good (`SetFloatValue`), all but `Clamp`, `Equals`, `Frac` and `Int`.
/// </remarks>
public sealed class VguiMaterialVars
{
    /// <summary>`CMaterialVar`: a value of one type, read as any.</summary>
    private sealed class Variable
    {
        public MaterialVarType Type { get; private set; }

        public Vector4 Vector { get; private set; }

        public int Size { get; private set; } = 4;

        public int Integer { get; private set; }

        public TextureTransform Matrix { get; private set; } = TextureTransform.Identity;

        public float Number => Vector.X;

        public Vector3 Vector3 => new(Vector.X, Vector.Y, Vector.Z);

        public void Set(in MaterialVariable value, string text)
        {
            (Type, Vector, Size, Integer) = (value.Type, new Vector4(value.X, value.Y, value.Z, value.W), value.Size, Truncated(value.X));
            Matrix = value.Type == MaterialVarType.Matrix ? MaterialProxies.TextureTransformFrom(text) : TextureTransform.Identity;
        }

        public void SetFloat(float value) => (Type, Vector, Integer) = (MaterialVarType.Number, new Vector4(value), Truncated(value));

        public void SetInt(int value) => (Type, Vector, Integer) = (MaterialVarType.Whole, new Vector4(value), value);

        public void SetVector(Vector4 value, int size)
        {
            for (int at = size; at < 4; at++)
            {
                value[at] = 0f;
            }

            (Type, Vector, Size, Integer) = (MaterialVarType.Vector, value, size, Truncated(value.X));
        }

        public void SetComponent(int at, float value)
        {
            if (at < 4)
            {
                Vector4 changed = Vector;
                changed[at] = value;
                (Vector, Integer) = (changed, Truncated(changed.X));
            }
        }

        public void SetMatrix(TextureTransform value) => (Type, Matrix) = (MaterialVarType.Matrix, value);
    }

    /// <summary>`CFloatInput`: a number, a variable, or one component of one.</summary>
    private readonly record struct Input(Variable? From, int Component, float Number)
    {
        public float Value
        {
            get
            {
                if (From is null)
                {
                    return Number;
                }

                if (Component < 0)
                {
                    return From.Number;
                }

                return Component < From.Size ? From.Vector[Component] : 0f;
            }
        }
    }

    /// <summary>`CResultProxy`: the variable written to, and which of its components; -1 for the whole.</summary>
    private readonly record struct Result(Variable To, int Component)
    {
        /// <summary>`SetFloatResult`.</summary>
        public void Set(float value)
        {
            if (To.Type != MaterialVarType.Vector)
            {
                To.SetFloat(value);
            }
            else if (Component >= 0)
            {
                To.SetComponent(Component, value);
            }
            else
            {
                To.SetVector(new Vector4(value), To.Size);
            }
        }

        /// <summary>`ComputeResultType`, no variable of ours being undefined.</summary>
        public MaterialVarType Type => To.Type == MaterialVarType.Vector && Component >= 0 ? MaterialVarType.Number : To.Type;
    }

    /// <summary>
    /// The parameters every `UnlitGeneric` has, and what they are where the file says nothing: by the parameter's type, after the
    /// shader's own (unlitgeneric_dx9.cpp:16-81, vertexlitgeneric_dx9_helper.cpp:66-159).
    /// </summary>
    private static readonly (string Name, string Value)[] Defaults =
    [
        ("$color", "[1 1 1]"), ("$color2", "[1 1 1]"), ("$alpha", "1.0"), ("$frame", "0"), ("$srgbtint", "[1 1 1]"),
        ("$basetexturetransform", "center .5 .5 scale 1 1 rotate 0 translate 0 0"),
        ("$envmaptint", "[1 1 1]"), ("$envmapframe", "0"), ("$envmapcontrast", "0.0"), ("$envmapsaturation", "1.0"), ("$envmapmaskframe", "0"),
        ("$envmapmasktransform", "center .5 .5 scale 1 1 rotate 0 translate 0 0"),
        ("$detailframe", "0"), ("$detailscale", "4.0"), ("$detailblendfactor", "1.0"), ("$detailblendmode", "0"),
        ("$detailtexturetransform", "center .5 .5 scale 1 1 rotate 0 translate 0 0"), ("$separatedetailuvs", "0"),
        ("$alphatestreference", "0.0"), ("$vertexalphatest", "0"), ("$hdrcolorscale", "0.0"), ("$gammacolorread", "0"), ("$linearwrite", "0"),
        ("$phong", "0"), ("$phongexponent", "0.0"), ("$phongtint", "[0 0 0]"), ("$phongalbedotint", "0"), ("$phongfresnelranges", "[0 0 0]"),
        ("$phongboost", "0.0"), ("$receiveflashlight", "0"), ("$depthblend", "0"), ("$depthblendscale", "0.0"),
        ("$distancealpha", "0"), ("$distancealphafromdetail", "0"), ("$softedges", "0"), ("$scaleedgesoftnessbasedonscreenres", "0"),
        ("$edgesoftnessstart", "0.5"), ("$edgesoftnessend", "0.5"),
        ("$glow", "0"), ("$glowx", "0.0"), ("$glowy", "0.0"), ("$glowalpha", "1.0"), ("$glowcolor", "[1 1 1]"), ("$glowstart", "0.0"), ("$glowend", "0.0"),
        ("$outline", "0"), ("$outlinealpha", "1.0"), ("$outlinecolor", "[1 1 1]"), ("$outlinestart0", "0.0"), ("$outlinestart1", "0.0"),
        ("$outlineend0", "0.0"), ("$outlineend1", "0.0"), ("$scaleoutlinesoftnessbasedonscreenres", "0"),
    ];

    /// <summary>Its texture parameters; a variable of any other name is no texture, whatever its text names.</summary>
    private static readonly HashSet<string> Textures = new(StringComparer.OrdinalIgnoreCase)
    {
        "$basetexture", "$detail", "$envmap", "$envmapmask", "$albedo", "$lightwarptexture", "$phongwarptexture", "$phongexponenttexture", "$selfillummask",
    };

    private readonly VmtMaterial _material;
    private readonly Dictionary<string, Variable> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action<VguiMaterialWorld>> _proxies = [];
    private readonly Func<string, int> _frames;

    /// <summary>The noise of the draw under way; null until a proxy of it asks.</summary>
    private Random? _noise;

    private VguiMaterialVars(VmtMaterial material, Func<string, int> frames)
    {
        _material = material;
        _frames = frames;

        foreach ((string name, _) in Defaults)
        {
            _variables[name] = new Variable();
        }

        foreach (string name in material.Keys)
        {
            // An empty value makes no variable, and a flag is none.
            if (!VmtMaterial.IsFlag(name) && MaterialVariable.Of(material.Value(name)) is not null)
            {
                _variables[name] = new Variable();
            }
        }

        Restart();

        foreach (MaterialProxy proxy in material.Proxies)
        {
            if (Runs(proxy) is { } runs)
            {
                _proxies.Add(runs);
            }
        }
    }

    /// <summary>A material's variables; null for one that draws as its panel says and no more, and for another shader than `UnlitGeneric`.</summary>
    /// <param name="material">The material.</param>
    /// <param name="frames">How many frames a texture has, by its name.</param>
    /// <returns>The variables, or null.</returns>
    public static VguiMaterialVars? Of(VmtMaterial material, Func<string, int> frames)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(frames);

        if (!material.Shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        VguiMaterialVars vars = new(material, frames);

        return vars.Moves || vars.Look != VguiMaterialLook.Plain ? vars : null;
    }

    /// <summary>`GetNumAnimationFrames()` of one of its textures; 0 for a variable that is none.</summary>
    /// <param name="variable">The texture's variable.</param>
    /// <returns>The count.</returns>
    public int FramesOf(string variable) => Textures.Contains(variable) && _material.Value(variable) is { Length: > 0 } texture ? _frames(texture) : 0;

    /// <summary>Whether a proxy of it runs.</summary>
    public bool Moves => _proxies.Count > 0;

    /// <summary>Its variables as the file says them, as a material just loaded has them.</summary>
    public void Restart()
    {
        foreach ((string name, string value) in Defaults)
        {
            Load(name, value);
        }

        foreach (string name in _material.Keys)
        {
            if (_variables.ContainsKey(name))
            {
                Load(name, _material.Value(name));
            }
        }

        // *Measured* in TF2 (B1326): `$color "$other"` draws black, as text reads 0, and yet a proxy may write to it, which it may not to a
        // variable of the material's own that is text. *Interpolated*: the shader has made a color of it.
        foreach (string name in (ReadOnlySpan<string>)["$color", "$color2"])
        {
            Variable color = _variables[name];

            if (color.Type == MaterialVarType.Text)
            {
                color.SetVector(color.Vector, 3);
            }
        }
    }

    private void Load(string name, string? value)
    {
        if (value is not null && MaterialVariable.Of(value) is { } read)
        {
            _variables[name].Set(read, value);
        }
    }

    /// <summary>One draw: every proxy, in the file's order.</summary>
    /// <param name="world">The game as they ask of it.</param>
    public void Bind(VguiMaterialWorld world)
    {
        _noise = null;

        foreach (Action<VguiMaterialWorld> proxy in _proxies)
        {
            proxy(world);
        }
    }

    /// <summary>A variable's first three components, for a test to read.</summary>
    /// <param name="name">Its name.</param>
    internal Vector3 this[string name] => _variables[name].Vector3;

    /// <summary>
    /// How it draws now: `$color` × `$color2`, whose components above 1 stay as they are and the others go through `GammaToLinear`
    /// (`SetModulationPixelShaderDynamicState_LinearColorSpace`, vertexlitgeneric_dx9_helper.cpp:1456), and `$alpha` held to 0 and 1.
    /// </summary>
    public VguiMaterialLook Look
    {
        get
        {
            Vector3 color = _variables["$color"].Vector3 * _variables["$color2"].Vector3;

            // A variable that is no matrix any more draws as none (BaseVSShader.cpp:317).
            TextureTransform transform = _variables["$basetexturetransform"] is { Type: MaterialVarType.Matrix } moved ? moved.Matrix : TextureTransform.Identity;

            return new VguiMaterialLook(
                new Vector4(Linear(color.X), Linear(color.Y), Linear(color.Z), Math.Clamp(_variables["$alpha"].Number, 0f, 1f)),
                _variables["$frame"].Integer,
                transform.IsIdentity ? null : transform,
                _material.TakesVertexColour,
                _material.TakesVertexAlpha);
        }
    }

    private static float Linear(float gamma) => gamma switch
    {
        >= 1f => gamma,
        > 0f => MathF.Pow(gamma, 2.2f),
        _ => 0f,
    };

    /// <summary>`( int )` of a float, as `cvttss2si` gives it: what does not fit is the lowest there is.</summary>
    private static int Truncated(float value) => value is >= int.MinValue and < 2147483648f ? (int)value : int.MinValue;

    /// <summary>`strtol` or `strtod` of an argument's start.</summary>
    private static float NumberOf(string text) => (float)VmtMaterial.LeadingDouble(text, out _);

    /// <summary>A proxy as it runs; null for one that fails to initialize, or does nothing for a HUD.</summary>
    private Action<VguiMaterialWorld>? Runs(MaterialProxy proxy) => proxy.Name switch
    {
        // The names are compared as they are written (`CreateInterfaceInternal`, interface.cpp:74).
        "Add" => Reckon(proxy, static (a, b) => a + b, static (a, b) => a + b, static (a, b) => unchecked(a + b)),
        "Subtract" => Reckon(proxy, static (a, b) => a - b, static (a, b) => a - b, static (a, b) => unchecked(a - b)),
        "Multiply" => Reckon(proxy, static (a, b) => a * b, static (a, b) => a * b, static (a, b) => unchecked(a * b)),
        "Divide" => Reckon(proxy, static (a, b) => a / b, static (a, b) => b == 0f ? a : a / b, Divided),
        "SelectFirstIfNonZero" => Reckon(
            proxy, static (a, b) => IsZero(a) ? b : a, static (a, b) => a == 0f ? b : a, static (a, b) => a == 0 ? b : a),
        "LessOrEqual" => LessOrEqual(proxy),
        "Clamp" => Clamp(proxy),
        "Equals" => Turn(proxy, static a => a),
        "Frac" => Turn(proxy, static a => a - Truncated(a)),
        "Int" => Turn(proxy, static a => Truncated(a)),
        "Abs" => ToResult(proxy, "srcVar1", static (_, source) => MathF.Abs(source)),
        "Exponential" => Exponential(proxy),
        "Sine" => Sine(proxy),
        "LinearRamp" => LinearRamp(proxy),
        "WrapMinMax" => WrapMinMax(proxy),
        "UniformNoise" => UniformNoise(proxy),
        "GaussianNoise" => GaussianNoise(proxy),
        "CurrentTime" => ToResult(proxy, null, static (world, _) => world.CurTime),
        "PlayerSpeed" => PlayerSpeed(proxy),
        "PlayerPosition" => PlayerPosition(proxy),
        "WaterLOD" => WaterLod(),
        "TextureTransform" => Transform(proxy),
        "MatrixRotate" => MatrixRotate(proxy),
        "TextureScroll" => TextureScroll(proxy),


        // The other two begin where their entity's animation did, and without one at 0 as the plain one.
        "AnimatedTexture" or "AnimatedOffsetTexture" or "AnimatedEntityTexture" => AnimatedTexture(proxy),
        _ => null,
    };

    /// <summary>`Vector::IsZero()` with its tolerance (vector.h:132).</summary>
    private static bool IsZero(Vector4 a) => MathF.Max(MathF.Abs(a.X), MathF.Max(MathF.Abs(a.Y), MathF.Abs(a.Z))) < 0.01f;

    private static int Divided(int a, int b) => b switch
    {
        0 => a,
        -1 => unchecked(-a),
        _ => a / b,
    };

    private Variable? Named(string? name) => name is not null && _variables.TryGetValue(name, out Variable? found) ? found : null;

    /// <summary>`$x[1]`: a variable, and one component of it.</summary>
    private (Variable? Variable, int Component) Part(string name)
    {
        int bracket = name.IndexOf('[', StringComparison.Ordinal);

        if (bracket < 0)
        {
            return (Named(name), -1);
        }

        string index = name[(bracket + 1)..];

        return (Named(name[..bracket]), Truncated(NumberOf(index[..VmtMaterial.LeadingIntegerEnd(index)])));
    }

    private Result? ResultOf(MaterialProxy proxy) =>
        Part(proxy.Argument("resultVar") ?? string.Empty) is ({ } to, int component) ? new Result(to, component) : null;

    /// <summary>`CFloatInput::Init`; null for a variable the material has not.</summary>
    private Input? InputOf(MaterialProxy proxy, string key, float otherwise)
    {
        if (proxy.Argument(key) is not { } text)
        {
            return new Input(null, -1, otherwise);
        }

        float number = (float)VmtMaterial.LeadingDouble(text, out int read);

        if (read > 0)
        {
            return new Input(null, -1, number);
        }

        return Part(text) is ({ } from, int component) ? new Input(from, component, 0f) : null;
    }

    private Action<VguiMaterialWorld>? Reckon(
        MaterialProxy proxy, Func<Vector4, Vector4, Vector4> vectors, Func<float, float, float> floats, Func<int, int, int> integers)
    {
        if (ResultOf(proxy) is not { } result || Named(proxy.Argument("srcVar1")) is not { } first || Named(proxy.Argument("srcVar2")) is not { } second)
        {
            return null;
        }

        return _ =>
        {
            switch (result.Type)
            {
                case MaterialVarType.Vector:
                    result.To.SetVector(vectors(first.Vector, second.Vector), result.To.Size);
                    break;
                case MaterialVarType.Number:
                    result.Set(floats(first.Number, second.Number));
                    break;
                case MaterialVarType.Whole:
                    result.To.SetFloat(integers(first.Integer, second.Integer));
                    break;
                default:
                    break;
            }
        };
    }

    /// <summary>`Equals`, `Frac` and `Int`: a whole number stays one.</summary>
    private Action<VguiMaterialWorld>? Turn(MaterialProxy proxy, Func<float, float> turn)
    {
        if (ResultOf(proxy) is not { } result || Named(proxy.Argument("srcVar1")) is not { } source || !SecondNamed(proxy))
        {
            return null;
        }

        return _ =>
        {
            switch (result.Type)
            {
                case MaterialVarType.Vector:
                    Vector4 from = source.Vector;
                    result.To.SetVector(new Vector4(turn(from.X), turn(from.Y), turn(from.Z), from.W), result.To.Size);
                    break;
                case MaterialVarType.Number:
                    result.Set(turn(source.Number));
                    break;
                case MaterialVarType.Whole:
                    result.To.SetInt(source.Integer);
                    break;
                default:
                    break;
            }
        };
    }

    /// <summary>`CFunctionProxy::Init` fails for a second source that is named and is not there, whether or not it is read.</summary>
    private bool SecondNamed(MaterialProxy proxy) => proxy.Argument("srcVar2") is not { Length: > 0 } name || Named(name) is not null;

    private Action<VguiMaterialWorld>? LessOrEqual(MaterialProxy proxy)
    {
        if (ResultOf(proxy) is not { } result ||
            Named(proxy.Argument("srcVar1")) is not { } first ||
            Named(proxy.Argument("srcVar2")) is not { } second ||
            Named(proxy.Argument("lessEqualVar")) is not { } less ||
            Named(proxy.Argument("greaterVar")) is not { } greater)
        {
            return null;
        }

        return _ =>
        {
            Variable source = first.Number <= second.Number ? less : greater;

            switch (result.Type)
            {
                case MaterialVarType.Vector:
                    result.To.SetVector(source.Vector, result.To.Size);
                    break;
                case MaterialVarType.Number:
                    result.Set(source.Number);
                    break;
                case MaterialVarType.Whole:
                    result.To.SetFloat(source.Integer);
                    break;
                default:
                    break;
            }
        };
    }

    private Action<VguiMaterialWorld>? Clamp(MaterialProxy proxy)
    {
        if (ResultOf(proxy) is not { } result || Named(proxy.Argument("srcVar1")) is not { } source || !SecondNamed(proxy) ||
            InputOf(proxy, "min", 0f) is not { } min || InputOf(proxy, "max", 1f) is not { } max)
        {
            return null;
        }

        return _ =>
        {
            (float low, float high) = Ordered(min.Value, max.Value);

            switch (result.Type)
            {
                case MaterialVarType.Vector:
                    Vector4 from = source.Vector;
                    result.To.SetVector(new Vector4(Held(from.X, low, high), Held(from.Y, low, high), Held(from.Z, low, high), Held(from.W, low, high)), result.To.Size);
                    break;
                case MaterialVarType.Number:
                    result.Set(Held(source.Number, low, high));
                    break;
                case MaterialVarType.Whole:
                    result.To.SetInt(HeldWhole(source.Integer, low, high));
                    break;
                default:
                    break;
            }
        };
    }

    private static (float Low, float High) Ordered(float a, float b) => a > b ? (b, a) : (a, b);

    /// <summary>Between two bounds.</summary>
    private static float Held(float value, float low, float high)
    {
        if (value < low)
        {
            return low;
        }

        return value > high ? high : value;
    }

    private static int HeldWhole(int value, float low, float high)
    {
        if (value < low)
        {
            return Truncated(low);
        }

        return value > high ? Truncated(high) : value;
    }

    /// <summary>A proxy that writes one number: `SetFloatResult`.</summary>
    private Action<VguiMaterialWorld>? ToResult(MaterialProxy proxy, string? sourceKey, Func<VguiMaterialWorld, float, float> value)
    {
        Variable? source = sourceKey is null ? null : Named(proxy.Argument(sourceKey));

        if (ResultOf(proxy) is not { } result || (sourceKey is not null && (source is null || !SecondNamed(proxy))))
        {
            return null;
        }

        return world => result.Set(value(world, source?.Number ?? 0f));
    }

    private Action<VguiMaterialWorld>? Exponential(MaterialProxy proxy) =>
        InputOf(proxy, "scale", 1f) is { } scale && InputOf(proxy, "offset", 0f) is { } offset &&
        InputOf(proxy, "minVal", float.MinValue) is { } min && InputOf(proxy, "maxVal", float.MaxValue) is { } max
            ? ToResult(proxy, "srcVar1", (_, source) =>
            {
                (float low, float high) = Ordered(min.Value, max.Value);
                return Held(scale.Value * MathF.Exp(source + offset.Value), low, high);
            })
            : null;

    private Action<VguiMaterialWorld>? Sine(MaterialProxy proxy) =>
        InputOf(proxy, "sinePeriod", 1f) is { } period && InputOf(proxy, "sineMax", 1f) is { } max &&
        InputOf(proxy, "sineMin", 0f) is { } min && InputOf(proxy, "timeOffset", 0f) is { } offset
            ? ToResult(proxy, null, (world, _) =>
            {
                float every = period.Value == 0f ? 1f : period.Value;
                float share = (float)((Math.Sin(2d * Math.PI * (world.CurTime - offset.Value) / every) * 0.5d) + 0.5d);
                return ((max.Value - min.Value) * share) + min.Value;
            })
            : null;

    private Action<VguiMaterialWorld>? LinearRamp(MaterialProxy proxy) =>
        InputOf(proxy, "rate", 1f) is { } rate && InputOf(proxy, "initialValue", 0f) is { } initial
            ? ToResult(proxy, null, (world, _) => (rate.Value * world.CurTime) + initial.Value)
            : null;

    private Action<VguiMaterialWorld>? WrapMinMax(MaterialProxy proxy) =>
        InputOf(proxy, "minVal", 0f) is { } min && InputOf(proxy, "maxVal", 1f) is { } max
            ? ToResult(proxy, "srcVar1", (_, source) =>
            {
                if (max.Value <= min.Value)
                {
                    return min.Value;
                }

                float span = max.Value - min.Value;
                float turns = (source - min.Value) / span;

                // Below 0 a whole turn too many is taken, so -1 gives 1 and not 0 (mathproxy.cpp:1006-1013).
                turns -= turns >= 0f ? Truncated(turns) : Truncated(turns) - 1;
                return (turns * span) + min.Value;
            })
            : null;

    /// <summary>
    /// The draw's own numbers, one after another, begun from the moment so that it shows the same however it is come to. *Interpolated*: TF2 takes
    /// them from the client's one stream, which all it draws goes on with.
    /// </summary>
    private Random NoiseAt(VguiMaterialWorld world) =>
#pragma warning disable CA5394, S2245 // Noise in a picture, not a secret.
        _noise ??= new Random(BitConverter.SingleToInt32Bits(world.CurTime));

    private Action<VguiMaterialWorld>? UniformNoise(MaterialProxy proxy) =>
        InputOf(proxy, "minVal", 0f) is { } min && InputOf(proxy, "maxVal", 1f) is { } max
            ? ToResult(proxy, null, (world, _) => (NoiseAt(world).NextSingle() * (max.Value - min.Value)) + min.Value)
            : null;

    private Action<VguiMaterialWorld>? GaussianNoise(MaterialProxy proxy) =>
        InputOf(proxy, "mean", 0f) is { } mean && InputOf(proxy, "halfwidth", 1f) is { } deviation &&
        InputOf(proxy, "minVal", float.MinValue) is { } min && InputOf(proxy, "maxVal", float.MaxValue) is { } max
            ? ToResult(proxy, null, (world, _) =>
            {
                Random random = NoiseAt(world);
                float normal = MathF.Sqrt(-2f * MathF.Log(1f - random.NextSingle())) * MathF.Cos(2f * MathF.PI * random.NextSingle());
                (float low, float high) = Ordered(min.Value, max.Value);
                return Held(mean.Value + (deviation.Value * normal), low, high);
            })
            : null;
#pragma warning restore CA5394, S2245

    /// <summary>`GetFloat( "scale", 0.005 )`.</summary>
    private static float ScaleOf(MaterialProxy proxy) => proxy.Argument("scale") is { } scale ? NumberOf(scale) : 0.005f;

    private Action<VguiMaterialWorld>? PlayerSpeed(MaterialProxy proxy)
    {
        float scale = ScaleOf(proxy);

        return ResultOf(proxy) is not { } result ? null : world =>
        {
            if (world.Center is not null)
            {
                result.Set(world.Velocity.Length() * scale);
            }
        };
    }

    private Action<VguiMaterialWorld>? PlayerPosition(MaterialProxy proxy)
    {
        float scale = ScaleOf(proxy);

        return ResultOf(proxy) is not { } result ? null : world =>
        {
            if (world.Center is { } center)
            {
                result.To.SetVector(new Vector4(center * scale, 0f), 3);
            }
        };
    }

    private Action<VguiMaterialWorld>? WaterLod() =>
        Named("$cheapwaterstartdistance") is not { } start || Named("$cheapwaterenddistance") is not { } end ? null : world =>
        {
            start.SetFloat(world.WaterLod.Start);
            end.SetFloat(world.WaterLod.End);
        };

    private Action<VguiMaterialWorld>? Transform(MaterialProxy proxy)
    {
        // Only the result has to be there (matrixproxy.cpp:40-73). One of these it names and cannot find is the material system's dummy, a 0
        // (`$dummyVar`, materialsystem.dll `0x180006bd0`), and not left out.
        Variable? Asked(string key) => proxy.Argument(key) is { Length: > 0 } name ? Named(name) ?? new Variable() : null;

        Variable? center = Asked("centerVar");
        Variable? scale = Asked("scaleVar");
        Variable? rotate = Asked("rotateVar");
        Variable? translate = Asked("translateVar");

        return ResultOf(proxy) is not { } result ? null : _ => result.To.SetMatrix(MaterialProxies.TextureTransformOf(
            center is null ? (0.5f, 0.5f) : (center.Vector.X, center.Vector.Y),
            scale is null ? (1f, 1f) : (scale.Vector.X, scale.Vector.Y),
            rotate?.Number ?? 0f,
            translate is null ? (0f, 0f) : (translate.Vector.X, translate.Vector.Y)));
    }

    private Action<VguiMaterialWorld>? MatrixRotate(MaterialProxy proxy)
    {
        // One it cannot find is a 0, which is no axis, and so the default's again (matrixproxy.cpp:172-176).
        Variable? about = Named(proxy.Argument("axisVar"));

        if (ResultOf(proxy) is not { } result || InputOf(proxy, "angle", 0f) is not { } angle)
        {
            return null;
        }

        return _ =>
        {
            Vector3 axis = about?.Vector3 ?? Vector3.UnitZ;
            axis = axis.Length() < 1e-3f ? Vector3.UnitZ : Vector3.Normalize(axis);
            (float sin, float cos) = MathF.SinCos(angle.Value * MathF.PI / 180f);
            float rest = 1f - cos;

            result.To.SetMatrix(new TextureTransform(
                ((axis.X * axis.X * rest) + cos, (axis.X * axis.Y * rest) - (axis.Z * sin), (axis.X * axis.Z * rest) + (axis.Y * sin), 0f),
                ((axis.Y * axis.X * rest) + (axis.Z * sin), (axis.Y * axis.Y * rest) + cos, (axis.Y * axis.Z * rest) - (axis.X * sin), 0f)));
        };
    }

    private Action<VguiMaterialWorld>? TextureScroll(MaterialProxy proxy)
    {
        if (Named(proxy.Argument("textureScrollVar")) is not { } to)
        {
            return null;
        }

        // `Init` asks none of these three whether it was found: one that was not stays 0.
        Input rate = InputOf(proxy, "textureScrollRate", 1f) ?? default;
        Input angle = InputOf(proxy, "textureScrollAngle", 0f) ?? default;
        Input scale = InputOf(proxy, "textureScale", 1f) ?? default;

        return world =>
        {
            TextureTransform moved = MaterialProxies.TextureScroll(world.CurTime, rate.Value, angle.Value, scale.Value);

            if (to.Type == MaterialVarType.Matrix)
            {
                to.SetMatrix(moved);
            }
            else
            {
                to.SetVector(new Vector4(moved.Row0.W, moved.Row1.W, 0f, 0f), 3);
            }
        };
    }

    /// <summary>`CBaseAnimatedTextureProxy` (baseanimatedtextureproxy.cpp:33-117) from a start of 0.</summary>
    private Action<VguiMaterialWorld>? AnimatedTexture(MaterialProxy proxy)
    {
        string texture = proxy.Argument("animatedTextureVar") ?? string.Empty;

        // A variable that is no texture is found, and then does nothing (:87).
        if (Named(texture) is null || Named(proxy.Argument("animatedTextureFrameNumVar")) is not { } number)
        {
            return null;
        }

        float rate = proxy.Argument("animatedTextureFrameRate") is { } said ? NumberOf(said) : 15f;
        bool wraps = proxy.Argument("animationNoWrap") is not { } no || Truncated(NumberOf(no)) == 0;

        return world =>
        {
            int count = FramesOf(texture);

            if (count <= 0)
            {
                return;
            }

            int frame = Truncated(rate * Math.Max(world.CurTime, 0f)) % count;
            int before = Truncated(rate * Math.Max(world.CurTime - world.FrameTime, 0f)) % count;

            // The frame it goes round in shows the last one where it is not to wrap, and that one alone.
            number.SetInt(before > frame && !wraps ? count - 1 : frame);
        };
    }
}

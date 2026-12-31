using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>The HUD's materials that draw otherwise than their panels say, each with its variables from frame to frame (B1326).</summary>
/// <param name="read">Reads a material by its name under `materials/`; null where there is none.</param>
/// <param name="frames">How many frames a texture has, by the name a material gives it.</param>
/// <remarks>
/// **After a seek a material is what playing would have made of it** (D270), as far back as the HUD hears before a landing. TF2 runs a material's
/// proxies as it is drawn, and a seek draws nothing on its way; so the ticks it passes are kept (<see cref="Pass"/>), and a material drawn first
/// after it runs through them before that draw. *Interpolated*: it takes them all for frames it was drawn in, once each.
///
/// **A paused frame is frozen** (D279): with the viewer paused and the clock where it was, what is drawn again is drawn as before, and no proxy runs.
/// </remarks>
public sealed class VguiMaterials(Func<string, VmtMaterial?> read, Func<string, int> frames)
{
    private sealed class Held(VguiMaterialVars vars)
    {
        public VguiMaterialVars Vars { get; } = vars;

        /// <summary>The seek it has caught up with, and the frame it was last drawn in.</summary>
        public int Seek { get; set; } = -1;

        public int Frame { get; set; } = -1;

        /// <summary>Its look at each of a frame's draws, the moment they are of, and how many the frame under way has had.</summary>
        public List<VguiMaterialLook> Looks { get; } = [];

        public float Moment { get; set; }

        public int Drawn { get; set; }

        /// <summary>The look of one with no proxy.</summary>
        public VguiMaterialLook? Still { get; set; }
    }

    /// <summary>Between a texture's name and the number of its frame.</summary>
    private const char FrameMark = '|';

    private readonly Dictionary<string, Held?> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _frameCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Name, int Frame), string> _frameNames = [];
    private readonly List<VguiMaterialWorld> _passed = [];
    private VguiMaterialWorld _world;
    private int _seek;
    private int _frame;
    private bool _paused;
    private bool _landed;
    private string? _lastPlain;

    /// <summary>A frame to be drawn begins.</summary>
    /// <param name="world">The game at it; its frame time is reckoned here.</param>
    /// <param name="held">Whether the viewer is paused. Under a pause in the demo itself the clock stands and TF2 runs the proxies on.</param>
    public void Begin(VguiMaterialWorld world, bool held = false)
    {
        _frame++;
        _paused = held && _landed && (world.CurTime - _world.CurTime) is 0f;
        _world = world with { FrameTime = Math.Max(world.CurTime - _world.CurTime, 0f) };

        if (_landed && !_paused)
        {
            _passed.Clear();
        }

        _landed = true;
    }

    /// <summary>A seek begins: every material starts from its file again.</summary>
    public void Restart()
    {
        _seek++;
        _passed.Clear();
        _landed = false;
    }

    /// <summary>The files are others', a map's having come or gone: every material and its frames are read again (B1350).</summary>
    public void Forget()
    {
        _held.Clear();
        _frameCounts.Clear();
        _lastPlain = null;
    }

    /// <summary>A tick a seek passes and does not draw.</summary>
    /// <param name="world">The game at it.</param>
    public void Pass(VguiMaterialWorld world)
    {
        _passed.Add(world with { FrameTime = _passed.Count == 0 ? 0f : Math.Max(world.CurTime - _passed[^1].CurTime, 0f) });
        _world = world;
    }

    /// <summary>A material is drawn: its proxies run, and it says how it looks.</summary>
    /// <param name="name">The material.</param>
    /// <returns>Its look; null for one that draws as its panel says.</returns>
    public VguiMaterialLook? Bind(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        // A line of text asks of the same page letter by letter.
        if (ReferenceEquals(name, _lastPlain))
        {
            return null;
        }

        if (Of(name) is not { } held)
        {
            _lastPlain = name;
            return null;
        }

        // Without a proxy nothing of it changes.
        if (!held.Vars.Moves)
        {
            return held.Still ??= held.Vars.Look;
        }

        if (held.Seek != _seek)
        {
            held.Seek = _seek;
            held.Looks.Clear();
            held.Vars.Restart();

            foreach (VguiMaterialWorld passed in _passed)
            {
                held.Vars.Bind(passed);
            }
        }

        if (held.Frame != _frame)
        {
            held.Frame = _frame;
            held.Drawn = 0;

            // One that was hidden as the viewer paused, and is shown now, has none of this moment.
            if (!_paused || (held.Moment - _world.CurTime) is not 0f)
            {
                held.Looks.Clear();
                held.Moment = _world.CurTime;
            }
        }

        if (held.Drawn >= held.Looks.Count)
        {
            held.Vars.Bind(_world);
            held.Looks.Add(held.Vars.Look);
        }

        return held.Looks[held.Drawn++];
    }

    private Held? Of(string name)
    {
        if (!_held.TryGetValue(name, out Held? held))
        {
            held = read(name) is { } material && VguiMaterialVars.Of(material, Frames) is { } vars ? new Held(vars) : null;
            _held[name] = held;
        }

        return held;
    }

    /// <summary>The name a texture's frame is drawn by.</summary>
    /// <param name="name">The material.</param>
    /// <param name="frame">`$frame`.</param>
    /// <returns>
    /// The name; null for a frame past the last, for which nothing is bound (`GetTextureHandle`, materialsystem.dll `0x18003a7e0`), so that what was
    /// drawn before shows instead (*measured* in TF2). One below 0 is the first.
    /// </returns>
    public string? FrameName(string name, int frame)
    {
        if (frame <= 0)
        {
            return name;
        }

        if (frame >= (Of(name)?.Vars.FramesOf("$basetexture") ?? 0))
        {
            return null;
        }

        if (!_frameNames.TryGetValue((name, frame), out string? named))
        {
            named = string.Create(CultureInfo.InvariantCulture, $"{name}{FrameMark}{frame}");
            _frameNames[(name, frame)] = named;
        }

        return named;
    }

    /// <summary>What <see cref="FrameName"/> put together.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The material and the frame.</returns>
    public static (string Name, int Frame) FrameOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        int mark = name.LastIndexOf(FrameMark);

        return mark > 0 && int.TryParse(name.AsSpan(mark + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int frame)
            ? (name[..mark], frame)
            : (name, 0);
    }

    private int Frames(string texture)
    {
        if (!_frameCounts.TryGetValue(texture, out int count))
        {
            count = frames(texture);
            _frameCounts[texture] = count;
        }

        return count;
    }
}

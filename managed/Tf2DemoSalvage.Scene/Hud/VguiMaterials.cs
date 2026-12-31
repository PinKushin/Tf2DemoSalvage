using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>The HUD's materials that draw otherwise than their panels say, each with its variables from frame to frame (B1326).</summary>
/// <param name="read">Reads a material by its name under `materials/`; null where there is none.</param>
/// <param name="frames">How many frames a material's texture has.</param>
/// <remarks>
/// **After a seek a material is what playing would have made of it** (D270). TF2 runs a material's proxies as it is drawn, and a seek draws nothing on its
/// way; so the frames it passes are kept (<see cref="Pass"/>), and a material drawn first after it runs through them before that draw.
/// *Interpolated*: it takes them all for frames it was drawn in, once each.
///
/// **A paused frame is frozen** (D279): with the viewer paused and the clock where it was, what is drawn again is drawn as before, and no proxy runs.
/// </remarks>
public sealed class VguiMaterials(Func<string, VmtMaterial?> read, Func<string, int> frames)
{
    private sealed class Held(VguiMaterialVars vars)
    {
        public VguiMaterialVars Vars { get; } = vars;

        /// <summary>The seek it has caught up with.</summary>
        public int Seek { get; set; } = -1;

        public VguiMaterialLook? Drawn { get; set; }
    }

    /// <summary>Between a texture's name and the number of its frame.</summary>
    private const char FrameMark = '|';

    private readonly Dictionary<string, Held?> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _frameCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<VguiMaterialWorld> _passed = [];
    private VguiMaterialWorld _world;
    private int _seek;
    private bool _paused;
    private bool _landed;

    /// <summary>A frame to be drawn begins.</summary>
    /// <param name="world">The game at it; its frame time is reckoned here.</param>
    /// <param name="held">Whether the viewer is paused. Under a pause in the demo itself the clock stands and TF2 runs the proxies on.</param>
    public void Begin(VguiMaterialWorld world, bool held = false)
    {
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

    /// <summary>A frame a seek passes and does not draw.</summary>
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

        if (!_held.TryGetValue(name, out Held? held))
        {
            held = read(name) is { } material && VguiMaterialVars.Of(material, () => Frames(name)) is { } vars ? new Held(vars) : null;
            _held[name] = held;
        }

        if (held is null)
        {
            return null;
        }

        if (held.Seek != _seek)
        {
            held.Seek = _seek;
            held.Drawn = null;
            held.Vars.Restart();

            foreach (VguiMaterialWorld passed in _passed)
            {
                held.Vars.Bind(passed);
            }
        }

        if (!_paused || held.Drawn is null)
        {
            held.Vars.Bind(_world);
            held.Drawn = held.Vars.Look;
        }

        return held.Drawn;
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

        return frame < Frames(name) ? string.Create(CultureInfo.InvariantCulture, $"{name}{FrameMark}{frame}") : null;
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

    private int Frames(string name)
    {
        if (!_frameCounts.TryGetValue(name, out int count))
        {
            count = frames(name);
            _frameCounts[name] = count;
        }

        return count;
    }
}

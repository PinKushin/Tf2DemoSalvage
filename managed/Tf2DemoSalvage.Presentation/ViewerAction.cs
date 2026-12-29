using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Something the user can ask the viewer to do, independent of which key says so.</summary>
/// <remarks>
/// **Actions are bound, not keys — which is how TF2 itself works.** Its spectator HUD carries
/// strings like
///
/// <code>
/// "TF_Spectator_SwitchCamModeKey"   "[%jump%]"
/// "TF_Spectator_CycleTargetFwdKey"  "[%attack%]"
/// </code>
///
/// — the label names the *action* and the engine substitutes whatever the player has actually
/// bound. Nothing in the game hardcodes "Space"; it hardcodes `+jump` and asks the binding table
/// what that is today.
///
/// This enum is the same idea. The presenter deals in actions and never sees a key; the view owns
/// the mapping and can be rebound without a presenter changing.
/// </remarks>
public enum ViewerAction
{
    /// <summary>Switch which camera the viewport draws through.</summary>
    /// <remarks>TF2 binds this to <c>+jump</c>, and the default here matches.</remarks>
    SwitchCameraMode,

    /// <summary>Watch through the target's eyes — Source's <c>firstperson</c>.</summary>
    /// <remarks>
    /// **A real Source command, not a name invented to look like one.** `firstperson` and
    /// `thirdperson` are the engine's own, which is what lets a pasted config reach them: the same
    /// argument recorded beside the command table, that using Valve's name is what makes a pasted
    /// config move our action instead of taking its key away.
    ///
    /// **No default key, deliberately.** <c>config_default.cfg</c> binds neither command, so TF2
    /// players reach third person by typing it or binding it themselves, and inventing a default
    /// here would take a key TF2 leaves alone. <see cref="SwitchCameraMode"/> on <c>+jump</c>
    /// already cycles the modes for anyone who wants a key, which is what the spectator HUD offers.
    /// </remarks>
    FirstPersonView,

    /// <summary>Watch from behind the target — Source's <c>thirdperson</c>.</summary>
    /// <remarks>See <see cref="FirstPersonView"/>; the pair is meaningless apart.</remarks>
    ThirdPersonView,

    /// <summary>Leave the players for the free camera — the spectator's <c>spec_mode 7</c>, `OBS_MODE_ROAMING` (B851).</summary>
    FreeView,

    /// <summary>Put the camera back where it starts — above the map, looking down.</summary>
    ResetCamera,

    /// <summary>Follow the next player.</summary>
    /// <remarks>TF2's <c>+attack</c>.</remarks>
    CycleTargetForward,

    /// <summary>Follow the previous player.</summary>
    /// <remarks>TF2's <c>+attack2</c>.</remarks>
    CycleTargetReverse,

    /// <summary>Start or stop playback.</summary>
    PlayPause,

    /// <summary>Put playback back to normal speed, forwards.</summary>
    /// <remarks>
    /// **The owner asked for this on `HOME` and gave the reason** (D101, B216): *"'Home means
    /// minimum' is literally 1x when it comes to video playback, its the default too"*.
    ///
    /// **It was proposed, agreed and deliberately NOT built** at the time — *"do not hard code home,
    /// no new hard codes"* — because every control was still a literal and this would have been one
    /// more to migrate. B214 built the mechanism; this is the first binding added through it.
    ///
    /// `HOME` is one of the keys `tf/cfg/config_default.cfg` leaves unbound, so it survives a pasted
    /// config. It is also a key real widgets use, which is what
    /// <see cref="WidgetKeys"/> is for.
    /// </remarks>
    ResetSpeed,

    /// <summary>Fly the free camera forward.</summary>
    FlyForward,

    /// <summary>Fly the free camera backward.</summary>
    FlyBack,

    /// <summary>Fly the free camera left.</summary>
    FlyLeft,

    /// <summary>Fly the free camera right.</summary>
    FlyRight,

    /// <summary>Fly the free camera up.</summary>
    FlyUp,

    /// <summary>Fly the free camera down.</summary>
    FlyDown,

    /// <summary>Fly SLOWER while held — Source's <c>+speed</c> is the walk key.</summary>
    /// <remarks>
    /// **Named `FlyFast` until 2026-08-26, and it made the camera four times faster** (B215). The
    /// name was the bug's other half: `IN_SPEED` divides the move factor by two in both
    /// `FullObserverMove` and `FullNoClipMove`, so a person pasting their own config (D69) bound the
    /// key they use for careful positioning and got a sprint.
    /// </remarks>
    FlyWalk,

    // **Everything below was a `ShortcutKeys` literal on a menu item until 2026-08-26** (B214,
    // D101). They are actions now for the same reason the flight keys are: a control nobody can
    // rebind is a control that fights whatever the user already has in their hands.

    /// <summary>Choose a demo to open.</summary>
    /// <remarks>Ours; TF2 opens demos from a console command, not a key.</remarks>
    OpenDemo,

    /// <summary>Fill the screen, or stop.</summary>
    /// <remarks>Ours. The engine changes mode through `mat_setvideomode`, which is a different
    /// question — see <c>ViewerSettings.FullScreenModeCommand</c>.</remarks>
    FullScreen,

    /// <summary>Capture the viewport to a file.</summary>
    /// <remarks>**TF2's own `screenshot`, on TF2's own F5** (B214).</remarks>
    Screenshot,

    /// <summary>Show or hide the frame-rate readout.</summary>
    /// <remarks>TF2's `cl_showfps`.</remarks>
    FrameRate,

    /// <summary>Show or hide the position readout.</summary>
    /// <remarks>
    /// TF2's `cl_showpos`, drawn by the same panel as <see cref="FrameRate"/>.
    ///
    /// **No default key, and that is Valve's answer rather than an omission.**
    /// `config_default.cfg` binds neither convar, so a user reaches both through the console or a
    /// config — and this viewer's menu. Inventing a default here would take a key TF2 leaves
    /// available (`docs/memory/no-hardcoded-controls-ever.md#tf2-binds-every-letter-but-o`), which
    /// is the opposite of what D101 is for. It is bindable, so a config that wants it can say so.
    /// </remarks>
    PositionReadout,

    /// <summary>Colour surfaces by their properties.</summary>
    /// <remarks>Ours; no single engine convar covers it.</remarks>
    SurfaceColours,

    /// <summary>Draw the world as wireframe.</summary>
    /// <remarks>TF2's `mat_wireframe`.</remarks>
    Wireframe,

    /// <summary>Replace every texture with flat white.</summary>
    /// <remarks>TF2's `mat_drawflat`.</remarks>
    DrawFlat,

    /// <summary>Draw the lightmap's luxel grid.</summary>
    /// <remarks>TF2's `mat_luxels`.</remarks>
    Luxels,

    /// <summary>Draw surface normals as colour.</summary>
    /// <remarks>TF2's `mat_normalmaps`.</remarks>
    NormalMaps,

    /// <summary>Draw which lightmap basis vector a surface leans on.</summary>
    /// <remarks>TF2's `mat_bumpbasis`.</remarks>
    BumpBasis,

    /// <summary>Draw the BSP leaf the camera stands in.</summary>
    /// <remarks>TF2's `mat_leafvis`.</remarks>
    LeafVis,

    /// <summary>Draw materials from their embedded thumbnail.</summary>
    /// <remarks>TF2's `mat_showlowresimage`.</remarks>
    LowResImage,

    /// <summary>Light the world normally.</summary>
    /// <remarks>TF2's `mat_fullbright 0`.</remarks>
    FullbrightOff,

    /// <summary>Draw with no lighting at all.</summary>
    /// <remarks>TF2's `mat_fullbright 1`.</remarks>
    FullbrightNoLighting,

    /// <summary>Draw the lighting alone.</summary>
    /// <remarks>TF2's `mat_fullbright 2`.</remarks>
    FullbrightLightingOnly,

    /// <summary>Show the scoreboard while held.</summary>
    /// <remarks>TF2's `+showscores` (`IN_ScoreDown`/`IN_ScoreUp`, `game/client/in_main.cpp`).</remarks>
    ShowScores,
}

/// <summary>
/// Which key performs which action, and the defaults when the user has not said.
/// </summary>
/// <remarks>
/// **Keys are named as strings here, deliberately.** This project cannot reference
/// <c>System.Windows.Forms.Keys</c> — that is the whole point of the boundary — so a binding is a
/// name, and the view turns the name into whatever its toolkit calls that key. It also means the
/// bindings survive in a settings file as text a person can read and edit, which is what TF2's own
/// <c>config.cfg</c> does.
///
/// **The defaults follow TF2 where TF2 has an equivalent**, read from its shipped
/// <c>tf_english.txt</c> rather than from memory: camera mode on jump, target cycling on the two
/// attack buttons. Flight uses WASD because TF2 has no flying camera to copy and WASD is what every
/// editor uses.
/// </remarks>
public sealed class KeyBindings
{
    private readonly Dictionary<ViewerAction, string> _bound;

    /// <summary>Every `bind` as the configs left it, key to command text — the viewer's own commands or not (B733).</summary>
    private readonly Dictionary<string, string> _commandBinds;

    /// <summary>Builds a binding table, filling anything unbound from the defaults.</summary>
    /// <param name="bound">Bindings to apply, or null for all defaults.</param>
    /// <param name="commandBinds">
    /// Every key's bound command as the configs left it, or null for this viewer's defaults — what
    /// <see cref="KeyForCommand"/> searches.
    /// </param>
    /// <exception cref="ArgumentNullException">A supplied binding names a null key.</exception>
    public KeyBindings(IReadOnlyDictionary<ViewerAction, string>? bound = null, IReadOnlyDictionary<string, string>? commandBinds = null)
    {
        _bound = new Dictionary<ViewerAction, string>(Defaults);
        _commandBinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (commandBinds is not null)
        {
            foreach ((string key, string command) in commandBinds)
            {
                _commandBinds[key] = command;
            }
        }
        else
        {
            foreach ((ViewerAction action, string key) in Defaults)
            {
                if (Commands.TryGetValue(action, out string? command))
                {
                    _commandBinds[key] = command;
                }
            }
        }

        if (bound is null)
        {
            return;
        }

        foreach ((ViewerAction action, string key) in bound)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);

            _bound[action] = key;
        }
    }

    /// <summary>What each action is bound to when the user has not said otherwise.</summary>
    /// <remarks>
    /// **`Space` for the camera mode, because that is what TF2 does** — its spectator HUD prints
    /// `[%jump%]` beside "Switch Camera Mode", and jump is Space unless rebound. Anyone who has
    /// spectated in TF2 will press it without being told, which is the whole argument for matching
    /// a convention rather than inventing one.
    /// </remarks>
    public static IReadOnlyDictionary<ViewerAction, string> Defaults { get; } =
        new Dictionary<ViewerAction, string>
        {
            [ViewerAction.SwitchCameraMode] = "SPACE",

            // **CTRL combos, because TF2's shipped defaults leave every letter but `o` bound.**
            // Measured against `tf/cfg/config_default.cfg` rather than assumed: 64 `bind` lines,
            // and the only free letter is `o`. Source has no modifier combos in its bind syntax, so
            // CTRL+key is ours to spend and a pasted config cannot collide with it — the same
            // reasoning the debug views below already use.
            //
            // **NOT `CTRL+c`, which was the first choice and was wrong.** The owner: *"ctrl c is a
            // bad bind, thats copy, people are going to use it as copy"*. A viewer that steals the
            // universal copy chord teaches its user that the application is broken, and no mnemonic
            // is worth that. The same argument rules out v, x, z, s and a.
            //
            // **Not a function key either, because every one is already spoken for.** Measured:
            // TF2's defaults bind F1, F2, F5, F6, F7, F10 and F12; this viewer uses F3, F4, F5, F8,
            // F9 and F11. Between them that is all twelve.
            //
            // **And not `CTRL+3`, though "third person" is the obvious mnemonic.** `CTRL+0`, `1` and
            // `2` are `mat_fullbright` levels, so a digit next to them reads as a third lighting
            // mode rather than as a camera.
            //
            // What is left is a letter that is free here and carries no destructive meaning
            // elsewhere: E for the eye (`OBS_MODE_IN_EYE`) and B for behind (`OBS_MODE_CHASE`).
            // `CTRL+b` is bold in a text editor, and this application edits no text.
            //
            // The commands themselves are `firstperson` and `thirdperson`, which
            // `config_default.cfg` binds to nothing — so a real config reaches them only if its
            // owner chose to, and reading it takes no key from anybody.
            [ViewerAction.FirstPersonView] = "CTRL+e",
            [ViewerAction.ThirdPersonView] = "CTRL+b",

            // G for going anywhere; a CTRL chord, as its two neighbors.
            [ViewerAction.FreeView] = "CTRL+g",

            // **`f` and `k` until 2026-08-26, and both were taken by a pasted config** (B214). TF2
            // binds `f` to `+inspect` and `k` to `cl_decline_first_notification` — commands this
            // viewer does not implement — so loading a real config removed reset-camera and
            // play/pause and only `ConfigConsole.Unbound()` said so.
            [ViewerAction.ResetCamera] = "CTRL+r",

            [ViewerAction.CycleTargetForward] = "MOUSE1",
            [ViewerAction.CycleTargetReverse] = "MOUSE2",
            [ViewerAction.FlyForward] = "w",
            [ViewerAction.FlyBack] = "s",
            [ViewerAction.FlyLeft] = "a",
            [ViewerAction.FlyRight] = "d",
            // **Vertical is its own pair of keys in Source too, and NOT jump.** `in_main.cpp` builds
            // the roaming camera's vertical from dedicated commands:
            //
            //     cmd->upmove += cl_upspeed.GetFloat() * KeyState (&in_up);
            //     cmd->upmove -= cl_upspeed.GetFloat() * KeyState (&in_down);
            //
            // `in_up`/`in_down` are `+moveup`/`+movedown` — separate from `+jump`, which is what
            // cycles the observer mode. So Valve has no collision here to reproduce.
            //
            // **TF2 does bind them, and this is a deliberate divergence rather than an oversight.**
            // `tf/cfg/config_default.cfg`:
            //
            //     bind "'"   "+moveup"
            //     bind "/"   "+movedown"
            //
            // Apostrophe and forward-slash — Quake-era defaults, nowhere near WASD.
            //
            // **Owner's call, overruling a proposal to use E and Q instead:** *"we keep the same
            // defaults then, but allow them to be changed just like tf2. them being all the way
            // over there is why i never used them im pretty sure though"*.
            //
            // The argument for matching even an awkward default is that a TF2 player's own config
            // translates, and rebinding is the escape hatch — which is exactly how the game handles
            // it. Picking more comfortable keys would make this viewer's controls a third thing to
            // learn, and the discomfort is the game's to own rather than ours to paper over.
            //
            // **It is worth stating what the first attempt got wrong**, because it looked right:
            // putting `FlyUp` on Space alongside `SwitchCameraMode` collided, `ProcessCmdKey`
            // checks flight keys first and swallowed the press, and three UI tests failed by TIMING
            // OUT on a key that did nothing — with Windows dinging on each unhandled press.
            [ViewerAction.FlyUp] = "'",
            [ViewerAction.FlyDown] = "/",
            [ViewerAction.FlyWalk] = "SHIFT",

            // **Everything below is on a key TF2's own `config_default.cfg` leaves alone** (B214).
            // That file binds 64 keys — every letter except `o` — so a default anywhere else is
            // taken away the moment a real config is pasted, and the action is silently gone.
            // `DefaultBindingConformanceTests` reads Valve's file and enforces this, so it cannot
            // drift.
            //
            // **`CTRL` combinations are safe by construction**: Source's `bind` has no syntax for a
            // modifier, so nothing in a real config can name one. That is what makes room for the
            // viewer's own actions at all — there are only six free single keys in the whole game.
            [ViewerAction.OpenDemo] = "CTRL+o",

            // The three keys TF2 does not use, spent on the things reached most often.
            [ViewerAction.FullScreen] = "F11",
            [ViewerAction.FrameRate] = "F8",

            // **`CTRL+p` because every action must have one, which is a project rule rather than
            // Valve's.** TF2 binds neither `cl_showfps` nor `cl_showpos` in `config_default.cfg`,
            // so parity alone would leave this unbound — and `ConfigConsoleConformanceTests.Unbound_
            // TheShippedDefaults_LeaveNothingUnreachable` refuses that, correctly: an action with no
            // default key is one nobody finds.
            //
            // A CTRL combination rather than a bare letter, for the reason recorded beside
            // `CTRL+o`: `config_default.cfg` binds every letter but `o`, so a real config takes any
            // single-key default away, and Source's `bind` has no syntax for a modifier so a
            // combination cannot collide with one. `p` is free among the twelve already used.
            [ViewerAction.PositionReadout] = "CTRL+p",
            [ViewerAction.SurfaceColours] = "F9",

            // **F5 is TF2's screenshot key and this is TF2's `screenshot` command**, so a config
            // that rebinds screenshots moves ours with it. It was F12 until B214 — which TF2 gives
            // to replay tips and Steam's overlay takes as well, while our F5 was a debug view. The
            // two were swapped against the game.
            [ViewerAction.Screenshot] = "F5",

            // `o` is the ONLY letter TF2 leaves unbound, and play/pause earns a single key.
            [ViewerAction.PlayPause] = "o",

            // **`HOME`, and it is free in TF2** — `END`, `INS`, `PGUP` and `PGDN` are all bound in
            // `config_default.cfg` and `HOME` is not. So it needs no `CTRL`, which matters: the
            // combinations exist because the letters ran out, not because they are preferable.
            [ViewerAction.ResetSpeed] = "HOME",

            [ViewerAction.NormalMaps] = "F3",
            [ViewerAction.BumpBasis] = "F4",

            [ViewerAction.Wireframe] = "CTRL+w",
            [ViewerAction.DrawFlat] = "CTRL+f",
            [ViewerAction.Luxels] = "CTRL+x",
            [ViewerAction.LeafVis] = "CTRL+l",
            [ViewerAction.LowResImage] = "CTRL+t",

            // Numbered after `mat_fullbright`'s own argument, so the key says which mode it picks.
            [ViewerAction.FullbrightOff] = "CTRL+0",
            [ViewerAction.FullbrightNoLighting] = "CTRL+1",
            [ViewerAction.FullbrightLightingOnly] = "CTRL+2",

            // **`TAB`, because that is what `tf/cfg/config_default.cfg` binds** (`bind "TAB" "+showscores"`) and TAB
            // is free here — this viewer has no tab-order focus traversal to steal it from (D69).
            [ViewerAction.ShowScores] = "TAB",
        };

    /// <summary>The Source command each action answers to.</summary>
    /// <remarks>
    /// **These are TF2's own command names, so a pasted config resolves without translation (D69).**
    /// `bind "w" "+forward"` out of somebody's `autoexec.cfg` or a mastercomfig VPK names an action
    /// this table already knows, and that is the whole requirement — a translation layer between
    /// their vocabulary and ours would mean the paste does not work.
    ///
    /// **`+jump` for the camera mode is not a liberty**, it is what the game does: TF2's spectator
    /// HUD prints `[%jump%]` beside "Switch Camera Mode".
    ///
    /// **Two actions have no Source equivalent** — resetting the camera and play/pause are things
    /// TF2 has no concept of — so they take names in the same style rather than borrowing an
    /// unrelated command. A config that binds them is ours to read; a TF2 config simply will not
    /// mention them, and the defaults stand.
    /// </remarks>
    public static IReadOnlyDictionary<ViewerAction, string> Commands { get; } =
        new Dictionary<ViewerAction, string>
        {
            [ViewerAction.SwitchCameraMode] = "+jump",

            // **Source's own camera commands, and neither is bound by config_default.cfg** — so a
            // real TF2 config mentions them only if its owner chose to, and reading them takes no
            // key away from anyone. Verified against the shipped file rather than assumed.
            [ViewerAction.FirstPersonView] = "firstperson",
            [ViewerAction.ThirdPersonView] = "thirdperson",
            [ViewerAction.FreeView] = "spec_mode 7",
            [ViewerAction.CycleTargetForward] = "+attack",
            [ViewerAction.CycleTargetReverse] = "+attack2",
            [ViewerAction.FlyForward] = "+forward",
            [ViewerAction.FlyBack] = "+back",
            [ViewerAction.FlyLeft] = "+moveleft",
            [ViewerAction.FlyRight] = "+moveright",
            [ViewerAction.FlyUp] = "+moveup",
            [ViewerAction.FlyDown] = "+movedown",
            [ViewerAction.FlyWalk] = "+speed",

            // **TF2's own names wherever TF2 has one, which is more of them than it looks** (B214).
            // `demo_togglepause` is "Toggles demo playback", which is exactly play/pause; the debug
            // views are the convars the menu labels already name; `screenshot` is the command F5 is
            // bound to. Using Valve's name is not decoration — it is what makes a pasted config move
            // our action instead of taking its key away.
            [ViewerAction.PlayPause] = "demo_togglepause",
            [ViewerAction.Screenshot] = "screenshot",
            [ViewerAction.FrameRate] = "cl_showfps",
            [ViewerAction.PositionReadout] = "cl_showpos",
            [ViewerAction.Wireframe] = "mat_wireframe",
            [ViewerAction.DrawFlat] = "mat_drawflat",
            [ViewerAction.Luxels] = "mat_luxels",
            [ViewerAction.NormalMaps] = "mat_normalmaps",
            [ViewerAction.BumpBasis] = "mat_bumpbasis",
            [ViewerAction.LeafVis] = "mat_leafvis",
            [ViewerAction.LowResImage] = "mat_showlowresimage",

            // **`mat_fullbright` takes an argument, so three actions share one convar.** Written
            // with the value, as a config would: `bind "CTRL+1" "mat_fullbright 1"`.
            [ViewerAction.FullbrightOff] = "mat_fullbright 0",
            [ViewerAction.FullbrightNoLighting] = "mat_fullbright 1",
            [ViewerAction.FullbrightLightingOnly] = "mat_fullbright 2",

            // Ours, because TF2 has nothing that means these. D79 rule 2: Valve's style, no name of
            // Valve's to borrow.
            [ViewerAction.ResetCamera] = "resetcamera",
            [ViewerAction.OpenDemo] = "opendemo",

            // Valve's own name, so `bind "TAB" "+showscores"` out of a real config lands without translation (D69).
            [ViewerAction.ShowScores] = "+showscores",

            // **`demo_timescale` is Valve's, but it is a ConCommand taking an argument** — "Sets
            // demo replay speed" — so `demo_timescale 1` would be the faithful spelling. It is not
            // used here because this action also clears REVERSE, which Valve's timescale cannot
            // express (D97): the engine has nothing that plays a demo backwards, so there is no
            // command of Valve's that means what this one means.
            [ViewerAction.ResetSpeed] = "resetspeed",
            [ViewerAction.FullScreen] = "togglefullscreen",
            [ViewerAction.SurfaceColours] = "mat_surfacecolours",
        };

    /// <summary>The action a Source command names, or null when nothing here answers to it.</summary>
    /// <param name="command">The command, such as <c>+forward</c>.</param>
    /// <returns>The action, or null.</returns>
    /// <remarks>
    /// **Null rather than an exception, and this is the "ignoring is the feature" rule.** A real
    /// config is hundreds of commands this viewer does not implement; every one of them arrives
    /// here and has to be waved through.
    /// </remarks>
    public static ViewerAction? ActionOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        foreach ((ViewerAction action, string named) in Commands)
        {
            if (string.Equals(named, command.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return action;
            }
        }

        return null;
    }

    /// <summary>Applies every bind in a Source config, leaving unknown commands alone.</summary>
    /// <param name="text">The config's text.</param>
    /// <returns>How many binds named an action this viewer implements.</returns>
    /// <remarks>
    /// **Returns a count so a caller can say something true.** "Loaded your config" is a claim, and
    /// a config whose every line was ignored deserves to be reported differently from one that
    /// rebound eight controls — otherwise a misspelt path and a working load look identical.
    /// </remarks>
    public int ApplySourceConfig(string? text) => ApplySourceConfigs([text ?? string.Empty]);

    /// <summary>Applies several configs together, as the engine executes them in turn.</summary>
    /// <param name="texts">Config contents, in the order they would be executed.</param>
    /// <returns>How many binds resolved to an action this viewer implements.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="texts"/> is null.</exception>
    /// <remarks>
    /// **Several, because a bind and the alias that gives it meaning live in different files.** The
    /// owner's `config.cfg` binds `w` to `+mfwd` and his `autoexec.cfg` defines what `+mfwd` does —
    /// so reading either alone finds nothing. Aliases are gathered from every file first, then the
    /// binds applied against the whole set.
    /// </remarks>
    public int ApplySourceConfigs(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);

        List<string> all = [.. texts];
        Dictionary<string, string> aliases = new(StringComparer.OrdinalIgnoreCase);

        foreach (string text in all)
        {
            foreach ((string name, string body) in SourceConfig.ReadAliases(text))
            {
                aliases[name] = body;
            }
        }

        int applied = 0;

        foreach (string text in all)
        {
            foreach ((string key, string command) in SourceConfig.ReadBinds(text))
            {
                // Stryker disable once : a mutant that empties the guard body leaves 'action'
                // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
                if (Resolve(command, aliases, depth: 0) is not { } action)
                {
                    continue;
                }

                // An `unbind` arrives as an empty command and cannot name an action, so it is
                // already skipped — a key the user unbound keeps this viewer's default rather than
                // becoming unreachable, since a TF2 config unbinding a movement key says nothing
                // about what a demo viewer should do with it.
                Bind(action, key);
                applied++;
            }
        }

        return applied;
    }

    /// <summary>The action a command names, following aliases.</summary>
    /// <remarks>
    /// **Depth-limited because aliases can define each other, including circularly.** A null-cancel
    /// script routinely redefines an alias from inside another one, and a config that loops would
    /// otherwise hang the viewer at startup — the worst place to discover it.
    ///
    /// **The FIRST recognised command in a body wins.** `+mfwd` expands to
    /// `-back; +forward; alias checkfwd +forward`; `-back` is a release command this viewer has no
    /// action for, `+forward` is the one that matters, and the trailing `alias` clause is a nested
    /// definition rather than an invocation.
    /// </remarks>
    private static ViewerAction? Resolve(
        string command, IReadOnlyDictionary<string, string> aliases, int depth)
    {
        if (ActionOf(command) is { } direct)
        {
            return direct;
        }

        if (depth >= 8 || !aliases.TryGetValue(command.Trim(), out string? body))
        {
            return null;
        }

        foreach (string inner in SourceConfig.Body(body))
        {
            if (Resolve(inner, aliases, depth + 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// `engine->Key_LookupBinding( binding )`: the key whose bind is this command, a leading `+` ignored on both sides, or
    /// null when no key is bound to it.
    /// </summary>
    /// <param name="binding">The command, as `UTIL_ReplaceKeyBindings` asks — `jump` for `%jump%` (cdll_util.cpp:917).</param>
    /// <returns>The key's name, or null.</returns>
    /// <remarks>
    /// **Every bind counts, not only the viewer's actions** (B733, D69): `bind "." "changeteam"` is a key TF2's spectator
    /// hint prints though this viewer never acts on `changeteam`. *Interpolated:* the lookup is closed engine code — the
    /// `+` rule follows from its caller stripping it, and with two keys on one command the first config bind answers
    /// where the engine walks button codes in order.
    /// </remarks>
    public string? KeyForCommand(string binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        ReadOnlySpan<char> asked = binding.StartsWith('+') ? binding.AsSpan(1) : binding.AsSpan();

        foreach ((string key, string command) in _commandBinds)
        {
            ReadOnlySpan<char> stored = command.StartsWith('+') ? command.AsSpan(1) : command.AsSpan();

            if (stored.Equals(asked, StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        return null;
    }

    /// <summary>The key bound to an action.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The key's name.</returns>
    public string KeyFor(ViewerAction action) =>
        _bound.TryGetValue(action, out string? key) ? key : string.Empty;

    /// <summary>Every action a key performs.</summary>
    /// <param name="key">The key's name, compared without case.</param>
    /// <returns>The actions, empty when the key is bound to nothing.</returns>
    /// <remarks>
    /// **Several actions may share a key, and that is not a mistake to reject.** Which of them
    /// applies depends on what the viewer is doing, and that is the caller's decision rather than
    /// the table's. Returning every match rather than the first means the caller can make it; a
    /// table that silently picked one would make the collision look like a lost binding.
    ///
    /// **The example this used to give was out of date, and it misled a test into existence**
    /// (2026-08-26). It said `Space` is both "switch camera mode" and "fly up" by default, *"exactly
    /// as TF2's jump is both jump and the spectator's mode switch"* — a good analogy for a binding
    /// that no longer exists. `FlyUp` moved to `'` when these were made to follow TF2's `+moveup`
    /// (D69), and **no key in <see cref="Defaults"/> now carries two actions at all.**
    ///
    /// The capability is still real and still needed, because a user's own config may bind whatever
    /// it likes to one key — which is the whole premise of D69. It is simply not exercised by the
    /// shipped defaults, so a test wanting a shared key has to build one.
    /// </remarks>
    public IReadOnlyList<ViewerAction> ActionsFor(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return [.. _bound
            .Where(pair => string.Equals(pair.Value, key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .OrderBy(action => action)];
    }

    /// <summary>Binds an action to a key, replacing whatever it had.</summary>
    /// <param name="action">The action.</param>
    /// <param name="key">The key's name.</param>
    /// <exception cref="ArgumentException">The key is empty.</exception>
    public void Bind(ViewerAction action, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        // `bind key command`, as the display lookup sees it — and the old key no longer answers for the command.
        if (Commands.TryGetValue(action, out string? command))
        {
            if (_bound.TryGetValue(action, out string? old) &&
                _commandBinds.TryGetValue(old, out string? oldCommand) &&
                string.Equals(oldCommand, command, StringComparison.Ordinal))
            {
                _commandBinds.Remove(old);
            }

            _commandBinds[key] = command;
        }

        _bound[action] = key;
    }

    /// <summary>Whether another table answers every question this one does, the same way and in the same order.</summary>
    /// <param name="other">The other table.</param>
    /// <returns>True when every action's key and every key's command, in order, are equal.</returns>
    /// <remarks>
    /// **So a run-time alias that changes nothing a key reaches changes nothing the window shows** (B821 review 2, Grok):
    /// a null-cancel script redefines an alias on every press, and each rebuilt table is equal to the last. The order of
    /// the commands is compared because <see cref="KeyForCommand"/> answers with the first match.
    /// </remarks>
    public bool SameAs(KeyBindings other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (_bound.Count != other._bound.Count || _commandBinds.Count != other._commandBinds.Count)
        {
            return false;
        }

        foreach ((ViewerAction action, string key) in _bound)
        {
            if (!other._bound.TryGetValue(action, out string? theirs) || !string.Equals(key, theirs, StringComparison.Ordinal))
            {
                return false;
            }
        }

        // Pair by pair in order, with no boxing (review 3, Fable): a null-cancel script compares on every press.
        using Dictionary<string, string>.Enumerator mine = _commandBinds.GetEnumerator();
        using Dictionary<string, string>.Enumerator theirsInOrder = other._commandBinds.GetEnumerator();

        while (mine.MoveNext() && theirsInOrder.MoveNext())
        {
            if (!string.Equals(mine.Current.Key, theirsInOrder.Current.Key, StringComparison.Ordinal) ||
                !string.Equals(mine.Current.Value, theirsInOrder.Current.Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Every binding, for writing to a settings file.</summary>
    /// <remarks>
    /// Ordered by action so a written file has a stable shape — a settings file that reorders
    /// itself between runs is one nobody can diff.
    /// </remarks>
    public IReadOnlyList<(ViewerAction Action, string Key)> All() =>
        [.. _bound.OrderBy(pair => pair.Key).Select(pair => (pair.Key, pair.Value))];
}

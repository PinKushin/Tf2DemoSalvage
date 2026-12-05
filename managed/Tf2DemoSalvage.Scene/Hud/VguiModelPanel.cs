using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CModelPanelModelAnimation` (basemodelpanel.h:35): one named animation of a <c>model</c> block.</summary>
/// <param name="Name">`m_pszName`.</param>
/// <param name="Sequence">`m_pszSequence`.</param>
/// <param name="Activity">`m_pszActivity`.</param>
/// <param name="PoseParameters">`m_pPoseParameters`: name and value, in order, or null.</param>
/// <param name="Default">`m_bDefault`.</param>
public sealed record VguiModelPanelAnimation(
    string? Name, string? Sequence, string? Activity, IReadOnlyList<(string Name, float Value)>? PoseParameters, bool Default);

/// <summary>`CModelPanelModelInfo` (basemodelpanel.h:111): what a <c>model</c> block says to draw.</summary>
public sealed class VguiModelPanelModelInfo
{
    /// <summary>`m_pszModelName`.</summary>
    public string? ModelName { get; set; }

    /// <summary>`m_pszModelName_HWM`: the hardware-morph model, used only when `UseHWMorphModels()`.</summary>
    public string? ModelNameHwm { get; set; }

    /// <summary>`m_nSkin`: -1 leaves the model's own.</summary>
    public int Skin { get; set; } = -1;

    /// <summary>`m_vecAbsAngles`.</summary>
    public (float X, float Y, float Z) AbsAngles { get; set; }

    /// <summary>`m_vecOriginOffset`.</summary>
    public (float X, float Y, float Z) OriginOffset { get; set; }

    /// <summary>`m_vecFramedOriginOffset`.</summary>
    public (float X, float Y, float Z) FramedOriginOffset { get; set; }

    /// <summary>`m_vecViewportOffset`.</summary>
    public (float X, float Y) ViewportOffset { get; set; }

    /// <summary>`m_pszVCD`.</summary>
    public string? Vcd { get; set; }

    /// <summary>`m_bUseSpotlight`.</summary>
    public bool UseSpotlight { get; set; }

    /// <summary>`m_mapBodygroupValues`: bodygroup index to value.</summary>
    public SortedDictionary<int, int> BodygroupValues { get; } = [];

    /// <summary>`m_Animations`.</summary>
    public Collection<VguiModelPanelAnimation> Animations { get; } = [];

    /// <summary>`m_AttachedModelsInfo`: path and skin.</summary>
    public Collection<(string? ModelName, int Skin)> AttachedModels { get; } = [];
}

/// <summary>
/// `CModelPanel` (game/client/game_controls/basemodelpanel.cpp): an `EditablePanel` that draws one client-side model,
/// with bone-merged attachments, from a <c>.res</c> <c>model</c> block — the match doors and the round sign. Not a
/// `CBaseModelPanel`: no pottery-wheel camera, and its own lights (<c>Paint</c>, :542).
/// </summary>
/// <remarks>
/// **Not ported:** a <c>vcd</c> (`SetupVCD`, :282): a client-only `C_SceneEntity` playing a choreo scene on the model,
/// which needs a `.vcd`/`scenes.image` event player and flex weights this project has neither of. No HUD `CModelPanel`
/// block sets one.
/// </remarks>
public class VguiModelPanel : VguiEditablePanel
{
    /// <summary>`VIEW_NEARZ` (view_shared.h), `view.zNear` (:618).</summary>
    public const float NearZ = 7f;

    /// <summary>`view.zFar` (:619).</summary>
    public const float FarZ = 1000f;

    private const int FullBoneMask = StudioBoneFlags.UsedByAnything;

    private static readonly float[] Identity4x4 =
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        0f, 0f, 0f, 1f,
    ];

    /// <summary>`static Vector white[6]` (:638): 0.4 on every face.</summary>
    private static readonly AmbientCube Grey = new(
        (0.4f, 0.4f, 0.4f), (0.4f, 0.4f, 0.4f), (0.4f, 0.4f, 0.4f), (0.4f, 0.4f, 0.4f), (0.4f, 0.4f, 0.4f), (0.4f, 0.4f, 0.4f));

    private readonly IMdlCache _mdlCache;

    /// <summary>The view target where the cache shares none (B725 5d).</summary>
    private readonly StudioViewTarget _ownViewTarget = new();

    /// <summary>The render context's view target this panel's draws write and read: the cache's, else its own.</summary>
    internal StudioViewTarget ViewTarget => _mdlCache.ViewTarget ?? _ownViewTarget;
    private readonly BoneFrameCounter _clock = new();
    private bool _panelDirty = true;
    private int _defaultAnimation;
    private PanelModel? _model;

    /// <summary>`CModelPanel( parent, name )` (:45).</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The name.</param>
    /// <param name="mdlCache">The models, by path.</param>
    public VguiModelPanel(VguiPanel? parent, string? name, IMdlCache mdlCache)
        : base(parent, name) =>
        _mdlCache = mdlCache ?? throw new ArgumentNullException(nameof(mdlCache));

    /// <inheritdoc/>
    public override string ClassName => "CModelPanel";

    /// <summary>`m_nFOV`: 54 (:47) until the <c>.res</c> says <c>fov</c>.</summary>
    public int FieldOfView { get; set; } = 54;

    /// <summary>`m_bStartFramed`.</summary>
    public bool StartFramed { get; private set; }

    /// <summary>`m_bAllowOffscreen`.</summary>
    public bool AllowOffscreen { get; private set; }

    /// <summary>`m_pModelInfo`, or null before a <c>model</c> block.</summary>
    public VguiModelPanelModelInfo? ModelInfo { get; private set; }

    /// <summary>`m_hModel != NULL`.</summary>
    public bool HasModel => _model is not null;

    /// <summary>The model's `GetSequence()`, or -1 with no model.</summary>
    public int Sequence => _model?.Sequence ?? -1;

    /// <summary>The model's `GetCycle()`.</summary>
    public float Cycle => _model?.Cycle ?? 0f;

    /// <summary>The model's `m_nSkin`.</summary>
    public int ModelSkin => _model?.Skin ?? 0;

    /// <summary>The model's `m_nBody`.</summary>
    public int ModelBody => _model?.Body ?? 0;

    /// <summary>`gpGlobals->frametime`, set by whoever drives the frame.</summary>
    public float FrameTime { get; set; }

    /// <inheritdoc/>
    /// <remarks>`CModelPanel::ApplySettings` (:77).</remarks>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        base.ApplySettings(block, context);

        FieldOfView = Int(block, "fov", 54);
        StartFramed = Int(block, "start_framed", 0) != 0;
        AllowOffscreen = Int(block, "allow_offscreen", 0) != 0;

        foreach (KeyValuesTree data in block.Children)
        {
            if (string.Equals(data.Name, HudPanelModels.ModelBlock, StringComparison.OrdinalIgnoreCase))
            {
                ParseModelInfo(data);
            }
        }
    }

    /// <summary>`ParseModelInfo` (:113).</summary>
    /// <param name="data">The <c>model</c> block.</param>
    public void ParseModelInfo(KeyValuesTree data)
    {
        ArgumentNullException.ThrowIfNull(data);

        VguiModelPanelModelInfo info = new()
        {
            ModelName = data.Find(HudPanelModels.ModelName)?.Value,
            ModelNameHwm = data.Find("modelname_hwm")?.Value,
            Skin = Int(data, "skin", -1),
            AbsAngles = (Float(data, "angles_x", 0f), Float(data, "angles_y", 0f), Float(data, "angles_z", 0f)),
            OriginOffset = (Float(data, "origin_x", 110f), Float(data, "origin_y", 5f), Float(data, "origin_z", 5f)),
            FramedOriginOffset = (Float(data, "frame_origin_x", 110f), Float(data, "frame_origin_y", 5f), Float(data, "frame_origin_z", 5f)),
            Vcd = data.Find("vcd")?.Value,
            UseSpotlight = Int(data, "spotlight", 0) == 1,
        };

        ModelInfo = info;

        foreach (KeyValuesTree entry in data.Children)
        {
            if (string.Equals(entry.Name, "animation", StringComparison.OrdinalIgnoreCase))
            {
                OnAddAnimation(entry);
            }
            else if (string.Equals(entry.Name, HudPanelModels.AttachedModel, StringComparison.OrdinalIgnoreCase))
            {
                info.AttachedModels.Add((entry.Find(HudPanelModels.ModelName)?.Value, Int(entry, "skin", -1)));
            }
        }

        _panelDirty = true;
    }

    /// <summary>`OnAddAnimation` (:163).</summary>
    /// <param name="data">The <c>animation</c> block.</param>
    public void OnAddAnimation(KeyValuesTree data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (ModelInfo is not { } info)
        {
            return;
        }

        List<(string Name, float Value)>? poses = null;

        foreach (KeyValuesTree entry in data.Children)
        {
            if (string.Equals(entry.Name, "pose_parameters", StringComparison.OrdinalIgnoreCase))
            {
                poses = [];

                foreach (KeyValuesTree pose in entry.Children)
                {
                    poses.Add((pose.Name, PanelLayout.Atof(pose.Value ?? "0")));
                }
            }
        }

        VguiModelPanelAnimation animation = new(
            data.Find("name")?.Value, data.Find("sequence")?.Value, data.Find("activity")?.Value, poses, Int(data, "default", 0) == 1);

        info.Animations.Add(animation);

        if (animation.Default)
        {
            _defaultAnimation = info.Animations.Count - 1;
        }
    }

    /// <summary>`CModelPanel::OnCommand` (:98): "animation &lt;name&gt;" updates the model and plays it.</summary>
    /// <param name="command">The command.</param>
    public override void OnCommand(string command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.StartsWith("animation", StringComparison.OrdinalIgnoreCase))
        {
            UpdateModel();

            // `command + 9 + 1`: past "animation" and the separator.
            SetSequence(command.Length > 10 ? command[10..] : string.Empty);
            return;
        }

        base.OnCommand(command);
    }

    /// <summary>`SetPanelDirty`.</summary>
    public void SetPanelDirty() => _panelDirty = true;

    /// <summary>`m_bPanelDirty`: whether the next `UpdateModel` sets the model up.</summary>
    internal bool PanelDirty => _panelDirty;

    /// <summary>The set-up model itself, for the test that a paint does not set it up again.</summary>
    internal object? SetUpModel => _model;

    /// <summary>The game event a <c>CModelPanel</c> listens for (`ListenForGameEvent( "game_newmap" )`, :56).</summary>
    public const string GameNewMap = "game_newmap";

    /// <summary>
    /// `CModelPanel::FireGameEvent` (:196-205): at `game_newmap`, "force the models to re-setup themselves" — the panel is
    /// dirty, so the next `UpdateModel` builds its models from the new level's frames (B779 review 2). The event alone
    /// leaves the model to that set-up, which deletes it (`DeleteModelData`, :395); a level change has released it already
    /// (<see cref="ForgetLevel"/>, review 8).
    /// </summary>
    /// <param name="name">The event's name.</param>
    public void OnGameEvent(string name)
    {
        if (string.Equals(name, GameNewMap, StringComparison.Ordinal))
        {
            _panelDirty = true;
        }
    }

    /// <summary>
    /// The level's end, as it reaches this panel's model: `CHLClient::LevelShutdown` releases every client entity
    /// (`cl_entitylist->Release()`, `cdll_client_int.cpp:1735`; `CClientEntityList::Release`, `cliententitylist.cpp:63-93`),
    /// the client-only `CModelPanelModel` among them, so `m_hModel.Get()` is null until the next `SetupModel` — and a panel
    /// that does not paint on the next level holds no old frames, skeleton or face (B779 review 8).
    /// </summary>
    public void ForgetLevel() => _model = null;

    /// <summary>`SetSkin` (:747).</summary>
    /// <param name="skin">The skin.</param>
    public void SetSkin(int skin)
    {
        if (ModelInfo is { } info)
        {
            info.Skin = skin;
            _panelDirty = true;
        }
    }

    /// <summary>`SetBodyGroup` (:367): recorded by index, for the next `SetupModel`.</summary>
    /// <param name="bodyGroupName">The bodygroup's name.</param>
    /// <param name="group">Its value.</param>
    public void SetBodyGroup(string bodyGroupName, int group)
    {
        if (ModelInfo is not { } info || _model is not { } model)
        {
            return;
        }

        int index = _mdlCache.FindBodygroup(model.Path, bodyGroupName);

        if (index == -1)
        {
            return;
        }

        info.BodygroupValues[index] = group;
        _panelDirty = true;
    }

    /// <summary>`SetSequence( pszName )` (:708): a named animation's sequence, else the name itself.</summary>
    /// <param name="name">The animation or sequence.</param>
    /// <returns>Whether the model has it.</returns>
    public bool SetSequence(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (ModelInfo is not { } info)
        {
            return false;
        }

        // `FindAnimByName` (:692), `FStrEq`: the friendly name first, else the name is the sequence.
        string? sequenceName = name;

        foreach (VguiModelPanelAnimation animation in info.Animations)
        {
            if (string.Equals(animation.Name, name, StringComparison.Ordinal))
            {
                sequenceName = animation.Sequence;
                break;
            }
        }

        if (_model is not { } model || sequenceName is null)
        {
            return false;
        }

        int sequence = model.Skinned.SequenceByLabel(sequenceName);

        if (sequence == -1)
        {
            return false;
        }

        model.Sequence = sequence;
        model.Cycle = 0f;
        return true;
    }

    /// <summary>`UpdateModel` (:520): a dirty panel sets its model up again.</summary>
    /// <remarks>
    /// **The engine's flag** (B779 reviews 3-5, 16). `UpdateModel` clears `m_bPanelDirty` after `SetupModel` whatever it
    /// found (:534), and `SetupModel` skips a model that fails to load (:473-478): the root animates without its missing
    /// attachment, set up once. So does ours, whose load is in the call too (`InitializeAsClientEntity`, :407;
    /// <see cref="IMdlCache.LoadMdl"/>). Reviews 3-5 kept a set-up's missed models and set the panel up again when one was
    /// found, for the per-frame precache that review 15 removed; with the load in the call, a missed model is one that does
    /// not load, remembered so until the level's end, so that route was dead and is gone (review 16).
    /// </remarks>
    public void UpdateModel()
    {
        if (_panelDirty)
        {
            SetupModel();
            _panelDirty = false;
        }
    }

    /// <summary>`SetupModel` (:387): a fresh model — skin, bodygroups, the default animation — and its attachments.</summary>
    /// <remarks>A model it names and cannot load is skipped, as the engine skips it (:398-412, :473-478).</remarks>
    private void SetupModel()
    {
        if (ModelInfo is not { } info)
        {
            return;
        }

        _model = null;

        if (DrawnModelName is not { Length: > 0 } path)
        {
            return;
        }

        // Loaded in the call, as `InitializeAsClientEntity` loads it (:407; B779 review 15): an event's `SetBodyGroup` right
        // after this finds the model.
        if (_mdlCache.LoadMdl(path) is not { Skinned: { } skinned } frames)
        {
            return;
        }

        PanelModel model = new(path, frames, skinned, NewEntity(skinned));

        if (info.Skin >= 0)
        {
            model.Skin = info.Skin;
        }

        foreach ((int group, int value) in info.BodygroupValues)
        {
            model.Body = _mdlCache.SetBodygroup(path, group, value, model.Body);
        }

        float curTime = HudViewport.Of(this)?.State.CurTime ?? 0f;

        if (info.Animations.Count > 0 && _defaultAnimation >= 0 && _defaultAnimation < info.Animations.Count)
        {
            VguiModelPanelAnimation animation = info.Animations[_defaultAnimation];
            int sequence = -1;

            if (animation.Activity is { Length: > 0 } activity)
            {
                sequence = skinned.ForActivity(activity);
            }
            else if (animation.Sequence is { Length: > 0 } label)
            {
                sequence = skinned.SequenceByLabel(label);
            }

            if (sequence != -1)
            {
                model.Sequence = sequence;
                model.Cycle = 0f;

                foreach ((string name, float value) in animation.PoseParameters ?? [])
                {
                    model.SetPoseParameter(name, value);
                }

                model.AnimTime = curTime;
            }
        }

        foreach ((string? attachedPath, int skin) in info.AttachedModels)
        {
            // An empty name names nothing: not looked for (review 5 item 1).
            if (attachedPath is not { Length: > 0 })
            {
                continue;
            }

            // Loaded in the call too (:472); skipped, as the engine skips a model that fails to load (:473-478).
            if (_mdlCache.LoadMdl(attachedPath) is not { Skinned: { } attachedModel } attachedFrames)
            {
                continue;
            }

            // `new C_BaseAnimating` (basemodelpanel.cpp:468): no flex of its own, no view target (B725 review 1).
            model.Attached.Add(new PanelModel(attachedPath, attachedFrames, attachedModel, NewEntity(attachedModel))
            {
                Skin = skin >= 0 ? skin : 0,
                IsBaseFlex = false,
            });
        }

        _model = model;

        // `CalculateFrameDistance` (:905): `m_flFrameDistance = 0`, then only a started-framed panel frames its model.
        if (StartFramed)
        {
            CalculateFrameDistanceInternal(info, frames.HeaderBounds);
        }
    }

    /// <summary>
    /// `GetModelName` (:344): the HWM model when `UseHWMorphModels()` and it loads, else the plain one. `UseHWMorphModels`
    /// returns false unconditionally (baseplayer_shared.cpp:94-105, its convar branch commented out), so it is the plain one.
    /// </summary>
    public string? DrawnModelName => ModelInfo?.ModelName;

    /// <summary>
    /// `CalculateFrameDistanceInternal` (:796): the origin offset and viewport offset that fit the model's bounds, rotated
    /// by the panel's angles, into the field of view.
    /// </summary>
    /// <remarks>
    /// **Interpolated:** `modelinfo->GetModelRenderBounds` is engine.dll, outside the SDK; taken as the studio header's box —
    /// the clipping box when authored, else the hull — the same box `C_BaseAnimating::GetRenderBounds` starts from
    /// (c_baseanimating.cpp:4548-4559) before it adds a sequence's.
    /// </remarks>
    private void CalculateFrameDistanceInternal(VguiModelPanelModelInfo info, StudioBox bounds)
    {
        (float X, float Y, float Z) center = ((bounds.MaxX + bounds.MinX) * 0.5f, (bounds.MaxY + bounds.MinY) * 0.5f, (bounds.MaxZ + bounds.MinZ) * 0.5f);
        (float X, float Y, float Z) min = (bounds.MinX - center.X, bounds.MinY - center.Y, bounds.MinZ - center.Z);
        (float X, float Y, float Z) max = (bounds.MaxX - center.X, bounds.MaxY - center.Y, bounds.MaxZ - center.Z);

        (float X, float Y, float Z)[] corners =
        [
            (max.X, max.Y, max.Z), (min.X, max.Y, max.Z), (max.X, min.Y, max.Z), (min.X, min.Y, max.Z),
            (max.X, max.Y, min.Z), (min.X, max.Y, min.Z), (max.X, min.Y, min.Z), (min.X, min.Y, min.Z),
        ];

        // `AngleMatrix( angPanelAngles, matRotation )` and `VectorTransform` with it.
        float[] rotation = VguiMdlPanel.AngleMatrix3x4(info.AbsAngles, (0f, 0f, 0f));

        (float X, float Y, float Z) Rotate((float X, float Y, float Z) v) => (
            (v.X * rotation[0]) + (v.Y * rotation[1]) + (v.Z * rotation[2]),
            (v.X * rotation[4]) + (v.Y * rotation[5]) + (v.Z * rotation[6]),
            (v.X * rotation[8]) + (v.Y * rotation[9]) + (v.Z * rotation[10]));

        (float X, float Y, float Z)[] xformed = Array.ConvertAll(corners, corner => Rotate(corner));

        // `VectorTransform( -vecTranslateCenter, … )`, and `vecTranslateCenter = -vecCenter`.
        (float X, float Y, float Z) xformCenter = Rotate(center);

        float width = Wide;
        float height = Tall;
        float tanFovX = MathF.Tan(FieldOfView * 0.5f * (MathF.PI / 180f));

        // `CalcFovY( ( m_nFOV * 0.5f ), flW/flH )`: the half angle, as Valve passes it.
        float tanFovY = MathF.Tan(VguiBaseModelPanel.CalcFovY(FieldOfView * 0.5f, height > 0f ? width / height : 1f) * (MathF.PI / 180f));
        float distance = 0f;

        foreach ((float X, float Y, float Z) point in xformed)
        {
            // `fabs( z / tanY - x )` and `fabs( y / tanX - x )`: the whole difference, unlike CBaseModelPanel's.
            float distanceZ = MathF.Abs((point.Z / tanFovY) - point.X);
            float distanceY = MathF.Abs((point.Y / tanFovX) - point.X);

            distance = MathF.Max(distance, MathF.Max(distanceZ, distanceY));
        }

        // "Scale the object down by 10%", then "Add the framing offset".
        distance *= 1.10f;
        xformCenter = (xformCenter.X + info.FramedOriginOffset.X, xformCenter.Y + info.FramedOriginOffset.Y, xformCenter.Z + info.FramedOriginOffset.Z);
        info.OriginOffset = (distance - xformCenter.X, -xformCenter.Y, -xformCenter.Z);

        (float X, float Y) screenMin = (99999f, 99999f);
        (float X, float Y) screenMax = (-99999f, -99999f);

        foreach ((float X, float Y, float Z) point in xformed)
        {
            float cameraX = point.X + distance;
            float screenX = ((point.Y / (tanFovX * cameraX) * 0.5f) + 0.5f) * width;
            float screenY = ((point.Z / (tanFovY * cameraX) * 0.5f) + 0.5f) * height;

            screenMin = (MathF.Min(screenMin.X, screenX), MathF.Min(screenMin.Y, screenY));
            screenMax = (MathF.Max(screenMax.X, screenX), MathF.Max(screenMax.Y, screenY));
        }

        screenMin = (Math.Clamp(screenMin.X, 0f, width), Math.Clamp(screenMin.Y, 0f, height));
        screenMax = (Math.Clamp(screenMax.X, 0f, width), Math.Clamp(screenMax.Y, 0f, height));

        // "Offset the view port based on the calculated model 2D center and the center of the viewport."
        (float X, float Y) screenCenter = ((screenMax.X + screenMin.X) * 0.5f, (screenMax.Y + screenMin.Y) * 0.5f);

        info.ViewportOffset = (-((width * 0.5f) - screenCenter.X), -((height * 0.5f) - screenCenter.Y));
    }

    /// <summary>`CModelPanel::Paint` (:542).</summary>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        base.Paint(surface, context);

        HudViewport? viewport = HudViewport.Of(this);

        if (viewport is not { State.HasLocalPlayer: true } || ModelInfo is not { } info)
        {
            return;
        }

        UpdateModel();

        if (_model is not { } model || Tall <= 0)
        {
            return;
        }

        // "prevent x from being pushed off the left side of the screen" (:564).
        int screenX = ScreenX();
        int left = !AllowOffscreen && screenX < 0 ? -screenX : 0;
        float widthRatio = ((float)Wide / Tall) / (4f / 3f);
        (float X, float Y, float Z) extra = (0f, 0f, 0f);

        // "HACK! HACK! to get our player models to appear the way they do in 4/3" (:578).
        if (model.Path.Contains("models/player/", StringComparison.Ordinal))
        {
            if (widthRatio > 1.05f)
            {
                extra = (-60f, 0f, 0f);
            }
            else if (widthRatio < 0.95f)
            {
                extra = (15f, 0f, 0f);
            }
        }

        (float X, float Y, float Z) origin = (info.OriginOffset.X + extra.X, info.OriginOffset.Y + extra.Y, info.OriginOffset.Z + extra.Z);

        // `C_BaseAnimating::InvalidateBoneCaches`, once a render frame (`cdll_client_int.cpp:2163`,
        // `c_baseanimating.cpp:3151-3154`): `g_iModelBoneCounter` is global, so the panel's entities rebuild their bones each
        // frame as the world's do (B917) — without it a jiggle bone, the one bone input that moves with time alone, is built
        // once. A panel paints once a frame.
        _clock.Advance();

        if (model.Sequence != -1)
        {
            model.FrameAdvance(FrameTime, viewport.State.CurTime);
        }

        FreeCamera camera = new()
        {
            Origin = (0f, 0f, 0f),
            Angles = (0f, 0f, 0f),
            FieldOfView = ScaleFovByWidthRatio(FieldOfView, widthRatio),
            NearZ = NearZ,
            FarZ = FarZ,
            Aspect = (float)Wide / Tall,
        };

        IReadOnlyList<LocalLight> locals = [];

        if (info.UseSpotlight)
        {
            // `LightDesc_t spotLight( vec3_origin + Vector( 0, 0, 200 ), Vector( 1, 1, 1 ), GetAbsOrigin() + Vector( 0, 0,
            // ( vecMaxs.z - vecMins.z ) * 0.75 ), 0.035, 0.873 )` (:655), through `InitSpot` (lightdesc.h:148).
            StudioBox bounds = model.Frames.RenderBoundsFor(model.Sequence);
            (float X, float Y, float Z) target = (origin.X, origin.Y, origin.Z + ((bounds.MaxZ - bounds.MinZ) * 0.75f));
            (float X, float Y, float Z) direction = (target.X, target.Y, target.Z - 200f);
            float length = MathF.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));

            direction = length > 0f ? (direction.X / length, direction.Y / length, direction.Z / length) : direction;
            locals = [new LocalLight(0f, 0f, 200f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, direction, MathF.Cos(0.035f), MathF.Cos(0.873f), 5f, Spot: true)];
        }

        StudioViewTarget viewTarget = ViewTarget;
        double curTime = viewport.State.CurTime;

        // The panel's entities are `C_BaseAnimating`s, whose jiggle bones step on `gpGlobals->realtime`
        // (`basemodelpanel.cpp:468`, `c_baseanimating.cpp:1586`) (B917): the HUD's animation clock, which the viewer's pause
        // holds, and the hold itself, which a frozen clock alone does not give a spring (D279, above Valve).
        bool held = viewport.State.AnimationHeld;

        if (held && !_jiggleHeld)
        {
            _jigglePauses++;
        }

        _jiggleHeld = held;
        PanelJiggle jiggle = new(viewport.State.RealTime, held, _jigglePauses);
        List<ModelInstance> drawn =
            [model.Draw(VguiMdlPanel.AngleMatrix3x4(info.AbsAngles, origin), null, locals, viewTarget, _mdlCache, curTime, FrameTime, jiggle)];

        foreach (PanelModel attached in model.Attached)
        {
            drawn.Add(attached.Draw(null, model.Entity, locals, viewTarget, _mdlCache, curTime, FrameTime, jiggle));
        }

        surface.Paint3D(
            left + (int)info.ViewportOffset.X, (int)info.ViewportOffset.Y, left + (int)info.ViewportOffset.X + Wide, (int)info.ViewportOffset.Y + Tall,
            camera.ToMatrix(), drawn);
    }

    /// <summary>`ScaleFOVByWidthRatio` (view.cpp): the 4:3 horizontal field of view widened for this aspect.</summary>
    /// <param name="fovDegrees">The 4:3 field of view.</param>
    /// <param name="ratio">The width ratio against 4:3.</param>
    /// <returns>Degrees.</returns>
    public static float ScaleFovByWidthRatio(float fovDegrees, float ratio)
    {
        float halfAngleRadians = fovDegrees * (0.5f * MathF.PI / 180f);
        float t = MathF.Tan(halfAngleRadians) * ratio;

        return 180f / MathF.PI * MathF.Atan(t) * 2f;
    }

    private int ScreenX()
    {
        int x = 0;

        for (VguiPanel? panel = this; panel is not null; panel = panel.Parent)
        {
            x += panel.X;
        }

        return x;
    }

    private AnimatingEntity NewEntity(PropModels.SkinnedModel model) => new(model.NewSkeleton(), _clock);

    /// <summary>Whether the viewer's pause held the panel's last paint (B917).</summary>
    private bool _jiggleHeld;

    /// <summary>How many of the viewer's pauses the panel has painted into: a held jiggle bone's new pause (D279 review 4).</summary>
    private int _jigglePauses;

    /// <summary>What a panel model's jiggle bones step on this paint (B917).</summary>
    /// <param name="RealTime">`gpGlobals->realtime`: the HUD's animation clock.</param>
    /// <param name="Held">Whether the viewer's pause holds it.</param>
    /// <param name="Pause">Which pause a held paint is in.</param>
    private readonly record struct PanelJiggle(double RealTime, bool Held, int Pause);

    private static float Float(KeyValuesTree tree, string name, float fallback) =>
        tree.Find(name)?.Value is { } value && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
            ? parsed
            : fallback;

    /// <summary>`CModelPanelModel` or an attached `C_BaseAnimating`: the client-side entity a panel draws.</summary>
    private sealed class PanelModel(string path, PropModels.ModelFrames frames, PropModels.SkinnedModel skinned, AnimatingEntity entity)
    {
        private float[]? _poseValues;

        public string Path { get; } = path;

        public PropModels.ModelFrames Frames { get; } = frames;

        public PropModels.SkinnedModel Skinned { get; } = skinned;

        public AnimatingEntity Entity { get; } = entity;

        public List<PanelModel> Attached { get; } = [];

        public int Sequence { get; set; }

        public float Cycle { get; set; }

        public float AnimTime { get; set; }

        public int Skin { get; set; }

        public int Body { get; set; }

        /// <summary>
        /// A <c>CModelPanelModel</c>, a C_BaseFlex (<c>basemodelpanel.h:23</c>); false for an attached model, a plain
        /// C_BaseAnimating whose <c>SetupWeights</c> is empty.
        /// </summary>
        public bool IsBaseFlex { get; init; } = true;

        private float[] PoseValues => _poseValues ??= DefaultPoses(Skinned);

        /// <summary>`SetPoseParameter( name, value )`: the first parameter of that name.</summary>
        public void SetPoseParameter(string name, float value)
        {
            for (int index = 0; index < Skinned.PoseParameters.Count; index++)
            {
                if (string.Equals(Skinned.PoseParameters[index].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    PoseValues[index] = StudioBlendGrid.Normalize(Skinned.PoseParameters[index], value);
                    return;
                }
            }
        }

        /// <summary>`C_BaseAnimating::FrameAdvance( flInterval )` (c_baseanimating.cpp:5464), playback rate 1.</summary>
        public void FrameAdvance(float interval, float curTime)
        {
            if (interval == 0f)
            {
                interval = curTime - AnimTime;

                if (interval <= 0.001f)
                {
                    return;
                }
            }

            if (AnimTime == 0f)
            {
                interval = 0f;
            }

            float cycle = Cycle + (interval * Skinned.BlendedCyclesPerSecond(Sequence, PoseValues));

            AnimTime = curTime;

            if (cycle < 0f || cycle >= 1f)
            {
                if (Skinned.Loops(Sequence))
                {
                    cycle -= (int)cycle;
                }
                else
                {
                    cycle = cycle < 0f ? 0f : 1f;
                }
            }

            Cycle = cycle;
        }

        /// <summary>`DrawModel( STUDIO_RENDER )`: posed at its cycle, or bone-merged onto <paramref name="follows"/>.</summary>
        /// <param name="modelToWorld">Its placement, or null to keep the last.</param>
        /// <param name="follows">The model it bone-merges onto, or null.</param>
        /// <param name="locals">The panel's lights.</param>
        /// <param name="viewTarget">The render context's view target.</param>
        /// <param name="cache">The cache that packed it, for its flexed mesh.</param>
        /// <param name="curTime">`gpGlobals->curtime`, for `RunFlexDelay`.</param>
        /// <param name="frameTime">`gpGlobals->frametime`, for `RunFlexDelay`.</param>
        /// <param name="jiggle">What its jiggle bones step on (B917).</param>
        public ModelInstance Draw(
            float[]? modelToWorld,
            AnimatingEntity? follows,
            IReadOnlyList<LocalLight> locals,
            StudioViewTarget viewTarget,
            IMdlCache cache,
            double curTime,
            double frameTime,
            PanelJiggle jiggle)
        {
            if (Entity.Pose is SkeletonPose pose)
            {
                // The ROOT model's bytes, as the world's (`EntityModels.Simulation.cs`, B293), assigned from an
                // already-nullable expression (B333).
                pose.JiggleSource = Skinned.Models.Count > 0
                    ? Skinned.Models[0]
                    : (ReadOnlyMemory<byte>?)null;
                pose.RealTime = jiggle.RealTime;
                pose.HoldsJiggle = jiggle.Held;
                pose.JigglePause = jiggle.Pause;
                pose.Sequence = Sequence;
                pose.PoseValues = PoseValues;

                if (modelToWorld is not null)
                {
                    pose.EntityTransform = modelToWorld;
                }

                pose.Cycle = Cycle;
            }

            Entity.Follows = follows;
            Entity.SetupBones(FullBoneMask, AnimTime);

            IReadOnlyDictionary<int, int>? skinSwap = null;

            if (Frames.SkinSwaps is { Count: > 0 } swaps)
            {
                skinSwap = swaps[Skin >= 0 && Skin < swaps.Count ? Skin : 0];
            }

            // The mesh flexed by the weights it draws with, as a world model's is (B779), and a C_BaseFlex's delayed weights.
            (float[]? flex, FlexSlots? flexRange) = _meshFlex.For(cache, Path, Frames, DrawnWeights, DelayedWeights(curTime, frameTime));

            return new ModelInstance(
                Path,
                Identity4x4,
                Grey,
                null,
                Bones: VguiMdlPanel.Skinned(Skinned.Bones, Entity.Bones),
                SkinSwap: skinSwap,
                BodyParts: Frames.BodyParts,
                Body: Body,
                Locals: locals,
                Face: Face(viewTarget),
                Flex: flex,
                FlexRange: flexRange);
        }

        /// <summary>
        /// The descriptor weights it draws with, computed once (its model never changes): a C_BaseFlex nothing drives runs
        /// its rules at each controller's minimum (`c_baseflex.cpp:1220-1222` with `m_flexWeight` zero), as the world's does
        /// (`EntityModelSet.FaceShading`); a C_BaseAnimating draws with `LockFlexWeights`' zeros (studiorender
        /// 0x1800584b0, B513): every descriptor 0. So does a C_BaseFlex whose model has no controllers:
        /// `SetupGlobalWeights` zeroes the weights and returns false before any rule runs (`c_baseflex.cpp:1198-1207`,
        /// `:1152-1155`).
        /// </summary>
        private float[] DrawnWeights => _restingWeights ??= IsBaseFlex && Frames.Flex.Controllers.Count > 0
            ? FaceFlex.Rules(Frames.Flex, StudioFlexRules.Resting(Frames.Flex))
            : new float[Frames.Flex.Descriptors.Count];

        /// <summary>
        /// A C_BaseFlex's delayed weights this draw (B779 review 1 item 7), or null for a draw that hands none.
        /// `UsesFlexDelayedWeights` is true for a C_BaseFlex with `flex_smooth` on (`c_baseflex.cpp:1123-1126`; on, as the
        /// world's faces take it), and `SetupLocalWeights` then runs `RunFlexDelay` into `m_flFlexDelayedWeight` and hands
        /// those to the mesh (`:1308-1311`): zeroed when the model is set (`:203-213`), they rise toward the weights over the
        /// first frames. Without controllers `SetupLocalWeights` never runs and `SetupGlobalWeights` zeroes them
        /// (`:1202-1205`) — the weights' own zeros. A plain C_BaseAnimating hands none.
        /// </summary>
        private float[]? DelayedWeights(double curTime, double frameTime)
        {
            if (!IsBaseFlex || Frames.Flex.Controllers.Count == 0)
            {
                return null;
            }

            float[] weights = DrawnWeights;
            _flexDelayed ??= new float[weights.Length];
            FaceFlex.Delay(weights, _flexDelayed, ref _flexDelayTime, curTime, frameTime);
            return _flexDelayed;
        }

        /// <summary>`m_flFlexDelayedWeight`.</summary>
        private float[]? _flexDelayed;

        /// <summary>`m_flFlexDelayTime`: written only by `RunFlexDelay` (`c_baseflex.cpp:1310`), zero before.</summary>
        private double _flexDelayTime;

        private readonly PanelMeshFlex _meshFlex = new();

        /// <summary>
        /// The eyes of a <c>CModelPanelModel</c>, a C_BaseFlex (<c>basemodelpanel.h:23</c>) (B725): its <c>m_viewtarget</c> is
        /// never set, (0, 0, 0) — only a debug build zeroes it (<c>c_baseflex.cpp:129-131</c>) — clamped by
        /// <c>SetViewTarget</c> in its <c>eyes</c> attachment's frame, its eye controllers at their minimum (nothing networks
        /// or drives them). A model without controllers never reaches <c>SetViewTarget</c> and reads the render context's last target (B725 5d).
        ///
        /// Written into this model's own <see cref="StudioFace"/>, one per panel model: the HUD paints, then the frame draws
        /// what it painted, before the next paint.
        /// </summary>
        private StudioFace? Face(StudioViewTarget shared)
        {
            // **The render context's one view target** (B725 5d): set where the model has controllers (its `SetViewTarget`,
            // its own target clamped), and read by its eyes either way — so without controllers they take the last one set.
            if (IsBaseFlex && Frames.Flex.Controllers.Count > 0)
            {
                shared.Target = StudioEyes.ClampedTarget(
                    (0f, 0f, 0f),
                    Frames,
                    Entity.Bones,
                    StudioEyes.RestingController(Frames, "eyes_updown"),
                    StudioEyes.RestingController(Frames, "eyes_rightleft"));
            }

            // The mouth (B725 5f): a C_BaseFlex nothing drives draws its rules at each controller's minimum
            // (`c_baseflex.cpp:1220-1222` with `m_flexWeight` zero), as the world's does (`EntityModelSet.FaceShading`).
            bool mouthed = Frames is { HasTeeth: true, Mouths.Count: > 0 } && Frames.Mouths[0].Bone >= 0
                && Frames.Mouths[0].Bone < Entity.Bones.Count;

            if (Frames.Eyeballs.Count == 0 && !mouthed)
            {
                return null;
            }

            if (_face is null || _face.Eyes.Length != Frames.Eyeballs.Count)
            {
                _face = new StudioFace(new EyeShading[Frames.Eyeballs.Count]);
            }

            StudioEyes.FillEyes(_face, Frames, Entity.Bones, shared.Target);

            _face.Mouth = mouthed
                ? StudioEyes.Mouth(Frames.Mouths[0], Entity.Bones.Bone(Frames.Mouths[0].Bone), DrawnWeights)
                : null;

            return _face;
        }

        /// <summary>What <see cref="Face"/> writes, kept (B725 review).</summary>
        private StudioFace? _face;

        /// <summary>What <see cref="DrawnWeights"/> computed.</summary>
        private float[]? _restingWeights;

        private static float[] DefaultPoses(PropModels.SkinnedModel model)
        {
            float[] values = new float[model.PoseParameters.Count];

            for (int index = 0; index < values.Length; index++)
            {
                values[index] = StudioBlendGrid.Normalize(model.PoseParameters[index], 0f);
            }

            return values;
        }
    }
}

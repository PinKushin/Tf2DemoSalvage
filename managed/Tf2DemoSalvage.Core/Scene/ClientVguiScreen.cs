using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_VGuiScreen` (`c_vguiscreen.cpp`) as a dispenser's gauge, `CDispenserControlPanel` (`c_obj_dispenser.cpp:330-372`), B1315.</summary>
/// <remarks>
/// <code>
/// SpawnControlPanels  one at each controlpanelN_ll of the building, as wide and tall as its _ur is away; for teammates alone        (tf_obj.cpp:460-556)
/// DrawModel           active;  a local player, of the owner's team where it is for teammates and he is of any;  not from behind     (c_vguiscreen.cpp:541-573)
/// ComputeEdges        lower left at the attachment, its x axis along the width, its y axis up the height                            (:432-444)
/// OnTickActive        the metal over 400 → the needle's place                                                                        (c_obj_dispenser.cpp:351-361)
/// RotatingProgressBar every 30 ms toward -85 + 170 × place degrees by 2.4;  from -85 when made                                       (RotatingProgressBar.cpp:80-160)
/// </code>
/// *Interpolated*: which panel it is goes by the building's team, as the server chooses it, and not by the name it sends (`m_nPanelName`); and the
/// needle's figures are TF2's `scripts/screens/obj_dispenser_*.res`, here in code, so a HUD's own of that name is not read; and the needle's 30 ms are the
/// game's, where vgui's are the wall clock's, so that a seek has it where playing would.
/// **And as the face of a spy's watch** (B1318), on the view model in his other hand (`VGUI_SCREEN_ATTACHED_TO_VIEWMODEL`):
/// <code>
/// GetControlPanelInfo which face, by the watch's view model                                                                         (tf_weapon_invis.cpp:351-370)
/// OnTick              the cloak meter over 100;  a pocket watch's green at 100, red below 40, or else yellow                         (vgui_pda_panel.cpp:202-292)
/// GetRenderGroup      drawn with the view models                                                                                    (c_vguiscreen.cpp:213-219)
/// </code>
/// The disguise kit and the engineer's tools have a screen of no name (`GetPanelName`, `tf_weapon_pda.h`), which draws nothing. *Not built*: a map's own
/// `vgui_screen`, which no map at hand has.
/// </remarks>
public sealed class ClientVguiScreen
{
    /// <summary>The faces of the watches, in the order `GetControlPanelInfo` asks.</summary>
    public enum Face
    {
        /// <summary>`pda_panel_spy_invis_pocket`, the Dead Ringer's.</summary>
        Pocket,

        /// <summary>`pda_panel_spy_invis_pocket_ttg`, the Enthusiast's Timepiece's.</summary>
        Timepiece,

        /// <summary>`pda_panel_spy_invis_pocket_hm`, the Quackenbirdt's.</summary>
        Quackenbirdt,

        /// <summary>`pda_panel_spy_invis`: a row of bars.</summary>
        Bars,
    }

    /// <summary>The weapon a watch is.</summary>
    private const string WatchClass = "CTFWeaponInvis";

    /// <summary>The server class.</summary>
    public const string ClassName = "CVGuiScreen";

    internal const string Table = "DT_VGuiScreen";

    /// <summary>`VGUI_SCREEN_ACTIVE`, `VGUI_SCREEN_VISIBLE_TO_TEAMMATES`, `VGUI_SCREEN_ATTACHED_TO_VIEWMODEL` (`shareddefs.h:547-549`).</summary>
    private const int Active = 1, ToTeammates = 2, OnViewModel = 4;

    /// <summary>`start_degrees` and `end_degrees`, and `approach_speed`, 80 a second, in one tick of 0.03 seconds.</summary>
    private const float Start = -85f, End = 85f, Turn = 2.4f, TickSeconds = 0.03f;

    /// <summary>`DISPENSER_MAX_METAL_AMMO`.</summary>
    private const float MostMetal = 400f;

    private int _flags;
    private float _next;
    private float _wanted = Start;

    /// <summary>`m_flWidth` and `m_flHeight`, in units.</summary>
    public (float Width, float Height) Size { get; private set; }

    /// <summary>`m_nAttachmentIndex`: the attachment of what it is on where its lower left corner is, from 1.</summary>
    public int Attachment { get; private set; }

    /// <summary>`m_flLastAngle`: the needle's, in degrees to the right.</summary>
    public float Needle { get; private set; } = Start;

    /// <summary>What it is on, by entity; null for nothing it is drawn for.</summary>
    public int? On { get; private set; }

    /// <summary>Whether it is a RED building's, or else a BLU one's.</summary>
    public bool Red { get; private set; }

    /// <summary>The face it is of the watch it is on; null on a building.</summary>
    public Face? Watch { get; private set; }

    /// <summary>`GetSpyCloakMeter()` of whose watch it is, 0 to 100.</summary>
    public float Cloak { get; private set; }

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        _flags = Integer("m_fScreenFlags");
        Attachment = Integer("m_nAttachmentIndex");
        Size = (state.Number($"{Table}.m_flWidth") ?? 0f, state.Number($"{Table}.m_flHeight") ?? 0f);

        int Integer(string name) => state.Integer($"{Table}.{name}") ?? 0;
    }

    /// <summary>`CObjectControlPanel::OnTick` and the needle's, and whether `DrawModel` draws it for the local player.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="screen">Its entity.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Think(ClientEntityList list, ClientEntity screen, float curtime)
    {
        ClientEntity? building = screen.MoveParent;
        bool held = (_flags & OnViewModel) != 0;

        Watch = held && building is { IsViewModel: true, ViewModelWeapon: { } weapon } &&
            string.Equals(list.Get(weapon)?.ClassName, WatchClass, StringComparison.Ordinal)
            ? FaceOf(building.ModelPath ?? string.Empty)
            : null;

        bool shown = (held ? Watch is not null : building?.Dispenser is not null) && (_flags & Active) != 0 && !screen.IsDormant && !building!.IsDormant &&
            (screen.Effects & ClientEntity.NoDrawEffect) == 0 &&
            ((_flags & ToTeammates) == 0 || (list.Get(list.LocalPlayer) is { } local && (local.Team <= 0 || local.Team == building.Team)));

        On = shown ? building!.Index : null;
        Red = building?.Team == SceneTeams.Red;

        if (Watch is not null)
        {
            // A spy the client no longer hears of leaves it where it was.
            if (building?.ViewModelOwner is { } spy && list.Get(spy) is { IsDormant: false } owner)
            {
                Cloak = owner.CloakMeter;
            }

            return;
        }

        // Out of sight it goes on to the metal last sent.
        if (building?.Dispenser is { } dispenser)
        {
            _wanted = Start + (dispenser.Metal / MostMetal * (End - Start));
        }

        // One tick a frame at the most, as `ivgui` runs a signal that is due.
        if (curtime < _next && curtime >= _next - (2f * TickSeconds))
        {
            return;
        }

        // Half a millisecond short, so that two frames of 0.015 are a tick.
        _next = curtime + TickSeconds - 0.0005f;
        Needle += Math.Clamp(_wanted - Needle, -Turn, Turn);
    }

    /// <summary>`CTFWeaponInvis::GetControlPanelInfo` (`tf_weapon_invis.cpp:351-370`).</summary>
    private static Face FaceOf(string model)
    {
        if (model.Contains("pocket", StringComparison.OrdinalIgnoreCase))
        {
            return Face.Pocket;
        }

        if (model.Contains("ttg_watch_spy", StringComparison.OrdinalIgnoreCase))
        {
            return Face.Timepiece;
        }

        return model.Contains("hm_watch", StringComparison.OrdinalIgnoreCase) ? Face.Quackenbirdt : Face.Bars;
    }
}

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
/// *Not built*: the panels on a view model, a spy's watch and his kit (`VGUI_SCREEN_ATTACHED_TO_VIEWMODEL`), and a map's own `vgui_screen`.
/// </remarks>
public sealed class ClientVguiScreen
{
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
        bool shown = building?.Dispenser is not null && (_flags & (Active | OnViewModel)) == Active && !screen.IsDormant && !building.IsDormant &&
            (screen.Effects & ClientEntity.NoDrawEffect) == 0 && list.Get(list.LocalPlayer) is { } local &&
            ((_flags & ToTeammates) == 0 || local.Team <= 0 || local.Team == building.Team);

        On = shown ? building!.Index : null;
        Red = building?.Team == SceneTeams.Red;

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
}

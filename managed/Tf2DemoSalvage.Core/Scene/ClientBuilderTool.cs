using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Which `CHudBaseBuildMenu`s have `m_bBuilderEquipped` (tf_hud_base_build_menu.h:63).</summary>
[Flags]
public enum BuilderMenus
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>`CHudMenuEngyBuild`.</summary>
    Build = 1,

    /// <summary>`CHudMenuEngyDestroy`.</summary>
    Destroy = 2,

    /// <summary>`CHudMenuSpyDisguise`.</summary>
    Disguise = 4,
}

/// <summary>`CTFWeaponPDA` on the client (tf_weapon_pda.cpp:156-196): the tool that opens its menu as the recorder takes it into his hand, B1309.</summary>
/// <remarks>
/// It opens only by its state going from carried to active, so a recording that begins with the tool in hand has no menu until he takes it out again; *seen* in
/// TF2. And **anybody's tool that is deleted closes it** (:186), whose menu it is or not.
/// </remarks>
public sealed class ClientBuilderTool
{
    /// <summary>`WEAPON_IS_CARRIED_BY_PLAYER` and `WEAPON_IS_ACTIVE` (shareddefs.h).</summary>
    private const int Carried = 1, Active = 2;

    private readonly BuilderMenus _menu;

    /// <summary>`m_iOldState`.</summary>
    private int _oldState;

    private ClientBuilderTool(BuilderMenus menu) => _menu = menu;

    /// <summary>`GetBuildMenu()` (:213, :234, :254).</summary>
    /// <param name="className">The server class.</param>
    /// <returns>The tool, or null for another weapon.</returns>
    internal static ClientBuilderTool? For(string? className) => className switch
    {
        "CTFWeaponPDA_Engineer_Build" => new ClientBuilderTool(BuilderMenus.Build),
        "CTFWeaponPDA_Engineer_Destroy" => new ClientBuilderTool(BuilderMenus.Destroy),
        "CTFWeaponPDA_Spy" => new ClientBuilderTool(BuilderMenus.Disguise),
        _ => null,
    };

    /// <summary>`OnDataChanged` (:157), before its base's, which keeps the state (c_basecombatweapon.cpp:171).</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="tool">The tool.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity tool)
    {
        int state = tool.Weapon.State;

        if (state != _oldState && tool.WeaponOwner == list.LocalPlayer)
        {
            if (_oldState == Active)
            {
                list.BuilderMenus &= ~_menu;
            }
            else if (state == Active && _oldState == Carried)
            {
                list.BuilderMenus |= _menu;
            }
        }

        _oldState = state;
    }

    /// <summary>`UpdateOnRemove` (:186).</summary>
    /// <param name="list">The client's entities.</param>
    internal void Removed(ClientEntityList list) => list.BuilderMenus &= ~_menu;
}

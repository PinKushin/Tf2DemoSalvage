# 120. The sniper's scope is two HUD elements and a field of view below zero (2026-12-24)

**Why this was read.** A zoomed sniper had no scope here (B998). The scope is not a post-process: it is a HUD panel whose
material warps the frame behind it. **Evidence class:** read from published source where a line is cited, *observed* where a
picture settled it.

## What draws it

`CHudScope` paints one texture four times, a quarter each, and fills the rest of the screen black (`tf_hud_scope.cpp`).
Its material is a world shader, `Refract`, on a panel: `Paint` first asks for a copy of the frame (`:398`). The four
quarters are mirrored by a `TextureTransform` proxy on `$bumptransform`, not by their coordinates. `CHudScopeCharge` is a
strip behind a window: the proxy `SniperRifleCharge` moves the window down the texture (`tf_weapon_sniperrifle.cpp:1317-1373`),
and an empty charge puts it past the texture's end, which is drawn only because the texture repeats.

## Three beliefs that were wrong

- **"The shaders are right, so the scope is."** Every test was green while the quarters were not mirrored and the strip was
  clamped away. The picture beside TF2's showed both at once.
- **"A charge is sent to its owner alone, so a watched player's strip is empty."** `SendProxy_SendLocalWeaponDataTable`
  (`:69`) binds a player's client. A SourceTV recording holds every rifle's, and TF2 draws it.
- **"TF2 hides a watched sniper's rifle and we do not."** `ShouldDrawViewModel` asks the local player only
  (`clientmode_tf.cpp:584-599`), so nothing hides a watched player's rifle, and yet TF2 shows none. The view model's field of
  view follows the zoom: `54 - ( 75 - 20 )` is -1 (`view.cpp:725-729`), a camera that sees nothing. With `demo_fov_override 90`
  the view does not zoom, and TF2 draws the rifle across the scope as ours does. The two pictures disagreed because the two
  programs were set differently.

# 121. A texture brings its own sampler (2026-12-24)

**Why this was read.** Two reviewers of the sniper scope (B998) asked why the scope's tint clamps and a refracting model's does
not. The answer was that nothing in the world's renderer asked the file (B1003). **Evidence class:** read from the shipped
`materialsystem.dll` and `vguimatsurface.dll`, and from `vtf.h` for the flags' names.

## The rule

Source has no sampler states in its shaders. Each time a texture is bound, `CTexture::SetFilteringAndClampingMode`
(`materialsystem.dll` `0x18003ef90`) sets them from the file's own flags (`vtf.h:35-64`):

- **Edges**: `BORDER` is a border both ways; else `CLAMPS` and `CLAMPT` each clamp their own direction; else it repeats.
- **Filter** (`0x18003ee10`), the first that holds: `POINTSAMPLE` is nearest; `NOMIP` is linear on the top level; everything else is
  anisotropic at 16 when `mat_forceaniso` is above 1, whatever `TRILINEAR` and `ANISOTROPIC` say.

That function reads the texture alone, no material and no shader. One table serves the world, sprites, reflection cubes, the blob
shadow, the sky, the war paint compositor and the HUD. A glyph page is made in code, with flags `0x40b0d` (`vguimatsurface.dll` `0x180005630`): nearest, clamped, no mips.

## What was believed

- **"A light warp clamps, it is a ramp."** Its file decides, and some do not clamp.
- **"The cable's normal map does not round it."** B478 predicted a profile across the strip and measured a ratio of 1. The
  prediction was right and the sampler was wrong: without anisotropy a strip eight pixels wide and very long reads a mip too small
  to hold the profile.
- **"None of the rest is a file's."** Said of the reflection cubes while fixing this. They are files, and 765 of the 30,821 in the
  stock maps' pakfiles say `NOMIP` (*exploratory count, no record kept*).

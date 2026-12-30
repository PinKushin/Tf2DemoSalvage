# A far fence keeps its wire

B1256, 2026-12-29. At the end of `cp_dustbowl`'s yard TF2 has a door of dense wire. The viewer had its frame and a few lines. Near by the two were equal.

*Measured first*: the wire is `door_grate001_metalgrate`, 256 by 256, cut at an alpha of 0.37, which is 94 of 255. At that door the geometry asks for mip level 4.66. Levels 4 and 5 hold 86 to 97 and 92 everywhere: the wire has been averaged away, and nearly nothing passes the cut. So by the book the viewer was right, and TF2 had no business drawing a wire there.

**Three wrong turns**, each killed by one observation:

- *A driver setting for TF2 alone.* The NVIDIA profiles on this PC have no entry for `tf_win64.exe`, and Vulkan has the wire too.
- *Anisotropic filtering.* `mat_forceaniso 1` changed the rest of the picture and not the grate.
- *A bias on every texture.* Fine detail elsewhere in the same stills is as strong in both (median 1.00 of 257 tiles).

*What settled where to look*: the grate was drawn on paper, pixel by pixel, from the map's own place for the door, and compared with TF2's still at every level and cut. Levels 3, 3.5 and 3.66 fit alike, with a correlation of 0.79 to 0.81; any level past 4, or a lower cut, 0.36 at best. "One level sharper" was the first reading of that. The
right one is in the word *alike*: what fits is every level with some of 32 by 32 in it.

*Read in `materialsystem.dll`* of 2026-12-16 (`0x1800381d0`), closed code that every texture goes through, files, cubes, procedural ones and render targets:

- the size is cut first, by the file's own `LOD` resource, then the material's limit, then `mat_picmip`, then the card's;
- then the levels are counted: one, and one more for each halving **while the smaller side is over 32**. 1024 by 64 has two, 512 by 32 one;
- `TEXTUREFLAGS_ALL_MIPS` (0x400) gives the whole chain, `NOMIP` (0x100) one level, and the launch option `-forceallmips` the whole chain to every texture;
- a cube (`ENVMAP`, 0x4000) has one level on a card that cannot mip a cube, which no card of today is;
- a texture that streams its large levels in (`TEXTUREFLAGS_STREAMABLE_COARSE`, `vtf.h:80`, and not its fine half) starts up to three levels down, while both sides are 5 or more. What it comes to at rest was *not read*, so the viewer has none of it.

**A fourth wrong turn, on the war paints**: the compositor asks for its finished texture with 0x100012 (finding 111 §3.8), neither `ALL_MIPS` nor `NOMIP`, so it was made to end at 32 as well. What makes the texture adds to those flags (`CompleteAsyncRead`, `0x1800541d0`): `ALL_MIPS` where it has any mip, and 0x240000. So a war paint has its
whole chain. The flags a caller passes are not the flags a texture has.

The flag is in the SDK's `vtf.h:45` with nothing said of it. 94 of the 34,971 textures of TF2's own files have it; 21,861 are over 32 and do not.

**Why Valve would want it** is *interpolated*: a level of a few texels saves nothing, and an average of a whole texture is what makes far wire, leaves and stripes go.

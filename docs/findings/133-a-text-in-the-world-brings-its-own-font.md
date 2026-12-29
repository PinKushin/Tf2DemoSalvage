# A text in the world brings its own font

B1201, 2026-12-29. `point_worldtext` puts a line of text in the air. No map of TF2's own shows one; community maps and server scripts do.

*Read in published source* (`c_point_worldtext.cpp`). Every other text of the game is asked of the window system, which draws letters from a font file. This one knows nothing of that. The client's own source holds five tables of 95 letters, each
with its place on a picture of the font, and thirteen materials choose among the five pictures. The picture's alpha is how far a texel is from the letter's edge, so the letter is as sharp near as far, and its outline and shadow come from the same number.

Three things in it look like slips, and are kept:

- **The first line's height is not scaled.** The box counts 64 or 128 units for it, the font's size in texels, whatever the text's. Later lines are scaled.
- **The box goes the wrong way.** A text of its own direction has its box from the origin UP by the height, while its lines go down. Look at the lower lines alone and TF2 leaves the whole text out.
- **A letter is a byte, and a byte has a sign.** `(unsigned)( nChar ) - 32` makes anything past the `~` a huge number, held to the table's last: an accented letter, two bytes, is `~~`.

*Measured* beside TF2 on a recording made for it: over twelve of the thirteen fonts, less than 0.1% of the pixels differ by more than 24 of 255. `docs/RISKS.md`, B1201, has the rest.

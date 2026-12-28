# Game audio — what a demo asks for, and what the game ships

Written 2026-08-22, at the start of the work. Nothing is played yet; this is what was measured
before writing a decoder, and two of the three measurements changed the plan.

## The decode side was already done

`svc_Sounds` decodes to `DecodedSound`, `SoundNames` maps an index to the precached name, and
`GameArchives.Read` opens any path in the user's VPKs. Every consumer of a decoded sound is a text
writer — trace, JSON, scan — so nothing plays. That is the expected state rather than a defect: the
parser was taken to a byte-identical round trip before the viewer existed, so decoded-and-not-yet-
used is the shape of the whole repository.

## A precached sound name is not always a path

*(evidence class: read from published source, then measured on the corpus)*

`public/soundchars.h` declares ten characters that may lead a name, and `PSkipSoundChars` skips
them before the remainder is opened:

```c
#define CHAR_STREAM        '*'   #define CHAR_USERVOX      '?'
#define CHAR_SENTENCE      '!'   #define CHAR_DRYMIX       '#'
#define CHAR_DOPPLER       '>'   #define CHAR_DIRECTIONAL  '<'
#define CHAR_DISTVARIANT   '^'   #define CHAR_OMNI         '@'
#define CHAR_SPATIALSTEREO ')'   #define CHAR_FAST_PITCH   '}'
```

So `archives.Read("sound/" + name)` returns null for any name carrying one, and the sound is
**silent** — indistinguishable from one not yet implemented, on a feature whose entire output is
sound.

**Measured across the ten committed demos** (`SoundCharProbe`): 34,436 precached names, **1,971 —
5.7% — carrying a prefix**. `)` 1783, `#` 122, `>` 60, `*` 28, `^` 3. About one sound in eighteen.

Two details worth keeping:

- **The characters are instructions, not noise.** `*` streams rather than loading whole, `#` takes
  the sound out of the DSP chain, `)` spatialises a stereo file. Stripping them keeps the path and
  loses the behaviour, which is the half-fix that looks complete.
- **Valve's comment and Valve's code disagree, and the code wins.** The comment says "as one of 1st
  2 chars"; `PSkipSoundChars` loops with no limit. Transcribed from the loop.

## MP3 is the majority format, and measuring one archive says the opposite

*(evidence class: measured on the shipped game)*

`public/tier2/riff.h` publishes the format codes — PCM 1, ADPCM 2, Xbox ADPCM 0x69, XMA 0x165 — and
Valve's own `VDAT` chunk. Which of them matter is a question about the shipped data.

`SoundFormatProbe`, over `tf2_sound_misc` alone — 3,230 entries:

| extension | count |
|---|---:|
| `.wav` | 2,757 |
| `.mp3` | 472 |

Which reads as "WAV is 85% of it, MP3 is a corner". **Over both sound archives — 15,958 entries —
it inverts:**

| extension | count | share |
|---|---:|---:|
| `.mp3` | **13,140** | 82% |
| `.wav` | 2,817 | 18% |
| `.midi` | 1 | |

The difference is `tf2_sound_vo_english`, which is voice lines and is almost entirely MP3. **So an
MP3 decoder is not an optional extra, it is most of the files** — and measuring the archive whose
name sounds general would have got that backwards.

**One qualification, stated so the number is not over-read:** this is a count of FILES, not of
sounds played. A match fires far more weapon and footstep effects than voice lines, so by playback
frequency the WAVs likely dominate. Both are needed; neither is a corner.

Of the WAVs, **2,815 of 2,817 are plain PCM** and two are ADPCM. So the WAV reader is a RIFF walk
and a copy, and ADPCM can be left until something asks for it — provided it is *reported* rather
than silently skipped. **Something did** (2026-12-28, B1204): one of the two is what a stunned player hears, and it had been
silent since. A refusal in a log is a report nobody reads. Ten more are in Half-Life 2's archives, which TF2 reads too. The
engine's own unpacking is Microsoft's, to the bit (`MsAdpcm`).

## The mixer is closed, and the string map is most of a specification

*(evidence class: read from a decompilation — partial)*

`snd_dma.cpp` and `SND_Spatialize` are not published. What `engine.dll` gives up cheaply is the
cvar name table, which names the model:

```
snd_front_headphone_position       snd_rear_headphone_position
snd_front_stereo_speaker_position  snd_rear_stereo_speaker_position
snd_front_surround_speaker_position snd_rear_surround_speaker_position
snd_headphone_pan_exponent         snd_headphone_pan_radial_weight
snd_stereo_speaker_pan_exponent    snd_stereo_speaker_pan_radial_weight
snd_surround_speaker_pan_exponent  snd_surround_speaker_pan_radial_weight
snd_rear_speaker_scale             snd_obscured_gain_dB
dsp_dist_min  dsp_dist_max  dsp_mix_min  dsp_mix_max  dsp_db_min  dsp_db_mixdrop
```

So the panning is a **speaker position plus an exponent plus a radial weight, per output
configuration** — headphones, stereo speakers, surround each with their own three. That is a lot of
shape recovered without decompiling a single function.

**What is NOT yet recovered: the function bodies.** The addresses are found — nine use sites in
`.text` — but Ghidra has not defined functions there, so nothing decompiled. Two instrument notes
for whoever continues:

- **Ghidra's reference table is empty for these strings** even though the program is analysed
  (11,170 functions, 11,960 symbols). `getReferenceCountTo` returns 0 for every one. The byte scan
  for the little-endian address constant found all nine, which is exactly what
  `docs/memory/nothing-is-closed.md#binaries-answer-what-the-sdk-cannot` already says to do.
- The next step is defining functions at those sites — the analysis covers 11,170 functions and not
  these — then decompiling.

Related: `docs/DECISIONS.md` D51 for why the mixing is ours and the output device is a sink.

## The WAV reader, and the one file that proved it too strict

*(evidence class: measured on the shipped game)*

`RiffWave` walks the chunks — it does not take the format at offset 20, because Valve ships its own
`VDAT` and `PADD` chunks and a sample rate read out of one of those plays the sound at the wrong
speed rather than failing. Odd-sized chunks carry a pad byte the size does not count, so skipping
exactly `size` lands one byte early on everything after it.

**Then it was run over all 2,757 shipped WAVs, and refused one.**

`sound/player/taunt_eng_swoosh.wav` carries a valid `fmt ` at offset 12 and a valid `data` at 36 —
100,924 bytes of audio, already read correctly — followed by `LIST`, `bext`, and an `FLLR` filler
chunk. After `FLLR` the ids read as `filr`, then `ilrl`, then four zero bytes: an authoring tool's
padding that nothing is meant to walk.

The reader returned null for the whole file. **It threw away audio it had already parsed**, because
of bytes past the end of everything it needed.

The fix is one word — `break` rather than `return null` — and the rule behind it is worth stating:
**a malformed chunk stops the walk; it does not condemn the file.** The engine reads `fmt ` and
`data` and does not care what trails them. A file whose damage lands *before* both chunks still
yields null, which is what the hostile-length test asserts, so the strictness that matters is
retained.

**Found by running against real data, not by thinking about it.** Ten hand-written fixtures all
passed; the file that mattered was the 2,757th real one. That is
`docs/memory/output-level-assertion-or-it-is-not-done.md` and `decode-must-be-total.md` arriving
together — a majority is not the standard, because the engine opens every one of these.

Sample rates across the 2,757: 44,100 for 2,449 of them, 22,050 for 302, 11,025 for four, and a
single file at 48,000. So a mixer has to resample, and the common case is a 44.1 kHz source.

## The attenuation parameters, recovered — the curve itself, not yet

*(evidence class: read from a decompilation, partial)*

The six cvars that parameterise Source's distance attenuation are all present in the live engine and
registered together in one block, `1032c490`–`1032c4dc`:

```
snd_refdist   snd_refdb   snd_foliage_db_loss   snd_gain   snd_gain_max   snd_gain_min
```

Their **defaults** were read straight out of the binary rather than from a decompiled function — the
compiler pools the literals, so each default sits beside its name in `.rdata`:

```
3320972  "36"            <- default
3320976  "snd_refdist"
3320988  "60"            <- default
3320992  "snd_refdb"
3321008  "snd_foliage_db_loss"
```

**`snd_refdist` = 36, `snd_refdb` = 60.** A reference distance and a reference level in dB, which
together are what a soundlevel is measured against.

**The formula is still missing, and this is the honest state of it.** The six use sites are all
inside one contiguous block at `1004249b`–`1004258b`, spaced exactly `0x30` apart — that is the
ConVar *registration*, a static initialiser, not the code that reads them. Ghidra has defined no
function there and the region is not disassembled, so nothing came out.

Two instrument notes for whoever finishes it:

- **Ghidra's reference table is empty for these strings** even though the program is analysed —
  11,170 functions, 11,960 symbols, and `getReferenceCountTo` returns 0 for every one. The byte
  scan for the little-endian address constant found all six, which is what
  `docs/memory/nothing-is-closed.md#binaries-answer-what-the-sdk-cannot` already prescribes.
- The next step is not another scan. It is finding the function that reads the ConVar OBJECTS —
  reached from the object, not from the name string — which means defining functions in that region
  first.

**Do not guess the curve from the parameter names.** Several plausible dB falloff formulas fit
"reference distance 36, reference level 60", they disagree by several dB at ordinary ranges, and a
wrong one is a plausible mix rather than an audible error.

## The MP3s are voice, not music — and the first cut of my own measurement was wrong

*(evidence class: measured on the shipped game)*

13,140 of 15,958 sound files are MP3, and "we need an MP3 decoder" was too coarse to act on. The
owner's question was the right one: *"see what files those mp3s actually are, because we dont need
the main menu music and stuff like that, we only need sounds which you hear in game"*.

| folder | files | size | heard in an ordinary demo? |
|---|---:|---:|---|
| `sound/vo` | **4,447** | 167 MB | **yes** — class responses and announcer |
| `sound/vo/mvm/*` | ~4,041 | 79 MB | only in an MvM demo |
| `sound/vo/compmode` | 926 | 42 MB | competitive mode |
| `sound/vo/halloween_*` | ~1,200 | 94 MB | event maps only |
| `sound/vo/taunts/*` | ~1,300 | 30 MB | **yes** |
| `sound/ambient_mp3/*` | ~250 | 30 MB | event and MvM map ambience |
| `sound/ui/holiday` | 4 | 7 MB | the only UI audio at all |

**There is essentially no menu music to skip.** The split is voice against everything else, and
voice is heard in game — so an MP3 decoder is needed. What the breakdown does say is that roughly
40% of the MP3s (MvM, Halloween, contract VO) belong to content a competitive or pub demo never
touches, and that this is a *runtime* saving rather than a shipping one: nothing is bundled, and a
file is only ever decoded when a demo names it.

**The first run of this probe reported MvM as the largest category, and that was an instrument
bug.** It keyed on the first three path segments, so for `sound/vo/announcer_am_lastmanalive01.mp3`
the third segment is the FILENAME — the largest population split into thousands of singletons and
disappeared from the list entirely, while the deeply-nested MvM folders survived intact and looked
dominant. Keying on the directory inverted the answer.

Same shape as every other instrument fault recorded here: the number was real, and it was a number
about the grouping rather than about the game.

## TF2's MP3s are ordinary, which decides where "control" actually lives

*(evidence class: measured on the shipped game)*

Before choosing between a library and a hand-rolled or OS decoder, the question worth answering is
whether Valve ships anything unusual. `Mp3HeaderProbe`, over 3,000 files from both sound archives:

| | count |
|---|---:|
| MPEG-1 Layer III | 2,991 |
| MPEG-2 Layer III | 9 |
| 44,100 Hz | 2,991 |
| 22,050 Hz | 9 |
| mono | 2,745 |
| stereo | 205 |
| joint stereo | 50 |
| carrying ID3v2 tags | 2,273 |
| **no frame sync found** | **0** |

**Plain, mostly-mono MPEG-1 Layer III at 44.1 kHz with ID3 tags** — files any player opens, authored
with ordinary tools. No custom container, no free-format frames, no odd rates.

**So there is no Valve-shaped behaviour in the MP3 layer to keep control of.** Everything Valve does
that this project cares about happens AFTER decode — attenuation, spatialisation, pitch, DSP, the
soundlevel scale — and all of that is in the mixer, which is ours by D51. The codec's whole job is
bytes to PCM frames, against a standard frozen in 1993.

That also makes a dormant library a smaller risk than it looks: a decoder for a standard that cannot
change is not the same liability as a dormant HTTP client.

**The argument that decides it for this repository is testability.** Every reader here has
byte-level tests over hand-built and real inputs, and `Content.Tests` was just added to CI's Linux
job specifically so those readers are gated. A managed decoder can be tested that way anywhere; an
OS codec reached through COM cannot be tested on the Linux job at all, and would skip exactly where
the gate was just extended to cover.

## NLayer is fast enough, measured — so the C and COM options need not be built

*(evidence class: measured, BenchmarkDotNet ShortRun on this machine)*

The choice was NLayer (managed), Media Foundation through COM (Windows only), or a portable C
decoder such as dr_mp3 behind a C ABI. The latter two are real work, so the cheap move was to
measure the easy option and find out whether the others are worth building.

| clip | decode whole | **first buffer** | allocated (whole) |
|---|---:|---:|---:|
| short voice line | 2.9 ms | **0.37 ms** | 73 KB |
| long voice line | 14.0 ms | **0.33 ms** | 171 KB |
| music track | 137.4 ms | **0.47 ms** | 1,009 KB |

**The first-buffer column is the one that decides it.** Throughput was never in doubt — a match
fires a handful of voice lines a second and no plausible decoder is short of that. The risk was
LATENCY at the moment a sound starts, and it is **~0.4 ms, flat regardless of clip length**. A
512-sample buffer at 44.1 kHz is 11.6 ms of audio, so beginning a sound costs about 3% of one buffer
period. It cannot hitch.

The whole-clip figures are decode-ahead costs paid once, and a voice line is replayed constantly, so
caching removes them entirely after the first play. Music at 137 ms is the largest file in the game
and would stream rather than decode whole — and even taken whole that is a real-time factor in the
thousands.

**So the C and COM alternatives are not worth building.** `CLAUDE.md` requires native code to be
justified by profiling rather than assumption, and the profile says there is nothing to fix. If that
ever changes, dr_mp3 behind a C ABI is a drop-in for the same narrow job — bytes to PCM — which is
exactly why this choice is low-stakes and reversible in a way the mixer's is not.

**Two honest qualifications.** This is a ShortRun of three iterations, and the error on the
whole-clip numbers is wide (the short clip reads 2.9 ms ± 1.3). The first-buffer numbers are tight,
and the margin against the 11.6 ms budget is thirty-fold, so the conclusion does not rest on the
precision. And an earlier claim of mine was wrong and is corrected in D51: COM does not preclude
cross-platform — Media Foundation specifically is Windows-only, but a portable C decoder behind a C
ABI would run anywhere. The testability argument stands only against Media Foundation.

### Correction: the budget was invented, and Valve ships a real one

The paragraph above compared NLayer's first-buffer cost against "a 512-sample buffer at 44.1 kHz is
11.6 ms". **That number was chosen, not sourced** — the owner challenged it immediately: *"how can
we know it will be fast enough without something to compare against? can we find tf2s audio
latency?"*

Yes, and it is in the engine, read the same way `snd_refdist` was — the default string sits
immediately before its cvar name in `.rdata`:

```
3049240  "0.1"
3049244  "snd_mixahead"
```

**`snd_mixahead` = 0.1, so Valve mixes 100 ms ahead of the play cursor.** That is the engine's own
latency budget: the window between a sound being triggered and being heard.

| | |
|---|---|
| Valve's mix-ahead window | **100 ms** |
| NLayer, first buffer | **0.33 – 0.47 ms** |
| margin | **~250x** |

So the conclusion is unchanged and the reasoning behind it is now sourced rather than assumed — and
the margin is twenty times larger than the invented budget suggested, not smaller.

**The method was the problem, not the answer**, which is the part worth keeping. "Fast enough"
against a threshold nobody can cite is the same fault as a conformance test asserting the SDK
against itself: it cannot fail for a reason that concerns the thing being judged. The same
adjacency trick that recovered `snd_refdist 36` and `snd_refdb 60` gave the real figure in about a
minute.

### What `snd_mixahead` actually means, from Valve's own game code

The entry above called it "how far ahead the mixer renders" and treated that as a budget. The owner
asked the right follow-up: *"does valve actually run it or does it work more like a clamp where
audio isnt heard if its over that latency?"* — and the answer is in `source-sdk-2013`, on the GAME
side, describing an engine cvar:

```cpp
// game/server/sceneentity.cpp:57
// Assume sound system is 100 msec lagged (only used if we can't find snd_mixahead cvar!)
#define SOUND_SYSTEM_LATENCY_DEFAULT ( 0.1f )

// :945
float CSceneEntity::GetSoundSystemLatency( void )
{
    if ( m_pcvSndMixahead )
        return m_pcvSndMixahead->GetFloat();

    // Assume 100 msec sound system latency
    return SOUND_SYSTEM_LATENCY_DEFAULT;
}
```

**It is neither a target the mixer chases nor a clamp that drops late audio. It is a fixed pipeline
DELAY that the engine treats as a known constant and schedules around.** The accessor is named
`GetSoundSystemLatency`, and `CSceneEntity` — choreographed scenes, lipsync, captions — reads it to
align facial animation with speech that will not be heard for another 100 ms. Nothing is discarded
for missing a deadline; everything is uniformly late by the same amount.

Two consequences, and the second is a parity requirement rather than a benchmark note:

- **For the decoder**, the reading is confirmed and the margin holds. 100 ms of already-mixed audio
  sits between the mixer and the speaker, so a 0.4 ms first buffer has enormous slack before a stall
  could be audible.
- **For the mixer**, a sound triggered at tick T is heard 100 ms later, and anything that must
  synchronise to audio has to account for it. That is a constant this project will need when the
  mix loop exists, alongside `snd_refdist 36` and `snd_refdb 60`.

**And the source is worth noting as much as the answer.** The mixer is closed, but its cvar's
MEANING is documented in published game code that merely consumes it — the same shape as
`docs/memory/nothing-is-closed.md#shipped-data-is-a-source` and `nothing-is-closed.md`. A grep of the SDK for the
cvar name found it immediately; the decompiler was never needed for this part.

## The audible radius IS published — found by grepping for callers

*(evidence class: read from published source)*

Acting on the lesson from `snd_mixahead`: the mixer is closed, so grep for what CALLS it rather than
for it. `SNDLVL_TO_ATTN` has four callers in the SDK, and one of them is the server deciding who is
sent a sound at all — which means it has to know how far the sound carries.

```cpp
// game/server/recipientfilter.cpp:409
maxAudible = ( 2 * SOUND_NORMAL_CLIP_DIST ) / attenuation;   // const.h:428 — 1000.0f

// :374, and this is the half that inverts easily
if ( attenuation <= 0 )
    return;              // no cropping at all: ATTN_NONE carries everywhere in the PVS
```

**So the audible radius is `2000 / attenuation`.** At `SNDLVL_NORM` (75) the attenuation is 0.8 and
the radius is **2,500 units**; at the clamped end, attenuation 4 gives **500 units**.

Two things worth stating because the intuition runs backwards on both:

- **A low soundlevel gives the SHORTEST radius, not the longest.** `SNDLVL_TO_ATTN` clamps to 4.0 at
  or below 50, and a larger attenuation divides into a smaller radius. Quiet sounds do not carry.
- **Attenuation zero means unbounded, not silent.** Valve's `Filter` returns early rather than
  computing a radius, leaving every recipient in. Reading it as a radius of zero would silence
  precisely the sounds meant to carry everywhere, and it would fail as a plausible mix rather than
  as an error.

**This is a cutoff, not a falloff.** It bounds where sound stops; it says nothing about the gain
curve inside that radius, which is what `snd_refdist` 36 and `snd_refdb` 60 parameterise and which
remains unrecovered. Implemented as `SoundAttenuation` with `SoundAttenuationConformanceTests`
pinning every constant against the SDK — seven tests, two verified by sabotage: reading zero as
silent reddens the ATTN_NONE test, and `>= 50` instead of `> 50` (a divide by zero at the boundary)
reddens two.

## The gain curve: what searching turned up, and why it is not being used

*(evidence class: none yet — this records a dead end, not a result)*

Two routes were tried after the parameters were recovered.

**The web has the formula, in a repository GitHub has legally removed.** A search surfaces it
attributed to `engine/audio/private/snd_dma.cpp` in a mirror of leaked 2007 Source engine code, in
the shape:

```
GAIN = (snd_refdist / dist) * 10 ^ ( ( SNDLVL - snd_refdb - dist * snd_foliage_db_loss / 1200 ) / 20 )
```

Fetching that file returns **HTTP 451 Unavailable For Legal Reasons**.

**Whose decision this was, corrected 2026-08-22: the assistant's, taken without asking.** The
original wording here presented "we do not route around the takedown" as a settled position of the
project, which reads as the owner's by default. It was not — he was never consulted, and said so on
being shown this:

> i didnt make that choice not to use the leaked source, you did without asking

Recorded because a decision attributed to the wrong person is worse than an unrecorded one: it
cannot be revisited by the person who would actually have to revisit it, and it borrows authority it
was never given. The same failure mode as the rest of this session's recovery work, arriving from
the opposite direction — there a reason was lost, here one was invented.

The reasoning offered for it stands on its own merits and nothing more: reverse-engineering a binary
the owner is licensed to run is a different act from obtaining source that was removed on legal
grounds, and this project already does the former freely.

**The owner's actual position, given afterwards, makes the question mostly moot:**

> for this i dont think its really super needed to copy valve directly because i dont think anyone
> will be able to tell a small difference in far away sounds

So exact parity on the distance curve is **not a requirement**. That downgrades B142 from a defect
to be corrected into a refinement worth having if the binary is being read anyway.

**The Valve Developer Community does not document it.** `snd_refdb` and `snd_refdist` do not appear
on the wiki's console-variable pages at all.

**So the formula above is a hypothesis with no citable provenance, and it is NOT implemented.** It is
recorded here only so the next attempt knows what to test against, and because leaving it out would
invite somebody to re-derive the same dead end.

**It is at least consistent with what was recovered independently**, which is worth noting as a
weak check rather than as support:

| | |
|---|---|
| unity gain at | `36 × 10^((75−60)/20)` = **202 units** |
| gain at the published cutoff (2,500) | `(36/2500) × 5.62` = 0.081, about **−22 dB** |

Both are plausible, and consistency is not evidence — many curves through two points would satisfy
it. `docs/memory/fallbacks-do-not-make-guesses-safe.md` applies exactly: a formula that produces
sensible-looking numbers is the failure mode here, not the safeguard.

**The remaining legitimate route is the decompiler, and it needs one more step than the constants
did.** The six cvar name strings lead only to the ConVar REGISTRATION block — six constructors
`0x30` apart in a static initialiser. The code that READS them reaches the ConVar OBJECTS, not the
name strings, so the next attempt is:

1. disassemble the registration block to recover each ConVar object's address (the `this` passed to
   the constructor),
2. scan `.text` for references to those object addresses,
3. define functions at the hits and decompile.

Ghidra has 11,170 functions in this binary and none covering that region, so step 3 means forcing
disassembly rather than relying on the existing analysis.

## Soundscripts: 13,052 entries, and 78% of them are one soundlevel

*Evidence class: measured on the shipped install, plus read from published source.*

**A precached name that is not a path is a soundscript key**, and this is the table that resolves
it. `FX_RicochetSound.Ricochet` names an entry in `scripts/game_sounds_weapons.txt` carrying a
channel, a volume, a pitch, a soundlevel, and one or more waves — so the demo says *what happened*
and the script says *what that sounds like*.

**The defaults are published**, in `CSoundParameters`' constructor in
`public/SoundEmitterSystem/isoundemittersystembase.h`:

| field | default |
|---|---|
| `channel` | `CHAN_AUTO` (0) |
| `volume` | `VOL_NORM` (1) |
| `pitch` | `PITCH_NORM` (100) |
| `soundlevel` | `SNDLVL_NORM` (75) |

These matter more than an edge case would, because **most entries state only some fields**. A wrong
default is not a wrong sound in one place; it is a wrong sound across thousands.

**The shipped scripts document their own syntax**, which is where the symbolic values were read from
rather than from a wiki. `game_sounds_weapons.txt` opens with the channel list, the statement that
*"these can be set with `channel` `2` or `channel` `chan_voice`"* — both forms occur, and handling
one silently mis-channels every entry using the other — and the legacy attenuation constants under
Valve's own heading, *"DON'T USE THESE - USE SNDLVL_ INSTEAD!!!"*.

That header also states `ATTN_NORM 0.8f`. **This is an independent confirmation of
`SNDLVL_TO_ATTN(75) = 0.8` from `soundflags.h`** — two shipped sources, one code and one data,
agreeing on a number that was previously known from one. Worth more than either alone, and it is
exactly the *shipped data is a source* point: the answer was sitting in a text file the game reads.

**Measured across the whole install** — all 21 `game_sounds*.txt` files in `tf2_misc_dir.vpk`:

| | |
|---|---|
| scripts | 21 |
| entries | **13,052** |
| entries using `rndwave` | 1,626 |
| entries stating a range for pitch or volume | 343 |

Every one of them parsed, every one carried at least one wave, and every soundlevel landed inside
the declared range. That is the standard `decode-must-be-total` sets and the same one that caught
`taunt_eng_swoosh.wav` in the WAV reader.

**The soundlevel distribution is lopsided in a way worth recording:**

| `SNDLVL` | entries |
|---|---|
| 95 | **10,115** |
| 75 (`SNDLVL_NORM`) | 759 |
| 0 (`SNDLVL_NONE`) | 676 |
| 74 | 330 |
| 80 (`SNDLVL_TALKING`) | 198 |

78% of every entry TF2 ships is `SNDLVL_95dB`, because the bulk of the entries are voice lines and
they are loud. Two consequences: the attenuation curve will be exercised almost entirely at one
input, and **a test asserting only that a soundlevel is "in range" cannot see a total failure of
symbolic resolution** — a collapse to the default puts everything at 75, which is in range. That
weakness was live in the first draft of the conformance suite and was found by sabotage, not by
review; the fix was to predict the shape (95 must outnumber 75 by an order of magnitude) and to
assert exact values against one real shipped entry.

**Two smaller findings:**

- **Ranges are ordinary, not exotic.** `"pitch" "90, 110"` means the engine picks per play, which is
  what stops a repeated sound going mechanical. A reader taking the first number produces a
  plausible sound with no variation — audible only by comparison with the game, and so among the
  hardest defects to notice.
- **Sound characters appear inside soundscripts too.** Shipped entries include
  `"wave" ">weapons/fx/nearmiss/bulletLtoR08.wav"`. Wave names are therefore kept verbatim and split
  at the point of use, so the prefix handling lives in one place rather than two.

## The manifest is not a glob, and the difference is 3,910 entries

*Evidence class: read from published source, then measured on the shipped install.*

**`scripts/game_sounds_manifest.txt` decides which soundscripts exist.** The SDK states the rule
from the other side, identically in `baseentity.h` and `c_baseentity.h`:

> These files need to be listed in scripts/game_sounds_manifest.txt

Loading every `game_sounds*.txt` in the archive is the obvious shortcut and it is wrong. Measured:

| | |
|---|---|
| `game_sounds*.txt` files shipped | 20 |
| files the manifest lists | **16** |
| entries a glob would load | 13,052 |
| entries the manifest actually loads | **9,142** |

**A glob adds 3,910 entries the engine does not have — 30% more than exist.** Every one of them
would resolve to a plausible sound, which is the failure mode that has no symptom.

**Three entries are commented out with `//` in the shipped manifest**, not absent from it:

```
	"preload_file"  	"scripts/game_sounds_player.txt"
	"precache_file"  	"scripts/game_sounds_mvm.txt"
//	"preload_file"  	"scripts/game_sounds_vo_mvm.txt"
//	"preload_file"  	"scripts/game_sounds_vo_mvm_mighty.txt"
//	"precache_file" 	"scripts/mvm_level_sounds.txt"
```

So Valve disabled two MvM voice scripts and left them shipping. A reader that does not handle
KeyValues comments loads them.

**Two keys name a script, not one.** `precache_file` and `preload_file` differ in *when* the engine
pulls samples into memory, not in whether the entries exist. Handling only `precache_file` loses
`game_sounds_player.txt` — the pain and footstep sounds, which is to say most of what a demo plays.

**Two files ship and are never listed at all**: `game_sounds_footsteps.txt` and
`game_sounds_vo_phonemes.txt`. Whether anything else loads them is *not* established here — this
manifest is the one in `tf2_misc_dir.vpk`, and a search path can carry another. Recorded as an open
question rather than as a conclusion: what is measured is that this manifest does not name them.

### The test that passed for the wrong reason

Worth recording because it nearly shipped. `Load_ACommentedOutEntry_IsNotRead` was written in
Valve's exact shape — `//`, then the key, then the path — and it **passed with comment handling
sabotaged**. An unhandled `//` becomes a token itself and shifts the pairing to
`("//", "precache_file")`, leaving the path orphaned in key position, so the script fails to load in
both worlds and the assertion cannot tell them apart.

That is a wrong *condition*, not a weak assertion, and the doctrine's remedy applies exactly: fix
the input. One extra token ahead of the key makes an unhandled comment pair
`("//", "x")` and then `("precache_file", "scripts/disabled.txt")` — which loads it, so correct and
broken now differ. Only then did the sabotage turn the test red.

**The general shape: a test whose fixture mimics real data exactly can be blind precisely because
the real data is well formed.** The distinguishing input was one no shipped file contains.

## Measured: the precache table holds paths, never script names — and old demos point at deleted sounds

*Evidence class: measured, across all ten gcor demos (34,436 precached names).*

Two findings, and the first invalidates an assumption this project's own soundscript reader was
built on.

### 1. Not one precached name is a soundscript key

`SoundScript`'s doc comment stated that a precached name *"may be a path — or a SCRIPT NAME like
`FX_RicochetSound.Ricochet`"*. That was reasoned, not measured. Measured, across every demo in the
committed corpus:

| | |
|---|---|
| precached names | 34,436 |
| resolved through a soundscript | **0** |
| resolved as a raw path | **34,436** |

Zero out of thirty-four thousand is not a corpus gap, it is the answer. **`soundprecache` carries
file paths.** Script names are what *game code* uses — `PrecacheScriptSound`, `EmitSound` — and the
engine resolves them to waves before the table is built.

**And `svc_Sounds` already carries the parameters**, which is the other half of why this matters.
`DecodedSound` has held `Volume`, `SoundLevel`, `Pitch`, `Channel`, `Flags`, the origin and the delay
since it was written. So the playback chain is shorter than the one built for it:

```
svc_Sounds → SoundNumber → soundprecache path → GameArchives → PCM
              └─ volume, soundlevel, pitch, channel all arrive in the message
```

`SoundScriptCatalog` is therefore **not on the critical path for demo playback**. It is not wasted —
it still holds the `rndwave` sets and the parameters for sounds triggered by game code rather than
by `svc_Sounds`, and its manifest work stands — but it was built one layer ahead of the evidence.

**This is the failure `docs/memory/nothing-is-closed.md#read-the-spec-before-measuring-our-data` describes, arriving
from the other direction.** That memory warns against measuring our own data when the question is
what the format does. Here the reverse: an assumption about what the format contains went unmeasured
for two commits while nineteen tests were written on top of it, every one of them green, because
they all asked whether the catalog agreed with its author.

### 2. Two thirds of a 2007 demo's sounds are not in the modern install

Resolving each precached path against a current TF2 install:

| Demo | Protocol | Precached | Cannot be opened |
|---|---|---|---|
| 2007 build 3258 | 11 | 2,230 | **1,476 (66%)** |
| 2008 build 3420 | 14 | 2,231 | 1,476 (66%) |
| 2009 build 3862 | 15 | 2,746 | 1,907 (69%) |
| 2011 build 4604 | 16 | 3,542 | 2,604 (74%) |
| 2013 build 1729296 | 24 | 4,437 | 3,316 (75%) |
| z1800 (modern) | 24 | 6,802 | **24 (0.35%)** |

**z1800 is the control and it is what makes this a finding rather than a bug report.** Same code,
same install, same resolver: 0.35% against 66–75%. The mechanism works; the content is gone.
Examples are unambiguous — `player/pain6.wav` through `player/pain14.wav`, and
`physics/metal/metal_grenade_roll_loop1.wav`. TF2 consolidated its pain sounds and the old files
were removed.

**The consequence for this project's whole premise is direct.** Decoding an old demo is only half of
playing one: the sounds it names no longer ship. A modern install cannot voice a 2007 demo, and no
amount of parser work changes that.

That is not a dead end, because the period clients are already on disk for the protocol dating work
(`docs/memory/where-the-game-and-clients-live.md`) and they carry the period *content* as well as
the period engine. So the search path becomes era-aware: resolve against the install matching the
demo's protocol, and fall back to the modern one. Unmeasured as yet — what is measured is that the
modern install alone is insufficient, by a factor of two thirds.

### Correction: the population above was the wrong one, and the real number is 10–20 per demo

*Evidence class: measured. Supersedes the percentages in the table above.*

**The precache table is the capability; `svc_Sounds` is the output.** A precache table lists
everything the map and the game modes *might* play, so measuring against it answers a question about
the install's completeness rather than about whether a given demo can be voiced. That is exactly the
error `docs/memory/measure-the-output-not-the-capability.md` names, committed here one commit after
citing that memory in a different context.

Measured on what each demo actually **plays**, distinct sound indices reached through `svc_Sounds`:

| Demo | Distinct played | Open | Missing |
|---|---|---|---|
| 2007 build 3258 POV | 22 | 12 | **10** |
| 2007 build 3258 STV | 30 | 19 | 11 |
| 2008 build 3420 POV | 36 | 20 | 16 |
| 2008 build 3420 STV | 45 | 27 | 18 |
| 2009 build 3862 POV | 46 | 26 | 20 |
| 2011 build 4604 POV | 37 | 24 | 13 |
| 2011 build 4604 STV | 43 | 28 | 15 |
| 2013 POV | 27 | 18 | 9 |
| 2013 STV | 76 | 57 | 19 |
| z1800 (modern) | 741 | 660 | **0** |

**Ten to twenty distinct sounds per old demo, not one to three thousand.** The proportion is similar
— a quarter to a half — but the absolute number is what decides the engineering, and it turns a
"ship the 2007 sound content" problem into a table small enough to write by hand.

That matters because **the app cannot go looking for period installs.** Owner, on being asked
whether resolution should become era-aware:

> uhh we cant look for old clients, if we need something from the old clients we have to include it
> in our app itself

Correct, and it should not have needed saying: the period clients on `F:` are research artefacts for
dating protocols. An end user has one modern install. Combined with the standing refusal to bundle
WAVs — *"they are horribly big for what they are"* — the only remaining shape is to ship the
**knowledge** rather than the assets: a mapping from removed paths to their surviving equivalents,
which is a few dozen rows of text.

Unresolved, and named rather than buried: **the probe's own table is incomplete.** It applies
`CreateStringTable` but not `UpdateStringTable`, so indices added by a later update cannot be
resolved and are skipped — 81 of z1800's 741 played indices fall in that hole. The missing counts
above are therefore over the *resolvable* subset. Fixing it needs the table-id-to-name mapping the
trace writer already does, and it can only make the "open" column larger.

### Resolved: they were re-encoded, not deleted. 60 of 63, recovered by an extension fallback

*Evidence class: measured.*

The owner's hypothesis, before any of this was checked:

> i really dont think any sounds have been removed, only moved and renamed

Correct, and the mechanism is narrower than "renamed": **TF2 re-encoded its voice lines from WAV to
MP3**, keeping the stem and the folder. `sound/vo/scout_BattleCry01.wav` ships today as
`sound/vo/scout_BattleCry01.mp3`.

The first search for them missed it by asking the wrong question — it indexed the install by
FILENAME, so `scout_BattleCry01.wav` matched nothing and reported 63 of 63 gone. Indexing by
**stem** instead:

| | |
|---|---|
| distinct played sounds that would not open | 63 |
| present under the same stem as MP3 | **60** |
| absent under any extension | **3** |

The three are `player/pl_fallpain4`, `8` and `10`.

**With a stated-path-first container fallback (`SoundFile`), the corpus resolves essentially
completely:**

| Demo | Played | Open | Missing |
|---|---|---|---|
| 2007 build 3258 POV | 22 | **22** | 0 |
| 2007 build 3258 STV | 30 | **30** | 0 |
| 2008 build 3420 POV | 36 | 34 | 2 |
| 2008 build 3420 STV | 45 | 44 | 1 |
| 2009 build 3862 POV | 46 | **46** | 0 |
| 2011 build 4604 POV / STV | 37 / 43 | **37 / 43** | 0 |
| 2013 POV / STV | 27 / 76 | **27 / 76** | 0 |
| z1800 (modern) | 741 | 660 | 0 |

**Three unopenable sounds across the entire corpus**, all the same fall-damage trio. A 2007 demo is
fully voiced by a 2026 install.

**Stated path first, always.** A file that still exists under its own name is the one the demo
meant, so the fallback runs only on a miss and can never prefer a re-encode over the original. That
ordering has its own test with a both-containers-present control, because without one "fell back
correctly" and "always uses the MP3" are indistinguishable.

**And if the last three ever do get shipped, MP3 is what Valve themselves chose.** Owner:

> tf2 even went mp3 in its later life too so us going to mp3 and converting old sounds wouldnt
> actually be different than valve really

So the size objection to bundling loses its force for a handful of files — though at three sounds,
silence is defensible too, and nothing is being shipped for now.

Still open, and it is the probe's limitation rather than the resolver's: 81 of z1800's 741 played
indices are not in the probe's table at all, because it applies `CreateStringTable` and not
`UpdateStringTable`. Production handles both — `DemoTraceWriter` resolves the table id — so this is
a gap in the measurement, and closing it can only raise the "open" column.

## Every sound every corpus demo plays now decodes, with zero refusals

*Evidence class: measured.*

`SoundSampleReader` gives one decoded type — `SoundSample`, interleaved floats — for both containers,
because the mixer must not care which it got. TF2 ships 82% MP3 and 18% WAV, and the same weapon can
be either across eras.

**The container is sniffed from the bytes, never from the path**, and that is not fastidiousness:
`SoundFile` serves 60 of the corpus's `.wav` names from `.mp3` files, so the extension a demo asked
for says nothing about what actually arrived. Trusting it would hand MP3 bytes to the RIFF walk.

**Measured over the whole corpus, on the sounds demos actually play:**

```
DECODE refusals by reason: none
```

Every sound that opens also decodes — 22 and 30 at 2007, 46 at 2009, 43 at 2011, 76 at 2013, and
660 in z1800, MP3 voice lines included. The counts are identical to the open counts, so nothing was
lost between finding a file and turning it into samples.

### Three details that fail as plausible audio rather than as errors

- **16-bit PCM normalises against 32768, not 32767.** Two's complement runs −32768…32767, so
  dividing by 32767 lets the single most negative sample reach −1.000031 and clip. One value in the
  whole range is affected, which is precisely why it needs a test rather than an ear.
- **8-bit WAV is UNSIGNED and centred on 128**, where every wider depth is signed. Read as signed it
  comes out inverted and offset — a click and a hum, not an exception.
- **A format not read is refused by name** (ADPCM's two files were, until B1204). A bare null would make "not implemented"
  indistinguishable from "corrupt file" and from "nothing was playing", and silence that reports
  nothing is this area's characteristic failure. The probe now counts refusals **by reason** for the
  same purpose: "12 sounds would not decode" cannot say whether that is two ADPCM files or a broken
  MP3 path, and those want different work.

**NLayer needed no fallback.** The benchmark that chose it measured 0.4 ms for a voice line against
a 100 ms `snd_mixahead` budget; against the corpus it also decoded every MP3 without one malformed-
input refusal. The C and COM options costed in `docs/findings/31-game-audio.md` stay unbuilt.

## The gain curve, recovered from the binary — and both errors in ours

**This section's curve is wrong, and stood for four months (B1038, 2026-12-25).** The right one is under B1038 in `docs/RISKS.md`. What misled: the function
was read as taking an attenuation, when its argument is the channel's distance multiplier, `10^((60 − level) / 20) / 36`; and the branch above 0.5, which
squeezes a loud sound under 1 and so holds it near full a long way out, was not mentioned. This same document came to state the multiplier correctly
further down (the music section, B545) without anyone holding the two beside each other. No test could object, because the tests were
written from this section. What found it was a picture and a recording from *across a room*: every earlier recording was made beside the sound, where
any curve gives 1. The account below is kept for how the function was found.

**B142 is closed, 2026-08-24.** The section above concluded the curve was ours, flagged it, and
recorded that fetching a leaked-source mirror returned HTTP 451 and was not routed around. None of
that was necessary: the curve is in `engine.dll`, and reading a shipped binary is not that.

`SND_GetGain`, at `101cbb00` in the live x86 `engine.dll`:

```c
relative = distance * attenuation / snd_refdist;   // snd_refdist = 36
gain = relative <= 1 ? snd_gain : snd_gain / relative;
if ( gain < snd_gain_min ) { taper to zero }       // snd_gain_min = 0.01
```

Pure inverse distance past the reference, exactly as the *reference distance* name implied — the
earlier reasoning about that was right. What it got wrong is everything around it.

### Two errors, and the first is the one that mattered

**The attenuation was not in the distance term.** Ours computed `refdist / distance` and left
attenuation out entirely, so every sound in the game fell off at the same rate regardless of its
soundlevel — which is the only thing a soundlevel does. A gunshot at SNDLVL 140 and an idle hum at
60 attenuated identically over distance; only their cutoffs differed.

**The `1 − distance / AudibleRadius` fade was invented, and its radius answers a different
question.** `(2 * SOUND_NORMAL_CLIP_DIST) / attenuation` is from `recipientfilter.cpp` and governs
whether the SERVER SENDS the event. `SND_GetGain` never mentions it; the engine's own silence point
is `snd_gain_min`. For ATTN_NORM that put a hard edge at 2,500 units where the engine's is at 4,500,
and dragged everything inside it down as well.

Measured against a listener 873 units from a machine hum at SNDLVL 75: **0.027 against the engine's
0.0515**, and a different shape everywhere past ~50 units.

### Finding it took three hops, and each dead end reported success

`FindSoundMixer.java` had already located the cvar name strings and printed
`0 functions with callers` — four separate runs, across two sessions. That reads as "not in this
binary" and means nothing of the kind:

1. **A cvar name is a constructor argument.** The only code mentioning `"snd_refdb"` is the static
   initialiser. The code that READS the value never touches the string.
2. **Those initialisers were never disassembled.** Ghidra's reference database has no entry for
   undisassembled bytes, and `getReferencesTo` returns an empty list rather than an error — so the
   query and the answer both looked fine.
3. **A reader loads a FIELD, not the object.** `mov eax, [base + 0x2c]` embeds `base + 0x2c` as its
   constant. Scanning for the object base found exactly two hits in four megabytes — the initialiser
   and one accessor — and none of the readers. Scanning `base + 0..0x60` found twenty-five, of which
   five read all five gain cvars.

The general lesson is `docs/memory/nothing-is-closed.md#binaries-answer-what-the-sdk-cannot` stated from the other
side: **an empty result from a decompiler's database is a fact about the analysis, not about the
binary.** Scan the bytes.

## What a wall does to a sound (B1039, 2026-12-25)

*Read in disassembly*, engine.dll of 2026-12-23 (x64), the installed file: Ghidra's copy is an older build. The rules with their addresses are in
`SoundObscuranceConformanceTests`. What they do not say of themselves:

- **A sound is treated as a thing with a size.** Four lines go to its edges, so a sound half round a corner loses less than one well behind it. Its size
  is its model's radius, or with no model a figure from its loudness: 24 units at 60 dB, 240 at 140.
- **The first blocked edge is free**, by `if ( ++count > 1 )`. So a wall that hides the source and one edge does nothing at all.
- **A sound far overhead has its edges put in odd places.** For a source more than 120 over the listener the code turns "up" to point down, but it has
  already made the first pair's sum by then. One side is asked above the source and the other below.
- **A new sound's first check waits for the end of its frame** (`snd_defer_trace`, 1). `0x18002aa90` weighs the start with the wall's gain held at 1, and
  only then marks it as new. So a sound is refused for being too quiet by its distance alone, though the wall is in it before a sample is mixed.
- **A watched player's own shot goes silent if the view leaves him while it plays.** The start writes 0 to both of the wall's gains, and a sound that is
  the view entity's own never sets them. Once it is another's, a sound that is not asked again eases to the 0 it holds. Kept, with a test.
- **One cycle, no list.** Two channels are asked a frame, each marked as done. The marks are cleared by a frame in which nobody was asked, so with one
  hum playing it is asked every other frame, and with twenty each waits eleven.
- **The game's own list of settings cuts fractions off**: `cvarlist.log` says -2 for this one's -2.70. That is also why it says 0 for `snd_gain_min`, which
  was taken in August for a value something had changed (`SoundConVarConformanceTests`).

## A soundscape restart reuses the loops that did not change

Reading `UpdateAudioParams` alone gives the wrong answer here, and it is worth recording because the
wrong answer was implemented and shipped an inaudible map.

`UpdateAudioParams` restarts whenever `soundscapeIndex` or `entIndex` changes
(`c_soundscape.cpp`), and `StartNewSoundscape` sets every playing loop's `volumeTarget` to zero. Read
that far and the conclusion is that crossing between two `env_soundscape` entities naming the SAME
soundscape fades the ambience out and back in.

It does not. `AddLoopingSound` reclaims the slot first (`c_soundscape.cpp:1100-1133`):

```c
// NOTE: will reuse existing entry (fade from current volume) if possible
//		this prevents pops
...
// NOTE: Will always restart/crossfade positional sounds
if ( sound.id != m_loopingSoundId && sound.pitch == pitch && !Q_strcasecmp( pSoundName, sound.pWaveName ) )
{
    if ( isAmbient == true && sound.isAmbient == true )   { /* reuse this sound */ }
    else if ( isAmbient == sound.isAmbient )
        if ( VectorsAreEqual( position, sound.position, 0.1f ) ) { /* reuse this sound */ }
}
```

So an **unpositioned** loop survives an entity change unconditionally, keeping its current volume; a
**positioned** one survives only where its target agrees within 0.1 units. Matched on wave and
pitch — never on volume, which is written to `volumeTarget` and faded to.

**The symptom of getting this wrong was silence, not a pop.** cp_process has 21 entities naming
`Gorge.Outside`, and the viewer's selection crossed between them every few hundred milliseconds
against a three-second fade, so the outdoor wind and birds never rose above about a fifth of their
volume — while the log showed the correct soundscape being chosen the entire time. Measured on the
running viewer: 90 changes in 3m49s, with pairs alternating at the 250 ms selection interval.

Two faults fed it, and both are fixed — the second later the same day:

- **The hysteresis was dead.** `Choose` reassigned its running `chosen` during the walk, so the
  branch testing "is this the current one" compared against a contender instead, and the current
  placement's own range was never established. Selection degenerated to bare nearest-visible with
  nothing resisting a flip. The engine measures the current FIRST and then skips it in the loop
  (`soundscape_system.cpp:339-362`), seeding `currentDistance = 0` and `bInRange = false`.
- **The PVS restriction was missing.** Only soundscapes in the listener's own visibility cluster
  contend in the engine (`m_soundscapesInCluster`, built at `LevelInitPostEntity`), and this project
  then read no visibility lump, so all 44 contended and a placement across the map could win on a
  long clear traceline. **Closed by B177:** `BspVisibility` reads the lump, and `Choose` considers a
  placement only when its cluster is visible from the listener's — the transpose of Valve's
  per-soundscape list, equal because `vvis` computes mutual visibility. From cp_process's far spawn,
  6 of the 44 are reachable.

**Valve hit the same wall in the same order**, and left the evidence in a comment four lines below
the reuse check: fading one positional sound out while fading another in sends alternating commands
naming the same sound, *"this will occasionally cause the sound to vanish entirely"*, so they stop
the old one immediately. Pops, then a crossfade, then the crossfade interfering with itself.

## The reuse rule above was right, and the implementation narrowed it — plus seven more (B462–B464)

*Read, published source; census measured on the install, 2026-10-04.* A parity audit re-read `ProcessPlayLooping`,
`AddLoopingSound` and the server's `soundscape.cpp` branch by branch. The section above had the reuse rule correct;
**the code built from it did not**: it kept loops only when the soundscape INDEX was unchanged and the whole resolved
list equal. The engine's match has no index in it — any earlier loop of the same wave and pitch is reclaimed, from
whatever soundscape — so a wave two soundscapes share played twice across every threshold between them.

**Valve's own comment misdescribes the code below it.** *"Will always restart/crossfade positional sounds"* reads as a
crossfade, and this project's test asserted one. The code stops the old sound and restarts its slot at once, at the
volume the slot had (`:1130-1144`). And the scan runs from the END of a list the new loops are appended to in script
order, so two loops of one wave at targets that did not move pair up crossed over and BOTH restart. The comment's
"always" is that ordering, not a rule anyone wrote down.

**The parser read numbers where the engine reads intervals.** `volume`, `pitch`, `attenuation` and a numeric
`soundlevel` are `RandomInterval( ReadInterval( ... ) )` — `strtok` on commas and `atof` — so a TryParse fell back to
1.0 and 100 on `".2, .3"`. Pitch was parsed and never reached the sink. The defaults were a reader's guess rather
than the engine's: volume 0, not 1 (a loop without one never starts), and soundlevel 75, not "none" — which mattered,
because the `soundlevel` key was not read either, and **79 of the 130 shipped positioned loops name a soundlevel and
no attenuation**, so every one played at full volume at any distance.

**The server side lost a slot's identity.** `localSound[i]` is slot i whether or not slot i−1 is set; this list
appended only the resolved targets, so a gap shifted every later target down — 109 installed soundscapes have one.
A proxy copies its master's position NAMES (`:52-54`), and this read the proxy's own, which none of the 1,094 proxies
of a positioned master carries.

**An instrument that agreed with the bug.** The output-level test for the gap first compared the set of places loops
sounded at with the set the lump names. On ctf_well it passed with the compaction put back: `Well.DeepInside` sets
positions 1, 2 and 4, and compacted it still sounds at exactly those three places — with machine_hum where
computer_tape belongs and computer_tape where computer_working does. Comparing (wave, place) pairs reddens it.

**Found on the way, and fixed in the next pass (B465):** the map's own `scripts/soundscapes_<map>.txt` was never
loaded — the engine re-reads the catalog per level, with the map's pakfile mounted — so koth_lazarus's soundscapes were
all index −1 here.

## The follow-ups: a third of the maps, and what C itself does to a number (B465, B479–B485)

*Measured on the install with the `soundscape-map-scripts` probe, 2026-10-04.* **The largest gap left in the
soundscape was not in the soundscape code at all — it was in WHICH FILES the catalog was built from.** The catalog was
built once per install, from the VPKs, with no map name, on the reasoning that it "comes from the install, not the
level". The engine rebuilds it at every `LevelInitPreEntity` and appends the map's own script, read through a
filesystem that has the map's pakfile mounted first. 71 of the 239 installed maps ship that script in their pakfile,
and on 66 of them 3,700 placements named a soundscape the viewer's catalog did not have — near any of them the viewer
kept whatever ambience had last started, or played none. The census and the
index order are the parts worth keeping: the map's entries are numbered after all 153 stock ones on both the client and
the server, so a demo's index means the same on each.

The same pass found the wave reader has the same blind spot one level down — pl_venice carries 35 sounds in its pakfile
and the sound cache never looks there (B485).

*Read, published source, 2026-10-05.* **The fix was not only the waves.** `CSoundEmitterSystem::LevelInitPreEntity`
(`SoundEmitterSystem.cpp:258-306`) also lays a level's own sound SCRIPT over the install's, through the same `"GAME"`
path: `maps/<map>_level_sounds.txt`, or — TF2's branch, on any map whose name holds `mvm` — four fixed MvM scripts,
`mvm_level_sounds.txt` first. That explains a detail found earlier and left unexplained: those MvM scripts are the ones
Valve commented out of `game_sounds_manifest.txt`, because they are loaded per level, not per install.
`LevelShutdownPostEntity` is `ClearSoundOverrides()`, so the overrides belong to one level. **What "override" means was
first interpolated from the interface's comment** (`isoundemittersystembase.h:257`) and then *settled in disassembly*
(`soundemittersystem.dll` x64, `AddSoundsFromFile` at `180004870`): the file is walked key by key, and with the override
flag a name already present gets a freshly parsed entry stored over its slot (`180004b58`) — whole, not merged. Before
that, if the old entry was not itself an override, it is pushed onto a restore list (`180004a1e`); if it was, only the
"duplicated replacements" count moves (`180004b05`). So the last override script to name a sound wins, and the stock
entry comes back at shutdown — the DevMsg strings name all three counts. Without the flag a repeat is skipped, which is
why the manifest is first-wins. The level name goes through `GetCleanMapName` first (`util_shared.cpp:1631-1674`), which
turns `maps/workshop/<x>.ugc<id>` into `maps/<x>`, so a workshop copy of a map reads the stock name's script. *Measured:* pl_venice's
`ambient/venice_wind_gust_01.mp3` does not open through the install and decodes once the level is loaded; pl_venice
ships no `_level_sounds.txt`, and no census of installed maps was taken.

*Read, published source and the C standard, 2026-10-04.* **`atof` returns a double**, and that is not pedantry here:
`ReadInterval` narrows the start on assignment and computes the range as `atof( token ) - tmp.start` in double, so
`Halloween.Outside`'s `".2, .3"` has a range of 0.099999994f in the engine and had 0.10000001f here. One float is not
audible; it is listed because the earlier test asserted the float subtraction, which is how a reading of the code gets
locked in by a test that agrees with it (B479). The shared reader had also never been the runtime the engine links:
no `inf` or `nan`, .NET's idea of white space, and zero where Microsoft's `atoi` clamps — while a private copy in the
vphysics surface parser had the first two right, measured against the shipped binary. The copy was the better
reader; it is the shared one now (B486).

**A named soundlevel is range-checked, not trusted.** `TextToSoundLevel` takes `atoi` of what follows `SNDLVL_` and
keeps it only from 1 to 180; anything else, zero included, is `SNDLVL_NORM` (B480). No stock soundscript names one
past 180, so this is mostly the rule a map's own script meets.

**A proxy's master is anything the server can cast to `CEnvSoundscape`, and it is read at ACTIVATE time.** The B464
reading took "master" to mean `env_soundscape`, and a census of the master's class said otherwise: 64 installed
proxies follow an `env_soundscape_triggerable` and 13 follow another proxy, all dropped. The second kind has a
property worth writing down: the server spawns every entity and only then activates them, and a proxy's `Precache`
is empty, so a proxy that follows a proxy copies whatever that proxy holds *at that moment* — its master's soundscape
if it activated first, or -1 and its own position keys if not. Which comes first is decided by an unstable-in-principle
`qsort` over keys that do not separate soundscapes; lump order is the reading taken (B481). A proxy that finds no
master is not discarded either: it stays in the contest at -1, and winning it means the client starts nothing.

**Where an entity stands is the server's reading of its key, not ours.** An `origin` goes through
`UTIL_StringToVector` — `atof` per field, missing fields zero — and an entity without one is at the world origin;
a position target is the first entity of its name, wherever that is. This parsed three floats or nothing and skipped
the rest (B482). No installed map exercises it; it is listed for the same reason as B480.

**"No soundscape" is not "silence".** The client's only route to fading a loop out is starting a new soundscape, and it
starts one only for an entity and an index it knows. Params that name neither — a masterless proxy winning, a player
leaving the last trigger — change nothing that is sounding. This project read "no soundscape" as "fade to silence"
twice, for an unknown index (B463) and then for no entity (B484).

## Triggerable soundscapes: two halves, and a touch order only a recording could settle (B483)

*Read, published source, 2026-10-05.* **An `env_soundscape_triggerable` is set two ways, and the viewer had neither.**
It is a `CEnvSoundscape`, so it sits in the server's list and contends by radius like any other — its empty `Think`
override stops nothing, because the contest runs from `FrameUpdatePostEntityThink`, not from thinks. And each
`trigger_soundscape` that names it (the FIRST entity of the name, and only if that is a triggerable) hands it the
player's touches: a start puts it at the head of `m_hTriggerSoundscapeList` and writes its params; an end removes it
and lets the new head write, or with the list empty writes `entIndex = 0`. Touches are edges: standing inside writes
nothing, so the radius contest can take over inside a trigger and keep it.

**What reaches a client is only the result.** The list and the touch state are server members; the client receives the
`audioparams_t` they produce, in `DT_LocalPlayerExclusive`, so a POV demo carries it for the recorder and a SourceTV
demo for nobody. The viewer listens at its camera, so — as for the radius contest (B173) — it plays the server's part:
the trigger brushes come from the map (each `*N`'s own subtree, placed at the trigger's origin), and the touch is a point
test at the listener. *Not reproducible:* the engine touches with the player's hull, which a camera does not have; the
Enable/Disable inputs, which are entity I/O.

*Measured, differential, 2026-10-05.* **The order of starts and ends is not in the published source, and it decides the
answer.** A recording made through the tf2 MCP on koth_lakeside_final (all six of its soundscapes are triggerables)
`setpos`'d the soldier from a spot inside both the Wood trigger and a thin Outside trigger into a SECOND Outside
trigger. The server wrote `entIndex 0`, not Outside. Only one order produces that: every start first (the new Outside
heads the list), then the ends (the old Outside's `FindAndRemove` takes the SAME triggerable out; Wood's end empties the
list). Map order, one transition at a time, ends in Outside. The first version of this fix did that, and the demo
caught it — the synthetic tests, written from the reading, all passed.

**The recorded view origin is the player's origin, not the eye.** `soundscape_dumpclient` printed the same z as the
demo's view origin while `getpos` printed 68 more; treated as the ear, it put the listener 20 units below the bottom of
the Wood trigger, and the replay left a trigger the server never left. A measurement of an instrument, not of the
engine — recorded because it was the first reading and it was wrong.

**In the recorder's own eyes there is nothing to simulate.** The same recording carries the answer the simulation
approximates: the recorder's client applied its networked params through `UpdateAudioParams`, so a first-person view on
the recorder now plays those, tick for tick, and the simulation is kept for the free camera, other players and SourceTV.

*Settled in disassembly, 2026-10-05.* **A soundscape with no `radius` key never wins — its radius is zero, not
"unlimited".** `m_flRadius` is a keyfield nobody initialises, so its value is the allocator's. The published SDK stops at
`engine->PvAllocEntPrivateData`; the shipped x64 `engine.dll` answers it: that `IVEngineServer` slot is a two-instruction
`calloc( 1, cb )` whose body allocates through `g_pMemAlloc` and then calls a function with `( p, 0, n )` — the memset.
A zero radius fails both halves of `m_flRadius > range || m_flRadius == -1`. This project had read a missing key as -1,
which made such an entity reach the whole map; the reading was a guess dressed as a default, and the test fixtures that
omitted the key had quietly depended on it.

## A soundscript range is the storage type's, not the script's (B487)

*Read from published source, then settled in disassembly, 2026-10-05.* `CSoundParametersInternal::VolumeFromString`,
`PitchFromString` and `SoundLevelFromString` (`SoundParametersInternal.cpp:498-550`) take a name or
`FromInterval( ReadInterval( sz ) )` — the same `atof`-of-tokens start and range soundscapes use (B462). Our reader had
sorted the pair and fallen back to the default on anything `TryParse` refused, and read a numeric soundlevel as one
integer. That was the whole of B487 as filed; the SDK says nothing more, because `FromInterval` is a plain assignment
and **what it does is decided by the field types**: `pitch_interval_t` is `uint8`, `soundlevel_interval_t` `uint16`,
`volume_interval_t` Valve's `float16`.

The x64 `soundemittersystem.dll` shows each narrowing: pitch and soundlevel are `CVTTSS2SI` into a 32-bit register, then a
byte or a word store; volume goes through `ConvertFloatTo16bits`, which **truncates** the mantissa rather than rounding.
`GetParametersForSound` then calls `RandomFloat( start, start + range )` over the stored, unsigned values summed as ints.
So a descending `"pitch" "110,90"` is not 90–110: its range of −20 is the byte 236 and the engine draws 110–346; a
soundlevel `"90,80"` draws 90–65616. A volume of `0.7` plays at 0.69970703125. The same disassembly gave the names the
SDK header only implies: `PITCH_LOW` 95, `PITCH_HIGH` 120 — neither of which the reader had known.

**On the shipped scripts it changes only the volumes** — every shipped pitch and soundlevel range is ascending whole
numbers, which survive the narrowing unchanged. `Weapon_CowMangler.Explode`'s `"0.95,1.0"` is now 1945/2048 to
32758/32768. The soundlevel also became a draw, last of the three, which `ExplosionSounds` now takes.

### Correction: the wave is not on a second stream — it is drawn third, and dealt (B502, B503)

*Disassembly, same day.* The first write-up of this section said the wave pick used *"the emitter's OWN uniform
stream"*, because FUN_180005680 calls `RandomInt` through a vtable on a global object rather than the import the values
use. Following the pointer killed that: the object at `0x18003b008` is a stream adaptor whose `RandomInt` slot
(`0x180003c90`) is `mov ecx, edx; mov edx, r8d; jmp [RandomInt]` — the same vstdlib export. One stream. What WAS wrong
was the order: the engine draws volume, pitch, wave, soundlevel, and `FromWorldAt` drew the wave first.

The same function carries what the misreading hid: each wave has an `available` byte, the pick is among the available
ones, and an EMITTED sound (`isbeingemitted`, every `EmitSoundByHandle`) clears the one it chose — a script's
`rndwave` is dealt like a deck. That is state across every client emission in order, which this project's
per-event seeded draws cannot hold; it is filed as B503 rather than half-built.

Reading where each client sound takes its soundlevel turned up three more: a footstep name with one wave reuses its
first parameters per foot (`m_StepSoundCache`); a sound PATCH (medigun loops, corpse scrapes) keeps the script's wave,
volume, soundlevel and channel from its own `Init` draw but plays the pitch `Play` gives it; and a scrape draws twice,
so its volume is the script volume twice over and its channel is the script's, not the `CHAN_BODY` the caller passed.
All fixed under B502.

## A script's waves are a deck, and the deck is dealt when the sound plays (B503)

*Disassembly, then a design forced by it, 2026-10-05.* Reading FUN_180005680 whole: each wave is a 4-byte record whose
byte 2 is its gender and byte 3 its `available` flag. The function lists, ascending, the waves whose gender matches and
whose flag is set; when that list is empty it sets every matching wave's flag again and lists them all; it returns
`list[ RandomInt( 0, count - 1 ) ]` (and falls back to `RandomInt( 0, n - 1 )` over everything only when no wave
matches the gender, which TF2's `GENDER_NONE` sounds never hit). Its single caller, FUN_180003370, writes 0 to the
picked wave's byte when its last argument is set — `isbeingemitted`, which `EmitSoundByHandle` passes and a plain
`GetParametersForSound` does not. Two details matter that a summary would lose: a READ can still reset an empty deck
(the reset is in the pick, not behind the flag), though the reset is invisible — any later pick on an empty deck resets
it too; and the flags belong to the ENTRY, so an explosion, an impact and an animation event naming one script draw
from one deck.

**The first framing of the fix was a load-time pass, and it could not work.** The filed plan was one tick-ordered pass
over every client emission, at load. But half the producers only exist during playback — a client bullet's impact
needs the struck player posed, the whiz needs the camera — and a scheduled (server) impact can share a surface's
`BulletImpact` script with a live (client) one. A wave baked at load is stale the moment a live emission of its script lands earlier. What does hold is
the observation underneath: the vstdlib generator here (`UniformRandomStream.RandomInt`) is a plain modulo that always
consumes one number, so a sound can carry the generator's RAW number at the wave's slot and be dealt later, against
whatever the deck holds then, without disturbing the soundlevel drawn after it. So every client script sound now
carries its draw, and the presenter — the one place both the schedule and the live emissions pass, in one tick order —
deals it. A stop or a volume/pitch change names the wave its start was dealt, as `CSoundPatch` and `S_AlterChannel`
act on the wave already playing.

**Correction (B782, 2026-11-20): the "plain modulo that always consumes one number" was the port's, not vstdlib's.**
B733 read vstdlib's `RandomInt` (`0x18000fb70`, finding 57): a span of one takes NO number, and a number above
`0x7fffffff - 2^31 % span` is refused and drawn again. So the raw-number trick took one number too many for every sound
with one wave available — a one-wave script, and the last card of every deal — and moved the soundlevel drawn after
it, and on a shared stream everything after that. The design survived; its carrier did not. A sound now carries its
stream's POSITION (seed, numbers made) to the deal, and the deal makes `GetParametersForSound`'s four draws there,
which is where FUN_180003370 makes them: the pick and its clear sit between the pitch and the soundlevel in one call.
Two sounds on one stream — a shrapnel then its impact, a scrape's own draw then its patch's `Init` — are a chain the
deal replays, the earlier with the count it was dealt.

**Seeking — the first answer was the intuitive one, and wrong.** The first version rebuilt the deck at a seek "as if
played to the tick": every scheduled sound through it, plus a ledger of live deals (4,601 sounds, 17.2 ms on f12). That
is a property a viewer wants, not one the engine has. Reading `demo_gototick` settled it (B504): the engine cannot
seek, only skip — `SkipToTick` (FUN_180073b10) reads ahead, and for a target behind it RELOADS the demo and reads ahead
from the start — and during a skip `svc_TempEntities` queueing (FUN_1801f9bc0) throws away every UNRELIABLE message
before queueing it. Explosions and impacts are unreliable. So a skip deals almost nothing, and the flags, which live in
soundemittersystem.dll, are never rewound: a skip back keeps the deck playing left. On f12 a skip to 90,006 now deals
**0** sounds — not one reliable temp entity in the match carries a script sound.

**And a skip is not silent otherwise — it is fast playback with the clock taken off** (disassembly, 2026-10-05,
B504). Game events fire: `ProcessGameEvent` (FUN_1801f9510) has no skip test, and on the client side only the ragdoll
and three menu panels ever ask `IsSkippingPlayback`. Frames render: `CDemoPlayer::ReadPacket` drops its "is this packet
due yet" gate while skipping and caps a read loop at 99 packets instead, `_Host_RunFrame` reads packets at least once a
frame while skipping, and `_Host_RunFrame_Render` has no skip test at all — only prediction is switched off. (*Addresses
move per build*: in the build stamped `0x6AC41507`, read 2026-11-28, `_Host_RunFrame_Render` is `0x1801a7670` and
`SCR_UpdateScreen` `0x1800e9d40` — both anchored by their telemetry strings, host.cpp and gl_screen.cpp — which sends
`FRAME_RENDER_START` as `FUN_18006f940(5)` only while `scr_disabled_for_loading` is clear. The `0x1800e8b40` quoted
elsewhere for `SCR_UpdateScreen` belongs to an earlier build; here it lies inside another function. **A reload renders
twice before going dark** (B873 review 11, item 9): `CDemoPlayer::StartPlayback` (`0x180074ed0`) calls
`SCR_BeginLoadingPlaque` (`0x1800e9ba0`), which runs `SCR_UpdateScreen` twice with the old level still connected and
then sets the flag; `CL_FullyConnected` (`0x18008d120`) clears it once the signon is read, inside the first skip loop.
So a rewind's first loop hears its events after a render made with the pre-rewind local player.) So every
99 packets or so the client simulates (animation events crossing whatever cycle jumped) and fires its queue; how many
packets exactly depends on how long the previous host frame took. The expectation going in was the reverse — that a
skip was a parse with nothing drawn — and the packet cap is what kills it: a skip that never rendered would not need
one. **Both are now reproduced the only way they can be: by doing what the engine does.** A seek in the viewer walks
the skip's frames — the real HUD hearing each batch's events unpainted, the moment built and posed so its animation
events are crossed — and hands the sounds to the deck frame by frame. On f12 a skip to 90,006 renders 908 frames in
5.7 s and deals 29 HUD sounds; every one of the 3,527 animation events those frames cross is a footstep, which only
reads. The number that cannot be reproduced is the frame count itself: the engine reads 99 packets per tick its host
frame built up, so a slow machine renders fewer, larger frames — the viewer models a frame shorter than a tick.

**One frame, several ticks.** The same host frame settles B505's interpolation: `_Host_RunFrame` calls
`_Host_RunFrame_Client` once per tick it accumulated, each parsing its packet and firing its game events, and renders
once afterwards. A frame that crosses two ticks therefore makes the second tick's HUD sounds before the first tick's
temp entities, so the order within a frame is phase first and tick second; one tick per frame is the special case the
first version assumed.

**Within a tick, the order is `OnRenderStart`'s (B505).** The client's frame is published (`cdll_client_int.cpp:2137-2255`):
game events during the parse, then data-changed callbacks, entity simulation (animation events and footsteps), physics,
and last `FireEvents`, which walks the temp-entity queue in arrival order. The timeline now numbers every temp entity
by its place in the stream, so a server dispatch and a client shot on one tick deal one impact script's deck in the
order the packet carried them. The first version had put the load-time list first on a tie, which was an assumption.

**The global stream is not reproducible, and reading why settles it.** `FX_FireBullets` reseeds vstdlib's stream for
every bullet from the TE's own seed (`tf_fx_shared.cpp:310`, `++iSeed` per pellet), which looks like a foothold — but
every client `RandomInt`/`RandomFloat` between two reseeds consumes from the same stream, `ClientAdjustStartSoundParams`
(`c_tf_player.cpp:11663`) for every sound among them, and nothing records how many. So each sound keeps its own
deterministic stream; the DRAW is interpolated, the deal is not. Measured on f12 through the presenter: the 2,629 blasts
all play `BaseExplosionEffect.Sound`'s three waves, and each of the 876 consecutive triples is a permutation.

## A landing is a footstep that prediction plays, and only for the recorder (B172)

The owner heard no landings. The footstep fix (`4bb16c37`) suggested the same route — an animation event — and it is
the wrong one: the landing sound comes from MOVEMENT. `CheckFalling` (`gamemovement.cpp:3919`) picks a volume from
`m_flFallVelocity` against 350, 290 and 580, TF2's `PlayerRoughLandingEffects` (`tf_gamemovement.cpp:2975`) mutes a
grapple and any scout landing short of fall damage, and the base hands the ground's step sound to `PlayStepSound` — the
same function and the same `m_nStepside` as a footstep, at the landing's volume. *Read from published source.*

The part with no prior art is who it reaches. **The server sends a landing only to clients OUTSIDE the lander's PVS**
(`baseplayer_shared.cpp:717-722`), on the stated assumption that those inside predict it — but only the lander's own
client runs his movement. So in the live game nobody near a player hears him land, and an STV demo has nothing to
reconstruct. The recorder of a POV demo is the one exception, because prediction runs during playback (D205): the
viewer now re-runs `CheckFalling` in `TfGameMovement` and plays each command's landing the first time it is predicted.
On the 2009 badlands POV demo that is 4 landings against the server's 7 — the missing three land in a command whose
acknowledging packet arrives on the same tick it is read, so no frame predicts it. *Measured; the engine skipping the
same three is interpolated from D205's order of reads.* The server's own `m_flFallVelocity` was the control, and it
nearly misled: its zero is networked as 0.03125, so a test for `== 0` counted no landings at all.

## The watcher's own mix: four ConVars the SDK never mentions (D218, B545)

`volume`, `snd_musicvolume`, `snd_mute_losefocus` and `voice_scale` are all engine-side. Not one of them appears in
source-sdk-2013. TF2's own `help` gave their registrations: `volume` and `snd_musicvolume` default to `"1.0"`, both
bounded 0 to 1 and `archive`. `snd_mute_losefocus` is `"1"`, `archive notconnected`, with no help text. `voice_scale`
is `"1"`, `archive`. *Read from the running game.*

**`snd_mute_losefocus` is on by default**, so TF2 goes silent the moment it loses focus, and the viewer now does too.
Only `volume` carries a description ("Sound volume"). Where the engine applies it is closed. This viewer applies it as
OpenAL's listener gain, at the end of the mix, following Quake's `S_TransferPaintBuffer`, which scales the painted
buffer by `volume` just before output. *Interpolated from the engine's lineage.* The instrument is OpenAL Soft's
loopback device, which renders the mix into memory: halving `volume` on a tone that is already playing halves the
rendered level, and 0 renders exact zeros (`AudioOutputDeviceTests`).

**Music was the open question.** `soundchars.h` has prefixes for streaming, voice, sentences, dry mix and spatial
modes, but none for music. So whatever `snd_musicvolume` selects, the selection lives in `engine.dll` (B545).

**Answered from the binary, 2026-10-15: music is a dry sound with no attenuation.** `snd_musicvolume`'s one reader is
the channel-gain routine, FUN_1800292f0. When the channel's bit 0x4 at +0x13c is set and its distance multiplier is
zero, the routine multiplies `snd_gain` by `snd_musicvolume` and by a duck scale. FUN_18002d5c0 sets that bit on
every sound start, and only when the wave's leading sound characters include `#` (`CHAR_DRYMIX`). The walk skips
exactly `soundchars.h`'s other nine characters, has no length cap, and stops at any other byte. Both start paths
(FUN_18002dd10, FUN_18002e990) write a zero distance multiplier only for soundlevel exactly 0. Any other soundlevel,
negative ones included, gives `10^((snd_refdb - sndlvl)/20) / snd_refdist`, which is positive. A soundlevel of 256 or
more takes a different gain branch that never reads the music volume. No path, no soundscript flag and no mixer group
take part. The guess "`#` and a path under `music/`" would have made the path a condition, and the engine never
checks it. A `#` sound at a nonzero soundlevel is not music either. *Read from the binary.* The duck scale (`DAT_1804600e8`, eased in FUN_18002fbe0) is 1 except while the
engine ducks music under speech, and it is not ported.

## Demo voice: five channels, a 100 ms pad, and a gain that applies `voice_scale` twice (B549)

Four voice decoders existed for months and only the probe, the corpus tests and the fuzzer called them. The playback
path between a decoded packet and the mixer is engine code, absent from the SDK, so it was read from TF2's x64
`engine.dll` (2026-10-15). *Read from the binary* for everything below unless marked.

- **The speaker is `client + 1`.** `CClientState::ProcessVoiceData` (`FUN_1801fa0d0`) adds one to the message's
  client and passes that entity to `GetPlayerInfo`, `Voice_GetChannel` (`FUN_180057a60`) and `Voice_AssignChannel`
  (`FUN_180057350`). It also drops a speaker whose name lacks `cl_voice_filter`, and nothing plays unless
  `voice_enable` is set.
- **Five channels and no more.** `Voice_AddIncomingData` (`FUN_180056eb0`) returns early for an index above 4, and
  `Voice_AssignChannel` returns -1 when none is free: a sixth simultaneous speaker is dropped.
- **Assigning a channel resets three things**: its buffer, its `CAutoGain` (`FUN_1800591d0`, called with
  `128, voice_maxgain, voice_avggain, voice_scale`), and a pad of `clamp(voice_buffer_ms, 1, 5000) × 0.001` s.
  `Voice_Idle` (`FUN_180058090`) counts the pad down by frame time and starts the channel's sound when it reaches zero.
  It ends the channel when the buffer runs dry. The ConVar defaults are `voice_maxgain` 10, `voice_avggain` 0.5,
  `voice_buffer_ms` 100, `voice_fadeouttime` 0.1 (`VoiceConVarConformanceTests`).
- **`CAutoGain::ProcessSamples` (`FUN_180058fe0`) normalises per 128-sample block.** It targets
  `32767 / (avg + (max - avg) × voice_avggain)` capped at `voice_maxgain`, and ramps to the target in fixed point
  over the next block. **`voice_scale` lands twice**: the next gain is multiplied by the scale, and a block's current
  gain is that next gain times the scale again. So `voice_scale 0.5` settles at a quarter of the unscaled level.
  Ported as found. The first block always passes at 1.0, because `Reset` starts the fixed gain at `0x80`.
- **The mixer's read fades the tail.** `Voice_GetOutputData` (`FUN_180057dc0`) multiplies the last
  `max(2, rate × voice_fadeouttime)` buffered samples by `1 - k / (N - 1)`, so a run of speech ends on silence.
- **The sound is `VoiceSE_StartChannel`'s** (`FUN_18005a670`): `entchannel = index + 8`, volume 1, pitch 100. A
  proximity channel plays at `SNDLVL_80dB` (`0x50`) from the speaker. Anything else plays at `SNDLVL_60dB` (`0x3c`)
  from the VIEW entity, so ordinary team voice is centred and unattenuated wherever the camera is.

- **The buffer is bounded and the newest audio wins.** Each channel's buffer is `0xac44` bytes, 22050 samples at the
  output rate (`FUN_180002bb0` sizes all five). Its write (`FUN_180016fd0`) always lands; on overflow the read point
  jumps to the write point, so the OLDEST unread samples are lost. The output rate is `Voice_Init`'s
  (`FUN_180058700`): 44100 for `steam` with no rate, otherwise the rate the init carried.
- **A second `svc_VoiceInit` ends every channel**: `ProcessVoiceInit` (`FUN_1801fa2b0`) calls `Voice_Init`, which calls
  `Voice_Deinit` (`FUN_180057510`) first.
- **The gain's fixed-point conversions are `CVTTSS2SI`** (180059121, 18005917d): out of range gives `0x80000000`,
  and the products after it are 32-bit `IMUL`s that wrap. .NET's own float-to-int cast saturates, so `VoiceAutoGain`
  converts explicitly. `voice_scale` is registered with no bounds (the four-argument constructor, flags `0x80`).
- **`Voice_Idle` is passed the host frame time** (`_Host_RunFrame_Client`, the load at 1801a59c6), so the pad drains
  on demo time: a paused demo holds a pending start.

**Seek and pause follow from the buffer.** The buffer only holds what has arrived. Stalled, no packet arrives, so a
voice plays out what had arrived and then starves. After a jump, a step back or a starve, speech resumes at the next
packet that arrives, behind a fresh pad, a fresh gain and a fresh decoder.

**The choices that are ours, not the engine's** — each is a place a listener could tell the difference:

1. **The channel layout assumes playback at the recording's own speed.** *Superseded:* `VoicePlan` was deleted in
   D283 group C, and the presenter now runs the engine's voice channels on the played path (finding 118). As written
   then: `VoicePlan` decides channel assignment, the
   plan's starves and buffer overflow once, in demo time. At another speed the presenter starves and resumes on the
   real transport — the mixer reads on the wall clock, packets arrive on demo time — so slow playback stutters as the
   engine's does, but which of five channels a resume lands on, and overflow at speed, are the 1x plan's.
2. **A channel run is handed to the device whole**, including speech that has not yet arrived. The engine's fade over
   the last `voice_fadeouttime` of what is buffered (FUN_180057dc0) is followed per voice with `SetVoiceGain` as the
   read closes on the end of what arrived — once a frame, where the engine fades per sample — and the voice is
   silenced when the read reaches it. The planned run's own end is faded per sample in the render.
3. **The device resamples `vaudio_speex` only.** The engine writes every packet linearly into a ring at the init's
   rate (`FUN_180056eb0`), and so do the channels for CELT and `steam` (`VoiceChannels`, findings/118, "step 3, the
   write loop ported"). `vaudio_speex` keeps the codec's rate until the owner decides how it follows the old 32-bit
   client (D288), so the device resamples that one.
4. **Steam Voice decoders are fresh per start, like the frame codecs.** The engine hands Steam Voice to
   `steamclient`'s `DecompressVoice`, whose state is not read.
5. **The view entity is `svc_ServerInfo`'s player slot + 1** (`DemoTimeline.RecorderEntityIndex`), not the engine's
   live view entity, which `svc_SetView` can change.
6. **SILK's sample count is one 20 ms frame per Steam SILK record**, from the corpus measurement in findings/02. The
   engine never counts; it decodes.
7. **A decode not ready when the pad drains starts late, skipping what the mixer would have read.** The engine
   decodes each packet as it arrives, so it never waits.
8. **The codec in force is the init a packet arrived under, by stream order** (`SceneVoice.Init`), and Steam Voice is
   decoded by its own audio record whatever the init named.
9. **Pan and gain are fixed when a run starts**, where the engine re-spatialises every mix.
10. **The mixer's clock advances at most 0.1 s a frame** (`snd_mixahead`'s default), so one long frame — a map load —
    does not drain every voice at once. *Interpolated, not read:* Quake's `S_Update_` lineage resumes painting from the
    device's position after a stall rather than painting the gap; TF2's own mixer was not re-read for it.
11. **Not ported (B549):** whatever the engine does with voice during a demo skip (B550). `cl_voice_filter` is ported:
    a case-sensitive CRT `strstr` (`FUN_18031b9dc`) of the filter in the speaker's name at the packet's tick, in
    `ProcessVoiceData` (`FUN_1801fba10`), default "" (`FUN_180011c50`). The speaking indicator is ported, the HUD speaker list and the head label both: a player speaks from their sound's start
    to their channel's free, `VoiceStatus` 1 and 0 in `Voice_Idle` and `FUN_180058bb0`. A `Voice_Init` mid-speech now stops every voice at its tick (`VoiceSpurt.EndTick`, the next init
    after the spurt's own, so the signon's — before all voice, its tick not ordered against the game's — is never read).

**Measured 2026-10-16.** On the heaviest voice demo in lcor (`2013-08-23-20-53-blu_vs_red-cp_granary.dem`: 6,861
packets, 2.39 MB of voice, 908 spurts), the plan's heap is 0.56 MB and it lays out in 46 ms in Release — so it runs off
the frame. The largest single render is 0.45 MB; the five largest together, the most five channels hold, 2.05 MB;
every render at once, which the first version kept resident, would be 49.6 MB (`voice-memory` probe). *Superseded 2026-12-20:* the plan and the probe are gone (finding 118, "Who has been
speaking rides the host").

**Not measured in TF2.** The task asked for slow playback in TF2 at `host_timescale 0.25`. The current client would
not play the voice demos available: z1800 and the 2020 ETF2L SourceTV demo both end at load with
`CL_ParseClassInfo_EndClasses: CreateDecoders failed`, and the 2026 recordings in `tf/` are the owner's own and hold
no voice. So the stutter is read from the binary (the mixer's read in `Voice_GetOutputData` against the arrival in
`Voice_AddIncomingData`), not heard.

**Output-level check:** `CorpusVoicePlaybackTests` plays the committed `z1800.dem` (806 `vaudio_celt` packets) through
the presenter. It asserts that the set of (entity, channel, start tick) started equals the plan's, and that every start
carries speech.

## A seek is a skip, and a skip still starts the static sounds (B550)

**What this project believed first.** A seek silenced everything and then re-established the loops that `LiveAt`
said were still holding a channel. That rule was invented, and it was wrong in three ways. A skip ahead in TF2 stops
nothing, so a music one-shot mid-song played on. A static one-shot in the skipped ticks plays, and ours dropped it as
"not re-established". A dynamic loop in the skipped ticks never plays, and ours re-established it.

**What the engine does.** Each point below is read from engine.dll build 11191711, from the decompile.

- `CDemoPlayer::SkipToTick` (FUN_180074e10) handles a target behind the current tick by calling `StartPlayback`
  through vtable +0x28 (FUN_180074ed0, logged as "DemoPlayer: Reloading demo file"). It then sets the skip tick and
  reads ahead from the start. A target ahead only sets the skip tick. A demo opened at a tick is a `StartPlayback`
  followed by a skip.
- `StartPlayback` begins with `SCR_BeginLoadingPlaque` (FUN_1800e9ba0). That function calls `S_StopAllSounds( true )`
  (FUN_18002ffb0, `snd_dma.cpp`, logged as "Stopped sound %s"). A skip back therefore stops every channel; a skip
  ahead stops none.
- `CL_DispatchSound` (FUN_18008caf0) drops a sound while `IsSkipping()` (vtable +0x48) is true. It lets a sound
  through only if `channel == CHAN_STATIC` (6) or the sound carries `SND_STOP` (4). Static sounds therefore start, and
  stops still stop. Every dynamic sound, a loop included, is gone.
- `S_StartStaticSound` (FUN_18002f4c0) uses the first channel from 0x40 whose sfx is null. If there is none, it
  grows `total_channels`. At `MAX_CHANNELS` (0x80) it logs "total_channels == MAX_CHANNELS" and starts nothing. So
  there are 64 static channels. A skip back on a long demo can fill them.

**How many, measured** (`static-sounds` probe, production timeline, waves read through the install):

| demo | static one-shots | static loop starts | static stops | loops live at the end |
|---|---|---|---|---|
| `demostf-cp_process_f12-2026-08-08-2207` | 7,782 (4,415 s of sound) | 263 | 194 | 6 |
| `demostf-pl_upward_f12-1491354` | 12,389 (7,803 s) | 630 | 831 | 4 |
| `20171113_2240_cp_badlands_red_blu` | 2,566 (1,825 s) | 133 | 196 | 1 |

So **the first port was wrong in a way the review caught**: it dispatched a skip's statics all at its landing. A skip
from the start of f12 then hands 7,782 one-shots to 64 channels in one frame. The oldest take them, and the map's six
hums find none free. The engine dispatches as each batch is read, a frame a batch (`DemoSkip`), with the mixer running
between. A one-shot that ends between two frames frees its channel for the next.

**Ported.** `RunSkipFrame` hands each batch to `SoundPresenter.SkipFrameRead`. The next pass, during the skip, runs
`PlaySkipFrames`: a reload stops everything first (`SkipWalk.ReloadPending`, set by a walk that began behind or by a
`Retarget` back). Then the batch's statics and stops start, and the playing sounds follow the listener. The landing
(`Update`) goes on from where the frames read and stops nothing they started. With no walk, as in a skip within one
frame, the landing does it all: it stops on a reload (an open, a move back, a skip that reloaded, B708) and dispatches
from the start or from the last played tick. `AudioOutput` refuses a 65th static voice. `LiveAt` is deleted, along
with the one-shot refusal it needed.

A batch read in the frame that lands, or while nothing could hear it, starts at the landing before the landing goes on.
A skip abandoned, or a landing sat out, leaves no batch for the next. A frame that reads several batches
(`DemoSkip.BatchesThisFrame`) dispatches them back to back. That is *interpolated* as the engine's read loop within one
frame, with the mixer running only between frames.

**Voice follows the same rule.** `VoicePresenter.Update` takes `stopped`: only a reload ended its channels, so a skip
ahead keeps following the voices still playing. Before, it forgot them unstopped. Its `Resume` no longer queues again a
spurt still playing, which would have started a second voice. *That path has no test of its own.*

**Tests:** `SoundPresenterSkipConformanceTests` and
`AudioOutputDeviceTests.Play_OnTheStaticChannelWithAllSixtyFourTaken_StartsNothingAndAStopFreesOne`. The presenter's
tests were made to fail three ways: by letting dynamic sounds through, by stopping on a skip ahead, and by a landing
that ignores what the frames did.

**Not ported, and named.**

- A sound the client emits by script name (one with a `WaveDraw`, a temp entity's) is not an `svc_Sounds`. It is left
  to the deck's skip rule (B504), which deals it and plays nothing. Whether the engine plays a reliable temp entity's
  sound fired during a skip was not read. The landing frame's own emitted sounds are dropped on any jump, as before.
- Whether the loading plaque's `S_PreventSound` (FUN_18002cba0) blocks the signon's own sounds was not read. Opening a
  demo at its first tick therefore dispatches statics only, where the engine, not skipping, might play everything.
- The soundscape's loops are `EmitAmbientSound`, which takes a static channel in the engine. Here they sit on keys of
  their own and do not count against the 64.
- Whether voice data read during a skip is dropped was not read. The voice repositions, as it did.

## The speech ducker: voice chat ducks, TF2's own voice lines cannot (B719)

`snd_ducking_off` defaults to 1, so in stock TF2 nothing ducks; a config that sets 0 turns on a ducker the SDK never
mentions. *Read in disassembly*, build 11191711: `S_Update` counts the active channels whose source answers
`IsVoiceSource`, keeps the loudest speaker volume on the 0-255 scale, and above `(int)(snd_duckerthreshold × 255)` moves a
duck toward `snd_ducktovolume` at `(1 − snd_ducktovolume) / time` a second, the attack time going down and the release
coming up. The paint multiplies every channel that is NOT a voice source by the duck as an integer over 256.

**The filing had the rate's numerator as the current duck.** It is the register holding the constant 1.0, loaded long
before; the rate is fixed per setting, which is what makes the attack and release times the time to cross the whole
range.

**Which sources are speech is the part with no prior art.** `IsVoiceSource` is a virtual on the audio source: demo voice
chat (`CAudioSourceVoice`) always says yes; a wave says yes when its sentence's `OPTIONS` carry `voice_duck 1`; an MP3
always says no. TF2's 12,668 MP3 voice lines therefore never duck the game, whatever their sentences say; of its 60
cached voice-archive waves, four do (the scout's motorcycle taunt and one soldier tank war cry). HL2's own voice archive,
read by the same census as a control, has 1,446. The ducker was built for HL2's scripted dialogue and survives in TF2
mainly as "other players' voice chat turns the game down". `SpeechDucker`, `AudioOutput.Update`; RISKS B719.

## The voice overdrive: the other duck, the one that is on by default (B549)

There are two ducks, and the one filed as not reaching a demo is the one that always does. B719's reading of the paint
said the overdrive scale "drops only while the local player transmits voice". *Read in disassembly*, build 11191711:
`ProcessVoiceData` (`FUN_1801fba10`) calls `Voice_AssignChannel` (`FUN_180058640`) for every incoming speaker, and
assigning ends in `VoiceSE_StartOverdrive` (`FUN_18005ba20`). The local transmit path (`FUN_1800568f0`) calls it too,
which is probably where the first reading stopped. So the stock client — `snd_ducking_off 1`, nothing from B719 — still
halves the game under voice chat.

- **On while a channel is assigned, not while it sounds.** The flag is set at assignment, which is the first packet's
  arrival, so the 100 ms pad already ducks. `Voice_Idle` (`FUN_180059380`) counts channels still in use and calls
  `VoiceSE_EndOverdrive` (`FUN_18005b880`) at zero, then `VoiceSE_Idle` (`FUN_18005b890`) with the host frame time.
- **The ramp** moves a timer by the frame time toward `voice_overdrivefadetime` (0.4) while on, back toward 0 while
  off, and at rest returns early with the scale at 0x100. Otherwise the scale is
  `(int)(256 / ((0.5 - 0.5 cos(t / fade × π)) × (voice_overdrive - 1) + 1))`: 170 at half time, 128 at full.
- **The paint takes the smaller** of this and the speech ducker's scale (`FUN_180041fb0`), never the product.
- **`voice_enable 0`** sets the scale to 0x100 and leaves the timer (`FUN_180058800` → `FUN_18005ba30`).
- **Demo time.** Because it is the host frame time, a paused demo holds the duck where it is.

*Not verified by listening.* The filing's address (`FUN_18005a5a0`) had moved: in this build it holds a Windows mixer
helper, found by the ConVar's own registration (`voice_overdrive` at `0x180521000`) and the only code reading its value.
`VoiceOverdrive`, `AudioOutput.VoiceIdle`, `VoicePresenter.Assigned`; RISKS B549.

## A channel's volume is an integer that ramps, except on its first frame (B724)

*Read in disassembly*, build 11191711. Each frame `S_Update` spatialises every channel, and the spatialiser sets each
speaker's volume as an integer target and steps the float the paint reads toward it: under 5 apart it is set at once;
otherwise it moves by the difference × frame time × 1/0.07, clamped to 20 a frame, and stops on the target. So a volume
change has a time constant of 70 ms (arithmetic from the read constant 14.285714 = 1/0.07, not measured) and a large one
moves at most 20 of 255 a frame. Below 2 the volume becomes `2v − 2`
before it is truncated, so anything under 1 is silent; the filing had the truncation first, which gives the same integer
for 1.5 and a different one for 1.25.

**What escapes the ramp is a new channel, and only that.** One flag bit, set by the channel's activation and cleared
by its first spatialisation in game, sets the volume at once; no other writer sets it, so a `SND_CHANGE_VOL`, a loop's
distance and the music volume all ramp. The frame time is the sound services' own, the real frame time unless a movie
is recording. With `snd_defer_trace` at its default the activation spatialises once with the flag clear and sets it
after, so the first spatialisation that snaps is the next `S_Update`'s; the paint sees the target either way.

**The ducker measures where the ramp is, not where it is going**: it reads the current volumes after the channel is
spatialised, so speech being turned down keeps ducking while it falls. And the voice mixer's fade over the end of what has
arrived is in the samples, outside the ramp; ported as a fade beside the channel's volume rather than a gain, which the
ramp would have smoothed into a lag of about its time constant and left volume at the cut (reasoned from the constant,
not measured). `SpeakerVolume`, `AudioOutput.Update`,
`AudioOutput.SetVoiceFade`; RISKS B724.

## The pan is a headphone law with a 1.5 power curve, and the cvars that name it do nothing (B724)

*Read in disassembly*, build 11191711. **What this replaced was ours**: a constant-power sine/cosine pan driven by the dot
product with the listener's right vector, written when `SND_Spatialize` was thought out of reach. It put a sound ahead
at 0.707 in each ear. The engine puts it at 0.646.

**TF2 opens its device as headphones by default.** `snd_surround_speakers` is "-1"; the sound init asks the XAudio2
device for max(that, 0) = 0 speakers, and a request for 0 is what sets the device's headphone flag, with two channels.
On that device the panner takes the sound's bearing from the listener's **right** vector, so 0° is the right ear and
180° the left, and gives each ear `s + (0.9 − s) × mono`, where `s = 1 − FastPow(d / 180, 1.5)` and `d` is the ear's
angle from the sound. A sound in one ear is 1 there and 0 in the other; ahead or behind, 0.646 in both (headphones
cannot tell the two apart, and the engine does not try). Elevation past 45° pushes toward mono at 1/45 a degree, so a
sound straight above is 0.9 in both ears.

**`FastPow` is not `pow`.** It is mathlib's bit trick: the float's bits read as an integer give a log2, a quadratic
corrects it, and the result's bits are built the same way back. 0.5^1.5 comes out 0.3537674 against 0.3535534. Ported
bit for bit, with the constants read from the binary.

**Three things that looked like inputs and are not.** `snd_headphone_pan_exponent`, `snd_headphone_pan_radial_weight`
and their surround twins are console commands whose callback writes a global nothing reads; the panner's 1.5 and 0.9
are constants. A dead cvar that a config can set is exactly the kind of knob that would have been wired up "for
parity" and changed nothing in the engine.

**Mono is where the surprises are.** The weight starts at 1 for a sound with no distance (soundlevel 0) and for an
omni one, `@`. Which spatial character a sound has is not "the first": the engine rescans the leading characters once
for each of `>`, `<`, `^`, `@`, `)`, and the later scan wins, so `)@` is `)`. And **a stereo wave with no spatial
character becomes `@`**, unless it is music or the local player's: a stereo file played in the world is heard in
both ears, not panned. That rule is set where the wave is attached to the channel, nowhere near the panner, and was
found by following who writes the character the panner reads.

**A volume for each ear**, as the engine keeps one per speaker: OpenAL has one gain a source, so a voice became two
sources, one playing the sound's left channel alone and one its right, started in one call. Each ear then rounds,
snaps and ramps on its own, and a pan is a pair of gains that can move, where before it was baked into the samples.

**Ported since, the same day** (RISKS B724): every channel is re-gained and re-panned every frame from where its entity
now is; the view entity's own sounds are 12 units ahead and summed into both ears when fully mono; a sound turns mono
inside its model's radius; a non-positioned soundscape loop is 0.9 in each ear; and `snd_surround_speakers 2` takes
the two-speaker law, four virtual speakers folded to two. **Still ours:** surround settings (4, 5, 6) play the
two-speaker law on this stereo output. (A parented entity's sound goes with it since B945, by its abs origin.) `SpeakerPan`;
`SpeakerPanConformanceTests`.

## 64 dynamic channels, and which one a new sound steals (B730)

**What was believed first.** Every dynamic start became a new voice, and nothing capped them. The engine's limit was
known, `MAX_CHANNELS` 128 of which 64 are static (B550), but the dynamic half was taken as "enough". It was not a
problem until B724 made a voice two OpenAL sources. **Measured** 2026-11-13 on this machine: the Creative router
`AL.GetApi()` loads ahead of OpenAL Soft holds 256 sources, so of 200 voices 128 started and 72 were refused, the
newest first. The engine would have stolen an old channel and played the new sound. Asking for more sources with
`ALC_MONO_SOURCES` did nothing on that router.

**The address was wrong as well.** `SND_PickDynamicChannel` had been cited as `FUN_18002a330` in six places. That
address is the tail of `SND_Spatialize` (`FUN_180029440`, `0x180029440-0x18002a3d0`). The real function is
`FUN_18002a480`. It was found from `voice_steal`: the ConVar is registered at `FUN_180002180` with default `"2"`
(`0x18036019c`) and flags 0. Its value pointer (`DAT_1804a64b8`) is read only at `0x18002a8c9` and `0x18002a957`,
both inside `FUN_18002a480`, and that function's one caller is `S_StartDynamicSound` (`FUN_18002e6e0`, which logs
"S_StartDynamicSound: %s volume > 255"). *Read from the decompile and checked against the disassembly; the SDK checkout
has no `snd_dma.cpp`.*

**What it does.** It walks channels 0 to 0x3f, and for each that holds an sfx:

1. If the start is not `CHAN_AUTO`, it looks for the busy channel of the same source (not −1) and the same entchannel.
   `CHAN_REPLACE` (−1) matches the busy channel's own entchannel unless that is 2, 5 or 7. A match is handed back to
   be reused, before any of the rules below.
2. `CHAN_VOICE` (2), `CHAN_STREAM` (5) and `CHAN_VOICE2` (7) are never candidates (mask `0xa4`).
3. A channel from the local player is passed over for a start from any other source. The sound services' +0x48 is
   `FUN_180018f30`, `source == player slot + 1`. That is the player slot, not the view entity, so SourceTV has one too.
4. A channel playing the same sfx is counted. Its volume is `(int)max(0, the 12 speaker volumes)`, and the quietest is
   kept, with a tie going to the one with fewer samples left.
5. Everything else is a candidate. The first empty channel is remembered as free.

After the walk:

- **The same-sound steal runs before the free channel is used.** With `voice_steal` above 1 and four copies of the
  sound playing (three if the new wave loops), the quietest copy is stolen even when channels are free. There is one
  exception: if that copy is nearer the listener than the new sound, the new sound gets nothing, unless it is
  `CHAN_WEAPON`. Distances are compared squared, summed y, x, z. A new sound exactly at the listener always takes it.
- Otherwise the first free channel.
- Otherwise, if `voice_steal` is 0, the first candidate. If not, the first candidate with volume below 5. Failing that,
  the one with the least time left: samples left over the sample rate. A looping wave counts its sample rate, so it
  always reads one second. `snd_show` (`FUN_180030870`) prints that same quotient as `timeleft` beside `looped`.
  Source vtable +0x28 is the rate (`S_StartDynamicSound` checks it against 11025, 22050 and 44100) and +0x40 the count.
- Otherwise nothing, and the sound does not start.

**What surprised.** The rule that most affects what you hear is not the cap. It is the fifth-copy rule: a fifth
copy of one sound started while four still play silences the quietest of them, or is itself silent if that one is
nearer. A test of "64 voices then one more" would never have found it.

**Ported.** `DynamicChannelPick.Pick` is the walk, a pure function over the 64 slots
(`DynamicChannelPickConformanceTests`). `AudioOutput` keeps each dynamic voice in a slot and frees a voice that has
ended before it picks. It reads each slot's speaker volumes, the OpenAL sample offset and the origin, and frees the
voice in the slot it is given. That replaces the old per-(entity, channel) stop for dynamic sounds. `SoundPresenter`
passes each start's origin, the listener and whether the source is the local player (`IAudioSink.PlayAt`). Every pass
it moves each followed voice's origin with its entity (`MoveVoice`), as `SND_Spatialize` moves `ch->origin`.
`voice_steal` is in `EngineConVars`. The soundscape's loops are static in the engine (`EmitAmbientSound`, and
`CHAN_STATIC` at `c_soundscape.cpp:1170`), so they are kept out of the dynamic 64. The sources a voice holds now stay
at 128 voices, 256 sources, on any device.

**Not ported, and why.** When B730 landed, no start here waited on a delay, because `SoundPresenter` did not read
`SceneSound.DelaySeconds`. So the engine's handling of channels started with a delay had nothing to act on. Both that
handling and the loop keep below are now ported (B732, next section). `SND_DO_NOT_OVERWRITE_EXISTING_ON_CHANNEL` still
has nothing to act on, because `SceneSound` does not carry it. A voice-chat channel starts without an origin, so it
counts as at the listener in a distance comparison. That comparison only arises between copies of one sfx, which voice
chat never has. **Seen in passing:** after the pick, `S_StartDynamicSound` leaves a looping sound playing if the same sfx
is started again on the same source and channel. It does not restart it. Ours restarted it, until B732.

## Delayed starts, and a loop started again (B732)

**What was believed first.** The B730 port described flag 0x20 at `ch +0x13c` as "a channel waiting out a delayed
start". It is not a waiting state. `S_StartDynamicSound` (`FUN_18002e6e0`) sets it for a delay of either sign: at
`0x18002efbc` for a positive one, and at `0x18002f05d` for a negative one. Nothing clears it but `S_FreeChannel`'s
memset of the whole 0x140-byte channel (`FUN_180045cc0`). So it marks a channel *started with* a delay, for that
channel's whole life. *Read from the disassembly.*

**Where the delay comes from.** `CL_DispatchSound` (`FUN_18008caf0`, `0x18008cd57-0x18008cd9c`) hands the sound's
`fDelay` on as `params.delay` unchanged, unless the sound carries `SND_DELAY` (0x10) and the delay is above -0.1f (the
constant at `0x18037b9dc`). In that case the delay is replaced by
`S_ComputeDelayForSoundtime(fDelay + last server tick time − (ticks this frame − 1) × interval, CLOCK_SYNC_SERVER)`, and
a result at or below 0 becomes 1e-6 (`0x358637bd`). That leaves no wait, but the channel is still flagged as started
with a delay. A negative `fDelay` is how the server says "already this far in". `soundinfo.h:345-356` reads it, ×10 when
negative, less the 0.1 offset `WriteDelta` added.

**Ticks this frame is 1 for a demo, which was first taken as the ticks a pass crosses.** The first port subtracted
(ticks the presenter's pass advanced − 1) intervals. The review asked about the order of that count; reading where the
count is written settled it instead. `_Host_RunFrame` (`FUN_1801a5eb0`) writes `DAT_180472a74 = 1` on its
single-threaded path (`0x1801a62c3`). It writes the previous frame's count only on the threaded one (`0x1801a6774`).
`FUN_1801a4860` chooses the threaded path only for an active local server with more than one client. A demo has no
server, so the term is 0.

**The clock.** `S_ComputeDelayForSoundtime` (`FUN_18002b110`) maps a server time onto the mixer's painted time:
1. With no latch, it takes one: the base is the sound's time less one tick, against the painted time now.
2. The delay is the sound's time past the base, in whole mixer samples, less the samples painted since the latch, plus
   `snd_delay_sound_shift` (0.01, registered at `FUN_180001960`).
3. Before the base, or more than 0.2 s out either way, the latch is dropped and the answer is 0.

The mixer's channel list (`FUN_180040420`) drops the server latch through `FUN_180030850`, its only caller, in three cases:
- No listed channel has both 0x20 and 0x40 (from the server). Voice-chat channels, sentences and source -2 don't count.
  So the latch lives only while a delayed server sound does. A channel still waiting on its data has already left the
  list by then: the mixer's ready test, vtable +0x60, is at `0x18004064a`, and the flag test at `0x1800407e3`. So a sound
  waiting on its wave holds nothing.
- `host_frametime_unbounded > host_frametime`: `movss [0x1807571b0]; comiss [0x1807571ac]; ja`,
  `0x180040911-0x180040920`. Both values are written by `Host_FilterTime` (`FUN_1801a1920`). The first is clamped to
  0.1 s (to 0.1 × the timescale under `host_timescale` or demo playback). The second is not. So the test means "this
  frame was clamped": a real frame longer than a tenth, at any timescale.
- The game is paused (sound services +0x78, the `jnz` at `0x18004090f`). Not ported.

**When, in the frame, and the first port had the order backwards.** The list is built in `S_Update`'s paint, once a
host frame. `_Host_RunFrame` (`FUN_1801a5eb0`) runs the client step first, and `CL_DispatchSound` times the frame's
sounds there. Then its "_Host_RunFrame_Sound" scope calls `FUN_180030870`. So a sound is timed against the latch as the
previous frame's paint left it.

The first two ports ran the rule in `Reclaim`, which the presenter calls before it dispatches. They dropped the latch
before the frame's own sounds were timed. They also measured the "frame" as painted time between passes, which a split
render block halved. The rule now runs in `AudioOutput.Update`, which the viewer calls last each frame. It is given the
host frame's real length.

`S_StopAllSounds` does not touch the latch. `DAT_1804a7570` is referenced only by `FUN_18002b110` and `FUN_180030850`.
After a seek, the next frame's paint drops it, because nothing is left to hold it.

**The ducker counts a voice source still waiting out its delay.** `S_Update`'s walk (`0x180030cb0-0x180030d69`)
spatialises every listed channel and counts a voice source (+0x30) by its speaker volumes, with no test of the startup
delay.

**What surprised.** *Arithmetic from the rules above, not measured:* the absolute delay barely matters. The first
`SND_DELAY` sound after a quiet spell always waits one tick plus the 0.01 s shift, whatever it carries. Only sounds that
overlap it are spaced by their server times. A delay that would put a sound more than 0.2 s from the latch plays at once.

**Not a timescale guard.** The review asked whether either unported drop guards `demo_timescale` or `host_timescale`.
Neither does. `Host_FilterTime` multiplies both frame times by the same scale, so steady fast or slow playback never trips
the clamp test. The server time outruns or lags the mixer, the delays ramp to ±0.2 s, the latch drops, and the cycle
repeats. That sawtooth is the engine's. *Read; not measured in TF2.*

**The start.**
- *Dynamic* (`0x18002ef7c-0x18002f063`): samples are `(int)(delay × rate)`.
  - Above 0, the mixer is told to wait that many samples (vtable +0x50, `FUN_18004f6d0`, which stores it at mixer
    `+0x2c`). `CAudioMixerWave::MixDataToDevice` (`FUN_18004f0c0`) pays the wait from `+0x2c` in the pass's output
    samples, as silence, before it reads a source sample. `MIX_PaintChannels` (`FUN_180042870`) calls
    `MIX_MixChannelsToPaintbuffer` once per rate, `(…, 0x2b11, 0x2b11)`, then 0x5622, then 0xac44. Each channel is mixed
    in the pass of its own rate, so the wait is samples / rate seconds and pitch does not stretch it. *Read in the review,
    which had left these two functions unchecked.*
  - Below 0, the skip is the negated count, taken modulo the sample count when the wave loops. A skip of the whole wave
    or more frees the channel and starts nothing, after the channel was already taken. Otherwise the mixer skips that
    many source samples at pitch 1 (vtable +0x10, `FUN_18004f6f0`, which sets the pitch to 1 around the mix).
- *Static* (`FUN_18002f4c0`) scales by pitch: samples are `(int)(pitch × 0.01 × rate × delay)`. Only its positive path
  sets 0x20 (`0x18002fbf3`). The count is paid the same way as a dynamic start's, so a static start waits pitch × delay.
  At pitch 50 and delay 0.2 that is 4410 samples, 0.1 s, against 0.2 s for a dynamic start.
- *When it is computed.* `CL_DispatchSound` computes it at `0x18008cd57`. That is before `S_StartSound` branches on
  stop and alter (`flags & 7`, `0x18002e7fd`), and before the skip return (`0x18008cdc2`).

**The pick, with a delay-started channel** (`SND_PickDynamicChannel`, `FUN_18002a480`):
- An exact (source, entchannel) match flagged 0x20 is not reused. It is gathered and weighed as nothing else
  (`0x18002a57a-0x18002a59a`). A plain exact match later in the walk returns at once (`0x18002a7b2`), and anything
  gathered before it is told nothing.
- After the walk, each gathered channel's `+0xa8` is set to the new start's painted time, unless it already holds an
  earlier one, compared unsigned. The value is `(uint)(long)(delay × 44100f + paintedtime)` (`0x18002a725-0x18002a82f`).
  `MIX_MixChannelsToPaintbuffer` (`FUN_180040ae0`, `0x180040ef1`) frees the channel when a mix reaches that time. A value
  of 0 means unset, so a new start at painted time 0 with no delay frees nothing. Otherwise the old sound plays until the
  new one begins.
- With two or more gathered, the one with the least samples left is reused, the first on a tie (`0x18002a810-0x18002a8bd`).
  One gathered falls through to the usual rules, and a free channel is taken.
- A same-sfx copy flagged 0x20 raises the copies the steal needs from four to five (`setnz bl; add ebx, 4`,
  `0x18002a8f1-0x18002a900`). A looping wave still needs three, set after the five (`cmovnz`, `0x18002a95e`).

**The loop keep** (`0x18002e8a4-0x18002e8df`, straight after the pick). If the channel the pick gave holds an sfx whose
source loops (+0x58), on the same source (+0xac), the same entchannel (+0xb0) and the same sfx (+0x8), the start jumps to
its exit and returns 0. The loop plays on. Otherwise the channel is freed and the new sound takes it.

The pick has already written `+0xa8` on every channel it gathered, the one it returns included (`0x18002a7e9`,
`0x18002a82f`). So when that kept loop was one of two or more delay-started copies, the mix frees it at the new start's
time anyway. That looks like a bug, but the engine does it; ours does the same, and a test pins it.

**Ported.**
- `SceneSound.ServerTimed` carries `SND_DELAY`, and `SceneSound.FromServer` carries `params.fromserver`.
- `SoundPresenter` asks the sink for the delay once, when the sound is dispatched (`IAudioSink.DelayFor`). It then
  carries the answer as a plain delay. The engine asks once in `CL_DispatchSound`, and a channel waiting on its wave
  keeps what it got: its mixer pays the wait only once the channel mixes. The first port asked again at each retry, with
  the old tick against the current clock, which dropped the latch every other delayed sound depended on.
- `ServerSoundClock` is the latch.
- `AudioOutput` keeps a painted clock, a `long` at 44100: real time on a speaker, rendered frames on the loopback.
  - `Reclaim`, `Play` and `Render` (at every due point in its block) free what is due and start what is due.
  - The latch drops run once a host frame, in `Update`, against the host frame's length.
  - `snd_delay_sound_shift` is a setting, read at each start.
  - A waiting voice holds its channel with its sources unstarted.
  - A negative delay is an `AL_SAMPLE_OFFSET`.
  - The `+0xa8` free times are kept per voice.
  - Each refusal is named (`StartRefusal`).

The rules are in `ServerSoundClockConformanceTests`, `DynamicChannelPickConformanceTests`,
`AudioOutputDelayConformanceTests` and `SoundPresenterChannelPlaceTests`.

**Interpolated.** The tick time is the demo's tick × the interval. Any constant offset from the engine's tick count is
cancelled by the latch.

**Not ported.**
- On a speaker, the waiting voice starts at the first `Reclaim` or `Play` past its time, so up to a frame late. Doing
  better needs a device clock, and the Creative router that `AL.GetApi()` loads has no `ALC_SOFT_device_clock`.
- The latch drop while the game is paused.
- A dynamic sound dropped by a skip is never dispatched here, so it never latches the clock as the engine's timing of
  it could.

## Every channel is re-spatialised every frame, and only an entity's channel asks for a radius (B731)

*Read in engine.dll* (`SND_Spatialize`, `FUN_180029440`). The client is asked where a channel is on every pass,
through `GetSoundSpatialization`, vtable `+0x10` of the sound services. The model radius is a field of that request
(`local_f4`), and it is filled in only when the channel's source is not 0 and its radius is still 0
(`local_160 != 0 && param_1[0x46] == 0.0`). So a world-sourced channel never takes a radius. That covers a positioned
soundscape loop, which is `SOUND_FROM_WORLD` (`c_soundscape.cpp:1177`). Its mono weight is therefore the one it
started with, for as long as it plays.

Nothing in the function distinguishes a soundscape loop or a voice channel from any other channel. Every channel the
mixer holds is panned again each frame by the device's law, against the listener's current right vector.

Two of our channel kinds were panned once at their start, so turning round left them in the wrong ear (B731):

- **Soundscape loops.** Each loop now keeps its voice and mono weight and is re-panned with each re-gain.
- **Proximity voice chat.** A proximity voice now joins the channels the sound presenter follows, so it follows its
  speaker, takes the speaker's model radius and the view-entity rule, and is re-panned and re-gained like any channel.
  Its start is spatialised the same way, so its first pass does not step.

A non-proximity voice is sourced at the view entity, at the ears (`VoiceSE_StartChannel`, above), so no turn moves its
pan.

## Two ways into the sum, one way out: local, dry, and `SND_SPEAKER` (B724)

*Read in the decompile and disassembly* of engine.dll build 11191711, and *read from published source* where the SDK
holds it. B724 had ported "the view entity's own sounds are summed into both ears" and filed two notes as
interpolations. Reading every branch of the two functions turned the two notes into five rules, two of which were
never filed.

**Where the flag comes from.** `SND_SPEAKER` is bit 6 of a sound's flags (`soundflags.h:125`). One piece of published
game code sets it: `env_microphone`, which plays what it hears again from its speaker entity with the original emitter
as `m_nSpeakerEntity` (`envmicrophone.cpp:479-493`), and refuses to hear a sound that already has it (`:444`). The
flags field is 11 bits on the wire, so the bit travels; `CL_DispatchSound` (`FUN_18008caf0`) passes the flags as they
arrived; and both starts, `S_StartDynamicSound` (`FUN_18002e6e0`) and `S_StartStaticSound` (`FUN_18002f4c0`), copy
bit 6 into bit 3 of the channel's `+0x13c`. Our timeline kept the speaker entity (for the mouth, B513) and dropped the
flag.

**Every place the channel bit is tested.** Found by searching for the byte forms of the test, with the sum's own test
as the control. The first form searched (`test byte ptr [reg+0x13c], 8`) did not find the control, which loads the
byte with `movzx`; the second form did.

| where | what it does |
|---|---|
| both starts (`0x18002ec0a` in the dynamic one) | a channel with the bit whose wave **loops** is freed: "Speaker ignored looping sound". It never plays. |
| `FUN_180027560` (`0x18002757e`) | the sum is skipped |
| `FUN_180040420` (`0x1800406d3`), `FUN_180040ae0` (`0x180040ca1`), `FUN_180042870` | the mixer keeps such channels out of the main pass and mixes them into paintbuffer 5 by themselves |
| `FUN_180040ae0` (`0x180040d63`) | the mouth asked for is the speaker entity's (B513, already ported) |
| `FUN_18002b900` | copied out for the active-sounds list; no behaviour |

**The sum has two triggers, and we had one.** `SND_Spatialize` (`FUN_180029440`) calls `FUN_180027560` with two
booleans. The first is *local*: `soundsource == -2 || soundsource == GetViewEntity()`, outside tool mode. The second
is *dry*: the channel's name has `#` among its sound characters (bit 2 of `+0x13c`, set by `FUN_18002dc10`) and it has
no distance multiplier. **Dry clears local**, so the view entity's own music is spatialised where it stands, but it is
still summed. On a device of fewer than three speakers both triggers do the same thing: when the mono weight is 1 or
more, each ear takes the sum of the panner's outputs times 1. So `#` music at soundlevel 0, which the panner gives 0.9
and 0.9, is 1.8 in each ear, from any entity. Ours was 0.9. This was not filed: the B724 port read the function for the
view entity and did not ask what the second argument was.

**-2 is `SOUND_FROM_UI_PANEL`** (`IEngineSound.h:29`), and it is local in every way the view entity is: 12 units
ahead, its gain taken there, summed. `FUN_18002db70` tests it before it asks for the view entity, so a UI panel's
stereo wave is never made omni. The mixer and the mouth code test it too (`0x1800407ec`, `0x180040cea`, `0x180047e86`):
a panel's sound is one the mouth code takes whatever its channel.

**No demo can carry -2.** `SoundInfo_t::WriteDelta` writes an entity index of 31 or less in five unsigned bits
(`soundinfo.h:167-171`), so -2 would arrive as 30. The published client emits it from the class menu's music and the
player model panel (`tf_classmenu.cpp:821`, `tf_playermodelpanel.cpp:1953`), neither of which a demo records.
**So the -2 half is not ported.** It was, for a day, as one `||`; a review asked whether a branch nothing can reach
should exist. The project's rule is that code production does not read is dead (D180), and this had no reader: no
message, no emitter of ours, and no client sound this viewer reproduces that the engine emits from a panel. Parity of a
rule nobody can run is a comment, so it is one, on `SpeakerPan.Traits`, with the addresses here for whoever adds an
emitter.

**Local also means 2 dB on the weapon channel.** After the distance gain, a local channel whose entchannel is 1,
`CHAN_WEAPON` (the test at `0x18002a095`), is multiplied by 1.2589254 (the float at `0x18036137c`, 10^(2/20)). The
local player's own gun is louder than anyone else's at the same distance. Not filed either, and not ours until now.

**What local skips, and we port neither side of:** the `>` directional branch, the `dspface` and `distmix` DSP
weights (left at 1 and 0), and occlusion (`FUN_180027ec0` answers 1 for a local channel).

### What the review of that port found (2026-11-14)

**The refusal was in the wrong place, and the place matters.** The first port returned from the presenter before the
sink was asked. The engine's test sits late in `S_StartDynamicSound`: after `SND_PickDynamicChannel` (`FUN_18002a480`)
has named a channel, after the loop keep (`0x18002e8a4-0x18002e8df`) and the free of whatever that channel held
(`FUN_180045cc0`), after the wave is loaded, at `0x18002ec0a`. So a speaker's looping sound plays nothing **and has
already cut off what its entity's channel was playing**; ours left the old sound running. The refusal is now the
sink's (`AudioOutput.Play`, `StartRefusal.SpeakerLoop`), after the pick and before the delay, which the engine reads
inside the branch the refusal skips. A loop already playing there is kept first, as in the engine. The static start
makes the same test on a channel that replaced nothing. Moving it also gave it the outcome every other refusal has:
the first port had borrowed "silent at its distance", which a retry's log line then said of a sound that was not
silent.

**Dry is not music, by one soundlevel.** The first port fed the dry trait from `SoundGain.IsMusic`, whose citation
names a different function and a different bit. They are the same walk: `IsMusic`'s addresses are an earlier build's,
and in this build it is the first loop of `FUN_18002dc10`, which steps over `! * ?` (mask `0x8000040200000000`),
`) < > @ ^` (mask `0x20000000a80001` from `)`) and `}`, sets mask 4 of `+0x13c` on `#`, and stops at anything else:
`soundchars.h`'s ten, no length cap. But the two predicates read different soundlevels. Music is the branch that
multiplies by `snd_musicvolume`, which a soundlevel of 256 or more never reaches. Dry is `mask 4 && dist_mult <= 0`
(`0x18002950a`), and a soundlevel of exactly 256 has no distance multiplier either: both starts take 256 off a
soundlevel of 256 or more and then test it for 0. So `#` at 256 is dry and summed, and not music.
`SoundGain.IsDry` is that; `IsMusic` keeps soundlevel 0. The mono weight had the same hole and is 1 at 256 now.

**The 2 dB has a condition the first port missed.** The start argument at `+0x38` is the soundlevel, and 256 and up is
`SNDLEVEL_TO_COMPATIBILITY_MODE` (`IEngineSound.h:40`): the starts set bit 3 of `+0x13d` for it. `SND_Spatialize`
splits on that bit, and the weapon multiply is in the branch without it. The other branch is goldsrc attenuation,
`1 − SNDLVL_TO_ATTN(level − 256) × 0.001 × distance` clamped to 0..1, and nothing else: no `snd_gain`, no music volume,
no 2 dB, no occlusion. `LocalWeapon` now takes the soundlevel and answers 1 from 256 up.

**One formula, where there were two.** The channel gain was written out at the start and again at the re-gain. It is
`SoundGain.OfChannel` now, and a sabotage of it reddens a test of each caller.

**And none of it has ever been heard in a demo we hold.** *Measured* with the `sound-flags` probe, through the
timeline the viewer plays from: the 15 committed demos and 10 real matches picked across 2011 to 2026, both points of
view, payload and control point maps. 352,278 sounds; 0 carry `SND_SPEAKER`, 0 name a speaker entity, 0 have a
soundlevel of 256 or more. The control is `SND_CHANGE_VOL`, a bit of the same flags field, which every one of the 25
carries (966 on the 2015 `ovo` match, the number an earlier measurement of that demo found). That is what one would
expect: the flag needs an `env_microphone` on the map, and compatibility mode needs engine code this game's published
source never asks for. So the flag is asserted on a synthetic demo and nowhere else, the compatibility gain curve is
filed and not ported, and the probe stays for the demo that proves this wrong. It is a sample of 25, not a census.

**Ported** (`SpeakerPan.Traits`, `ChannelTraits`, `SpeakerPan.Spatialize`, `SoundGain.IsDry`, `SoundGain.LocalWeapon`,
`SoundGain.OfChannel`, `SceneSound.ThroughSpeaker`, `SoundPlace.Speaker`, `StartRefusal.SpeakerLoop`): the flag is
carried from the decoder; a local or dry channel is summed unless it has the flag; a looping wave with the flag takes
its channel and plays nothing; a local `CHAN_WEAPON` channel below compatibility mode is 2 dB up.
`LocalChannelConformanceTests`, `AudioOutputSpeakerLoopConformanceTests`, `SceneSoundSpeakerFlagConformanceTests`.

**Not ported:** the speaker paintbuffer. The engine mixes `SND_SPEAKER` channels apart, which is what lets it treat
them alone (the comment at `envmicrophone.cpp:478` says the flag "applies the speaker filter"); where buffer 5 is
processed was not read, and this viewer runs no DSP at all. *Interpolated:* a speaker's sound here is heard clean.

## Every sound has a mix group, and "1 : Generic" is not "no reverb" (B1019)

**What was believed first.** A recording of the same 17 seconds of a spawn room by TF2 and by this viewer was 4.3 dB louder here.
The mixer plays a tone at the level it is told, so the fault was taken to be one thing: a sound that should not play, or a volume.
It was three.

**One: TF2 multiplies every channel by its mix group's volume.** *Decompiled, the mix read in disassembly*, x64 engine.dll build
1007. `scripts/soundmixers.txt` is read once, at sound init (`0x1800260a0`): up to 80 rows of eleven columns that put a sound in
a group by a piece of its name, the class of the entity that makes it, its channel and its soundlevel, then up to 32 mixes, each a
volume a group. The groups are decided once, as a channel starts (`0x180025e40`), and the volume is applied each time it is
spatialised, to the gain and before the ears share it (`0x18002a10e`), so it is under each ear's ramp (B724). TF2's `Default_Mix`
is 0.72 for nearly everything. The rules with their addresses are in `SoundMixerConformanceTests`.

- **A group's second row does nothing.** `0x180025280` numbers groups by first row and leaves a later row of the same name at -1, and
  a channel takes a row's own number. So TF2's `"UI" "ui/"`, `"Player" "physics/"`, `"Dialog" "combined/"` and the second rows of
  "Combat" and "Doors" put nothing in their groups, though each still uses one of a channel's eight places. The file reads as if they did.
- **The mix a frame plays under is the last frame's choice.** `S_Update` spatialises every channel, and then its paint reads
  `snd_soundmixer` (`0x180046910`), so a freeze cam goes quiet from the frame after.
- **There is a second ducker, and it is on.** The speech ducker (B719) is off by default. This one (`0x180026940`) is not: every tenth
  of a second it adds up what each "causes ducking" group plays at, and turns down each "is ducked" group of lower priority while one
  is over its threshold. In TF2's file a voice line over a fifth of full takes `ambient/water`, `ambient/wind` and seven more folders to 60%.
  It borrows the speech ducker's attack and release times, and waits while that one is down. **But not its clock**: the speech ducker
  steps by the sound frame, wall time, and this one by `host_time` (`0x1807571c4`), which is the demo's: it stands still in a pause and slows
  with playback. The first port gave it the sound frame, marked interpolated; reading who writes the address settled it.
- **A full table breaks the file.** At the 80th row the loader stops without reading the closing brace, takes it for the name of the first mix,
  and has none called "Default_Mix", so everything plays at 1. TF2's file has 69 rows. Kept, with a test.
- **Who sets the mix** is published: the freeze cam (`c_baseplayer.cpp:836-839`, `:913-914`, `:930-931`) and a soundscape's
  `soundmixer` key (`c_soundscape.cpp:621-624`, `:705-713`). A soundscape that starts *during* a freeze cam reverts it: its own key is
  refused and the revert for "wrote no mixer" still runs. No soundscape TF2 ships has the key, and nothing in its client.dll or
  engine.dll names "Menu_Only", though the file defines it (*measured*: a search of both files that does find "FreezeCam_Only").

**Two: one loop of ours never stopped.** The second recording still held a tone at 15,734 Hz that TF2's has not. It is in
`ambient/outdoors_quiet_birds.wav`, the first loop of the soundscape *outside* the room. This project numbers a soundscape's loops itself and
hands the number to the sink as a channel; it began at 0, which is `CHAN_AUTO`, which a stop by channel refuses. So the first loop
a session started was never stopped: left at the last step of its fade, or, after one frame longer than the fade, at full. Every
test of the fade used a sink that stops whatever it is told to. `Update_LeavingASoundscape_StopsItsFirstLoopOnTheDevice` uses the device's.

**Three: TF2 plays the room.** *Measured*, by lining each loop's file up with each recording: ours holds one copy of
`underground.wav` at 0.387, which is 0.6 × 0.9 × 0.72. TF2's holds one at 0.296, a second 58 ms later at 0.128, and a scatter of small
ones after (docs/measurements/2026-12-25-spawn-room-mix.md). That is a reverb. The soundscape asks for `dsp 1`,
which its own comment calls "Generic" and whose row in `dsp_presets.txt` is an empty pass-through, so 1 had been taken as "nothing". *Decompiled:* the mixer asks
`dsp_room == 1` and uses **`dsp_automatic`** instead (`0x18003ac20`). `S_Update` then measures the room itself (`0x180022650`): three traces a
frame out from the listener to twenty in all (`0x180024000`), a room's width, length, height and how much its walls reflect, and a preset
built from them between two templates (`0x180035b50`), kept in up to forty slots and used again when the listener comes back. Of the 150 `dsp` lines in TF2's
soundscape scripts 101 ask for 1 and the rest for a fixed preset (*measured*, a count over the shipped files), so **TF2 plays nearly
everything through a reverb this viewer had not got** (built since: the next section).

## The room's echo, and what a film can say that code cannot (B1020, 2026-12-26)

The effect is whole-number arithmetic from end to end, so a port can be checked to the sample, and was: each stage was read twice, apart, and a second program written from the same reading had to give
the same four integers. What went wrong went wrong around it.

- **The mix share of 0.24 had two explanations, and the first was taken.** TF2's film has each loop of a spawn room at 0.763 of its dry level. The arithmetic gives 0.758 for a share of 0.24, which among the rooms'
  templates only streets and alleys have, so it was concluded that the loops had begun while an outdoor room was current. But 0.24 is also 0.8 times 0.3, preset 1's own limits, which the first
  `dsp_room 1` applies, *and* what the demo itself sets (*measured*: `dsp_mix_max "0.8"`, `dsp_db_mixdrop "0.3"` in the file). Three causes, one number; a match to one part in a hundred did not choose between them.
- **A recording sets the ConVars of whoever watches it.** *Decompiled*, engine.dll build 1007 `0x1800741e0`: the demo player hands each `dem_consolecmd` to the command buffer and runs it, whatever it is. *Measured* on
  a recording of 2026: it opens with seventeen `dsp_` ConVars, for they are all FCVAR_DEMO. Seven of them are 0, `dsp_water` and `dsp_spatial` among them, because the engine puts those at 0 while a level loads and the
  recording begins in that moment. So a player's own demo plays with no water effect in TF2. This is *inferred*: the film of such a demo shows the pass that `dsp_spatial` names to be off, under a config that turns it on.
- **`dsp_enhance_stereo` looked like nothing and was not.** Its preset, 40, is a delay of 100 ms and no more, the same in both ears, and its default is off, so it was filed as not worth building. The owner's config has it on,
  and so has mastercomfig. TF2's film of one shot in a closed room then showed the room's copy 63 ms behind in the right ear and 86 in the left, which no effect of one channel can do. *Decompiled* (`0x180028fa0`): a second,
  smaller walk of rays looks for the walls at the listener's left and right and turns each ear's delay by what it finds, a millisecond a foot. 58 ms of the diffusor and 5 feet; 58 and 28.
- **Two slips of the engine's own, kept.** The walk that measures the room means to ask what is above the listener before it sets the height of its rays, and asks what is below him a second time (`0x1800244b6`); and water's
  amplifier compares its gain with a floor that its ramp stops one step short of, so it fades once where it was meant to swell and fall (`0x180033a70`).
- **A word in the presets' file means one number wherever it stands.** `DLY LINEAR` is meant as a plain delay by the file's own comment. The table has `LINEAR` once, for how stages are chained, where it is 1; as a delay 1 is an all-pass.

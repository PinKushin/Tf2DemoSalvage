using System;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary><c>HDRType_t</c>: <c>HDR_TYPE_NONE</c>, <c>HDR_TYPE_INTEGER</c>, <c>HDR_TYPE_FLOAT</c>.</summary>
public enum HdrType
{
    /// <summary>No HDR: overbright light clips, nothing is tone mapped.</summary>
    None = 0,

    /// <summary>HDR into 8-bit targets, scaled by the tone-map scale on the way out — TF2's on any DX9 PC.</summary>
    IntegerHdr = 1,

    /// <summary>Floating-point targets; only at <c>mat_hdr_level 3</c>.</summary>
    FloatHdr = 2,
}

/// <summary>Which HDR type TF2 runs, as <c>shaderapidx9.dll</c> and <c>engine.dll</c> decide it (B62).</summary>
/// <remarks>Every address is x64 TF2's, read in disassembly; the citations are in <c>HdrTypeConformanceTests</c>.</remarks>
public static class BspHdr
{
    /// <summary><c>mat_hdr_level</c>'s default, "2" (<c>shaderapidx9.dll 0x18007e700</c>).</summary>
    public const int DefaultMatHdrLevel = 2;

    /// <summary>A DX9-class device's level: anything a current PC or DXVK reports is at least 90.</summary>
    public const int Dx9Level = 95;

    /// <summary><c>HardwareCaps_t::m_HDRType</c> as the caps computation sets it (<c>0x1800293eb-0x180029448</c>).</summary>
    /// <param name="supportsInteger">The device can do integer HDR.</param>
    /// <param name="supportsFloat">The device can do float HDR.</param>
    /// <param name="matHdrLevel"><c>mat_hdr_level</c>.</param>
    /// <returns>Float only at level 3, so never at TF2's default.</returns>
    public static HdrType CapsHdrType(bool supportsInteger, bool supportsFloat, int matHdrLevel)
    {
        if (supportsFloat && matHdrLevel == 3)
        {
            return HdrType.FloatHdr;
        }

        return supportsInteger ? HdrType.IntegerHdr : HdrType.None;
    }

    /// <summary><c>CHardwareConfig::GetHDRType</c> (<c>0x180004810</c>).</summary>
    /// <param name="hdrEnabled"><c>m_bHDREnabled</c>, which <see cref="MapHasHdr"/> decides per map.</param>
    /// <param name="dxLevel">The DX support level.</param>
    /// <param name="caps">The caps' type.</param>
    /// <returns>The caps' type when enabled at DX 90 or above, else none.</returns>
    public static HdrType HdrTypeInUse(bool hdrEnabled, int dxLevel, HdrType caps) =>
        hdrEnabled && dxLevel >= 90 ? caps : HdrType.None;

    /// <summary><c>Map_CheckForHDR</c>'s lump test (<c>engine.dll 0x1800ffa10</c>).</summary>
    /// <param name="map">The map's bytes.</param>
    /// <returns>True when the HDR lighting and world lights are present, and from version 20 the HDR leaf ambient.</returns>
    public static bool MapHasHdr(ReadOnlySpan<byte> map)
    {
        BspHeader header = BspHeader.Parse(map);

        return header.Lump(BspLumpIndex.LightingHdr).Length > 0 &&
            header.Lump(BspLumpIndex.WorldLightsHdr).Length > 0 &&
            (header.Version < 20 || header.Lump(BspLumpIndex.LeafAmbientLightingHdr).Length > 0);
    }

    /// <summary>The type TF2 runs on this map at its defaults, on a DX9-class device.</summary>
    /// <param name="map">The map's bytes.</param>
    /// <returns><see cref="HdrType.IntegerHdr"/> on an HDR map, else <see cref="HdrType.None"/>.</returns>
    /// <remarks>Map_CheckForHDR also asks for <c>mat_hdr_level</c> at least 2, which the default meets.</remarks>
    public static HdrType ForTf2(ReadOnlySpan<byte> map) => ForTf2(map, MatHdrLevel);

    /// <summary>The HDR type a map is drawn with at one <c>mat_hdr_level</c> (B537).</summary>
    /// <param name="map">The map's bytes.</param>
    /// <param name="matHdrLevel"><c>mat_hdr_level</c>: 0 and 1 are LDR, 2 integer HDR; 3 is drawn as 2, the float path not being built.</param>
    /// <returns>The type.</returns>
    public static HdrType ForTf2(ReadOnlySpan<byte> map, int matHdrLevel) => HdrTypeInUse(
        MapHasHdr(map) && EnabledAt(matHdrLevel),
        Dx9Level,
        CapsHdrType(supportsInteger: true, supportsFloat: true, Math.Min(matHdrLevel, DefaultMatHdrLevel)));

    /// <summary>Whether a map runs HDR at the process's <see cref="MatHdrLevel"/>: <c>GetHDRType() != HDR_TYPE_NONE</c>, the level AND the map.</summary>
    /// <param name="map">The map's bytes.</param>
    /// <returns>What every loader asks before it takes an HDR lump or file.</returns>
    /// <remarks>
    /// *Read in disassembly*, <c>engine.dll</c> of 2026-12-23: <c>Map_LoadModel</c> runs <c>Map_CheckForHDR</c> first (<c>0x180102884</c>), and vtable <c>+0x1b0</c> is
    /// asked for the lighting (<c>0x180102ba2</c>), the faces (<c>0x180104423</c>), the leaf ambient (<c>0x180104eff</c>), the world lights (<c>0x1801032e4</c>) and each
    /// <c>.vhv</c> (<c>0x1800f36b2</c>, <c>0x1800f7269</c>). A level of 2 on a map without all three HDR lumps is no HDR for any of them.
    /// </remarks>
    public static bool On(ReadOnlySpan<byte> map) => ForTf2(map) != HdrType.None;

    /// <summary>
    /// The watcher's <c>mat_hdr_level</c>, as the engine holds it: one value for the process, read when a map loads (B537).
    /// </summary>
    /// <remarks>
    /// **A process-wide value because the engine's is** — `g_pMaterialSystemHardwareConfig` — and because what it
    /// decides is asked in a dozen loaders that are handed a map's bytes and nothing else. The viewer sets it once from
    /// the config before any map is read; changing it takes a map reload, as it does in TF2. **Every reader that
    /// consults it also takes the answer as an argument**, and the tests pass that: they run in parallel and must not
    /// write this.
    /// </remarks>
    public static int MatHdrLevel { get; set; } = DefaultMatHdrLevel;

    /// <summary>Whether the process's <see cref="MatHdrLevel"/> allows HDR; a loader that has the map asks <see cref="On"/>.</summary>
    public static bool Enabled => EnabledAt(MatHdrLevel);

    /// <summary>Whether <c>GetBloomAmount</c> blooms this map at a <c>mat_hdr_level</c> (B537).</summary>
    /// <param name="map">The map's bytes.</param>
    /// <param name="matHdrLevel"><c>mat_hdr_level</c>.</param>
    /// <returns>True from level 1 on a map with HDR lighting (<c>viewpostprocess.cpp:1429-1432</c>): level 1 is LDR with bloom.</returns>
    public static bool BloomOn(ReadOnlySpan<byte> map, int matHdrLevel) => matHdrLevel >= 1 && MapHasHdr(map);

    /// <summary>Whether a <c>mat_hdr_level</c> turns HDR on.</summary>
    /// <param name="matHdrLevel">The level.</param>
    /// <returns>True from 2 up.</returns>
    public static bool EnabledAt(int matHdrLevel) => matHdrLevel >= DefaultMatHdrLevel;

    /// <summary>The <c>Water</c> shader's three HDR-dependent scales.</summary>
    /// <param name="type">The HDR type.</param>
    /// <returns>
    /// The reflect tint's (<c>water.cpp:296-312</c>), c7.z's overbright (<c>:351-355</c>), and the reflection view's tone-map
    /// scale (<c>SetLightmapScaleForWater</c>, <c>viewrender.cpp:2726-2736</c>, from <c>PushView</c> <c>:5351</c>).
    /// </returns>
    public static (float ReflectTint, float Overbright, float ReflectionViewScale) WaterScales(HdrType type) =>
        type == HdrType.IntegerHdr ? (4f, 4f, 0.25f) : (1f, 1f, 1f);
}

using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A map's color tables as one frame is drawn with them (B1253).</summary>
/// <param name="Unchanged">How much of the picture's own color stays, <c>flDefaultColorCorrectionWeight</c>.</param>
/// <param name="Tables">At most four tables by path, the heaviest first, with <c>flWeights</c>.</param>
public sealed record SceneColorCorrection(float Unchanged, IReadOnlyList<(string File, float Weight)> Tables)
{
    /// <summary>No table: the picture as it is.</summary>
    public static SceneColorCorrection None { get; } = new(1f, []);
}

/// <summary>Every <c>color_correction</c> and <c>color_correction_volume</c> the client holds, and what they weigh this frame (B1253).</summary>
/// <remarks>
/// <c>C_ColorCorrection</c> and <c>C_ColorCorrectionVolume</c> with the material system's side of them (`materialsystem.dll` of
/// 2026-12-16): <c>OnDataChanged( DATA_UPDATE_CREATED )</c> adds a lookup by its file's name (`c_colorcorrection.cpp:74-90`),
/// the destructor takes it out, and each frame <c>ResetColorCorrectionWeights</c> then every <c>ClientThink</c> weigh them
/// (`cdll_client_int.cpp:2204-2207`). The server does the fades, into <c>m_flCurWeight</c> (`server/colorcorrection.cpp:205-271`).
/// </remarks>
public sealed class ColorCorrectionFeed
{
    /// <summary>The server classes.</summary>
    public const string ClassName = "CColorCorrection";

    /// <inheritdoc cref="ClassName"/>
    public const string VolumeClassName = "CColorCorrectionVolume";

    /// <summary>Their tables (`server/colorcorrection.cpp:110-117`, `colorcorrectionvolume.cpp:92-95`).</summary>
    public const string Table = "DT_ColorCorrection";

    /// <inheritdoc cref="Table"/>
    public const string VolumeTable = "DT_ColorCorrectionVolume";

    /// <summary>
    /// The fields as the server sends them. The client's table spells three otherwise, <c>m_minFalloff</c>, <c>m_maxFalloff</c> and
    /// <c>m_netLookupFilename</c> (`c_colorcorrection.cpp:42-50`), and TF2 applies them all the same.
    /// </summary>
    internal static readonly string[] Properties =
        ["m_vecOrigin", "m_MinFalloff", "m_MaxFalloff", "m_flCurWeight", "m_netlookupFilename", "m_bEnabled"];

    /// <inheritdoc cref="Properties"/>
    internal static readonly string[] VolumeProperties = ["m_Weight", "m_lookupFilename"];

    private const string OriginKey = $"{Table}.m_vecOrigin";
    private const string MinKey = $"{Table}.m_MinFalloff";
    private const string MaxKey = $"{Table}.m_MaxFalloff";
    private const string WeightKey = $"{Table}.m_flCurWeight";
    private const string FileKey = $"{Table}.m_netlookupFilename";
    private const string VolumeWeightKey = $"{VolumeTable}.m_Weight";
    private const string VolumeFileKey = $"{VolumeTable}.m_lookupFilename";

    /// <summary>The ConVar that turns every one off (`c_colorcorrection.cpp:16`), default 0.</summary>
    public const string DisableConVar = "mat_colcorrection_disableentities";

    /// <summary>`min( numLookups, COLOR_CORRECTION_MAX_TABLES )` (`0x180004ae0`).</summary>
    private const int MostTables = 4;

    /// <summary>Those held, by entity, in the order they came.</summary>
    private readonly List<Held> _held = [];

    /// <summary>What <see cref="Frame"/> weighs, kept so that a frame makes nothing.</summary>
    private readonly List<(string File, float Weight)> _weighed = [];

    /// <summary>This frame's weights.</summary>
    public SceneColorCorrection Current { get; private set; } = SceneColorCorrection.None;

    /// <summary>One entity.</summary>
    private sealed class Held
    {
        public required int Entity { get; init; }

        public required int Serial { get; init; }

        public required EntityState State { get; init; }

        /// <summary>The lookup's file, `m_CCHandle`; null before its creation is seen, or where the name was in use.</summary>
        public string? File { get; set; }

        /// <summary>Whether `OnDataChanged( DATA_UPDATE_CREATED )` has run.</summary>
        public bool Created { get; set; }
    }

    /// <summary>Applies one snapshot entry.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <param name="entity">Its state after the update, or null.</param>
    /// <param name="update">What the snapshot said.</param>
    /// <remarks>One that leaves the snapshot is held: both are `FL_EDICT_ALWAYS`, and a think asks no dormancy.</remarks>
    public void Observe(int entityIndex, EntityState? entity, EntityUpdateType update)
    {
        if (update == EntityUpdateType.Leave)
        {
            return;
        }

        EntityState? one = update != EntityUpdateType.Delete && entity is { ClassName: ClassName or VolumeClassName } ? entity : null;
        int at = _held.Count - 1;

        while (at >= 0 && _held[at].Entity != entityIndex)
        {
            at--;
        }

        if (at >= 0)
        {
            // A full packet destroys every entity and makes what it lists anew, under the serials they had.
            if (one is { JustCreated: false } && ReferenceEquals(_held[at].State, one) && _held[at].Serial == one.SerialNumber)
            {
                return;
            }

            _held.RemoveAt(at);
        }

        if (one is not null)
        {
            _held.Add(new Held { Entity = entityIndex, Serial = one.SerialNumber, State = one });
        }
    }

    /// <summary>Weighs them for a frame.</summary>
    /// <param name="local">The local player's `GetAbsOrigin()`, or null for none.</param>
    /// <param name="disabled"><see cref="DisableConVar"/>.</param>
    public void Frame(Vector3? local, bool disabled)
    {
        if (_held.Count == 0)
        {
            Current = SceneColorCorrection.None;
            return;
        }

        // **Once a frame, not once a packet**: `ProcessOnDataChangedEvents` runs in `OnRenderStart`, just before the weights are
        // reset (`cdll_client_int.cpp:2194`, `:2204`), so one made and one deleted since the last frame never meet.
        foreach (Held made in _held)
        {
            if (!made.Created)
            {
                made.Created = true;
                made.File = Free(Named(made.State.Text(IsVolume(made.State) ? VolumeFileKey : FileKey)));
            }
        }

        // `SetLookupWeight` (`0x180003a00`) sorts by weight.
        _weighed.Clear();
        float sum = 0f;

        foreach (Held held in _held)
        {
            if (held.File is { } file && WeightOf(held.State, local, disabled) is > 0f and float weight)
            {
                int at = _weighed.Count;

                while (at > 0 && _weighed[at - 1].Weight < weight)
                {
                    at--;
                }

                _weighed.Insert(at, (file, weight));
            }
        }

        if (_weighed.Count == 0)
        {
            Current = SceneColorCorrection.None;
            return;
        }

        // `GetCurrentColorCorrection` (`0x180004ae0`).
        if (_weighed.Count > MostTables)
        {
            _weighed.RemoveRange(MostTables, _weighed.Count - MostTables);
        }

        foreach ((_, float weight) in _weighed)
        {
            sum += weight;
        }

        if (sum > 0.999f)
        {
            for (int at = 0; at < _weighed.Count; at++)
            {
                _weighed[at] = (_weighed[at].File, _weighed[at].Weight * (1f / sum));
            }
        }

        // The same object while nothing moved: what reads the tables goes by it.
        if (!Stands())
        {
            Current = new SceneColorCorrection(sum > 0.999f ? 0f : 1f - sum, [.. _weighed]);
        }
    }

    /// <summary>
    /// The name, unless one held has it: `AddLookup` (`0x1800037e0`) answers no usable handle for a name it already has. The second of
    /// a file is dead, and stays so when the first goes.
    /// </summary>
    private string? Free(string? file)
    {
        foreach (Held other in _held)
        {
            if (string.Equals(other.File, file, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return file;
    }

    /// <summary>Whether <see cref="Current"/> says what was just weighed.</summary>
    private bool Stands()
    {
        if (Current.Tables.Count != _weighed.Count)
        {
            return false;
        }

        for (int at = 0; at < _weighed.Count; at++)
        {
            if (!Current.Tables[at].Equals(_weighed[at]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Both `ClientThink`s (`c_colorcorrection.cpp:107-146`, `c_colorcorrectionvolume.cpp:104-108`).</summary>
    private static float WeightOf(EntityState state, Vector3? local, bool disabled)
    {
        if (IsVolume(state))
        {
            return state.Number(VolumeWeightKey) ?? 0f;
        }

        float current = state.Number(WeightKey) ?? 0f;

        // `if ( !m_bEnabled && m_flCurWeight == 0 )` weighs 0, which the product below is too.
        if (disabled || local is not { } player)
        {
            return 0f;
        }

        float min = state.Number(MinKey) ?? 0f;
        float max = state.Number(MaxKey) ?? 0f;
        float away = 0f;

#pragma warning disable S1244 // `m_minFalloff != -1`, the SDK's exact compares.
        if (min != -1f && max != -1f && min != max)
#pragma warning restore S1244
        {
            (float x, float y, float z) = state.Vector(OriginKey) ?? default;
            away = Math.Clamp((Vector3.Distance(player, new Vector3(x, y, z)) - min) / (max - min), 0f, 1f);
        }

        return current * (1f - away);
    }

    private static bool IsVolume(EntityState state) => state.ClassName == VolumeClassName;

    /// <summary>A file as `FindOrAddFileName` names it, with one kind of slash; case is left to the comparison. Null for none.</summary>
    private static string? Named(string? file) => string.IsNullOrEmpty(file) ? null : file.Replace('\\', '/');
}

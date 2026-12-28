using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One puff of a volume, `SmokeGrenadeParticle` (`c_func_smokevolume.cpp:47-55`), by the cells it is between and not by its place.</summary>
/// <param name="Home">The cell it is in, or is leaving.</param>
/// <param name="Other">The cell it is going to; its own while it trades with none.</param>
/// <param name="Share">How far it has gone, 0 to 1: its place, its light and its fade are that much the other cell's.</param>
/// <param name="RotationFactor">`m_RotationFactor`.</param>
/// <param name="Rotation">`m_CurRotation`, in radians as it is drawn.</param>
/// <param name="Shade">`m_ColorInterp`: how much of the second color it has, of 255.</param>
/// <param name="Arrived">
/// The cell it has come to, where the trade that ended has set `m_Pos` alone (`:449-459`): its light and fade are as they were on the way until
/// that cell is next looked at (`:392-395`). Below zero for none.
/// </param>
public readonly record struct VolumePuff(int Home, int Other, float Share, float RotationFactor, float Rotation, byte Shade, int Arrived = -1);

/// <summary>`C_FuncSmokeVolume` (`c_func_smokevolume.cpp:35-638`): a map's `func_smokevolume`, a grid of puffs that change places with their neighbors (B990).</summary>
/// <remarks>
/// <code>
/// OnDataChanged:  created: a grid of cells m_ParticleSpacingDistance wide in the box;  FillVolume: a puff in each whose middle is not in a solid
/// Update:         m_CurrentDensity to m_Density by m_DensityRampSpeed;  none → nothing more
///   each cell:    not trading → a neighbor that is not either, looked for from a random corner, and they start, for half to all of
///                 m_ParticleSpacingDistance / ( m_MovementSpeed + 0.1 ) seconds
///                 trading → its share of the way by a cosine;  done → they have changed places
/// Simulate:       each turns by its own factor of m_RotationSpeed
/// </code>
/// **Neither the view nor dormancy stops it**, so it is the demo's and is copied with its entity (D270). What a cell looks like, its light and how
/// near a wall is, is the map's and never changes: `SmokeVolumeCells` works it out where it is drawn. *Not carried by that*: the light styles as they
/// were at the fill, which a client keeps.
/// </remarks>
public sealed class ClientSmokeVolume
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CFuncSmokeVolume";

    /// <summary>`func_smokevolume`, as a map names it.</summary>
    public const string MapClassName = "func_smokevolume";

    internal const string Table = "DT_FuncSmokeVolume";

    /// <summary>`SF_EMISSIVE`.</summary>
    private const int EmissiveFlag = 1;

    /// <summary>
    /// Above Valve: more cells than any map asks for (540 is TF2's most) and than the manager has puffs for (2,048). A demo that says they are a
    /// thousandth of a unit wide would have the engine, and this viewer, ask for all the memory there is.
    /// </summary>
    private const int MostCells = 1 << 16;

    private VolumePuff[] _puffs = [];
    private int[] _puffOf = [];
    private int[] _tradesWith = [];
    private float[] _clock = [];
    private float[] _duration = [];
    private bool _firstFrame = true;
    private float _spacing;
    private float _rampSpeed;
    private float _rotationSpeed;
    private float _movementSpeed;
    private float _density;
    private Vector3 _mins;
    private Vector3 _maxs;

    /// <summary>The puffs, in the order they were made; the last is drawn first.</summary>
    public IReadOnlyList<VolumePuff> Puffs => _puffs;

    /// <summary>`m_xCount`, `m_yCount` and `m_zCount`.</summary>
    public (int X, int Y, int Z) Cells { get; private set; }

    /// <summary>`m_CurrentDensity`, 0 for a volume that draws nothing.</summary>
    public float Density { get; private set; }

    /// <summary>`m_ParticleRadius`.</summary>
    public float Radius { get; private set; }

    /// <summary>`m_Color1` and `m_Color2`, 0 to 1.</summary>
    public (Vector3 First, Vector3 Second) Colors { get; private set; }

    /// <summary>`IsEmissive`: the light is added to its color, not its color by the light.</summary>
    public bool Emissive { get; private set; }

    /// <summary>`m_MaterialName`; null for none.</summary>
    public string? Material { get; private set; }

    /// <summary>The render box about the entity's own place: `SetBBox`'s, and the cull radius once more (`:289`, `:338-343`, `particlemgr.cpp:203-212`).</summary>
    public (Vector3 Min, Vector3 Max) Box => (_mins - new Vector3(2f * Radius), _maxs + new Vector3(2f * Radius));

    /// <summary>
    /// `GetSmokeParticlePos` (`:113-119`): the middle of a cell, from `WorldAlignMins()`, the collision's own, with no origin added. The box is
    /// `WorldSpaceAABB`'s (`:338`), with one: a volume that has an origin is filled round the map's and culled round its own.
    /// </summary>
    /// <param name="cell">`z · xCount · yCount + y · xCount + x`.</param>
    /// <returns>The place.</returns>
    public Vector3 CellAt(int cell)
    {
        (int x, int y, int z) = Coordinates(cell);

        return _mins + (new Vector3(x, y, z) * _spacing) + new Vector3(_spacing * 0.5f);
    }

    /// <summary>`m_Pos`: where a puff is.</summary>
    /// <param name="puff">The puff.</param>
    /// <returns>The place.</returns>
    public Vector3 PlaceOf(VolumePuff puff) =>
        puff.Arrived >= 0 ? CellAt(puff.Arrived) : Vector3.Lerp(CellAt(puff.Home), CellAt(puff.Other), puff.Share);

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        float Number(string name) => state.Number($"{Table}.{name}") ?? 0f;

        static Vector3 Part((byte Red, byte Green, byte Blue) color) => new Vector3(color.Red, color.Green, color.Blue) / 255f;

        Colors = (Part(SunFeed.Color32(state.Integer($"{Table}.m_Color1"))), Part(SunFeed.Color32(state.Integer($"{Table}.m_Color2"))));
        Material = state.Text($"{Table}.m_MaterialName") is { Length: > 0 } named ? ClientSmokeStackEntity.MaterialOf(named) : null;
        Radius = Number("m_ParticleDrawWidth") * 0.5f;
        _spacing = Number("m_ParticleSpacingDistance");
        _rampSpeed = Number("m_DensityRampSpeed");
        _rotationSpeed = Number("m_RotationSpeed");
        _movementSpeed = Number("m_MovementSpeed");
        _density = Number("m_Density");
        Emissive = ((state.Integer($"{Table}.m_spawnflags") ?? 0) & EmissiveFlag) != 0;

        (float x, float y, float z) = state.Vector("DT_CollisionProperty.m_vecMins") ?? default;
        _mins = new Vector3(x, y, z);
        (x, y, z) = state.Vector("DT_CollisionProperty.m_vecMaxs") ?? default;
        _maxs = new Vector3(x, y, z);
    }

    /// <summary>`OnDataChanged`, with `Start` and `FillVolume` on its creation.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(ClientEntityList list, bool created)
    {
        if (!created)
        {
            return;
        }

        Density = _density;

        Vector3 across = ((_maxs - _mins) / _spacing) + new Vector3(0.5f);
        float asked = MathF.Truncate(across.X) * MathF.Truncate(across.Y) * MathF.Truncate(across.Z);

        if (!(asked is >= 1f and <= MostCells && across is { X: >= 1f, Y: >= 1f, Z: >= 1f }))
        {
            return;
        }

        Cells = ((int)across.X, (int)across.Y, (int)across.Z);
        Fill(list);
    }

    private void Fill(ClientEntityList list)
    {
        int count = Cells.X * Cells.Y * Cells.Z;
        int room = list.ParticleRoom();
        List<VolumePuff> puffs = [];
        Func<float, float, float, int>? contents = list.PointContents?.Invoke(list);

        _puffOf = new int[count];
        _tradesWith = new int[count];
        _clock = new float[count];
        _duration = new float[count];
        Array.Fill(_puffOf, -1);
        Array.Fill(_tradesWith, -1);

        for (int x = 0; x < Cells.X; x++)
        {
            for (int y = 0; y < Cells.Y; y++)
            {
                for (int z = 0; z < Cells.Z; z++)
                {
                    int cell = CellOf(x, y, z);
                    Vector3 at = CellAt(cell);

                    // `CONTENTS_SOLID`.
                    if (((contents?.Invoke(at.X, at.Y, at.Z) ?? 0) & 1) != 0 || puffs.Count >= room)
                    {
                        continue;
                    }

                    byte shade = (byte)(list.RandInt() * 255 / ClientEntityList.RandMost);
                    float factor = list.Rand(-1f, 1f);

                    _puffOf[cell] = puffs.Count;
                    puffs.Add(new VolumePuff(cell, cell, 0f, factor, list.Rand(-_rotationSpeed, _rotationSpeed), shade));
                }
            }
        }

        _puffs = [.. puffs];
        list.ParticlesMade(_puffs.Length);
    }

    /// <summary>`CParticleMgr::UpdateAllEffects`' pass over it: `Update`, then but on its first frame `SimulateParticles`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    internal void Update(ClientEntityList list, float frameTime)
    {
        float step = MathF.Min(frameTime, ClientFuncDust.LongestStep);

        if (Density < _density)
        {
            Density = MathF.Min(Density + (_rampSpeed * step), _density);
        }
        else if (Density > _density)
        {
            Density = MathF.Max(Density - (_rampSpeed * step), _density);
        }

        bool first = _firstFrame;

        _firstFrame = false;

        if (Density is 0f)
        {
            return;
        }

        Trade(list, step);

        if (first)
        {
            return;
        }

        for (int each = 0; each < _puffs.Length; each++)
        {
            VolumePuff puff = _puffs[each];

            _puffs[each] = puff with { Rotation = puff.Rotation + (puff.RotationFactor * (MathF.PI / 180f) * _rotationSpeed * step) };
        }
    }

    /// <summary>"Update all the moving traders and establish new ones."</summary>
    private void Trade(ClientEntityList list, float step)
    {
        float longest = _spacing / (_movementSpeed + 0.1f);

        if (float.IsNaN(longest))
        {
            return;
        }

        for (int cell = 0; cell < _puffOf.Length; cell++)
        {
            if (_puffOf[cell] < 0)
            {
                continue;
            }

            int other = _tradesWith[cell];

            if (other < 0)
            {
                int its = _puffOf[cell];

                _puffs[its] = _puffs[its] with { Home = cell, Other = cell, Share = 0f, Arrived = -1 };
                Seek(list, cell, longest);
            }
            else if (cell < other)
            {
                // "This makes sure the trade only gets updated once per frame."
                Move(cell, other, step);
            }
        }
    }

    /// <summary>"Is there an adjacent one that's not trading?"</summary>
    private void Seek(ClientEntityList list, int cell, float longest)
    {
        (int x, int y, int z) = Coordinates(cell);
        int fromX = list.RandInt();
        int fromY = list.RandInt();
        int fromZ = list.RandInt();

        for (int tried = 0; tried < 27; tried++)
        {
            int testX = x + Offset((tried / 9) + fromX);
            int testY = y + Offset((tried / 3 % 3) + fromY);
            int testZ = z + Offset((tried % 3) + fromZ);

            if ((testX, testY, testZ) == (x, y, z) ||
                testX < 0 || testY < 0 || testZ < 0 || testX >= Cells.X || testY >= Cells.Y || testZ >= Cells.Z)
            {
                continue;
            }

            int other = CellOf(testX, testY, testZ);

            if (_puffOf[other] < 0 || _tradesWith[other] >= 0)
            {
                continue;
            }

            _tradesWith[cell] = other;
            _tradesWith[other] = cell;
            _clock[cell] = _clock[other] = 0f;
            _duration[cell] = _duration[other] = list.Rand(longest * 0.5f, longest);
            return;
        }

        static int Offset(int index) => (index % 3) - 1;
    }

    private void Move(int cell, int other, float step)
    {
        int mine = _puffOf[cell];
        int its = _puffOf[other];

        float clock = _clock[other] + step;

        _clock[cell] = _clock[other] = clock;

        if (clock >= _duration[cell])
        {
            _tradesWith[cell] = _tradesWith[other] = -1;
            _puffOf[cell] = its;
            _puffOf[other] = mine;
            _puffs[mine] = _puffs[mine] with { Arrived = other };
            _puffs[its] = _puffs[its] with { Arrived = cell };
            return;
        }

        float gone = 0.5f - (MathF.Cos(clock * MathF.PI / _duration[cell]) * 0.5f);

        _puffs[mine] = _puffs[mine] with { Home = cell, Other = other, Share = gone, Arrived = -1 };
        _puffs[its] = _puffs[its] with { Home = other, Other = cell, Share = gone, Arrived = -1 };
    }

    private int CellOf(int x, int y, int z) => (z * Cells.X * Cells.Y) + (y * Cells.X) + x;

    private (int X, int Y, int Z) Coordinates(int cell) =>
        (cell % Cells.X, cell / Cells.X % Cells.Y, cell / (Cells.X * Cells.Y));
}

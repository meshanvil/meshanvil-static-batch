#nullable enable
using System.Numerics;

namespace MeshAnvil.StaticBatch;

/// <summary>Triangle data. Null indices mean consecutive triples of vertices. Custom0 holds four floats per vertex.</summary>
public sealed class MeshArrays
{
    public Vector3[] Positions { get; init; } = [];
    public Vector3[]? Normals { get; init; }
    public Vector4[]? Tangents { get; init; }
    public Vector4[]? Colors { get; init; }
    public Vector2[]? Uv { get; init; }
    public Vector2[]? Uv2 { get; init; }
    public float[]? Custom0 { get; init; }
    public int[]? Indices { get; init; }

    public int VertexCount => Positions.Length;
    public int TriangleCount => (Indices?.Length ?? VertexCount) / 3;

    internal bool IsTriangleData()
    {
        int count = VertexCount;
        int indexCount = Indices?.Length ?? count;
        return count > 0 && indexCount >= 3 && indexCount % 3 == 0 &&
            (Normals is null || Normals.Length == count) &&
            (Tangents is null || Tangents.Length == count) &&
            (Colors is null || Colors.Length == count) &&
            (Uv is null || Uv.Length == count) &&
            (Uv2 is null || Uv2.Length == count) &&
            (Custom0 is null || Custom0.LongLength == 4L * count) &&
            (Indices is null || System.Array.TrueForAll(Indices, index => (uint)index < (uint)count));
    }

    internal int Layout(bool includeColor) =>
        (Normals is null ? 0 : 1) | (Tangents is null ? 0 : 2) |
        (Uv is null ? 0 : 4) | (Uv2 is null ? 0 : 8) | (Custom0 is null ? 0 : 16) |
        (includeColor && Colors is not null ? 32 : 0);
}

/// <summary>Geometry, its transform into the destination frame, and an optional vertex color multiplier.</summary>
public readonly record struct MergePart(MeshArrays Mesh, Affine Relative, Vector4? Tint = null);

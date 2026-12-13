#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MeshAnvil.StaticBatch;

public enum MergeSpace
{
    /// <summary>The material can use a shared frame with identity basis.</summary>
    World,
    /// <summary>Preserve basis and local height. Tilted bases also require the same origin.</summary>
    LocalFlat,
    /// <summary>Preserve basis. The material tolerates a change in the local origin.</summary>
    LocalBasis,
    /// <summary>The material requires its original object transform and stays out of batches.</summary>
    Exact
}

public static class MergeSpaces
{
    public static MergeSpace Stricter(MergeSpace a, MergeSpace b) => a >= b ? a : b;
}

/// <summary>A surface or object eligible for grouping. Its key identifies compatible render state.</summary>
public sealed record MergeCandidate(int Id, string Key, Affine Transform, Vector3 Center, MergeSpace Space,
    int Vertices, bool Dynamic = false);

/// <summary>The compatible input IDs and their destination frame, relative to the planning root.</summary>
public sealed record MergeGroup(string Key, Affine Frame, IReadOnlyList<int> Ids);

public static class StaticMerge
{
    public const float DefaultCell = 4f;
    public const int DefaultMaxVertices = 200_000;

    private readonly record struct Bucket(string Key, MergeSpace Space, double X, double Z, Affine LocalFrame);

    /// <summary>Groups compatible inputs by XZ cell. Singletons and oversized candidates stay unbatched.</summary>
    public static IReadOnlyList<MergeGroup> Plan(IReadOnlyList<MergeCandidate> items,
        float cell = DefaultCell, int maxVertices = DefaultMaxVertices)
    {
        if (!float.IsFinite(cell) || cell <= 0)
            throw new ArgumentOutOfRangeException(nameof(cell));
        if (maxVertices <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxVertices));

        var buckets = new Dictionary<Bucket, List<MergeCandidate>>();
        foreach (var item in items)
        {
            if (item.Dynamic || item.Space == MergeSpace.Exact || item.Vertices <= 0 ||
                item.Vertices > maxVertices || !item.Transform.IsInvertible || !Affine.IsFinite(item.Center))
                continue;

            var transform = item.Transform;
            var localFrame = item.Space switch
            {
                MergeSpace.LocalBasis => transform with { O = Vector3.Zero },
                MergeSpace.LocalFlat when transform.PreservesHorizontalPlane =>
                    transform with { O = new Vector3(0, transform.O.Y, 0) },
                MergeSpace.LocalFlat => transform,
                _ => Affine.Identity
            };
            var bucket = new Bucket(item.Key, item.Space,
                Math.Floor((double)item.Center.X / cell), Math.Floor((double)item.Center.Z / cell), localFrame);
            if (!buckets.TryGetValue(bucket, out var members))
                buckets.Add(bucket, members = new());
            members.Add(item);
        }

        var result = new List<MergeGroup>();
        foreach (var (bucket, members) in buckets)
        {
            var batch = new List<MergeCandidate>();
            int vertices = 0;
            foreach (var item in members)
            {
                if (item.Vertices > maxVertices - vertices)
                    Flush();
                batch.Add(item);
                vertices += item.Vertices;
            }
            Flush();

            void Flush()
            {
                if (batch.Count > 1)
                {
                    var frame = bucket.Space == MergeSpace.World
                        ? Affine.Translation(batch[0].Center)
                        : batch[0].Transform;
                    result.Add(new MergeGroup(bucket.Key, frame, batch.Select(item => item.Id).ToArray()));
                }
                batch.Clear();
                vertices = 0;
            }
        }
        return result;
    }

    /// <summary>Copies triangles into a shared frame. Vertex colors are optional even within a batch.</summary>
    public static MeshArrays Merge(IReadOnlyList<MergePart> parts)
    {
        if (parts.Count == 0)
            throw new ArgumentException("At least one mesh part is required.", nameof(parts));

        var first = parts[0].Mesh;
        int layout = first.Layout(includeColor: false);
        foreach (var part in parts)
        {
            if (!part.Mesh.IsTriangleData() || part.Mesh.Layout(includeColor: false) != layout)
                throw new ArgumentException("Parts must contain valid triangles with matching vertex channels.", nameof(parts));
            if (!part.Relative.IsInvertible)
                throw new ArgumentException("Parts must have invertible transforms.", nameof(parts));
        }

        int vertexCount = parts.Sum(part => part.Mesh.VertexCount);
        var result = new MeshArrays
        {
            Positions = new Vector3[vertexCount],
            Normals = first.Normals is null ? null : new Vector3[vertexCount],
            Tangents = first.Tangents is null ? null : new Vector4[vertexCount],
            Colors = parts.Any(part => part.Mesh.Colors is not null || part.Tint.HasValue)
                ? new Vector4[vertexCount] : null,
            Uv = first.Uv is null ? null : new Vector2[vertexCount],
            Uv2 = first.Uv2 is null ? null : new Vector2[vertexCount],
            Custom0 = first.Custom0 is null ? null : new float[checked(vertexCount * 4)],
            Indices = new int[parts.Sum(part => part.Mesh.Indices?.Length ?? part.Mesh.VertexCount)]
        };

        int vertexOffset = 0;
        int indexOffset = 0;
        foreach (var part in parts)
        {
            var mesh = part.Mesh;
            var transform = part.Relative;
            bool mirrored = transform.Determinant < 0;
            var inverse = result.Normals is null ? default : transform.Inverse();
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                int output = vertexOffset + i;
                result.Positions[output] = transform.Point(mesh.Positions[i]);
                if (result.Normals is not null)
                {
                    var normal = mesh.Normals![i];
                    result.Normals[output] = Normalize(new(
                        Vector3.Dot(inverse.X, normal), Vector3.Dot(inverse.Y, normal), Vector3.Dot(inverse.Z, normal)));
                }
                if (result.Tangents is not null)
                {
                    var tangent = mesh.Tangents![i];
                    var direction = Normalize(transform.Vector(new(tangent.X, tangent.Y, tangent.Z)));
                    result.Tangents[output] = new Vector4(direction, mirrored ? -tangent.W : tangent.W);
                }
                if (result.Colors is not null)
                    result.Colors[output] = (mesh.Colors?[i] ?? Vector4.One) * (part.Tint ?? Vector4.One);
            }
            mesh.Uv?.CopyTo(result.Uv!, vertexOffset);
            mesh.Uv2?.CopyTo(result.Uv2!, vertexOffset);
            mesh.Custom0?.CopyTo(result.Custom0!, vertexOffset * 4);

            int indexCount = mesh.Indices?.Length ?? mesh.VertexCount;
            for (int index = 0; index < indexCount; index += 3)
            {
                result.Indices![indexOffset + index] = vertexOffset + (mesh.Indices?[index] ?? index);
                int second = index + (mirrored ? 2 : 1);
                int third = index + (mirrored ? 1 : 2);
                result.Indices[indexOffset + index + 1] = vertexOffset + (mesh.Indices?[second] ?? second);
                result.Indices[indexOffset + index + 2] = vertexOffset + (mesh.Indices?[third] ?? third);
            }
            vertexOffset += mesh.VertexCount;
            indexOffset += indexCount;
        }
        return result;
    }

    private static Vector3 Normalize(Vector3 direction) =>
        direction == Vector3.Zero ? direction : Vector3.Normalize(direction);
}

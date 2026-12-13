#nullable enable
using System.Collections.Generic;
using Godot;

namespace MeshAnvil.StaticBatch;

public static partial class StaticBatch
{
    /// <summary>Replaces compatible static mesh instances below a live scene root.</summary>
    public static Stats Merge(Node3D root, StaticBatchOptions? options = null)
    {
        var stats = new Stats();
        foreach (string _ in Run(root, options ?? new StaticBatchOptions(), stats)) { }
        return stats;
    }

    private static IEnumerable<string> RunEdition(Node3D root, StaticBatchOptions options, Stats stats,
        HashSet<Node> protectedParents)
    {
        var sources = new List<Source>();
        foreach (var step in Collect(root, options, stats, protectedParents, sources, new Queue<Node3D>()))
            yield return step;
        foreach (var step in MergeVisible(root, sources, options, stats))
            yield return step;
    }

    private static bool IsLocalRoot(Node3D node) => false;
    private static bool TriangleCountSupported(MeshArrays geometry, StaticBatchOptions options) => true;
    private static bool RangeSupported(MeshInstance3D node, StaticBatchOptions options) =>
        node.VisibilityRangeBegin == 0 && node.VisibilityRangeEnd == 0;
}

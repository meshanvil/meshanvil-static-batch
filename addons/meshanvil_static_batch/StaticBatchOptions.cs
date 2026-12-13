#nullable enable
using System;
using Godot;

namespace MeshAnvil.StaticBatch;

public sealed partial class StaticBatchOptions
{
    /// <summary>Side length of a visible batch cell in root-space units.</summary>
    public float Cell { get; init; } = StaticMerge.DefaultCell;

    /// <summary>Maximum number of vertices per generated batch surface.</summary>
    public int MaxVertices { get; init; } = StaticMerge.DefaultMaxVertices;

    /// <summary>Consolidate compatible untextured standard materials by baking albedo into vertex colors.</summary>
    public bool FlattenPlainColors { get; init; } = true;

    /// <summary>Optional space policy for supported materials. Return Exact to preserve an individual surface.</summary>
    public Func<BaseMaterial3D, MergeSpace>? MaterialRule { get; init; }

    internal void Validate()
    {
        if (!float.IsFinite(Cell) || Cell <= 0)
            throw new ArgumentOutOfRangeException(nameof(Cell));
        if (MaxVertices <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxVertices));
        ValidateEdition();
    }

    partial void ValidateEdition();
}

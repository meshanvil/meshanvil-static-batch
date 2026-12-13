#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using GIMode = Godot.GeometryInstance3D.GIModeEnum;
using ShadowMode = Godot.GeometryInstance3D.ShadowCastingSetting;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;

namespace MeshAnvil.StaticBatch;

public static partial class StaticBatch
{
    public const string NoBatch = "no_batch";
    private const string Generated = "meshanvil_generated";
    private const int ScanChunk = 32;
    private static readonly HashSet<Node3D> ActiveRoots = new();

    /// <summary>Visible mesh instances, visible surfaces, and shadow-casting mesh instances in a subtree.</summary>
    public readonly record struct Counts(int Nodes, int Surfaces, int ShadowCasters);

    /// <summary>Metrics from the most recent operation that used this report.</summary>
    public sealed partial class Stats
    {
        private readonly Dictionary<string, int> _skipped = new();
        public Counts Before { get; internal set; }
        public Counts After { get; internal set; }
        public int Groups { get; internal set; }
        public int NodesRemoved { get; internal set; }
        public int SurfacesMerged { get; internal set; }
        public int FlattenedSurfaces { get; internal set; }
        public int CanonicalMaterials { get; internal set; }
        public IReadOnlyDictionary<string, int> Skipped => _skipped;

        internal void Reset()
        {
            Before = After = default;
            Groups = NodesRemoved = SurfacesMerged = FlattenedSurfaces = CanonicalMaterials = 0;
            _skipped.Clear();
            ResetEdition();
        }

        partial void ResetEdition();

        internal void Skip(string reason) => _skipped[reason] = _skipped.GetValueOrDefault(reason) + 1;

        public override string ToString() =>
            $"Nodes {Before.Nodes} → {After.Nodes}, surfaces {Before.Surfaces} → {After.Surfaces}, " +
            $"shadow casters {Before.ShadowCasters} → {After.ShadowCasters}, visible batch groups {Groups}";
    }

    private sealed record Surface(MeshArrays Geometry, Material Material);

    private sealed record Source(MeshInstance3D Node, Affine Transform, NVector3 Center, Surface[] Surfaces);

    private sealed record VisibleSurface(int Owner, MeshArrays Geometry, Material Material, NVector4? Tint);

    private readonly record struct RenderState(uint Layers, ShadowMode Shadow, GIMode GI, float RangeEnd, float RangeMargin)
    {
        internal static RenderState From(MeshInstance3D node) =>
            new(node.Layers, node.CastShadow, node.GIMode, node.VisibilityRangeEnd, node.VisibilityRangeEndMargin);

        internal void AddTo(Node3D root, ArrayMesh mesh, Affine frame, string name)
        {
            var output = new MeshInstance3D
            {
                Name = name,
                Mesh = mesh,
                Transform = GodotMeshArrays.ToGodot(frame),
                Layers = Layers,
                CastShadow = Shadow,
                GIMode = GI,
                VisibilityRangeEnd = RangeEnd,
                VisibilityRangeEndMargin = RangeMargin
            };
            output.SetMeta(Generated, true);
            root.AddChild(output);
        }
    }

    /// <summary>Counts visible geometry in the root, including shadow-only instances in the caster count.</summary>
    public static Counts Measure(Node3D root)
    {
        ArgumentNullException.ThrowIfNull(root);
        int nodes = 0;
        int surfaces = 0;
        int casters = 0;
        foreach (var node in Walk(root))
        {
            if (node is not MeshInstance3D instance || !instance.IsVisibleInTree() ||
                instance.IsQueuedForDeletion() || instance.Mesh is not { } mesh)
                continue;
            nodes++;
            if (instance.CastShadow != ShadowMode.ShadowsOnly)
                surfaces += mesh.GetSurfaceCount();
            if (instance.CastShadow != ShadowMode.Off)
                casters++;
        }
        return new Counts(nodes, surfaces, casters);
    }

    private static IEnumerable<string> Run(Node3D root, StaticBatchOptions options, Stats stats)
    {
        ArgumentNullException.ThrowIfNull(root);
        options.Validate();
        if (!root.IsInsideTree() || root.IsQueuedForDeletion())
            throw new ArgumentException("The batch root must be active in the scene tree.", nameof(root));
        if (ActiveRoots.Any(active => active == root || active.IsAncestorOf(root) || root.IsAncestorOf(active)))
            throw new InvalidOperationException("A batch operation already owns this subtree.");
        var rootTransform = GodotMeshArrays.ToNumerics(root.GlobalTransform);
        if (!rootTransform.IsInvertible)
            throw new ArgumentException("The batch root must have an invertible global transform.", nameof(root));

        ActiveRoots.Add(root);
        try
        {
            stats.Reset();
            stats.Before = Measure(root);
            if (root.IsVisibleInTree() && !root.HasMeta(NoBatch))
            {
                var protectedParents = VisibilityTargets(root);
                foreach (var step in RunEdition(root, options, stats, protectedParents))
                    yield return step;
            }
        }
        finally
        {
            ActiveRoots.Remove(root);
            if (GodotObject.IsInstanceValid(root) && root.IsInsideTree())
                stats.After = Measure(root);
        }
    }

    private static IEnumerable<string> Collect(Node3D root, StaticBatchOptions options, Stats stats,
        HashSet<Node> protectedParents, List<Source> collected, Queue<Node3D> localRoots)
    {
        var rootInverse = GodotMeshArrays.ToNumerics(root.GlobalTransform).Inverse();
        var cache = new Dictionary<(ulong Mesh, int Surface), (MeshArrays? Geometry, bool HasLods)>();
        int scanned = 0;
        foreach (var node in Walk(root, Prune).Skip(1))
        {
            if (++scanned % ScanChunk == 0)
                yield return "Scanning static geometry";
            if (IsBlocked(node))
                continue;
            if (node is Node3D local && IsLocalRoot(local))
            {
                localRoots.Enqueue(local);
                continue;
            }
            if (node is not MeshInstance3D instance || instance.Mesh is not { } mesh)
                continue;
            if (protectedParents.Contains(instance) || !InstanceSupported(instance) ||
                !RangeSupported(instance, options) || mesh is ArrayMesh { ShadowMesh: not null } ||
                (mesh is ArrayMesh arrayMesh && arrayMesh.GetBlendShapeCount() != 0))
            {
                stats.Skip("Instance settings or mesh deformation");
                continue;
            }

            var transform = rootInverse * GodotMeshArrays.ToNumerics(instance.GlobalTransform);
            var center = transform.Point(GodotMeshArrays.ToNumerics(mesh.GetAabb().GetCenter()));
            if (!transform.IsInvertible || !Affine.IsFinite(center))
            {
                stats.Skip("Non-invertible transform");
                continue;
            }

            var surfaces = new List<Surface>();
            int expected = mesh.GetSurfaceCount();
            for (int i = 0; i < expected; i++)
            {
                if (instance.GetActiveMaterial(i) is not { } material)
                {
                    stats.Skip("Missing surface material");
                    break;
                }
                var key = (mesh.GetInstanceId(), i);
                if (!cache.TryGetValue(key, out var data))
                {
                    bool hasLods = GodotMeshArrays.HasLods(mesh, i);
                    data = (hasLods ? null : GodotMeshArrays.Read(mesh, i), hasLods);
                    cache.Add(key, data);
                }
                if (data.HasLods || data.Geometry is { } geometry && !TriangleCountSupported(geometry, options))
                {
                    stats.Skip("Preserved mesh LOD or triangle budget");
                    break;
                }
                if (data.Geometry is not { } arrays || arrays.VertexCount > options.MaxVertices)
                {
                    stats.Skip("Unsupported triangle data or vertex budget");
                    break;
                }
                surfaces.Add(new Surface(arrays, material));
            }
            if (expected > 0 && surfaces.Count == expected)
                collected.Add(new Source(instance, transform, center, surfaces.ToArray()));
        }
        yield return "Static geometry collected";

        bool Prune(Node node) => node != root && (IsBlocked(node) || node is Node3D local && IsLocalRoot(local));
    }

    private static IEnumerable<string> MergeVisible(Node3D root, List<Source> sources, StaticBatchOptions options, Stats stats)
    {
        var palette = new BatchRules.Palette();
        var candidates = new List<MergeCandidate>();
        var surfaces = new List<VisibleSurface>();
        var states = new RenderState[sources.Count];
        for (int owner = 0; owner < sources.Count; owner++)
        {
            if (owner > 0 && owner % ScanChunk == 0)
                yield return "Matching visible materials and render settings";
            var source = sources[owner];
            var state = states[owner] = RenderState.From(source.Node);
            foreach (var surface in source.Surfaces)
            {
                MergeSpace space = surface.Material is BaseMaterial3D standard && BatchRules.SupportsVisibleBatch(standard)
                    ? options.MaterialRule?.Invoke(standard) ?? BatchRules.Default(standard)
                    : MergeSpace.Exact;
                if (space == MergeSpace.Exact)
                    stats.Skip("Material requires original instance");
                var canonical = options.FlattenPlainColors && space != MergeSpace.Exact && surface.Geometry.Colors is null
                    ? palette.Canonical(surface.Material)
                    : null;
                var material = canonical ?? surface.Material;
                var data = surface.Geometry;
                NVector4? tint = canonical is null ? null : GodotMeshArrays.ToNumerics(((StandardMaterial3D)surface.Material).AlbedoColor);
                string key = FormattableString.Invariant(
                    $"{material.GetInstanceId()}/{state.Layers}/{(int)state.Shadow}/{(int)state.GI}/{state.RangeEnd:R}/{state.RangeMargin:R}/{data.Layout(includeColor: true)}");
                candidates.Add(new MergeCandidate(surfaces.Count, key, source.Transform, source.Center, space, data.VertexCount));
                surfaces.Add(new VisibleSurface(owner, data, material, tint));
            }
        }
        var plan = CompleteSurfaceGroups.Keep(StaticMerge.Plan(candidates, options.Cell, options.MaxVertices),
            surfaces.Select(surface => surface.Owner).ToArray());
        yield return "Visible batches planned";

        var replacements = new List<(ArrayMesh Mesh, Affine Frame, RenderState State)>();
        var replaced = new HashSet<int>();
        var canonicalMaterials = new HashSet<ulong>();
        int mergedSurfaces = 0;
        int flattened = 0;
        foreach (var group in plan)
        {
            var first = surfaces[group.Ids[0]];
            var inverse = group.Frame.Inverse();
            var parts = new List<MergePart>(group.Ids.Count);
            foreach (int id in group.Ids)
            {
                var surface = surfaces[id];
                parts.Add(new MergePart(surface.Geometry, inverse * sources[surface.Owner].Transform, surface.Tint));
                replaced.Add(surface.Owner);
                if (surface.Tint.HasValue)
                {
                    flattened++;
                    canonicalMaterials.Add(surface.Material.GetInstanceId());
                }
            }
            var mesh = new ArrayMesh();
            GodotMeshArrays.Add(mesh, StaticMerge.Merge(parts), first.Material);
            replacements.Add((mesh, group.Frame, states[first.Owner]));
            mergedSurfaces += group.Ids.Count;
            yield return "Building visible batch meshes";
        }

        foreach (var replacement in replacements)
            replacement.State.AddTo(root, replacement.Mesh, replacement.Frame, "MeshAnvilBatch");
        foreach (int index in replaced)
        {
            var original = sources[index].Node;
            original.Hide();
            original.QueueFree();
        }
        stats.Groups += replacements.Count;
        stats.NodesRemoved += replaced.Count;
        stats.SurfacesMerged += mergedSurfaces;
        stats.FlattenedSurfaces += flattened;
        stats.CanonicalMaterials += canonicalMaterials.Count;
        yield return "Visible batches installed";
    }

    private static bool InstanceSupported(MeshInstance3D node)
    {
        using var visibilityParent = node.VisibilityParent;
        return node.GetChildCount(includeInternal: true) == 0 && node.GetType() == typeof(MeshInstance3D) &&
            node.GetScript().AsGodotObject() is null && node.Skin is null && visibilityParent.IsEmpty &&
            node.MaterialOverlay is null && node.Transparency == 0 && node.CustomAabb == default &&
            node.ExtraCullMargin == 0 && !node.IgnoreOcclusionCulling && node.LodBias == 1;
    }

    private static bool IsBlocked(Node node) =>
        node.IsQueuedForDeletion() || node.HasMeta(NoBatch) || node.HasMeta(Generated) ||
        node is RigidBody3D or CharacterBody3D or AnimatableBody3D or Skeleton3D ||
        node is Node3D spatial && (spatial.TopLevel || !spatial.IsVisibleInTree());

    private static HashSet<Node> VisibilityTargets(Node3D root)
    {
        var targets = new HashSet<Node>();
        foreach (var node in Walk(root).OfType<Node3D>())
        {
            using var path = node.VisibilityParent;
            if (!path.IsEmpty && node.GetNodeOrNull(path) is { } target)
                targets.Add(target);
        }
        return targets;
    }

    private static IEnumerable<Node> Walk(Node root, Func<Node, bool>? prune = null)
    {
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            yield return node;
            if (prune?.Invoke(node) == true)
                continue;
            for (int i = node.GetChildCount() - 1; i >= 0; i--)
                pending.Push(node.GetChild(i));
        }
    }
}

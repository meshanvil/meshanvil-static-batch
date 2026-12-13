#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace MeshAnvil.StaticBatch;

public static class BatchRules
{
    /// <summary>Local triplanar projection preserves individual origins unless explicitly opted in.</summary>
    public static MergeSpace Default(Material? material)
    {
        if (material is not BaseMaterial3D standard || !SupportsVisibleBatch(standard))
            return MergeSpace.Exact;

        bool localTriplanar = (standard.Uv1Triplanar && !standard.Uv1WorldTriplanar) ||
            (standard.UV2Triplanar && !standard.UV2WorldTriplanar);
        return localTriplanar ? MergeSpace.Exact : MergeSpace.World;
    }

    internal static bool SupportsVisibleBatch(BaseMaterial3D material) =>
        (material.Transparency is BaseMaterial3D.TransparencyEnum.Disabled or BaseMaterial3D.TransparencyEnum.AlphaScissor) &&
        material.NextPass is null && !material.Grow && !material.UseParticleTrails && !material.UsePointSize && !material.RefractionEnabled &&
        !material.ProximityFadeEnabled && material.BillboardMode == BaseMaterial3D.BillboardModeEnum.Disabled &&
        material.DistanceFadeMode == BaseMaterial3D.DistanceFadeModeEnum.Disabled &&
        material.StencilMode == BaseMaterial3D.StencilModeEnum.Disabled && material.GetScript().AsGodotObject() is null;

    internal sealed class Palette
    {
        private readonly Dictionary<ulong, StandardMaterial3D?> _bySource = new();
        private readonly Dictionary<string, StandardMaterial3D> _bySignature = new(StringComparer.Ordinal);

        internal StandardMaterial3D? Canonical(Material material)
        {
            ulong id = material.GetInstanceId();
            if (!_bySource.TryGetValue(id, out var canonical))
                _bySource.Add(id, canonical = Create(material));
            return canonical;
        }

        private StandardMaterial3D? Create(Material material)
        {
            if (material is not StandardMaterial3D source || source.VertexColorUseAsAlbedo ||
                source.Transparency != BaseMaterial3D.TransparencyEnum.Disabled || source.AlbedoColor.A != 1 ||
                !FitsVertexColor(source.AlbedoColor.R) || !FitsVertexColor(source.AlbedoColor.G) ||
                !FitsVertexColor(source.AlbedoColor.B))
                return null;

            using var properties = new Godot.Collections.Dictionary();
            foreach (var property in source.GetPropertyList())
            {
                using var descriptor = property;
                var usage = (PropertyUsageFlags)(int)descriptor["usage"];
                if ((usage & PropertyUsageFlags.Storage) == 0)
                    continue;
                string name = (string)descriptor["name"];
                if (name is "albedo_color" or "resource_name" or "resource_path" or "resource_local_to_scene" or "script" ||
                    name.StartsWith("metadata/", StringComparison.Ordinal))
                    continue;
                Variant value = source.Get(name);
                if (value.VariantType == Variant.Type.Object && value.AsGodotObject() is not null)
                    return null;
                properties[name] = value;
            }

            string signature = Convert.ToBase64String(GD.VarToBytes(properties));
            if (_bySignature.TryGetValue(signature, out var existing))
                return existing;

            var canonical = (StandardMaterial3D)source.Duplicate();
            canonical.ResourceName = "MeshAnvil vertex albedo";
            canonical.AlbedoColor = Colors.White;
            canonical.VertexColorUseAsAlbedo = true;
            canonical.VertexColorIsSrgb = true;
            _bySignature.Add(signature, canonical);
            return canonical;
        }

        private static bool FitsVertexColor(float value) =>
            value >= 0 && value <= 1 && MathF.Abs(value * 255f - MathF.Round(value * 255f)) < 0.00002f;
    }
}

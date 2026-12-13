#nullable enable
using System;
using System.Linq;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;

namespace MeshAnvil.StaticBatch;

internal static class GodotMeshArrays
{
    private const Mesh.ArrayFormat Custom0Float4 =
        (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);

    internal static MeshArrays? Read(Mesh mesh, int index)
    {
        if (mesh is ArrayMesh arrayMesh)
        {
            var format = arrayMesh.SurfaceGetFormat(index);
            const Mesh.ArrayFormat unsupported = Mesh.ArrayFormat.FormatBones | Mesh.ArrayFormat.FormatWeights |
                Mesh.ArrayFormat.FormatCustom1 | Mesh.ArrayFormat.FormatCustom2 | Mesh.ArrayFormat.FormatCustom3 |
                Mesh.ArrayFormat.FlagUse2DVertices;
            if (arrayMesh.SurfaceGetPrimitiveType(index) != Mesh.PrimitiveType.Triangles ||
                (format & unsupported) != 0)
                return null;
            const Mesh.ArrayFormat customMask =
                (Mesh.ArrayFormat)((long)Mesh.ArrayFormat.FormatCustomMask << (int)Mesh.ArrayFormat.FormatCustom0Shift);
            if ((format & Mesh.ArrayFormat.FormatCustom0) != 0 && (format & customMask) != Custom0Float4)
                return null;
        }
        else if (mesh is not PrimitiveMesh or PointMesh or RibbonTrailMesh or TubeTrailMesh)
        {
            return null;
        }

        using var source = mesh.SurfaceGetArrays(index);
        if (source.Count != (int)Mesh.ArrayType.Max)
            return null;
        Variant At(Mesh.ArrayType type) => source[(int)type];
        bool Has(Mesh.ArrayType type) => At(type).VariantType != Variant.Type.Nil;
        if (!Has(Mesh.ArrayType.Vertex) || Has(Mesh.ArrayType.Bones) || Has(Mesh.ArrayType.Weights))
            return null;

        var positions = At(Mesh.ArrayType.Vertex).AsVector3Array().Select(ToNumerics).ToArray();
        NVector4[]? tangents = null;
        if (Has(Mesh.ArrayType.Tangent))
        {
            var packed = At(Mesh.ArrayType.Tangent).AsFloat32Array();
            if (packed.LongLength != 4L * positions.Length)
                return null;
            tangents = new NVector4[positions.Length];
            for (int i = 0; i < tangents.Length; i++)
                tangents[i] = new(packed[i * 4], packed[i * 4 + 1], packed[i * 4 + 2], packed[i * 4 + 3]);
        }

        var indices = Has(Mesh.ArrayType.Index) ? At(Mesh.ArrayType.Index).AsInt32Array() : null;
        var result = new MeshArrays
        {
            Positions = positions,
            Normals = Has(Mesh.ArrayType.Normal) ? At(Mesh.ArrayType.Normal).AsVector3Array().Select(ToNumerics).ToArray() : null,
            Tangents = tangents,
            Colors = Has(Mesh.ArrayType.Color) ? At(Mesh.ArrayType.Color).AsColorArray().Select(ToNumerics).ToArray() : null,
            Uv = Has(Mesh.ArrayType.TexUV) ? At(Mesh.ArrayType.TexUV).AsVector2Array().Select(ToNumerics).ToArray() : null,
            Uv2 = Has(Mesh.ArrayType.TexUV2) ? At(Mesh.ArrayType.TexUV2).AsVector2Array().Select(ToNumerics).ToArray() : null,
            Custom0 = Has(Mesh.ArrayType.Custom0) ? At(Mesh.ArrayType.Custom0).AsFloat32Array() : null,
            Indices = indices is { Length: > 0 } ? indices : null
        };
        return result.IsTriangleData() ? result : null;
    }

    internal static bool HasLods(Mesh mesh, int index)
    {
        if (mesh is not ArrayMesh)
            return false;
        using var surface = RenderingServer.MeshGetSurface(mesh.GetRid(), index);
        if (!surface.TryGetValue("lods", out var lods))
            return false;
        using var entries = lods.AsGodotArray();
        return entries.Count > 0;
    }

    internal static void Add(ArrayMesh destination, MeshArrays data, Material material)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = data.Positions.Select(ToGodot).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = data.Indices!;
        if (data.Normals is not null)
            arrays[(int)Mesh.ArrayType.Normal] = data.Normals.Select(ToGodot).ToArray();
        if (data.Tangents is not null)
        {
            var packed = new float[checked(data.Tangents.Length * 4)];
            for (int i = 0; i < data.Tangents.Length; i++)
            {
                var tangent = data.Tangents[i];
                packed[i * 4] = tangent.X;
                packed[i * 4 + 1] = tangent.Y;
                packed[i * 4 + 2] = tangent.Z;
                packed[i * 4 + 3] = tangent.W;
            }
            arrays[(int)Mesh.ArrayType.Tangent] = packed;
        }
        if (data.Colors is not null)
            arrays[(int)Mesh.ArrayType.Color] = data.Colors.Select(color => new Color(color.X, color.Y, color.Z, color.W)).ToArray();
        if (data.Uv is not null)
            arrays[(int)Mesh.ArrayType.TexUV] = data.Uv.Select(ToGodot).ToArray();
        if (data.Uv2 is not null)
            arrays[(int)Mesh.ArrayType.TexUV2] = data.Uv2.Select(ToGodot).ToArray();
        if (data.Custom0 is not null)
            arrays[(int)Mesh.ArrayType.Custom0] = data.Custom0;

        int index = destination.GetSurfaceCount();
        destination.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: data.Custom0 is null ? 0 : Custom0Float4);
        if (destination.GetSurfaceCount() != index + 1)
            throw new InvalidOperationException("Godot could not create a batch surface.");
        destination.SurfaceSetMaterial(index, material);
    }

    internal static Affine ToNumerics(Transform3D value) =>
        new(ToNumerics(value.Basis.X), ToNumerics(value.Basis.Y), ToNumerics(value.Basis.Z), ToNumerics(value.Origin));

    internal static NVector3 ToNumerics(Vector3 value) => new(value.X, value.Y, value.Z);
    internal static NVector4 ToNumerics(Color value) => new(value.R, value.G, value.B, value.A);
    private static NVector2 ToNumerics(Vector2 value) => new(value.X, value.Y);

    internal static Transform3D ToGodot(Affine value) =>
        new(new Basis(ToGodot(value.X), ToGodot(value.Y), ToGodot(value.Z)), ToGodot(value.O));

    private static Vector3 ToGodot(NVector3 value) => new(value.X, value.Y, value.Z);
    private static Vector2 ToGodot(NVector2 value) => new(value.X, value.Y);
}

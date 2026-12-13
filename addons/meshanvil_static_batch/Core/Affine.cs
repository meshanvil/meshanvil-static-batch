#nullable enable
using System;
using System.Numerics;

namespace MeshAnvil.StaticBatch;

/// <summary>An affine transform with basis columns X, Y, Z and origin O.</summary>
public readonly record struct Affine(Vector3 X, Vector3 Y, Vector3 Z, Vector3 O)
{
    public static readonly Affine Identity = new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Zero);

    public static Affine Translation(Vector3 origin) => Identity with { O = origin };

    public Vector3 Point(Vector3 point) => Vector(point) + O;

    public Vector3 Vector(Vector3 direction) => X * direction.X + Y * direction.Y + Z * direction.Z;

    public float Determinant => Vector3.Dot(X, Vector3.Cross(Y, Z));

    internal bool IsInvertible =>
        IsFinite(X) && IsFinite(Y) && IsFinite(Z) && IsFinite(O) &&
        float.IsFinite(Determinant) && MathF.Abs(Determinant) > 1e-12f;

    internal bool PreservesHorizontalPlane => Y.X == 0 && Y.Z == 0 && X.Y == 0 && Z.Y == 0;

    internal static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    public static Affine operator *(Affine a, Affine b) =>
        new(a.Vector(b.X), a.Vector(b.Y), a.Vector(b.Z), a.Point(b.O));

    public Affine Inverse()
    {
        if (!IsInvertible)
            throw new InvalidOperationException("The affine transform has no stable inverse.");

        float determinant = Determinant;
        var rowX = Vector3.Cross(Y, Z) / determinant;
        var rowY = Vector3.Cross(Z, X) / determinant;
        var rowZ = Vector3.Cross(X, Y) / determinant;
        var inverse = new Affine(
            new(rowX.X, rowY.X, rowZ.X),
            new(rowX.Y, rowY.Y, rowZ.Y),
            new(rowX.Z, rowY.Z, rowZ.Z),
            Vector3.Zero);
        return inverse with { O = -inverse.Vector(O) };
    }
}

using Loadpath.Model;

namespace Loadpath.Ifc;

/// <summary>A coordinate system given by its origin and axes, or the transformation out of it into the one around it.</summary>
internal readonly record struct Affine(Vec3 Origin, Vec3 X, Vec3 Y, Vec3 Z)
{
    public static readonly Affine Identity = new(Vec3.Zero, Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ);

    /// <summary>
    /// Whether the axes are perpendicular and of length one, so that shapes keep their size. Mirroring is allowed.
    /// </summary>
    public bool KeepsShape
    {
        get
        {
            const double Tolerance = 1e-6;
            return Math.Abs(X.Dot(X) - 1) < Tolerance && Math.Abs(Y.Dot(Y) - 1) < Tolerance && Math.Abs(Z.Dot(Z) - 1) < Tolerance
                && Math.Abs(X.Dot(Y)) < Tolerance && Math.Abs(Y.Dot(Z)) < Tolerance && Math.Abs(Z.Dot(X)) < Tolerance;
        }
    }

    public Vec3 Point(Vec3 p) => Origin + Direction(p);

    public Vec3 Point(P2 p) => Origin + p.X * X + p.Y * Y;

    public Vec3 Direction(Vec3 d) => d.X * X + d.Y * Y + d.Z * Z;

    public Vec3 Direction(P2 d) => d.X * X + d.Y * Y;

    /// <summary>The transformation that applies <paramref name="inner"/> first and then this one.</summary>
    public Affine After(Affine inner) =>
        new(Point(inner.Origin), Direction(inner.X), Direction(inner.Y), Direction(inner.Z));

    /// <summary>The transformation back, or null if this one flattens space.</summary>
    public Affine? Inverse()
    {
        Vec3 yz = Y.Cross(Z);
        double volume = X.Dot(yz);
        if (Math.Abs(volume) < 1e-12 * X.Length * Y.Length * Z.Length || volume == 0)
        {
            return null;
        }

        // The rows of the inverse matrix are the columns of this one.
        Vec3 a = yz / volume;
        Vec3 b = Z.Cross(X) / volume;
        Vec3 c = X.Cross(Y) / volume;
        Vec3 origin = new(-a.Dot(Origin), -b.Dot(Origin), -c.Dot(Origin));
        return new Affine(origin, new Vec3(a.X, b.X, c.X), new Vec3(a.Y, b.Y, c.Y), new Vec3(a.Z, b.Z, c.Z));
    }

    /// <summary>Right-handed axes with the given z, and x as close to <paramref name="towardsX"/> as it can be.</summary>
    /// <remarks>
    /// Without a usable hint, x follows the rule of the standard: the global X axis, or Z if z is parallel to it.
    /// </remarks>
    public static Affine FromAxes(Vec3 origin, Vec3 z, Vec3? towardsX)
    {
        z = z.Normalized();
        Vec3 hint = towardsX ?? Vec3.UnitX;
        Vec3 x = hint - hint.Dot(z) * z;
        if (x.Length < 1e-9 * Math.Max(hint.Length, 1e-9))
        {
            hint = Math.Abs(z.X) < 0.9 ? Vec3.UnitX : Vec3.UnitZ;
            x = hint - hint.Dot(z) * z;
        }

        x = x.Normalized();
        return new Affine(origin, x, z.Cross(x), z);
    }
}

namespace Loadpath.Ifc;

/// <summary>A point or direction in the plane of a section.</summary>
internal readonly record struct P2(double X, double Y)
{
    public double Length => Math.Sqrt(X * X + Y * Y);

    public static P2 operator +(P2 a, P2 b) => new(a.X + b.X, a.Y + b.Y);

    public static P2 operator -(P2 a, P2 b) => new(a.X - b.X, a.Y - b.Y);

    public static P2 operator -(P2 a) => new(-a.X, -a.Y);

    public static P2 operator *(double s, P2 a) => new(s * a.X, s * a.Y);

    public double Dot(P2 b) => X * b.X + Y * b.Y;

    /// <summary>Positive if <paramref name="b"/> lies counter-clockwise of this direction.</summary>
    public double Cross(P2 b) => X * b.Y - Y * b.X;

    /// <summary>This direction turned by a quarter, clockwise.</summary>
    public P2 Right => new(Y, -X);
}

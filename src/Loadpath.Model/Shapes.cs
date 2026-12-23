namespace Loadpath.Model;

/// <summary>
/// The outline of a cross-section. All lengths in metres. Depth runs along the member's local z axis ("up the web"), width
/// along local y. See <see cref="Member"/> for the axes.
/// </summary>
public abstract record SectionShape;

/// <param name="Fillet">Radius between web and flange; 0 if the source does not give one.</param>
public sealed record IShape(double Depth, double Width, double Web, double Flange, double Fillet = 0) : SectionShape;

/// <param name="OuterRadius">Outside corner radius; 0 for sharp corners.</param>
public sealed record BoxShape(double Depth, double Width, double Wall, double OuterRadius = 0) : SectionShape;

public sealed record PipeShape(double Diameter, double Wall) : SectionShape;

public sealed record RectangleShape(double Depth, double Width) : SectionShape;

public sealed record RoundShape(double Diameter) : SectionShape;

/// <summary>A channel whose web stands along local z and whose flanges point towards positive local y.</summary>
public sealed record ChannelShape(double Depth, double Width, double Web, double Flange, double Fillet = 0) : SectionShape;

/// <summary>An angle with one leg along local z and one along positive local y, meeting at the lower left corner.</summary>
public sealed record AngleShape(double Depth, double Width, double Thickness, double Fillet = 0) : SectionShape;

/// <summary>A tee with the flange on top.</summary>
public sealed record TeeShape(double Depth, double Width, double Web, double Flange, double Fillet = 0) : SectionShape;

/// <summary>
/// Any closed outline, as (y, z) points without repeating the first. Holes are outlines inside it. The points are relative to
/// the centroid; the outside runs counter-clockwise and holes run clockwise.
/// </summary>
public sealed record OutlineShape(IReadOnlyList<(double Y, double Z)> Points, IReadOnlyList<IReadOnlyList<(double Y, double Z)>> Holes)
    : SectionShape;

/// <summary>
/// Section properties about the centroid, in metres. The y axis is the strong axis of an upright I-shape: bending it up or
/// down, as gravity does to a beam, is governed by <see cref="Iy"/>.
/// </summary>
/// <param name="J">St Venant torsion constant.</param>
/// <param name="ShearY">Effective area for shear along local y; 0 means shear deformation is ignored. Likewise ShearZ.</param>
/// <param name="Sy">Elastic section modulus about y, for the extreme fibre that yields first. Likewise Sz.</param>
/// <param name="Zy">Plastic section modulus about y. Likewise Zz.</param>
/// <param name="Cw">Warping constant.</param>
public sealed record Section(
    string Name, double Area, double Iy, double Iz, double J, double ShearY = 0, double ShearZ = 0,
    double Sy = 0, double Sz = 0, double Zy = 0, double Zz = 0, double Cw = 0, SectionShape? Shape = null);

/// <summary>A linear elastic, isotropic material in SI units: pascals and kilograms per cubic metre.</summary>
public sealed record Material(string Name, double E, double G, double Density, double Fy = 0, double Fu = 0);

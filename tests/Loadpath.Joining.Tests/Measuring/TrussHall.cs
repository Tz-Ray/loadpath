using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>
/// Trusses on columns, with chords that run through and web members that stop short of them, joined by roof beams.
/// </summary>
internal static class TrussHall
{
    public static void Draw(Sketch sketch)
    {
        Random random = sketch.Random;
        double span = random.Between(14, 30), bay = random.Between(5, 8), level = random.Between(5, 9),
            depth = random.Between(1.4, 2.4);
        int trusses = random.Next(2, 5), panels = 2 * random.Next(3, 6);
        bool welded = random.Chance(0.5), warren = random.Chance(0.5);
        double pitch = random.Chance(0.5) ? random.Between(0.02, 0.08) : 0;
        IShape column = Sections.Column(random), cross = Sections.Beam(random, bay);
        double chordSize = random.Pick(0.14, 0.16, 0.18, 0.20), webSize = random.Pick(0.08, 0.10, 0.12);
        var chord = new BoxShape(chordSize, chordSize, 0.008);
        var web = new BoxShape(webSize, webSize, 0.005);
        Vec3 Top(int t, double panel) =>
            new(panel * span / panels, t * bay, level + depth + pitch * Math.Min(panel, panels - panel) * span / panels);
        Vec3 Bottom(int t, double panel) => new(panel * span / panels, t * bay, level);

        for (int t = 0; t < trusses; t++)
        {
            string[] onTop = [.. Enumerable.Range(0, panels + 1).Select(p => $"top {t},{p}")];
            string[] atBottom = [.. Enumerable.Range(0, panels + 1).Select(p => $"bottom {t},{p}")];
            foreach (int side in new[] { 0, panels })
            {
                string id = sketch.Draw(
                    MemberRole.Column, column, Top(t, side) with { Z = 0 }, Top(t, side) + chordSize / 2 * Vec3.UnitZ,
                        Vec3.UnitX, 0, 0, onTop[side], atBottom[side]);
                sketch.StandOnGround(id);
            }

            double face = column.Depth / 2 + random.Between(0, 0.015);
            int half = panels / 2;
            if (pitch > 0)
            {
                sketch.Draw(MemberRole.Beam, chord, Top(t, 0), Top(t, half), Vec3.UnitZ, face, 0.002, onTop.AsSpan(..(half + 1)));
                sketch.Draw(MemberRole.Beam, chord, Top(t, half), Top(t, panels), Vec3.UnitZ, 0.002, face, onTop.AsSpan(half..));
            }
            else
            {
                sketch.Draw(MemberRole.Beam, chord, Top(t, 0), Top(t, panels), Vec3.UnitZ, face, face, onTop);
            }

            // The bottom chord comes in two pieces, spliced between panel points.
            Vec3 splice = Bottom(t, half + 0.5);
            sketch.Draw(MemberRole.Beam, chord, Bottom(t, 0), splice, Vec3.UnitZ, face, 0.002,
                [.. atBottom[..(half + 1)], $"splice {t}"]);
            sketch.Draw(MemberRole.Beam, chord, splice, Bottom(t, panels), Vec3.UnitZ, 0.002, face,
                [$"splice {t}", .. atBottom[(half + 1)..]]);

            for (int p = 0; p <= panels; p++)
            {
                if (!warren && p > 0 && p < panels)
                    Web(Bottom(t, p), Top(t, p), atBottom[p], onTop[p]);
                if (p == panels)
                    continue;

                // Diagonals fall towards the middle, or zigzag.
                bool falls = warren ? p % 2 == 0 : p < half;
                if (falls)
                    Web(Top(t, p), Bottom(t, p + 1), onTop[p], atBottom[p + 1]);
                else
                    Web(Bottom(t, p), Top(t, p + 1), atBottom[p], onTop[p + 1]);
            }

            if (t == 0)
                continue;
            for (int p = 0; p <= panels; p += 2)
            {
                Vec3 lift = (chordSize - cross.Depth) / 2 * Vec3.UnitZ;
                double cut = (p % panels == 0 ? column.Web : chordSize) / 2 + 0.01;
                sketch.Draw(MemberRole.Beam, cross, Top(t - 1, p) + lift, Top(t, p) + lift, Vec3.UnitZ, cut, cut,
                    $"top {t - 1},{p}", onTop[p]);
            }
        }

        void Web(Vec3 from, Vec3 to, string start, string end)
        {
            // Detailers slide web members along the chord to make room for the welds.
            double slide = random.Between(-0.03, 0.03);
            Vec3 a = from + slide * Vec3.UnitX, b = to - slide * Vec3.UnitX;
            double rise = Math.Abs((b - a).Normalized().Z);
            sketch.Draw(MemberRole.Brace, web, a, b, Vec3.UnitX, Cut(), Cut(), start, end);

            double Cut() => chordSize / 2 / rise + (welded ? random.Between(0, 0.02) : random.Between(0.05, 0.20));
        }
    }
}

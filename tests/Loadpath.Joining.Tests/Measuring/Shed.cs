using Loadpath.Model;

namespace Loadpath.Joining.Tests.Measuring;

/// <summary>
/// Pitched portal frames with purlins lying on the rafters, eaves beams, gable posts and bracing in roof and walls.
/// </summary>
internal static class Shed
{
    public static void Draw(Sketch sketch)
    {
        Random random = sketch.Random;
        double span = random.Between(12, 28), bay = random.Between(5, 7), eaves = random.Between(4, 8),
            slope = random.Between(4, 20) * Math.PI / 180;
        int frames = random.Next(3, 6);
        IShape column = Sections.Beam(random, 0.8 * span), rafter = Sections.Beam(random, 0.7 * span),
            strut = Sections.Beam(random, bay, lighter: 1);
        IShape purlin = new(0.160, 0.065, 0.003, 0.003);
        bool rafterOnTop = random.Chance(0.4);
        double clearance = random.Between(0, 0.015);
        var columns = new string[frames, 2];
        double rise = Math.Tan(slope) * span / 2;
        Vec3 Eaves(int f, int side) => new(side * span, f * bay, eaves);
        Vec3 Ridge(int f) => new(span / 2, f * bay, eaves + rise);

        // Work points: rafter axis over column axis, and rafter axis at the ridge.
        for (int f = 0; f < frames; f++)
        {
            for (int side = 0; side < 2; side++)
            {
                string corner = $"eaves {f},{side}", ridge = $"ridge {f}";
                Vec3 foot = Eaves(f, side) with { Z = 0 }, inward = side == 0 ? Vec3.UnitX : -Vec3.UnitX;
                double halfOnColumn = rafter.Depth / 2 / Math.Cos(slope);
                double head = rafterOnTop ? eaves - halfOnColumn - column.Depth / 2 * Math.Tan(slope) : eaves + halfOnColumn;
                string id = sketch.Draw(MemberRole.Column, column, foot, foot with { Z = head }, inward, 0, 0, corner);
                sketch.StandOnGround(id);
                columns[f, side] = id;

                double cut = (rafterOnTop ? -column.Depth / 2 : column.Depth / 2 + clearance) / Math.Cos(slope);
                string rafterId = sketch.Draw(
                    MemberRole.Beam, rafter, Eaves(f, side), Ridge(f), Vec3.UnitZ, cut, clearance / 2, corner, ridge);
                if (f == 0 || f == frames - 1)
                    GablePost(f, side, rafterId);
                Purlins(f, side, rafterId);
            }
        }

        for (int side = 0; side < 2; side++)
        {
            for (int f = 0; f + 1 < frames; f++)
            {
                sketch.Draw(
                    MemberRole.Beam, strut, Eaves(f, side), Eaves(f + 1, side), Vec3.UnitZ,
                    column.Web / 2 + 0.01, column.Web / 2 + 0.01, $"eaves {f},{side}", $"eaves {f + 1},{side}");
            }

            WallBrace(random.Next(frames - 1), side);
        }

        RoofBrace(random.Next(2) * (frames - 2));

        void GablePost(int f, int side, string rafterId)
        {
            Vec3 top = (Eaves(f, side) + Ridge(f)) / 2;
            string joint = $"gable {f},{side}";
            sketch.Join(joint, rafterId);
            double under = rafter.Depth / 2 / Math.Cos(slope) + 0.08 * Math.Tan(slope);
            string id = sketch.Draw(
                MemberRole.Column, new IShape(0.160, 0.160, 0.008, 0.013), top with { Z = 0 }, top with { Z = top.Z - under },
                Vec3.UnitY,
                0, random.Between(0, 0.01), joint);
            sketch.StandOnGround(id);
        }

        void Purlins(int f, int side, string rafterId)
        {
            Vec3 along = (Ridge(f) - Eaves(f, side)).Normalized();
            Vec3 normal = along.Cross(Vec3.UnitY);
            normal = normal.Z < 0 ? -normal : normal;
            double length = (Ridge(f) - Eaves(f, side)).Length;
            int count = (int)(length / 1.8);

            // Clear of the eaves, the ridge and the gable post, where a purlin would be part of another joint.
            for (int n = 0; n < count; n++)
            {
                double at = 1.0 + n * (length - 2.0) / Math.Max(1, count - 1);
                if (Math.Abs(at - length / 2) < 0.5)
                    continue;
                string joint = $"purlin {f},{side},{n}";
                sketch.Join(joint, rafterId);
                if (f + 1 == frames)
                    continue;
                Vec3 from = Eaves(f, side) + at * along + ((rafter.Depth + purlin.Depth) / 2) * normal;
                sketch.Draw(
                    MemberRole.Beam, purlin, from, from + bay * Vec3.UnitY, normal, f == 0 ? -rafter.Width / 2 : 0.005,
                    f + 2 == frames ? -rafter.Width / 2 : 0.005,
                    joint, $"purlin {f + 1},{side},{n}");
            }
        }

        void WallBrace(int f, int side)
        {
            SectionShape shape = Sections.Brace(random);
            for (int turn = 0; turn < 2; turn++)
            {
                Vec3 from = Eaves(f + turn, side) with { Z = 0 }, to = Eaves(f + 1 - turn, side);
                Vec3 across = (to - from).Normalized();
                sketch.Draw(
                    MemberRole.Brace, shape, from, to, Vec3.UnitX,
                    column.Width / 2 / Math.Abs(across.Y) + random.Between(0.05, 0.25),
                    strut.Depth / 2 / Math.Abs(across.Z) + random.Between(0.05, 0.25), $"foot {f + turn},{side}",
                        $"eaves {f + 1 - turn},{side}");
                sketch.Join($"foot {f + turn},{side}", columns[f + turn, side]);
            }
        }

        void RoofBrace(int f)
        {
            SectionShape shape = Sections.Brace(random);
            for (int side = 0; side < 2; side++)
            {
                for (int turn = 0; turn < 2; turn++)
                {
                    Vec3 from = Eaves(f + turn, side), to = Ridge(f + 1 - turn);
                    double across = Math.Abs((to - from).Normalized().Y), cut = rafter.Width / 2 / across;
                    sketch.Draw(
                        MemberRole.Brace, shape, from, to, Vec3.UnitZ, cut + random.Between(0.05, 0.25),
                        cut + random.Between(0.05, 0.25),
                        $"eaves {f + turn},{side}", $"ridge {f + 1 - turn}");
                }
            }
        }
    }
}

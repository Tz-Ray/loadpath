// Section outlines, made fit for drawing: a known direction of travel, no repeated points, triangles for the ends, and how
// much light reaches each corner.
import type { Section, YZ } from '../data/types.ts';

export interface Profile {
    /** The outline against the clock seen from the end of the member (looking down x), holes with it, so that the outside of
     * the steel is always on the right. */
    loops: YZ[][];
    min: YZ;
    max: YZ;
    /** Larger of depth and width. */
    size: number;
}

export function area(loop: readonly YZ[]): number {
    let twice = 0;
    loop.forEach((a, i) => {
        const b = loop[(i + 1) % loop.length]!;
        twice += a[0] * b[1] - b[0] * a[1];
    });
    return twice / 2;
}

function clean(loop: readonly YZ[]): YZ[] {
    return loop.filter((p, i) => {
        const before = loop[(i || loop.length) - 1]!;
        return Math.hypot(p[0] - before[0], p[1] - before[1]) > 1e-6;
    });
}

const turned = (loop: YZ[], sign: number): YZ[] => (area(loop) * sign < 0 ? loop.toReversed() : loop);

/** Curves turn by at most this from one drawn face to the next. It must stay below the angle at which an edge is drawn. */
const TURN = (30 * Math.PI) / 180;

/**
 * Leaves out points that hardly change a curve. Rolled sections come with dozens of points in each fillet, and every one of them
 * would be drawn on each of thousands of members. Corners always stay, and so do the points where a flat face runs into a curve:
 * without them the whole face would lean.
 *
 * @param off How far the outline may be off
 */
export function thinned(loop: YZ[], off: number): YZ[] {
    const n = loop.length;
    if (n < 9) return loop;
    const at = (i: number): YZ => loop[i % n]!;
    const turn = (i: number): number => {
        const [a, b, c] = [at(i + n - 1), at(i), at(i + 1)];
        return Math.abs(Math.atan2(orient(a, b, c), (b[0] - a[0]) * (c[0] - b[0]) + (b[1] - a[1]) * (c[1] - b[1])));
    };
    const edge = (i: number): number => Math.hypot(at(i + 1)[0] - at(i)[0], at(i + 1)[1] - at(i)[1]);
    const start = Math.max(0, loop.findIndex((_, i) => turn(i) > TURN));
    const kept = [at(start)];
    let [last, bend] = [start, 0];
    for (let i = start + 1; i < start + n; i++) {
        bend += turn(i);
        // Could a straight line lead past this point to the next?
        const [a, b] = [at(last), at(i + 1)];
        const long = Math.hypot(b[0] - a[0], b[1] - a[1]) || 1;
        let far = 0;
        for (let k = last + 1; k <= i; k++) far = Math.max(far, Math.abs(orient(a, b, at(k))) / long);
        const [before, after] = [edge(i - 1), edge(i)];
        if (Math.max(before, after) > 4 * Math.min(before, after) || far > off || bend + turn(i + 1) > TURN + 1e-9) {
            kept.push(at(i));
            [last, bend] = [i, 0];
        }
    }
    return kept.length > 2 ? kept : loop;
}

/** A section without a usable outline is drawn as a thin square bar, so that the member can still be seen and clicked. */
const UNKNOWN: YZ[] = [[-0.03, -0.03], [0.03, -0.03], [0.03, 0.03], [-0.03, 0.03]];

export function profileOf(section: Pick<Section, 'outline' | 'holes'>): Profile {
    let outer = turned(clean(section.outline), 1);
    let holes = section.holes.map((h) => turned(clean(h), -1)).filter((h) => h.length > 2 && Math.abs(area(h)) > 1e-10);
    if (outer.length < 3 || Math.abs(area(outer)) < 1e-10) [outer, holes] = [UNKNOWN, []];
    const [ys, zs] = [outer.map((p) => p[0]), outer.map((p) => p[1])];
    const min: YZ = [Math.min(...ys), Math.min(...zs)];
    const max: YZ = [Math.max(...ys), Math.max(...zs)];
    const size = Math.max(max[0] - min[0], max[1] - min[1]);
    return { loops: [outer, ...holes].map((l) => thinned(l, 5e-4 * size)), min, max, size };
}

/**
 * The different shapes among sections, and which of them each section has. A file may give every joist a section of its own, and
 * members of one shape are drawn at one stroke.
 */
export function shapesOf(sections: readonly Pick<Section, 'outline' | 'holes'>[]): { profiles: Profile[]; which: number[] } {
    const profiles: Profile[] = [];
    const known = new Map<string, number>();
    const which = sections.map((section) => {
        const key = JSON.stringify([section.outline, section.holes]);
        const own = known.get(key) ?? profiles.push(profileOf(section)) - 1;
        known.set(key, own);
        return own;
    });
    return { profiles, which };
}

const orient = (a: YZ, b: YZ, c: YZ): number => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);

/** Cuts each hole open to the outline, giving one loop that visits some points twice. */
function bridged(loops: readonly YZ[][]): YZ[] {
    let loop = [...loops[0]!];
    const rightmost = (h: YZ[]): number => h.reduce((best, p, i) => (p[0] > h[best]![0] ? i : best), 0);
    const holes = loops.slice(1).sort((a, b) => b[rightmost(b)]![0] - a[rightmost(a)]![0]);
    for (const hole of holes) {
        const from = rightmost(hole);
        const p = hole[from]!;
        const edges = [loop, ...holes].flatMap((l) => l.map((a, i): [YZ, YZ] => [a, l[(i + 1) % l.length]!]));
        const clear = (q: YZ): boolean => edges.every(([a, b]) => {
            if ([a, b].some((e) => e === p || e === q)) return true;
            return orient(p, q, a) * orient(p, q, b) >= 0 || orient(a, b, p) * orient(a, b, q) >= 0;
        });
        const byDistance = loop.map((q, i) => ({ i, d: Math.hypot(q[0] - p[0], q[1] - p[1]) })).sort((a, b) => a.d - b.d);
        const to = (byDistance.find(({ i }) => clear(loop[i]!)) ?? byDistance[0]!).i;
        loop = [...loop.slice(0, to + 1), ...hole.slice(from), ...hole.slice(0, from + 1), ...loop.slice(to)];
    }
    return loop;
}

/** Triangles covering the steel, as points against the clock, three for each. */
export function triangulate(loops: readonly YZ[][]): YZ[] {
    const loop = bridged(loops);
    const triangles: YZ[] = [];
    const inside = (p: YZ, a: YZ, b: YZ, c: YZ): boolean => orient(a, b, p) >= 0 && orient(b, c, p) >= 0 && orient(c, a, p) >= 0;
    while (loop.length > 3) {
        let ear = -1;
        let best = -Infinity;
        for (let i = 0; i < loop.length; i++) {
            const [a, b, c] = [loop.at(i - 1)!, loop[i]!, loop[(i + 1) % loop.length]!];
            const turn = orient(a, b, c);
            if (turn <= 1e-14) {
                // A corner with no area can go at once, without a triangle.
                if (Math.abs(turn) <= 1e-14 && best < 0) [ear, best] = [i, 0];
                continue;
            }
            if (turn <= best) continue;
            if (loop.every((p) => p === a || p === b || p === c || !inside(p, a, b, c))) [ear, best] = [i, turn];
        }
        // Only an outline that crosses itself has no ear. Stop with what there is.
        if (ear < 0) break;
        if (best > 0) triangles.push(loop.at(ear - 1)!, loop[ear]!, loop[(ear + 1) % loop.length]!);
        loop.splice(ear, 1);
    }
    if (loop.length === 3 && orient(loop[0]!, loop[1]!, loop[2]!) > 0) triangles.push(...loop);
    return triangles;
}

/**
 * How open the surroundings of a point on the outline are: 1 on a flat outside face, less in the corner between web and
 * flange. This is what makes an I-shape read as one from far away, and costs nothing while drawing.
 */
export function openness(at: YZ, normal: YZ, loops: readonly YZ[][], reach: number): number {
    const RAYS = 15;
    let blocked = 0;
    let all = 0;
    const [oy, oz] = [at[0] + normal[0] * reach * 1e-3, at[1] + normal[1] * reach * 1e-3];
    for (let i = 0; i < RAYS; i++) {
        const angle = ((i + 0.5) / RAYS - 0.5) * Math.PI;
        const [c, s] = [Math.cos(angle), Math.sin(angle)];
        const [dy, dz] = [normal[0] * c - normal[1] * s, normal[0] * s + normal[1] * c];
        let nearest = reach;
        for (const loop of loops) {
            for (let j = 0; j < loop.length; j++) {
                const [a, b] = [loop[j]!, loop[(j + 1) % loop.length]!];
                const [ey, ez] = [b[0] - a[0], b[1] - a[1]];
                const cross = dy * ez - dz * ey;
                if (Math.abs(cross) < 1e-12) continue;
                const t = ((a[0] - oy) * ez - (a[1] - oz) * ey) / cross;
                const u = ((a[0] - oy) * dz - (a[1] - oz) * dy) / cross;
                if (t > 0 && t < nearest && u >= 0 && u <= 1) nearest = t;
            }
        }
        all += c;
        blocked += c * (1 - nearest / reach);
    }
    return 1 - blocked / all;
}

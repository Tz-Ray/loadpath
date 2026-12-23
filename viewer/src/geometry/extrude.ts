// One member of unit length for each section, drawn many times. Positions are (t, y, z): t goes from 0 to 1 along the
// member and is stretched, and bent, by the graphics card.
import type { YZ } from '../data/types.ts';
import { openness, type Profile, triangulate } from './outline.ts';

/** t, y, z, normal x, y, z, light */
export const SOLID_STRIDE = 7;
/** t, y, z, normals of the two faces that meet here (y, z each), 1 if it is always drawn */
export const EDGE_STRIDE = 8;

/** Faces that meet at less than this are parts of one curved surface. */
const SMOOTH = Math.cos((35 * Math.PI) / 180);

export interface Mesh {
    vertices: Float32Array<ArrayBuffer>;
    indices: Uint32Array<ArrayBuffer>;
}

const faceNormal = (a: YZ, b: YZ): YZ => {
    const l = Math.hypot(b[0] - a[0], b[1] - a[1]);
    return [(b[1] - a[1]) / l, -(b[0] - a[0]) / l];
};

const between = (a: YZ, b: YZ): YZ => {
    const l = Math.hypot(a[0] + b[0], a[1] + b[1]);
    return [(a[0] + b[0]) / l, (a[1] + b[1]) / l];
};

const smooth = (a: YZ, b: YZ): boolean => a[0] * b[0] + a[1] * b[1] > SMOOTH;

/**
 * How many straight parts to draw each bent member with. All of them are drawn again for each step of a movement, so a large
 * building gets fewer. Each number divides the 12 parts between the points whose movement is known, so those are always met.
 *
 * @param sides Corners of the outlines of all members together
 */
export const partsFor = (sides: number): 12 | 6 | 4 => (sides * 12 <= 300_000 ? 12 : sides * 6 <= 300_000 ? 6 : 4);

/** @param segments How many straight parts a bent member is drawn with. */
export function solid({ loops, size }: Profile, segments: number): Mesh {
    const vertices: number[] = [];
    const indices: number[] = [];
    const put = (...v: number[]): number => vertices.push(...v) / SOLID_STRIDE - 1;

    loops.forEach((loop, which) => {
        const normals = loop.map((a, i) => faceNormal(a, loop[(i + 1) % loop.length]!));
        // The inside of a tube is only ever seen where it is cut.
        const light = (p: YZ, n: YZ): number => (which === 0 ? openness(p, n, loops, size) : 0.5);
        loop.forEach((a, i) => {
            const b = loop[(i + 1) % loop.length]!;
            const own = normals[i]!;
            const [before, after] = [normals.at(i - 1)!, normals[(i + 1) % loop.length]!];
            const [na, nb] = [smooth(before, own) ? between(before, own) : own, smooth(own, after) ? between(own, after) : own];
            const middle: YZ = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
            const [la, lm, lb] = [light(a, na), light(middle, own), light(b, nb)];
            // A long face with a dark corner needs points in between, or the shade would spread all over it.
            const uneven = Math.abs(la - lm) + Math.abs(lb - lm) > 0.12 && Math.hypot(b[0] - a[0], b[1] - a[1]) > 0.2 * size;
            // One is enough where they would count many times.
            const cuts = !uneven ? [0, 1] : segments === 1 ? [0, 0.15, 0.4, 0.6, 0.85, 1] : [0, 0.5, 1];
            const across = cuts.map((u) => {
                const p: YZ = [a[0] + (b[0] - a[0]) * u, a[1] + (b[1] - a[1]) * u];
                return { p, n: u === 0 ? na : u === 1 ? nb : own, l: u === 0 ? la : u === 1 ? lb : light(p, own) };
            });
            const rows = Array.from({ length: segments + 1 }, (_, k) =>
                across.map(({ p, n, l }) => put(k / segments, p[0], p[1], 0, n[0], n[1], l)));
            for (let k = 0; k < segments; k++) {
                for (let j = 0; j + 1 < across.length; j++) {
                    const [p, q, r, s] = [rows[k]![j]!, rows[k]![j + 1]!, rows[k + 1]![j + 1]!, rows[k + 1]![j]!];
                    indices.push(p, q, r, p, r, s);
                }
            }
        });
    });

    const cap = triangulate(loops);
    for (let i = 0; i < cap.length; i += 3) {
        const [a, b, c] = [cap[i]!, cap[i + 1]!, cap[i + 2]!];
        indices.push(put(1, ...a, 1, 0, 0, 1), put(1, ...b, 1, 0, 0, 1), put(1, ...c, 1, 0, 0, 1));
        indices.push(put(0, ...a, -1, 0, 0, 1), put(0, ...c, -1, 0, 0, 1), put(0, ...b, -1, 0, 0, 1));
    }
    return { vertices: new Float32Array(vertices), indices: new Uint32Array(indices) };
}

/**
 * Lines, two points each: along every corner of the outline, and around both ends. A corner within a curved surface is
 * marked as such and only drawn where the surface turns away from the eye.
 */
export function edges({ loops }: Profile, segments: number): Float32Array<ArrayBuffer> {
    const out: number[] = [];
    for (const loop of loops) {
        const normals = loop.map((a, i) => faceNormal(a, loop[(i + 1) % loop.length]!));
        loop.forEach((a, i) => {
            const b = loop[(i + 1) % loop.length]!;
            const [before, own] = [normals.at(i - 1)!, normals[i]!];
            const sharp = smooth(before, own) ? 0 : 1;
            for (let k = 0; k < segments; k++) {
                out.push(k / segments, ...a, ...before, ...own, sharp, (k + 1) / segments, ...a, ...before, ...own, sharp);
            }
            for (const t of [0, 1]) out.push(t, ...a, ...own, ...own, 1, t, ...b, ...own, ...own, 1);
        });
    }
    return new Float32Array(out);
}

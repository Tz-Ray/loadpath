// Which member is under the pointer. Worked out here rather than read back from the graphics card: a few thousand boxes
// take well under a millisecond, and it can be tested without one.
import type { YZ } from '../data/types.ts';
import type { Profile } from '../geometry/outline.ts';
import { add, along, dot, scale, sub, type Vec3 } from '../math.ts';
import type { Ray } from '../view/camera.ts';

export interface Target {
    from: Vec3;
    axes: readonly [Vec3, Vec3, Vec3];
    /** Where the body starts and ends along the axis. */
    range: readonly [number, number];
    profile: Profile;
    /** Points of the axis if the member is drawn bent. */
    bent?: readonly Vec3[];
}

export interface Hit {
    index: number;
    /** Distance from the eye. */
    distance: number;
    point: Vec3;
}

/** Distances at which a line enters and leaves a box, or null. */
function through(o: Vec3, d: Vec3, min: Vec3, max: Vec3): [number, number] | null {
    let [near, far] = [-Infinity, Infinity];
    for (const i of [0, 1, 2] as const) {
        if (Math.abs(d[i]) < 1e-12) {
            if (o[i] < min[i] || o[i] > max[i]) return null;
            continue;
        }
        const [a, b] = [(min[i] - o[i]) / d[i], (max[i] - o[i]) / d[i]];
        near = Math.max(near, Math.min(a, b));
        far = Math.min(far, Math.max(a, b));
    }
    return near <= far && far > 0 ? [near, far] : null;
}

/** Whether a point is in the steel, not in a hole or between the flanges. */
export function inside(p: YZ, loops: readonly YZ[][]): boolean {
    let odd = false;
    for (const loop of loops) {
        loop.forEach((a, i) => {
            const b = loop[(i + 1) % loop.length]!;
            if (a[1] > p[1] !== b[1] > p[1] && p[0] < ((b[0] - a[0]) * (p[1] - a[1])) / (b[1] - a[1]) + a[0]) odd = !odd;
        });
    }
    return odd;
}

/** All distances at which the ray meets the body of a straight member. */
function meets(ray: Ray, { from, axes, range, profile }: Target): number[] {
    const away = sub(ray.from, from);
    const o: Vec3 = [dot(away, axes[0]), dot(away, axes[1]), dot(away, axes[2])];
    const d: Vec3 = [dot(ray.to, axes[0]), dot(ray.to, axes[1]), dot(ray.to, axes[2])];
    if (!through(o, d, [range[0], ...profile.min], [range[1], ...profile.max])) return [];
    const found: number[] = [];
    for (const loop of profile.loops) {
        for (let i = 0; i < loop.length; i++) {
            const [a, b] = [loop[i]!, loop[(i + 1) % loop.length]!];
            const [ey, ez] = [b[0] - a[0], b[1] - a[1]];
            const cross = d[1] * ez - d[2] * ey;
            if (Math.abs(cross) < 1e-12) continue;
            const t = ((a[0] - o[1]) * ez - (a[1] - o[2]) * ey) / cross;
            const u = ((a[0] - o[1]) * d[2] - (a[1] - o[2]) * d[1]) / cross;
            const s = o[0] + t * d[0];
            if (t > 0 && u >= 0 && u <= 1 && s >= range[0] && s <= range[1]) found.push(t);
        }
    }
    if (Math.abs(d[0]) > 1e-12) {
        for (const s of range) {
            const t = (s - o[0]) / d[0];
            if (t > 0 && inside([o[1] + t * d[1], o[2] + t * d[2]], profile.loops)) found.push(t);
        }
    }
    return found.sort((a, b) => a - b);
}

/** Closest approach of a ray to the straight line from a to b: distance along the ray, and apart. */
export function approach(ray: Ray, a: Vec3, b: Vec3): { distance: number; apart: number } {
    const [e, r] = [sub(b, a), sub(a, ray.from)];
    const [ee, ed, er, dr] = [dot(e, e), dot(e, ray.to), dot(e, r), dot(ray.to, r)];
    const bottom = ee - ed * ed;
    const s = ee === 0 ? 0 : Math.min(1, Math.max(0, bottom > 1e-12 * ee ? (ed * dr - er) / bottom : 0));
    const on = along(a, e, s);
    const distance = Math.max(0, dot(sub(on, ray.from), ray.to));
    const gap = sub(on, along(ray.from, ray.to, distance));
    return { distance, apart: Math.sqrt(dot(gap, gap)) };
}

/** Whether the ray clearly misses a member. Most do, so this comes first and makes no arrays. */
function passes({ from: o, to: d }: Ray, { from, axes: [x], range, profile }: Target, spread: number): boolean {
    const middle = (range[0] + range[1]) / 2;
    const [cx, cy, cz] = [from[0] + x[0] * middle - o[0], from[1] + x[1] * middle - o[1], from[2] + x[2] * middle - o[2]];
    const ahead = cx * d[0] + cy * d[1] + cz * d[2];
    const reach = (range[1] - range[0]) / 2 + profile.size + spread * Math.abs(ahead);
    return cx * cx + cy * cy + cz * cz - ahead * ahead > reach * reach;
}

export interface PickOptions {
    /** Size of a pixel at distance 1 from the eye, in metres. */
    pixel: number;
    /** A member may be missed by so many pixels: from far away they are thinner than a pointer is precise. */
    slack: number;
    shown: (index: number) => boolean;
    /** False for points that a section cut has taken away. */
    kept?: (p: Vec3) => boolean;
}

/** The member the ray meets first. If it meets none, the one it passes most closely, if that is close enough. */
export function pick(ray: Ray, targets: readonly Target[], { pixel, slack, shown, kept }: PickOptions): Hit | null {
    let best: Hit | null = null;
    let near: { index: number; pixels: number; distance: number } | null = null;
    targets.forEach((target, index) => {
        if (!shown(index)) return;
        const { from, axes, range, bent, profile } = target;
        if (!bent && passes(ray, target, pixel * slack)) return;
        if (!bent) {
            const distance = meets(ray, target).find((t) => !kept || kept(along(ray.from, ray.to, t)));
            if (distance !== undefined) {
                if (!best || distance < best.distance) best = { index, distance, point: along(ray.from, ray.to, distance) };
                return;
            }
        }
        const line = bent ?? [along(from, axes[0], range[0]), along(from, axes[0], range[1])];
        // A bent member is taken for a round bar: its slope makes the exact outline not worth the trouble.
        const radius = bent ? 0.35 * profile.size : 0;
        for (let i = 0; i + 1 < line.length; i++) {
            const { distance, apart } = approach(ray, line[i]!, line[i + 1]!);
            const pixels = Math.max(0, apart - radius) / (pixel * Math.max(distance, 1e-9));
            if (pixels > slack || (near && (pixels > near.pixels || (pixels === near.pixels && distance >= near.distance)))) continue;
            if (!kept || kept(along(ray.from, ray.to, distance))) near = { index, pixels, distance };
        }
    });
    if (best || !near) return best;
    const { index, distance } = near as { index: number; distance: number };
    return { index, distance, point: add(ray.from, scale(ray.to, distance)) };
}

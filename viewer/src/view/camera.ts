// Where the eye is. One perspective camera does for everything: a flat, parallel view is the same camera from very far
// away through a very long lens, so that every change of view is one smooth movement.
import { add, along, type Box, boxOf, clamp, dot, length, normalize, scale, sub, type Vec3 } from '../math.ts';

export interface Pose {
    /** The point that the eye turns around. */
    target: Vec3;
    /** Direction from the target to the eye: angle in plan from +X, and height above the horizon, in radians. */
    yaw: number;
    pitch: number;
    /** Height of the picture at the target, in metres. */
    span: number;
    /** Vertical angle of view in radians. */
    lens: number;
}

export const WIDE = (28 * Math.PI) / 180;
export const FLAT = (0.6 * Math.PI) / 180;
const UPRIGHT = Math.PI / 2;

/** Yaw and pitch of the views an engineer asks for by name. */
export const VIEWS = {
    iso: { label: 'Isometric', hint: 'From the front right, above', yaw: (-52 * Math.PI) / 180, pitch: (24 * Math.PI) / 180, lens: WIDE },
    plan: { label: 'Plan', hint: 'From above, +Y up', yaw: -UPRIGHT, pitch: UPRIGHT, lens: FLAT },
    front: { label: 'Front', hint: 'Elevation seen from −Y', yaw: -UPRIGHT, pitch: 0, lens: FLAT },
    right: { label: 'Right', hint: 'Elevation seen from +X', yaw: 0, pitch: 0, lens: FLAT },
    back: { label: 'Back', hint: 'Elevation seen from +Y', yaw: UPRIGHT, pitch: 0, lens: FLAT },
    left: { label: 'Left', hint: 'Elevation seen from −X', yaw: Math.PI, pitch: 0, lens: FLAT },
} as const;
export type ViewName = keyof typeof VIEWS;

export interface Frame {
    /** Pixels of the drawing area, in CSS units. */
    width: number;
    height: number;
    /** Parts of it that are covered by panels. */
    inset: { left: number; right: number; top: number; bottom: number };
}

export interface Basis {
    right: Vec3;
    up: Vec3;
    /** Towards the eye. */
    back: Vec3;
}

export function basisOf({ yaw, pitch }: Pick<Pose, 'yaw' | 'pitch'>): Basis {
    const [cy, sy, cp, sp] = [Math.cos(yaw), Math.sin(yaw), Math.cos(pitch), Math.sin(pitch)];
    return { right: [-sy, cy, 0], up: [-sp * cy, -sp * sy, cp], back: [cp * cy, cp * sy, sp] };
}

/** Matrices in the order the graphics card reads them: column by column. */
export type Mat4 = Float32Array<ArrayBuffer>;

export interface Projection extends Basis {
    eye: Vec3;
    /** World to clip space. */
    matrix: Mat4;
    near: number;
    far: number;
    /** CSS pixels for a metre at distance 1 from the eye. */
    focal: number;
    centre: { x: number; y: number };
}

/** @param radius Everything lies within this distance of the origin. */
export function project(pose: Pose, frame: Frame, radius: number): Projection {
    const basis = basisOf(pose);
    const { right, up, back } = basis;
    const away = pose.span / 2 / Math.tan(pose.lens / 2);
    const eye = along(pose.target, back, away);
    const middle = dot(eye, back);
    const near = Math.max(middle - radius, away * 0.02);
    const far = Math.max(middle + radius, near * 1.01);
    const f = 1 / Math.tan(pose.lens / 2);
    const aspect = frame.width / frame.height;
    // The target sits in the middle of what the panels leave free.
    const { inset } = frame;
    const shiftX = (inset.left - inset.right) / frame.width;
    const shiftY = (inset.bottom - inset.top) / frame.height;
    const depth = [(far + near) / (far - near), (2 * far * near) / (far - near)] as const;
    // Rows of clip = projection * view, written out: w = distance in front of the eye.
    const t: Vec3 = [-dot(right, eye), -dot(up, eye), -dot(back, eye)];
    const row = (v: Vec3, tv: number): number[] => [v[0], v[1], v[2], tv];
    const w = row(scale(back, -1), -t[2]);
    const x = row(right, t[0]).map((v, i) => (f / aspect) * v + shiftX * w[i]!);
    const y = row(up, t[1]).map((v, i) => f * v + shiftY * w[i]!);
    const z = w.map((v, i) => depth[0] * v - (i === 3 ? depth[1] : 0));
    const matrix = new Float32Array(16);
    [x, y, z, w].forEach((r, i) => r.forEach((v, j) => (matrix[4 * j + i] = v)));
    return {
        ...basis, eye, matrix, near, far, focal: (f * frame.height) / 2,
        centre: { x: ((1 + shiftX) / 2) * frame.width, y: ((1 - shiftY) / 2) * frame.height },
    };
}

/** Where a point is in the picture, in CSS pixels, with its distance in front of the eye; null if it is behind. */
export function screen(p: Vec3, view: Projection): { x: number; y: number; depth: number } | null {
    const d = sub(p, view.eye);
    const depth = -dot(d, view.back);
    if (depth <= view.near * 0.5) return null;
    return {
        x: view.centre.x + (view.focal * dot(d, view.right)) / depth,
        y: view.centre.y - (view.focal * dot(d, view.up)) / depth,
        depth,
    };
}

export interface Ray {
    from: Vec3;
    /** Of length 1. */
    to: Vec3;
}

export function rayAt(x: number, y: number, view: Projection): Ray {
    const [dx, dy] = [(x - view.centre.x) / view.focal, (view.centre.y - y) / view.focal];
    return { from: view.eye, to: normalize(add(add(scale(view.right, dx), scale(view.up, dy)), scale(view.back, -1))) };
}

/** Moves and zooms so that all the points are in sight with some air around them, looking the same way. */
export function fit(points: readonly Vec3[], pose: Pose, frame: Frame, air = 1.12): Pose {
    if (!points.length) return pose;
    const { right, up, back } = basisOf(pose);
    const free = {
        width: Math.max(40, frame.width - frame.inset.left - frame.inset.right),
        height: Math.max(40, frame.height - frame.inset.top - frame.inset.bottom),
    };
    const flat = points.map((p): Vec3 => [dot(p, right), dot(p, up), dot(p, back)]);
    const box = boxOf(flat);
    let [cx, cy] = [(box.min[0] + box.max[0]) / 2, (box.min[1] + box.max[1]) / 2];
    const cz = (box.min[2] + box.max[2]) / 2;
    const slope = 2 * Math.tan(pose.lens / 2);
    let span = length(sub(box.max, box.min)) || 1;
    // Nearer points look larger, so the size of the picture and what is in it depend on each other.
    for (let round = 0; round < 12; round++) {
        const away = span / slope;
        let [x0, x1, y0, y1] = [Infinity, -Infinity, Infinity, -Infinity];
        for (const p of flat) {
            const shrink = away / Math.max(away - (p[2] - cz), away * 0.05);
            const [x, y] = [(p[0] - cx) * shrink, (p[1] - cy) * shrink];
            [x0, x1, y0, y1] = [Math.min(x0, x), Math.max(x1, x), Math.min(y0, y), Math.max(y1, y)];
        }
        cx += (x0 + x1) / 2;
        cy += (y0 + y1) / 2;
        // `span` metres fill the whole height, of which only a part is free.
        const wanted = Math.max((y1 - y0) / free.height, (x1 - x0) / free.width) * frame.height * air;
        span = clamp(wanted, 0.3, 1e6);
    }
    const target = add(add(scale(right, cx), scale(up, cy)), scale(back, cz));
    return { ...pose, target, span };
}

const shortest = (from: number, to: number): number => {
    const turn = (to - from) % (2 * Math.PI);
    return turn > Math.PI ? turn - 2 * Math.PI : turn < -Math.PI ? turn + 2 * Math.PI : turn;
};

/** Between two poses, 0 to 1. Zoom and lens change by equal factors in equal times, which is what looks even. */
export function between(a: Pose, b: Pose, t: number): Pose {
    const even = (x: number, y: number): number => x * (y / x) ** t;
    return {
        target: along(a.target, sub(b.target, a.target), t),
        yaw: a.yaw + shortest(a.yaw, b.yaw) * t,
        pitch: a.pitch + (b.pitch - a.pitch) * t,
        span: even(a.span, b.span),
        lens: even(a.lens, b.lens),
    };
}

export function orbit(pose: Pose, yaw: number, pitch: number): Pose {
    return { ...pose, yaw: pose.yaw + yaw, pitch: clamp(pose.pitch + pitch, -UPRIGHT, UPRIGHT) };
}

/** Moves the picture by so many pixels. */
export function pan(pose: Pose, dx: number, dy: number, height: number): Pose {
    const { right, up } = basisOf(pose);
    const metres = pose.span / height;
    return { ...pose, target: along(along(pose.target, right, -dx * metres), up, dy * metres) };
}

/** Zooms so that what is under (x, y) stays there. */
export function zoom(pose: Pose, factor: number, x: number, y: number, view: Projection, frame: Frame, limits: readonly [number, number]): Pose {
    const span = clamp(pose.span * factor, limits[0], limits[1]);
    const kept = 1 - span / pose.span;
    const metres = pose.span / frame.height;
    const { right, up } = view;
    const target = along(along(pose.target, right, (x - view.centre.x) * metres * kept), up, (view.centre.y - y) * metres * kept);
    return { ...pose, target, span };
}

/**
 * Turns around, and zooms towards, the depth of `p` from now on, without changing the picture: the eye stays where it is
 * and only the plane it is focused on moves.
 */
export function refocus(pose: Pose, p: Vec3): Pose {
    const { back } = basisOf(pose);
    const away = pose.span / 2 / Math.tan(pose.lens / 2);
    const shift = dot(sub(p, pose.target), back);
    const left = away - shift;
    if (left < away * 0.02) return pose;
    return { ...pose, target: along(pose.target, back, shift), span: (pose.span * left) / away };
}

export function corners({ min, max }: Box): Vec3[] {
    return [0, 1, 2, 3, 4, 5, 6, 7].map((i): Vec3 => [i & 1 ? max[0] : min[0], i & 2 ? max[1] : min[1], i & 4 ? max[2] : min[2]]);
}

export const radiusOf = (box: Box): number => Math.max(length(box.min), length(box.max));

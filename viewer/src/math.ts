// Vectors are plain arrays in double precision. Only what goes to the graphics card becomes 32-bit, after the model's
// centre has been taken off: a building at its map coordinates would otherwise shake by centimetres.

export type Vec3 = readonly [number, number, number];
export type Box = { readonly min: Vec3; readonly max: Vec3 };

export const add = (a: Vec3, b: Vec3): Vec3 => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
export const sub = (a: Vec3, b: Vec3): Vec3 => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
export const scale = (a: Vec3, s: number): Vec3 => [a[0] * s, a[1] * s, a[2] * s];
/** a + b s */
export const along = (a: Vec3, b: Vec3, s: number): Vec3 => [a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s];
export const mix = (a: Vec3, b: Vec3, t: number): Vec3 => along(a, sub(b, a), t);
export const dot = (a: Vec3, b: Vec3): number => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
export const cross = (a: Vec3, b: Vec3): Vec3 => [
    a[1] * b[2] - a[2] * b[1],
    a[2] * b[0] - a[0] * b[2],
    a[0] * b[1] - a[1] * b[0],
];
export const length = (a: Vec3): number => Math.hypot(a[0], a[1], a[2]);
export const distance = (a: Vec3, b: Vec3): number => length(sub(a, b));
export const normalize = (a: Vec3): Vec3 => {
    const l = length(a);
    return l > 0 ? scale(a, 1 / l) : [0, 0, 1];
};
export const clamp = (x: number, low: number, high: number): number => Math.min(high, Math.max(low, x));

export function boxOf(points: Iterable<Vec3>): Box {
    const min: [number, number, number] = [Infinity, Infinity, Infinity];
    const max: [number, number, number] = [-Infinity, -Infinity, -Infinity];
    for (const p of points) {
        for (const i of [0, 1, 2] as const) {
            min[i] = Math.min(min[i], p[i]);
            max[i] = Math.max(max[i], p[i]);
        }
    }
    return min[0] <= max[0] ? { min, max } : { min: [0, 0, 0], max: [0, 0, 0] };
}

export function group<T, K>(items: Iterable<T>, key: (item: T) => K): Map<K, T[]> {
    const groups = new Map<K, T[]>();
    for (const item of items) {
        const k = key(item);
        const list = groups.get(k);
        if (list) list.push(item);
        else groups.set(k, [item]);
    }
    return groups;
}

/** The largest, and 0 if there is none above it. Unlike Math.max(...) it takes lists of any length. */
export function most<T>(items: Iterable<T>, value: (item: T) => number): number {
    let largest = 0;
    for (const item of items) largest = Math.max(largest, value(item));
    return largest;
}

/** The value that has as much weight below it as above. */
export function median(values: readonly { value: number; weight: number }[]): number {
    const sorted = values.toSorted((a, b) => a.value - b.value);
    let left = sorted.reduce((sum, v) => sum + v.weight, 0) / 2;
    return (sorted.find((v) => (left -= v.weight) <= 0) ?? sorted.at(-1))?.value ?? 0;
}

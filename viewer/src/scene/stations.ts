// Values along a member, given at uneven stations.
import type { Vec3 } from '../math.ts';

/** The first station of the interval that holds `x`. Stations are in order, and may repeat where a value jumps. */
function interval(at: ArrayLike<number>, x: number): number {
    let [low, high] = [0, at.length - 1];
    while (high - low > 1) {
        const middle = (low + high) >> 1;
        if (at[middle]! <= x) low = middle;
        else high = middle;
    }
    return low;
}

function share(at: ArrayLike<number>, i: number, x: number): number {
    const span = at[i + 1]! - at[i]!;
    return span > 0 ? Math.min(1, Math.max(0, (x - at[i]!) / span)) : 0;
}

export function valueAt(at: ArrayLike<number>, values: ArrayLike<number>, x: number): number {
    if (at.length < 2) return values[0] ?? 0;
    const i = interval(at, x);
    return values[i]! + (values[i + 1]! - values[i]!) * share(at, i, x);
}

export function moveAt(at: ArrayLike<number>, move: ArrayLike<number>, x: number): Vec3 {
    if (at.length < 2) return [move[0] ?? 0, move[1] ?? 0, move[2] ?? 0];
    const i = interval(at, x);
    const t = share(at, i, x);
    const of = (axis: number): number => move[3 * i + axis]! + (move[3 * i + 3 + axis]! - move[3 * i + axis]!) * t;
    return [of(0), of(1), of(2)];
}

/**
 * Movement between stations along a smooth curve through them. A member that bends has no corners, and at the scale at which
 * movements are drawn straight lines between a few stations would look like some.
 */
export function curveAt(at: ArrayLike<number>, move: ArrayLike<number>, x: number): Vec3 {
    if (at.length < 3) return moveAt(at, move, x);
    const i = interval(at, x);
    const [t, h, last] = [share(at, i, x), at[i + 1]! - at[i]!, at.length - 1];
    if (h <= 0) return moveAt(at, move, x);
    const value = (k: number, axis: number): number => move[3 * k + axis]!;
    const slope = (k: number, axis: number): number => (at[k + 1]! > at[k]! ? (value(k + 1, axis) - value(k, axis)) / (at[k + 1]! - at[k]!) : 0);
    /** Slope at a station: of the parabola through it and its neighbours. */
    const tangent = (k: number, axis: number): number => {
        const [a, b] = k === 0 ? [0, 1] : k === last ? [last - 2, last - 1] : [k - 1, k];
        const [ha, hb] = [at[a + 1]! - at[a]!, at[b + 1]! - at[b]!];
        if (ha <= 0 || hb <= 0) return slope(Math.min(k, last - 1), axis);
        const [sa, sb] = [slope(a, axis), slope(b, axis)];
        const bend = (sb - sa) / (ha + hb);
        return k === 0 ? sa - bend * ha : k === last ? sb + bend * hb : sa + bend * ha;
    };
    const of = (axis: number): number =>
        (1 + 2 * t) * (1 - t) ** 2 * value(i, axis) + t * (1 - t) ** 2 * h * tangent(i, axis)
        + t * t * (3 - 2 * t) * value(i + 1, axis) - t * t * (1 - t) * h * tangent(i + 1, axis);
    return [of(0), of(1), of(2)];
}

/** The curve as a list of points close enough to be joined by straight lines. The stations are among them. */
export function finely(at: readonly number[], move: readonly number[], parts = 4): { at: number[]; move: number[] } {
    const places = at.flatMap((x, i) => {
        const next = at[i + 1];
        return next === undefined || next <= x ? [x] : Array.from({ length: parts }, (_, k) => x + ((next - x) * k) / parts);
    });
    let station = 0;
    return {
        at: places,
        // Where two stations share a place each keeps its own value.
        move: places.flatMap((x) => (x === at[station] ? move.slice(3 * station, 3 * ++station) : curveAt(at, move, x))),
    };
}

export interface Peak {
    x: number;
    value: number;
}

/**
 * The largest value on either side of zero, for labels. One that is small beside the other is left out: it would be a
 * number without a reason.
 */
export function peaks(xs: ArrayLike<number>, ys: ArrayLike<number>, least = 0.05): Peak[] {
    let [high, low] = [0, 0];
    for (let i = 1; i < ys.length; i++) {
        // A value that is constant over a stretch is labelled at its start; rounding must not move the label along.
        if (ys[i]! > ys[high]! + 1e-9 * Math.abs(ys[high]!)) high = i;
        if (ys[i]! < ys[low]! - 1e-9 * Math.abs(ys[low]!)) low = i;
    }
    if (!ys.length) return [];
    const most = Math.max(ys[high]!, -ys[low]!);
    if (most <= 0) return [];
    return [high, low]
        .map((i, side) => ({ x: xs[i]!, value: ys[i]!, wanted: side === 0 ? ys[i]! : -ys[i]! }))
        .filter(({ wanted }) => wanted > least * most)
        .map(({ x, value }) => ({ x, value }));
}

export interface Stretch {
    from: number;
    to: number;
    a: number;
    b: number;
}

/** The straight parts of a diagram, cut where it goes through zero, so that each lies on one side. */
export function stretches(at: ArrayLike<number>, values: ArrayLike<number>): Stretch[] {
    const out: Stretch[] = [];
    for (let i = 0; i + 1 < at.length; i++) {
        const [from, to, a, b] = [at[i]!, at[i + 1]!, values[i]!, values[i + 1]!];
        if (a * b < 0) {
            const zero = from + ((to - from) * a) / (a - b);
            out.push({ from, to: zero, a, b: 0 }, { from: zero, to, a: 0, b });
        } else if (a !== 0 || b !== 0) out.push({ from, to, a, b });
    }
    return out;
}

// Where the gap of a joint is. The data says how wide it is, but not along whose axis it was measured: a beam that stops short of
// a column has the gap at its own end, and so does the column's joint with that beam. So it is measured here once more, from the
// ends of both members, and drawn where the distance is the one the data gives.
import type { Model, Physical } from '../data/model.ts';
import type { Decision, End } from '../data/types.ts';
import { add, along, dot, scale, sub, type Vec3 } from '../math.ts';

/** The smallest box around the drawn body of a member. */
interface Block {
    /** Middle of the section at the drawn start. */
    origin: Vec3;
    axes: readonly [Vec3, Vec3, Vec3];
    half: readonly [number, number];
    length: number;
}

function blockOf(model: Model, p: Physical): Block {
    const { axes } = model.piece(p.pieces[0]!);
    const outline = model.doc.sections[p.section]!.outline;
    const range = (k: 0 | 1): [number, number] =>
        outline.reduce<[number, number]>(([low, high], q) => [Math.min(low, q[k]), Math.max(high, q[k])], outline.length ? [Infinity, -Infinity] : [0, 0]);
    const [y, z] = [range(0), range(1)];
    const [start, end] = [model.endOf(p, 'Start').drawn, model.endOf(p, 'End').drawn];
    return {
        origin: add(start, add(scale(axes[1], (y[0] + y[1]) / 2), scale(axes[2], (z[0] + z[1]) / 2))),
        axes, half: [(y[1] - y[0]) / 2, (z[1] - z[0]) / 2], length: dot(sub(end, start), axes[0]),
    };
}

/** How far a block reaches from its axis in a direction. */
const reach = ({ axes, half }: Block, n: Vec3): number => half[0] * Math.abs(dot(axes[1], n)) + half[1] * Math.abs(dot(axes[2], n));

/**
 * Distance along a member's axis, beyond its end, to where it meets the other body: below zero if that lies behind the end.
 * `wide` is how much of the member's own section counts beside its axis, from 0 to 1. Null if it passes by.
 */
export function ahead(from: Vec3, direction: Vec3, own: Block, other: Block, wide: number): number | null {
    let [enter, leave] = [-Infinity, Infinity];
    const p = sub(from, other.origin);
    const sides = [[other.axes[0], 0, other.length], [other.axes[1], -other.half[0], other.half[0]], [other.axes[2], -other.half[1], other.half[1]]] as const;
    for (const [n, low, high] of sides) {
        const [at, speed] = [dot(p, n), dot(direction, n)];
        const more = wide * reach(own, n) + 1e-6;
        if (Math.abs(speed) < 1e-9) {
            if (at < low - more || at > high + more) return null;
            continue;
        }
        const [a, b] = [(low - more - at) / speed, (high + more - at) / speed];
        enter = Math.max(enter, Math.min(a, b));
        leave = Math.min(leave, Math.max(a, b));
    }
    if (enter > leave) return null;
    return enter > 0 ? enter : leave < 0 ? leave : 0;
}

export type Gap = { from: Vec3; to: Vec3 } | null;

/** A large building has ten thousand ends, and all of them are drawn again whenever one is chosen. */
const known = new WeakMap<Model, { blocks: Map<Physical, Block>; gaps: Map<Decision, Gap> }>();

/** The two sides of the gap that was closed, or null if there is none, or if it is not at the end of either member. */
export function gapOf(model: Model, d: Decision): Gap {
    let seen = known.get(model);
    if (!seen) known.set(model, (seen = { blocks: new Map(), gaps: new Map() }));
    let gap = seen.gaps.get(d);
    if (gap === undefined) seen.gaps.set(d, (gap = measure(model, d, seen.blocks)));
    return gap;
}

function measure(model: Model, d: Decision, blocks: Map<Physical, Block>): Gap {
    const [own, other] = [model.bySource.get(d.source), d.joinedTo ? model.bySource.get(d.joinedTo) : undefined];
    if (!own || !other || d.gap < 5e-4) return null;
    for (const p of [own, other]) if (!blocks.has(p)) blocks.set(p, blockOf(model, p));
    const tries: readonly (readonly [Physical, End, Physical])[] = [[own, d.end, other], [other, 'Start', own], [other, 'End', own]];
    let best: Gap = null;
    // Coordinates are rounded to six digits, so two measurements never agree entirely.
    let least = Math.max(3e-3, 0.03 * d.gap);
    for (const [p, end, target] of tries) {
        const [block, body] = [blocks.get(p)!, blocks.get(target)!];
        const { drawn, outward } = model.endOf(p, end);
        const middle = end === 'Start' ? block.origin : along(block.origin, block.axes[0], block.length);
        for (const wide of [0, 0.5, 1]) {
            const s = ahead(middle, outward, block, body, wide);
            if (s === null || Math.abs(Math.abs(s) - d.gap) >= least) continue;
            least = Math.abs(Math.abs(s) - d.gap);
            best = { from: drawn, to: along(drawn, outward, Math.sign(s) * d.gap) };
        }
    }
    return best;
}

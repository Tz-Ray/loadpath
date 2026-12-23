// What is drawn on top of the members: force diagrams, loads, reactions, supports, and the story of each joint.
import type { Model } from '../data/model.ts';
import type { Force, LoadCase, Result } from '../data/types.ts';
import { add, along, clamp, cross, distance, dot, length, median, most, normalize, scale, sub, type Vec3 } from '../math.ts';
import { FillSet, LineSet, MarkSet } from '../render/sets.ts';
import { confidenceClass, confidenceColour, isLoose, rgb, type Rgb } from '../scale/colour.ts';
import { ratio, show } from '../units.ts';
import { gapOf } from './gap.ts';
import type { Label } from './labels.ts';
import type { Palette } from './look.ts';
import { moveAt, peaks, stretches } from './stations.ts';

export type Shown = (piece: number) => boolean;

export const FORCE_NAMES: Record<Force, { name: string; long: string; quantity: 'force' | 'moment' }> = {
    n: { name: 'N', long: 'Axial force, tension above zero', quantity: 'force' },
    vz: { name: 'Vz', long: 'Shear along the web', quantity: 'force' },
    vy: { name: 'Vy', long: 'Shear across the web', quantity: 'force' },
    my: { name: 'My', long: 'Bending about the strong axis', quantity: 'moment' },
    mz: { name: 'Mz', long: 'Bending about the weak axis', quantity: 'moment' },
    t: { name: 'T', long: 'Torsion', quantity: 'moment' },
};

/** Where a positive value is drawn. Positive My stretches the +z side and positive Mz the −y side: moments go there. */
export function sideOf(force: Force, [, y, z]: readonly [Vec3, Vec3, Vec3]): Vec3 {
    if (force === 'vy') return y;
    return force === 'mz' ? scale(y, -1) : z;
}

export function largestForce(result: Result, force: Force, shown: Shown): number {
    let most = 0;
    result.members.forEach((m, i) => {
        if (m && shown(i)) for (const v of m[force]) most = Math.max(most, Math.abs(v));
    });
    return most;
}

/** @param own Draws the selected member, more strongly than the others, to the scale of `largest`. */
export function forceDiagrams(model: Model, result: Result, force: Force, shown: Shown, look: Palette, own = false, largest = largestForce(result, force, shown)) {
    const [fill, lines] = [new FillSet(), new LineSet()];
    /** The largest value on each side of each member, not of each of its pieces: neighbours share the one between them. */
    const labels = new Map<string, Label & { piece: number }>();
    const { quantity } = FORCE_NAMES[force];
    const colourOf = (v: number): Rgb => (v < 0 ? look.negative : look.positive);
    result.members.forEach((m, i) => {
        if (!m || !shown(i) || largest === 0) return;
        const side = sideOf(force, model.piece(i).axes);
        const values = m[force].map((v) => (Math.abs(v) < 1e-5 * largest ? 0 : v));
        for (const { from, to, a, b } of stretches(m.at, values)) {
            const [p, q] = [model.point(i, from), model.point(i, to)];
            const [gp, gq] = [scale(side, a), scale(side, b)];
            const colour = colourOf(a + b);
            const none: Vec3 = [0, 0, 0];
            fill.triangle([p, q, q], colour, own ? 0.5 : 0.3, [none, none, gq]);
            fill.triangle([p, q, p], colour, own ? 0.5 : 0.3, [none, gq, gp]);
            lines.add(p, q, { colour, width: own ? 2.2 : 1.4 }, gp, gq);
            if (a !== 0) lines.add(p, p, { colour, width: 1, alpha: 0.45 }, none, gp);
            if (b !== 0) lines.add(q, q, { colour, width: 1, alpha: 0.45 }, none, gq);
        }
        for (const { x, value } of peaks(m.at, values, 0.3)) {
            const key = `${model.owner[i]!.index} ${value > 0}`;
            const weight = Math.abs(value) / largest + (own ? 10 : 0);
            if (weight > (labels.get(key)?.weight ?? 0)) {
                labels.set(key, { piece: i, at: model.point(i, x), grow: scale(side, value), text: show(value, quantity, largest), weight, strong: own });
            }
        }
    });
    return { fill, lines, labels: [...labels.values()], largest };
}

/** The nodes at the ends of the pieces that are shown. What acts on the others would hang in the air. */
function nodesOf({ doc }: Model, shown: Shown): ReadonlySet<number> {
    return new Set(doc.members.flatMap((m, i) => (shown(i) ? [m.start, m.end] : [])));
}

/** Half the size of a section in a direction, from its axis to its skin. */
function reach(model: Model, piece: number, direction: Vec3): number {
    const { axes, section } = model.piece(piece);
    const outline = model.doc.sections[section]!.outline;
    return Math.max(0, ...outline.map(([y, z]) => y * dot(axes[1], direction) + z * dot(axes[2], direction)));
}

export function loadArrows(model: Model, load: LoadCase, shown: Shown, look: Palette) {
    const lines = new LineSet();
    const labels: Label[] = [];
    const lineLoads = load.lines.filter((l) => shown(l.member));
    const near = nodesOf(model, shown);
    const nodeLoads = load.nodes.filter((n) => near.has(n.node));
    const mostLine = most(lineLoads, (l) => Math.max(length(l.a), length(l.b)));
    const mostNode = most(nodeLoads, (n) => length(n.force));
    const tall = clamp(model.size * 0.033, 0.2, 2.5);
    const style = { colour: look.load, width: 1.4 };
    for (const { member, from, to, a, b } of lineLoads) {
        const larger = Math.max(length(a), length(b));
        if (larger === 0) continue;
        const direction = normalize(length(a) >= length(b) ? a : b);
        const { axes } = model.piece(member);
        const end = Math.min(to, model.lengths[member]!);
        const lengthwise = Math.abs(dot(direction, axes[0])) > 0.9;
        // A load along the member, such as a column's own weight, is drawn beside it instead of inside it.
        const aside = lengthwise ? scale(axes[1], reach(model, member, axes[1]) + 0.1 * tall) : scale(direction, -reach(model, member, scale(direction, -1)) - 0.02 * tall);
        const count = clamp(Math.round((end - from) / (0.7 * tall)), 2, lengthwise ? 3 : 24);
        const tip = (t: number): Vec3 => add(model.point(member, from + (end - from) * t), aside);
        const shaft = (t: number): Vec3 => scale(add(scale(a, 1 - t), scale(b, t)), tall / mostLine);
        for (let i = 0; i <= count; i++) lines.arrow(tip(i / count), shaft(i / count), 0.28 * tall, { ...style, alpha: 0.85 });
        if (!lengthwise) lines.add(add(tip(0), scale(shaft(0), -1)), add(tip(1), scale(shaft(1), -1)), style);
        const t = length(a) === length(b) ? 0.5 : length(a) > length(b) ? 0 : 1;
        labels.push({ at: add(tip(t), scale(shaft(t), -1)), text: show(larger, 'line'), colour: look.load, weight: larger / mostLine });
    }
    for (const { node, force } of nodeLoads) {
        const size = length(force);
        if (size === 0) continue;
        const at = model.local(model.doc.nodes[node]!.at);
        const shaft = scale(force, (2.2 * tall) / mostNode);
        lines.arrow(at, shaft, 0.5 * tall, { ...style, width: 2.4 });
        labels.push({ at: add(at, scale(shaft, -1)), text: show(size, 'force'), colour: look.load, weight: 1 + size / mostNode });
    }
    return { lines, labels };
}

/** The sum of a load case as it acts on the building, with the members' own weight. */
export function total({ ownWeight, nodes, lines }: LoadCase, lengths: ArrayLike<number>): Vec3 {
    let sum: Vec3 = [0, 0, -(ownWeight ?? 0)];
    for (const { force } of nodes) sum = add(sum, force);
    for (const { member, from, to, a, b } of lines) sum = along(sum, add(a, b), (Math.min(to, lengths[member]!) - from) / 2);
    return sum;
}

export const reactionSum = ({ reactions }: Result): Vec3 => reactions.reduce<Vec3>((sum, r) => add(sum, r.force), [0, 0, 0]);

/**
 * What the sums of loads and reactions say. A difference is not a mistake of the analysis, whose own error is given with each
 * result: the data has no place for loads at one point of a member or for supports that move, and may lack the own weight.
 */
export function balance(applied: Vec3, reactions: Vec3): string {
    const rest = add(applied, reactions);
    const scale = Math.max(length(applied), length(reactions));
    if (length(rest) <= 1e-3 * scale) return 'Loads and reactions balance.';
    if (rest[2] > 0 && Math.hypot(rest[0], rest[1]) <= 1e-3 * scale) {
        return `The supports carry ${show(rest[2], 'force')} more than the loads listed here. That is most likely the frame’s own weight, which the data does not list.`;
    }
    return `Loads and reactions differ by ${show(length(rest), 'force')}. The data does not list loads at one point of a member, or supports that move.`;
}

export function reactionArrows(model: Model, result: Result, shown: Shown, look: Palette) {
    const lines = new LineSet();
    const labels: Label[] = [];
    const near = nodesOf(model, shown);
    const reactions = result.reactions.filter((r) => near.has(r.node));
    const largest = most(reactions, (r) => length(r.force));
    if (largest === 0) return { lines, labels, tall: 0 };
    const tall = clamp(model.size * 0.07, 0.4, 5);
    const style = { colour: look.ink, width: 2 };
    for (const { node, force } of reactions) {
        const at = model.local(model.doc.nodes[node]!.at);
        // Up and sideways apart, as they are designed for.
        for (const part of [[0, 0, force[2]], [force[0], force[1], 0]] as const) {
            const size = length(part);
            if (size < 0.02 * largest) continue;
            const shaft = scale(part, tall * Math.max(0.25, size / largest) / size);
            lines.arrow(at, shaft, 0.2 * tall, style);
            labels.push({ at: add(at, scale(shaft, -1)), text: show(size, 'force'), colour: look.ink, weight: size / largest });
        }
    }
    return { lines, labels, tall };
}

/** A block for a support that holds everything, a pyramid for one that lets the column turn, a small one for a part of it. */
export function supports(model: Model, look: Palette, shown: Shown): FillSet {
    const fill = new FillSet();
    const used = nodesOf(model, shown);
    const held = model.doc.nodes.filter((n, i) => n.fixed !== 0 && used.has(i));
    // As large as the usual section of the building.
    const usual = median(model.doc.sections.map((s) => ({ value: Math.max(...s.outline.flat().map(Math.abs), 0.05), weight: 1 })));
    const shade = (k: number): Rgb => look.support.map((v) => clamp(v * k, 0, 255)) as unknown as Rgb;
    for (const { at, fixed } of held) {
        const g = 1.7 * usual * ((fixed & 7) === 7 ? 1 : 0.6);
        const p = model.local(at);
        const corner = (x: number, y: number, z: number): Vec3 => [p[0] + x * g, p[1] + y * g, p[2] + z * g];
        const top = (fixed & 56) === 56 ? 1 : 0;
        const around = [[-1, -1], [1, -1], [1, 1], [-1, 1]] as const;
        around.forEach(([x, y], i) => {
            const [u, v] = around[(i + 1) % 4]!;
            const colour = shade([0.8, 0.95, 0.75, 0.88][i]!);
            const [low, high] = [top ? -0.8 : -1.3, 0];
            fill.triangle([corner(x, y, low), corner(u, v, low), corner(u * top, v * top, high)], colour);
            if (top) fill.triangle([corner(x, y, low), corner(u, v, high), corner(x, y, high)], colour);
        });
        if (top) {
            fill.triangle([corner(-1, -1, 0), corner(1, -1, 0), corner(1, 1, 0)], shade(1.1));
            fill.triangle([corner(-1, -1, 0), corner(1, 1, 0), corner(-1, 1, 0)], shade(1.1));
        }
    }
    return fill;
}

/**
 * Order in which joints deserve a look: ends joined to nothing first, then the least sure. The confidence of a loose end says how
 * sure it is that nothing was near, so it can be 1, and is no reason to put it last.
 */
export function byDoubt(model: Model): number[] {
    const { decisions } = model.doc;
    return decisions.map((_, i) => i).sort((a, b) =>
        Number(isLoose(decisions[b]!)) - Number(isLoose(decisions[a]!)) || decisions[a]!.confidence - decisions[b]!.confidence || a - b);
}

/** The point on the axis of a member that is nearest to `p`. */
export function nearestOn(model: Model, source: string, p: Vec3): Vec3 | null {
    let [best, least] = [null as Vec3 | null, Infinity];
    for (const piece of model.bySource.get(source)?.pieces ?? []) {
        const s = clamp(dot(sub(p, model.point(piece, 0)), model.piece(piece).axes[0]), 0, model.lengths[piece]!);
        const q = model.point(piece, s);
        const away = distance(p, q);
        if (away < least) [best, least] = [q, away];
    }
    return best;
}

/** @param shown Whether the member that owns a decision is in sight. */
export function jointMarks(model: Model, order: readonly number[], shown: (decision: number) => boolean, active: number | null) {
    const [marks, lines] = [new MarkSet(), new LineSet()];
    const places: { decision: number; at: Vec3 }[] = [];
    // The doubtful ones are drawn last, over the others.
    for (const i of order.toReversed()) {
        if (!shown(i)) continue;
        const d = model.doc.decisions[i]!;
        const place = model.placeOf(d);
        if (!place) continue;
        const kind = confidenceClass(d);
        const colour = rgb(confidenceColour(kind));
        places.push({ decision: i, at: place.drawn });
        if (i === active) continue;
        marks.add(place.drawn, [6, 8, 9.5, 12, 14, 15][kind]!, colour, isLoose(d));
        const gap = gapOf(model, d);
        if (gap) lines.add(gap.from, gap.to, { colour, width: 3 });
    }
    return { marks, lines, places };
}

/** The joint that is looked at: the gap that was closed, how far the member was lengthened, and the link to the node. */
export function jointStory(model: Model, decision: number, look: Palette) {
    const lines = new LineSet();
    const labels: Label[] = [];
    const d = model.doc.decisions[decision]!;
    const place = model.placeOf(d);
    if (!place) return { lines, labels, points: [] as Vec3[] };
    const { drawn, level, node } = place;
    const colour = rgb(confidenceColour(confidenceClass(d)));
    const points = [drawn, level, node];
    const size = 0.5 * Math.max(0.1, ...model.doc.sections[model.bySource.get(d.source)?.section ?? 0]!.outline.flat().map(Math.abs));
    if (d.gap > 5e-4) {
        const gap = gapOf(model, d);
        if (gap) {
            lines.add(gap.from, gap.to, { colour, width: 7 });
            const way = normalize(sub(gap.to, gap.from));
            const side = normalize(Math.abs(way[2]) > 0.8 ? [1, 0, 0] : cross(way, [0, 0, 1]));
            // A bar of dimension at both sides, across the way the gap was measured.
            for (const p of [gap.from, gap.to]) {
                for (const v of [side, normalize(cross(way, side))]) lines.add(along(p, v, -size), along(p, v, size), { colour: look.ink, width: 1.4 });
            }
            points.push(gap.from, gap.to);
        }
        const at = gap ? scale(add(gap.from, gap.to), 0.5) : drawn;
        labels.push({ at, text: `gap ${show(d.gap, 'movement')}`, weight: 5, strong: true, colour: look.ink });
    }
    // From the end of the drawn body to where the analysis has it.
    if (!isLoose(d)) {
        lines.add(drawn, level, { colour: look.ink, width: 1.8, dash: 7 });
        if (d.offset > 5e-4) {
            lines.add(level, node, { colour: look.ink, width: 1.8, dash: 3 });
            labels.push({ at: node, text: `link ${show(d.offset, 'movement')}`, weight: 3, colour: look.ink });
        }
        lines.add(along(node, [0, 0, 1], -0.03), along(node, [0, 0, 1], 0.03), { colour: look.ink, width: 9 });
    }
    // The data says how far away the runner-up is, but not in which direction. So it is named where it comes nearest.
    const other = d.runnerUp ? nearestOn(model, d.runnerUp, drawn) : null;
    if (other) {
        const away = d.runnerUpGap ? `, ${show(d.runnerUpGap, 'movement')} away` : '';
        labels.push({ at: other, text: `${model.labelOf(d.runnerUp!)}${away}`, weight: 2, colour: look.ink });
        points.push(other);
    }
    if (isLoose(d)) labels.push({ at: drawn, text: 'joined to nothing', weight: 4, strong: true, colour });
    return { lines, labels, points };
}

/** The ratios of the members that fail, worst first: the first thing to be read off the picture. */
export function failures(model: Model, shown: Shown, colour: Rgb): Label[] {
    return model.physicals
        .filter((p) => p.status === 'failed' && p.pieces.some(shown))
        .map((p): Label => {
            const check = model.piece(p.governing).check!;
            return {
                at: model.point(p.governing, clamp(check.at, 0, model.lengths[p.governing]!)), text: check.ratio === undefined ? 'fails' : ratio(check.ratio),
                weight: check.ratio ?? 1, colour, strong: true,
            };
        });
}

/** The point that moves most, with its movement. */
export function mostMoved(model: Model, result: Result, shown: Shown): { label: Label | null; largest: number } {
    let [largest, piece, station] = [0, -1, 0];
    result.members.forEach((m, i) => {
        if (!m || !shown(i)) return;
        for (let k = 0; k < m.at.length; k++) {
            const size = Math.hypot(m.move[3 * k]!, m.move[3 * k + 1]!, m.move[3 * k + 2]!);
            if (size > largest) [largest, piece, station] = [size, i, k];
        }
    });
    if (piece < 0) return { label: null, largest };
    const m = result.members[piece]!;
    const s = m.at[station]!;
    return { largest, label: { at: model.point(piece, s), move: moveAt(m.at, m.move, s), text: show(largest, 'movement'), weight: 1, strong: true } };
}

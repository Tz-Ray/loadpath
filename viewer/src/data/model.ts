// What the page needs to know beyond the document itself: which pieces make up a physical member, where its drawn body
// really ended, storeys and their levels, and counts.
import { add, along, type Box, boxOf, clamp, dot, group, length, median, scale, sub, type Vec3 } from '../math.ts';
import type { Check, Decision, Doc, End, Member } from './types.ts';

/**
 * `failed` wins over everything; `unchecked` also stands for a member with no check at all. `partly` passed all that was checked, but a
 * rigid floor hides the force along it.
 */
export type Status = 'failed' | 'unchecked' | 'partly' | 'exempt' | 'passed';

export function statusOf(check: Check | undefined): Status {
    if (!check) return 'unchecked';
    if (check.outcome === 'Failed' || (check.ratio ?? 0) > 1) return 'failed';
    if (check.outcome === 'NotChecked') return check.butForAxialForce && check.ratio !== undefined ? 'partly' : 'unchecked';
    return check.outcome === 'NotRequired' ? 'exempt' : 'passed';
}

/** A member as the building file has it. */
export interface Physical {
    index: number;
    source: string;
    /** Its name in the file, and what is left of it where room is short. */
    name: string;
    label: string;
    role: string;
    storey: string | null;
    section: number;
    material: string;
    /** Indices of its pieces, from start to end. */
    pieces: number[];
    /** Distance from the start of the member to the start of each piece. */
    offsets: number[];
    length: number;
    decisions: Partial<Record<End, number>>;
    status: Status;
    /** Largest ratio of any piece, whatever its outcome. */
    ratio: number | null;
    /** The piece that governs: a failed one, else the one with the highest ratio. */
    governing: number;
}

/** A height at which many beams lie, or on which the building stands. */
export interface Height {
    /** About the centre. */
    level: number;
    /** Outline in plan of what lies there, about the centre. */
    corners: (readonly [number, number])[];
}

/** The smallest convex outline around points in plan. */
export function hull(points: readonly (readonly [number, number])[]): (readonly [number, number])[] {
    const sorted = points.toSorted((a, b) => a[0] - b[0] || a[1] - b[1])
        .filter((p, i, all) => !i || p[0] !== all[i - 1]![0] || p[1] !== all[i - 1]![1]);
    const half = (list: typeof sorted): typeof sorted => {
        const out: typeof sorted = [];
        for (const p of list) {
            while (out.length > 1) {
                const [a, b] = [out.at(-2)!, out.at(-1)!];
                if ((b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]) > 1e-9) break;
                out.pop();
            }
            out.push(p);
        }
        return out.slice(0, -1);
    };
    const outline = [...half(sorted), ...half(sorted.toReversed())];
    return outline.length ? outline : sorted.slice(0, 1);
}

/**
 * A name without what it says twice. Revit writes "family:type:type:number", which is too long for a list, and what tells one
 * member from the next comes last.
 */
export function brief(name: string): string {
    const parts = name.split(':');
    return parts.length > 2 && /^\d+$/.test(parts.at(-1)!) && parts.at(-2) ? `${parts.at(-2)} ${parts.at(-1)}` : name;
}

export interface Summary {
    members: number;
    pieces: number;
    failed: number;
    unchecked: number;
    partly: number;
    worst: Physical | null;
}

/** Where one end of a member was drawn, and the way from there to the node it was joined to. */
export interface JointPlace {
    /** End of the drawn body. */
    drawn: Vec3;
    /** Away from the member, along its axis. */
    outward: Vec3;
    /** Point of the axis level with the node. */
    level: Vec3;
    node: Vec3;
}

export class Model {
    readonly doc: Doc;
    /** Taken off every coordinate before it is drawn. */
    readonly centre: Vec3;
    /** About the centre. */
    readonly box: Box;
    readonly size: number;
    /** Lowest support, or lowest point, about the centre. */
    readonly ground: number;
    readonly physicals: Physical[] = [];
    readonly bySource = new Map<string, Physical>();
    /** Physical member of each piece. */
    readonly owner: Physical[] = [];
    /** Names of the storeys, from the bottom up. */
    readonly storeys: string[];
    readonly summary: Summary;
    /** Where the drawn body starts and ends along each piece, in metres from its start: two numbers for each. */
    readonly drawn: Float64Array;
    /** Length of each piece between its two analysed ends. */
    readonly lengths: Float64Array;

    constructor(doc: Doc) {
        this.doc = doc;
        const box = boxOf([...doc.nodes.map((n) => n.at), ...doc.members.flatMap((m) => [m.from, m.to])]);
        this.centre = scale(add(box.min, box.max), 0.5);
        this.box = { min: sub(box.min, this.centre), max: sub(box.max, this.centre) };
        this.size = Math.max(length(sub(box.max, box.min)), 0.1);
        const supports = doc.nodes.filter((n) => n.fixed !== 0).map((n) => this.local(n.at));
        this.ground = supports.length ? boxOf(supports).min[2] : this.box.min[2];

        this.lengths = Float64Array.from(doc.members, (m) => length(sub(m.to, m.from)));
        this.drawn = new Float64Array(2 * doc.members.length);
        this.lengths.forEach((l, i) => (this.drawn[2 * i + 1] = l));
        this.gather();
        this.trim();
        this.storeys = this.order();
        this.summary = this.count();
    }

    local(p: Vec3): Vec3 {
        return sub(p, this.centre);
    }

    piece(index: number): Member {
        return this.doc.members[index]!;
    }

    /** A point of a piece about the centre, `s` metres from its start. */
    point(index: number, s: number): Vec3 {
        const m = this.piece(index);
        return along(this.local(m.from), m.axes[0], s);
    }

    /**
     * Index of the result a check speaks of, or -1. A combination can be there twice, first-order and second-order, under one name.
     * Strength is checked with the forces of the second.
     */
    resultOf(name: string | undefined): number {
        const { results } = this.doc;
        const second = results.findIndex((r) => r.name === name && r.secondOrder);
        return second >= 0 ? second : results.findIndex((r) => r.name === name);
    }

    /** Name of a result, with its kind of analysis where the name alone would leave two to choose from. */
    resultName(index: number): string {
        const { results } = this.doc;
        const own = results[index]!;
        const twice = results.some((r, i) => i !== index && r.name === own.name);
        return twice ? `${own.name}, ${own.secondOrder ? 'second' : 'first'} order` : own.name;
    }

    labelOf(source: string): string {
        return this.bySource.get(source)?.label ?? source;
    }

    placeOf(decision: Decision): JointPlace | null {
        const owner = this.bySource.get(decision.source);
        const node = decision.node === undefined ? undefined : this.doc.nodes[decision.node];
        if (!owner || owner.pieces.length === 0) {
            // It is so short that it vanished inside the joint.
            return node ? { drawn: this.local(node.at), outward: [0, 0, 1], level: this.local(node.at), node: this.local(node.at) } : null;
        }
        const { drawn, outward, level } = this.endOf(owner, decision.end);
        return { drawn, outward, level, node: node ? this.local(node.at) : level };
    }

    /** One end of a member: where its drawn body ends, and where the analysis has it end. */
    endOf({ pieces }: Pick<Physical, 'pieces'>, end: End): Omit<JointPlace, 'node'> {
        const first = end === 'Start';
        const piece = first ? pieces[0]! : pieces.at(-1)!;
        const m = this.piece(piece);
        return {
            drawn: this.point(piece, this.drawn[2 * piece + (first ? 0 : 1)]!),
            outward: scale(m.axes[0], first ? -1 : 1),
            level: this.local(first ? m.from : m.to),
        };
    }

    /** Puts the pieces of each physical member in order. */
    private gather(): void {
        const { members, decisions } = this.doc;
        for (const [source, list] of group(members.keys(), (i) => members[i]!.source)) {
            const first = members[list[0]!]!;
            const place = (i: number): number => dot(sub(members[i]!.from, first.from), first.axes[0]);
            list.sort((a, b) => place(a) - place(b));
            const start = place(list[0]!);
            const offsets = list.map((i) => place(i) - start);
            const physical: Physical = {
                index: this.physicals.length,
                source,
                name: first.name,
                label: brief(first.name) || source,
                role: first.role,
                storey: first.storey ?? null,
                section: first.section,
                material: first.material,
                pieces: list,
                offsets,
                length: offsets.at(-1)! + this.lengths[list.at(-1)!]!,
                decisions: {},
                ...this.verdict(list),
            };
            this.physicals.push(physical);
            this.bySource.set(source, physical);
            for (const i of list) this.owner[i] = physical;
        }
        decisions.forEach((d, i) => {
            const physical = this.bySource.get(d.source);
            if (physical) physical.decisions[d.end] = i;
        });
    }

    private verdict(pieces: number[]): Pick<Physical, 'status' | 'ratio' | 'governing'> {
        const order: Status[] = ['failed', 'unchecked', 'partly', 'passed', 'exempt'];
        const checks = pieces.map((i) => this.piece(i).check);
        const statuses = checks.map(statusOf);
        const status = order.find((s) => statuses.includes(s))!;
        const ratios = checks.map((c) => c?.ratio ?? -1);
        const ratio = Math.max(...ratios);
        // A failure without a ratio still governs.
        const failed = statuses.indexOf('failed');
        const highest = ratios.indexOf(ratio);
        const governing = failed >= 0 && statuses[highest] !== 'failed' ? failed : highest;
        return { status, ratio: ratio < 0 ? null : ratio, governing: pieces[governing]! };
    }

    /** The analysis lengthens members to meet at nodes; the picture shows them as they were drawn. */
    private trim(): void {
        for (const p of this.physicals) {
            const at = (end: End): Decision | undefined => {
                const i = p.decisions[end];
                return i === undefined ? undefined : this.doc.decisions[i];
            };
            const [first, last] = [p.pieces[0]!, p.pieces.at(-1)!];
            const [start, end] = [at('Start')?.extension ?? 0, at('End')?.extension ?? 0];
            // Never so much that nothing is left of the piece to see and to click.
            this.drawn[2 * first] = clamp(start, -p.length, 0.45 * this.lengths[first]!);
            this.drawn[2 * last + 1] = this.lengths[last]! - clamp(end, -p.length, 0.45 * this.lengths[last]!);
        }
    }

    /**
     * Storeys in the order in which their steel lies. Where a storey itself is cannot be told from it: many files give the beams
     * that carry a floor to the storey below. So these heights serve for sorting and are never shown.
     */
    private order(): string[] {
        const lowest = (p: Physical): number => Math.min(...p.pieces.flatMap((i) => [this.piece(i).from[2], this.piece(i).to[2]]));
        return [...group(this.physicals.filter((p) => p.storey !== null), (p) => p.storey!)]
            .map(([name, inside]) => ({ name, at: median(inside.map((p) => ({ value: lowest(p), weight: p.length }))) }))
            .sort((a, b) => a.at - b.at).map(({ name }) => name);
    }

    /** Heights worth marking beside the pieces that are shown: of the axes of most beams, and of the lowest support. */
    heights(shown: (piece: number) => boolean): Height[] {
        const { members, nodes } = this.doc;
        const lying = members.flatMap((m, i) => (shown(i) && Math.abs(m.axes[0][2]) < 0.05 ? [{ i, value: this.local(m.from)[2], weight: this.lengths[i]! }] : []))
            .sort((a, b) => a.value - b.value);
        const all = lying.reduce((sum, l) => sum + l.weight, 0);
        const floors: (typeof lying)[] = [];
        for (const l of lying) {
            // Beams and girders of one floor lie within a depth of each other.
            if (floors.length && l.value - floors.at(-1)!.at(-1)!.value < 0.6) floors.at(-1)!.push(l);
            else floors.push([l]);
        }
        const plan = (points: readonly Vec3[]): Height['corners'] => hull(points.map((p) => [p[0], p[1]]));
        const found = floors.filter((f) => f.reduce((sum, l) => sum + l.weight, 0) > 0.05 * all)
            .map((f): Height => ({ level: median(f), corners: plan(f.flatMap(({ i }) => [this.local(members[i]!.from), this.local(members[i]!.to)])) }));
        const feet = [...new Set(members.flatMap((m, i) => (shown(i) ? [m.start, m.end] : [])))].filter((n) => nodes[n]!.fixed !== 0).map((n) => this.local(nodes[n]!.at));
        if (feet.length) {
            const level = boxOf(feet).min[2];
            found.unshift({ level, corners: plan(feet.filter((p) => p[2] < level + 0.6)) });
        }
        return found;
    }

    private count(): Summary {
        const of = (status: Status): number => this.physicals.filter((p) => p.status === status).length;
        let worst: Physical | null = null;
        for (const p of this.physicals) if (p.ratio !== null && p.ratio > (worst?.ratio ?? -1)) worst = p;
        return { members: this.physicals.length, pieces: this.doc.members.length, failed: of('failed'), unchecked: of('unchecked'), partly: of('partly'), worst };
    }
}

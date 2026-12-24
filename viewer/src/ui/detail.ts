// Everything about one member.
import type { Physical } from '../data/model.ts';
import { statusOf } from '../data/model.ts';
import type { Decision, End, Force, Result } from '../data/types.ts';
import { FORCES } from '../data/types.ts';
import { clamp, dot, type Vec3 } from '../math.ts';
import { profileOf } from '../geometry/outline.ts';
import { finely, moveAt, peaks } from '../scene/stations.ts';
import { FORCE_NAMES } from '../scene/layers.ts';
import { isLoose } from '../scale/colour.ts';
import { fixed, isNothing, ratio, show, significant } from '../units.ts';
import { type Child, fill, h, svg, swatch } from './dom.ts';
import { remark } from './findings.ts';
import { jointSwatch } from './joints.ts';
import { type Context, memberLink, mention, STATUS } from './parts.ts';
import { type Curve, plot } from './plot.ts';
import { resultPicker } from './results.ts';
import { computed, effect } from './signal.ts';

const PLOT = { width: 300, height: 74 };

/** `curve` is the movement again, at more places than the stations the data has. */
export type Whole = { at: number[]; move: number[]; curve: { at: number[]; move: number[] } } & Record<Force, number[]>;

/** The results of all pieces of a member, end to end; null if one of them has none. */
export function whole(p: Pick<Physical, 'pieces' | 'offsets'>, result: Pick<Result, 'members'>): Whole | null {
    const out = { at: [], move: [], curve: { at: [], move: [] }, ...Object.fromEntries(FORCES.map((f) => [f, []])) } as unknown as Whole;
    for (const [k, piece] of p.pieces.entries()) {
        const m = result.members[piece];
        if (!m || m.at.length === 0) return null;
        out.at.push(...m.at.map((s) => s + p.offsets[k]!));
        out.move.push(...m.move);
        const fine = finely(m.at, m.move);
        out.curve.at.push(...fine.at.map((s) => s + p.offsets[k]!));
        out.curve.move.push(...fine.move);
        for (const f of FORCES) out[f].push(...m[f]);
    }
    return out;
}

/** Movement across the member, measured from the straight line between its two moved ends: what limits are set on. */
export function sag({ at, move }: Pick<Whole, 'at' | 'move'>, axis: Vec3): number[] {
    const across = at.map((_, i) => dot(moveAt(at, move, at[i]!), axis));
    const [first, last, length] = [across[0]!, across.at(-1)!, at.at(-1)! || 1];
    return across.map((v, i) => v - (first + ((last - first) * at[i]!) / length));
}

function sectionSketch(context: Context, p: Physical): SVGSVGElement {
    const { loops, min, max, size } = profileOf(context.model.doc.sections[p.section]!);
    const d = loops.map((loop) => `M${loop.map(([y, z]) => `${y.toFixed(4)} ${(-z).toFixed(4)}`).join('L')}Z`).join('');
    const [cy, cz] = [(min[0] + max[0]) / 2, -(min[1] + max[1]) / 2];
    const r = size * 0.54;
    return svg('svg', { class: 'sketch', viewBox: `${cy - r} ${cz - r} ${2 * r} ${2 * r}`, 'aria-hidden': 'true' }, svg('path', { d, 'fill-rule': 'evenodd' }));
}

function check(context: Context, p: Physical): HTMLElement {
    const { model } = context;
    const c = model.piece(p.governing).check;
    const place = c && show(p.offsets[p.pieces.indexOf(p.governing)]! + c.at, 'length');
    const parts: Child[] = [];
    if (p.ratio !== null) {
        const bar = h('div', { class: 'gauge', 'aria-hidden': 'true' }, h('span', { class: p.status === 'unchecked' || p.status === 'partly' ? 'fill striped' : 'fill' }));
        bar.style.setProperty('--share', String(clamp(p.ratio / 1.25, 0, 1)));
        parts.push(bar);
    }
    if (c && c.name) {
        parts.push(h('p', {}, c.name, h('span', { class: 'quiet' }, ` · ${[c.clause, c.equation && `equation ${c.equation}`].filter(Boolean).join(', ')}`)));
        if (c.ratio !== undefined) parts.push(h('p', { class: 'quiet' }, `${c.combination}, ${place} from the start`));
    }
    const reasons = new Set(p.pieces.map((i) => model.piece(i).check).filter((k) => k?.reason).map((k) => k!.reason));
    for (const reason of reasons) parts.push(h('p', {}, reason));
    if (p.pieces.some((i) => !model.piece(i).check)) parts.push(h('p', {}, 'The file has no check for this member.'));
    if ((p.status === 'unchecked' || p.status === 'partly') && p.ratio !== null) parts.push(h('p', { class: 'quiet' }, 'The ratio is of the checks that were made. Others are missing, so this is not a pass.'));
    if (p.pieces.length > 1) {
        // Pieces that are checked as one all carry the same ratio. Then there is nothing to list.
        const words = p.pieces.map((i) => {
            const own = model.piece(i).check;
            return { word: own?.ratio === undefined ? '–' : ratio(own.ratio), failed: statusOf(own) === 'failed' };
        });
        const differ = words.some(({ word, failed }) => word !== words[0]!.word || failed !== words[0]!.failed);
        parts.push(h('p', { class: 'quiet' }, `Analysed in ${p.pieces.length} pieces`, ...(differ ? [': ', ...words.slice(0, 12).flatMap(({ word, failed }, k) =>
            [k ? ' · ' : '', failed ? h('span', { class: 'bad' }, word) : word]), words.length > 12 && ' …'] : ['.'])));
    }
    return h('section', { class: `check ${p.status}` },
        h('p', { class: 'verdict' }, p.ratio !== null && h('strong', {}, ratio(p.ratio)), h('span', {}, STATUS[p.status])), ...parts);
}

export function curves(context: { model: Pick<Context['model'], 'piece'> }, p: Pick<Physical, 'pieces' | 'offsets'>, result: Pick<Result, 'members'>): Curve[] {
    const all = whole(p, result);
    if (!all) return [];
    const { axes } = context.model.piece(p.pieces[0]!);
    const largest = (f: Force): number => Math.max(...all[f].map(Math.abs));
    const force = (f: Force): Curve => {
        const { name, long, quantity } = FORCE_NAMES[f];
        const scale = largest(f);
        // Rounding is as large as the largest value where there is no force. A diagram of it would show a force labelled 0 kN.
        const none = isNothing(scale, quantity);
        return { title: name, note: long, at: all.at, values: all[f].map((v) => (none || Math.abs(v) < 1e-6 * scale ? 0 : v)), format: (v) => show(v, quantity, scale) };
    };
    // The lesser ones only where they are more than rounding or a trifle beside the main ones.
    const matters = (f: Force, beside: Force): boolean => largest(f) > 0.02 * largest(beside) && largest(f) > 1;
    const [down, across] = [axes[2], axes[1]].map((axis) => sag(all, axis)) as [number[], number[]];
    const most = (v: number[]): number => Math.max(...v.map(Math.abs));
    const strong = most(down) >= most(across);
    const [values, length] = [strong ? down : across, all.at.at(-1)!];
    const bent = most(values);
    return [
        force('my'), force('vz'), force('n'),
        ...(matters('mz', 'my') ? [force('mz')] : []), ...(matters('vy', 'vz') ? [force('vy')] : []), ...(matters('t', 'my') ? [force('t')] : []),
        {
            title: 'Deflection', at: all.curve.at, values: sag(all.curve, strong ? axes[2] : axes[1]), marks: peaks(all.at, values, 0.15),
            note: bent > 1e-9 * length ? `between the ends, ${strong ? 'along' : 'across'} the web: L/${significant(length / bent, length / bent < 1000 ? 3 : 2)}` : 'between the ends',
            format: (v) => show(v, 'movement', bent),
        },
    ];
}

function diagrams(context: Context, p: Physical): HTMLElement {
    const { model, state } = context;
    const { results } = model.doc;
    if (!results.length) return h('p', { class: 'quiet' }, 'The file holds no results.');
    const body = h('div');
    const governing = model.piece(p.governing).check?.combination;
    const other = model.resultOf(governing);
    effect(() => {
        const result = results[state.result()]!;
        const list = curves(context, p, result);
        const joints = p.offsets.slice(1);
        fill(body,
            other >= 0 && other !== state.result() && h('p', { class: 'quiet' }, 'The check is governed by ',
                h('button', { type: 'button', class: 'link', click: () => state.result.set(other) }, model.resultName(other)), '.'),
            other < 0 && governing && h('p', { class: 'quiet' }, `The check is governed by ${governing}, whose forces are not in this page. The diagrams below are for the result chosen above.`),
            ...(list.length ? list.map((c) => {
                // A diagram of nothing would only take up room.
                const zero = c.values.every((v) => v === 0);
                const title = h('figcaption', {}, h('b', {}, c.title), h('span', { class: 'quiet' }, ` ${c.note}`));
                return zero ? h('figure', { class: 'zero' }, title, h('span', {}, 'zero')) : h('figure', {}, title, plot(c, PLOT, joints, state.probe));
            })
                : [h('p', { class: 'quiet' }, 'This member was not analysed.')]));
    });
    const where = h('p', { class: 'quiet where' });
    effect(() => {
        const s = state.probe();
        fill(where, s === null ? `Start on the left, ${show(p.length, 'length')} long. Bending is drawn on the side in tension.` : `${show(s, 'length')} from the start`);
    });
    return h('div', {}, h('div', { class: 'field' }, h('span', { id: 'detail-result' }, 'Result'), Object.assign(resultPicker(context), { ariaLabel: 'Result' })), body, where);
}

function joint(context: Context, index: number | undefined, end: End): HTMLElement {
    const { model, state, visit } = context;
    const active = index !== undefined && state.joint() === index;
    const name = end === 'Start' ? 'Start' : 'End';
    if (index === undefined) return h('div', { class: 'end' }, h('h3', {}, name), h('p', { class: 'quiet' }, 'The file does not say how this end was joined.'));
    const d: Decision = model.doc.decisions[index]!;
    const [other, near] = [d.joinedTo, d.runnerUp].map((id) => (id ? model.bySource.get(id) : undefined));
    const key = (colour: string): HTMLElement | false => active && swatch(colour);
    const fact = (term: string, ...value: Child[]): HTMLElement => h('div', {}, h('dt', {}, term), h('dd', {}, ...value));
    return h('div', { class: active ? 'end active' : 'end' },
        h('h3', {}, jointSwatch(d), ` ${name}: `, isLoose(d) ? 'joined to nothing'
            : d.rule === 'Ground' ? 'on the ground'
            : h('span', {}, 'to ', other ? memberLink(context, other) : (d.joinedTo ?? 'a node'), ' ', key('var(--joint-other)'))),
        h('p', {}, ...mention(context, d.explanation)),
        h('dl', { class: 'pairs' },
            !isLoose(d) && fact('Rule', d.rule),
            !isLoose(d) && fact('Joint', d.fixity.toLowerCase()),
            !isLoose(d) && fact('Gap', d.gap > 5e-4 ? show(d.gap, 'movement') : 'none'),
            Math.abs(d.extension) > 5e-4 && fact(d.extension > 0 ? 'Lengthened by' : 'Shortened by', show(Math.abs(d.extension), 'movement')),
            d.offset > 5e-4 && fact('Beside the node by', show(d.offset, 'movement')),
            fact(isLoose(d) ? 'Sure that it is loose' : 'Confidence', fixed(d.confidence, 2)),
            d.runnerUp && fact('Runner-up', near ? memberLink(context, near) : d.runnerUp, d.runnerUpGap !== undefined && `, ${show(d.runnerUpGap, 'movement')} away`, ' ', near && key('var(--joint-runner-up)'))),
        !active && h('button', { type: 'button', class: 'plain', click: () => visit(index) }, 'Look at this joint'));
}

/** What the program had to say about one member. */
function remarks(context: Context, source: string): HTMLElement | null {
    const own = context.model.doc.findings.filter((f) => f.subject === source);
    return own.length ? h('section', {}, h('h2', {}, 'Findings'), ...own.map((f) => remark(context, f, false))) : null;
}

/** A long name may be broken where its parts meet, rather than in the middle of a number. */
const breakable = (name: string): Child[] => name.split(/(?<=:)/).flatMap((part) => [part, h('wbr')]);

/** A member that is not in the analysis, but whose joints are in the data. Why it was joined matters all the same. */
function absent(context: Context, source: string, close: () => void): Child[] {
    const { decisions } = context.model.doc;
    const at = (end: End): number | undefined => {
        const i = decisions.findIndex((d) => d.source === source && d.end === end);
        return i < 0 ? undefined : i;
    };
    const ends = h('section', { class: 'ends' });
    effect(() => fill(ends, h('h2', {}, 'How its ends were joined'), joint(context, at('Start'), 'Start'), joint(context, at('End'), 'End')));
    return [
        h('div', { class: 'top bare' }, h('div', {}, h('h2', { tabindex: -1 }, source), h('p', {}, 'This member has no piece of its own in the analysis, so it is not drawn.')), closer(close)),
        ends, remarks(context, source),
    ];
}

const closer = (close: () => void): HTMLElement => h('button', { type: 'button', class: 'close', 'aria-label': 'Close', click: close },
    svg('svg', { viewBox: '0 0 12 12', 'aria-hidden': 'true' }, svg('path', { d: 'M2 2 10 10M10 2 2 10' })));

/** Fills the panel for the selected member, and empties it when there is none. */
export function detail(context: Context, panel: HTMLElement, close: () => void): void {
    const { model, state } = context;
    /** Owner of the joint that is looked at, if it has no piece that could be selected. */
    const missing = computed(() => {
        const source = state.joint() === null ? undefined : model.doc.decisions[state.joint()!]!.source;
        return source === undefined || model.bySource.has(source) ? null : source;
    });
    effect(() => {
        const index = state.selected();
        const source = index === null ? missing() : null;
        panel.hidden = index === null && source === null;
        panel.scrollTop = 0;
        if (index === null) return fill(panel, ...(source === null ? [] : absent(context, source, close)));
        const p = model.physicals[index]!;
        const ends = h('section', { class: 'ends' });
        effect(() => {
            fill(ends, h('h2', {}, 'How its ends were joined'), ...(['Start', 'End'] as const).map((end) => joint(context, p.decisions[end], end)));
        });
        // In the story of the joints they come first.
        effect(() => void ends.classList.toggle('first', state.tab() === 'joints'));
        const facts = [p.role, p.storey, model.doc.sections[p.section]!.name, p.material, show(p.length, 'length')].filter(Boolean).join(' · ');
        fill(panel,
            h('div', { class: 'top' },
                sectionSketch(context, p),
                h('div', {}, h('h2', { tabindex: -1 }, p.label), h('p', {}, facts), p.name !== p.label && p.name && h('p', { class: 'id' }, ...breakable(p.name)), p.label !== p.source && h('p', { class: 'id' }, p.source)),
                closer(close)),
            check(context, p),
            h('section', {}, h('h2', {}, 'Inner forces'), diagrams(context, p)),
            ends, remarks(context, p.source));
    });
}

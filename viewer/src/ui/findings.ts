import type { Finding, Severity } from '../data/types.ts';
import { group } from '../math.ts';
import { plural } from '../units.ts';
import { fill, h, svg } from './dom.ts';
import { type Context, longList, memberLink, mention } from './parts.ts';
import { effect, signal } from './signal.ts';

const SEVERITIES: Severity[] = ['Error', 'Warning', 'Note'];
const MEANING: Record<Severity, string> = {
    Error: 'Something could not be done, or had to be left out.',
    Warning: 'The result may be wrong and somebody should look.',
    Note: 'Something was decided on the reader’s behalf.',
};

/** A shape for each, so that colour is not the only sign. */
export function severityMark(severity: Severity): SVGSVGElement {
    const shape = {
        Error: svg('rect', { x: 2, y: 2, width: 8, height: 8 }),
        Warning: svg('path', { d: 'M6 1.2 11 10.5H1Z' }),
        Note: svg('circle', { cx: 6, cy: 6, r: 3.4 }),
    }[severity];
    return svg('svg', { viewBox: '0 0 12 12', class: `severity ${severity.toLowerCase()}`, role: 'img', 'aria-label': severity }, shape);
}

/** Findings that say the same of different members, together. A file may repeat one a thousand times and hide the others. */
export function alike(findings: readonly Finding[]): Finding[][] {
    return [...group(findings, (f) => JSON.stringify([f.severity, f.code, f.message])).values()];
}

const FEW = 4;

function several(context: Context, same: readonly Finding[]): HTMLElement {
    const [first] = same as [Finding];
    const link = (f: Finding): HTMLElement => {
        const subject = f.subject ? context.model.bySource.get(f.subject) : undefined;
        return h('li', {}, subject ? memberLink(context, subject) : h('span', { class: 'quiet' }, f.subject ?? 'The file'));
    };
    const list = h('ul', { class: 'subjects' }, ...same.slice(0, FEW).map(link));
    let count = Math.min(FEW, same.length);
    const more = h('button', { type: 'button', class: 'link' });
    const say = (): void => {
        more.textContent = `${(same.length - count).toLocaleString('en')} more`;
        last.hidden = count === same.length;
    };
    const last = h('li', {}, more);
    more.addEventListener('click', () => {
        last.before(...same.slice(count, count + 50).map(link));
        count = Math.min(same.length, count + 50);
        say();
    });
    list.append(last);
    say();
    return h('div', { class: 'finding' },
        severityMark(first.severity),
        h('div', {},
            h('p', { class: 'subject' }, h('b', {}, `${same.length.toLocaleString('en')} times`), h('span', { class: 'code' }, first.code)),
            h('p', {}, ...mention(context, first.message)), list));
}

/** One finding. In the panel of its own member the member need not be named again. */
export function remark(context: Context, f: Finding, named = true): HTMLElement {
    const subject = f.subject ? context.model.bySource.get(f.subject) : undefined;
    const code = h('span', { class: 'code' }, f.code);
    return h('div', { class: 'finding' },
        severityMark(f.severity),
        h('div', {},
            named && h('p', { class: 'subject' }, subject ? memberLink(context, subject) : f.subject ? h('span', { class: 'quiet' }, f.subject) : 'The file', code),
            h('p', {}, ...mention(context, f.message), !named && code)));
}

export function findings(context: Context): HTMLElement {
    const { model } = context;
    const all = model.doc.findings;
    const entries = alike(all);
    const hidden = signal<ReadonlySet<Severity>>(new Set());
    const filters = SEVERITIES.map((s) => {
        const count = all.filter((f) => f.severity === s).length;
        const button = h('button', {
            type: 'button', title: MEANING[s], click: () => {
                const next = new Set(hidden());
                if (!next.delete(s)) next.add(s);
                hidden.set(next);
            },
        }, severityMark(s), ` ${plural(count, s)}`);
        effect(() => button.setAttribute('aria-pressed', String(!hidden().has(s))));
        return button;
    });
    const list = h('div');
    effect(() => {
        const shown = SEVERITIES.filter((s) => !hidden().has(s)).flatMap((s) => entries.filter(([f]) => f!.severity === s));
        fill(list, longList(shown, (same) => (same.length > 1 ? several(context, same) : remark(context, same[0]!)), all.length ? 'All are filtered out.' : 'Nothing was found that needs a word.'));
    });
    return h('div', {},
        h('p', { class: 'headline' }, all.length ? plural(all.length, 'finding') : 'No findings'),
        h('p', {}, 'What a person should know about how the building was read and joined.'),
        h('div', { class: 'choice several', role: 'group', 'aria-label': 'Severities to show' }, ...filters),
        list);
}

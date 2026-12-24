import type { Physical, Status, Summary } from '../data/model.ts';
import { type ColourBy, COLOURINGS, type Colouring, FAILED, PARTLY, UNCHECKED, UTILISATION } from '../scale/colour.ts';
import { plural, ratio } from '../units.ts';
import { fill, h, swatch } from './dom.ts';
import { choice, type Context, longList, verdict, whereOf } from './parts.ts';
import { effect } from './signal.ts';

/** Classes with their colours and counts. A click singles one out in the picture. */
export function legend({ state }: Pick<Context, 'state'>, colouring: Colouring, name: (label: string) => string = (l) => l): HTMLElement {
    const most = Math.max(...colouring.classes.map((c) => c.count), 1);
    const rows = colouring.classes.map((c, i) => {
        const bar = h('span', { class: 'bar', 'aria-hidden': 'true' });
        bar.style.setProperty('--share', String(c.count / most));
        return h('button', {
            type: 'button', class: c.count ? 'class' : 'class none', title: 'Show only these',
            click: () => state.isolated.set(state.isolated() === i ? null : i),
        }, swatch(c.colour, c.striped ? 'striped' : 'solid'), h('span', { class: 'name' }, name(c.label)), bar, h('span', { class: 'count' }, c.count.toLocaleString('en')));
    });
    effect(() => rows.forEach((row, i) => row.setAttribute('aria-pressed', String(state.isolated() === i))));
    return h('div', { class: 'legend', role: 'group', 'aria-label': colouring.title }, h('p', { class: 'quiet counted' }, `Number of ${colouring.counted}`), ...rows);
}

const STATUS_ORDER: Status[] = ['failed', 'partly', 'passed', 'unchecked', 'exempt'];

function swatchOf(p: Physical): HTMLElement {
    if (p.status === 'failed') return swatch(FAILED);
    if (p.status === 'unchecked') return swatch(UNCHECKED, 'striped');
    if (p.status === 'partly') return swatch(PARTLY, 'striped');
    return swatch(p.ratio === null ? '#c4c6c4' : (UTILISATION.find((u) => p.ratio! <= u.upTo) ?? UTILISATION[0]).colour);
}

/** How it turned out, in a sentence that never says more than was checked. */
export function outcome({ members, failed, unchecked, partly }: Summary): string {
    const rest = unchecked ? ` ${plural(unchecked, 'was', 'were')} not checked.` : '';
    return !members ? 'There is no member to show.'
        : failed ? `${plural(failed, 'member fails', 'members fail')} a check.`
        : unchecked === members ? 'No member was checked.'
        : partly ? `No check fails, but some are open.${rest}`
        : unchecked ? `The ${members - unchecked} members that were checked pass.${rest}` : 'Every member passes.';
}

function headline({ model, state, show }: Context): HTMLElement {
    const { members, pieces, failed, unchecked, partly, worst } = model.summary;
    const errors = model.doc.findings.filter((f) => f.severity === 'Error').length;
    return h('div', {},
        h('p', { class: failed ? 'headline bad' : 'headline' }, outcome(model.summary)),
        partly > 0 && h('p', {}, `${plural(partly, 'member passes', 'members pass')} all but one check: a rigid floor hides the force along such a member, and its ratio leaves that out. This is not a pass.`),
        // What was left out belongs beside the verdict: a building that passes without half of its members does not pass.
        errors > 0 && h('p', {}, h('button', { type: 'button', class: 'link', click: () => state.tab.set('findings') }, plural(errors, 'error')), ' in the findings. Read them before you trust this.'),
        h('dl', { class: 'facts' },
            h('div', {}, h('dt', {}, 'Members'), h('dd', {}, members.toLocaleString('en')), h('dd', { class: 'quiet' }, `in ${pieces.toLocaleString('en')} pieces`)),
            h('div', {}, h('dt', {}, 'Worst'), h('dd', { class: worst && worst.ratio! > 1 ? 'bad' : undefined }, worst ? ratio(worst.ratio!) : '–'),
                worst && h('dd', { class: 'quiet' }, h('button', { class: 'link', type: 'button', click: () => show(worst) }, worst.label))),
            h('div', {}, h('dt', {}, 'Fail'), h('dd', { class: failed ? 'bad' : undefined }, failed.toLocaleString('en'))),
            h('div', {}, h('dt', {}, 'Not checked'), h('dd', {}, unchecked.toLocaleString('en')))),
    );
}

export function memberRow({ show, model }: Pick<Context, 'show' | 'model'>, p: Physical): HTMLElement {
    return h('button', { type: 'button', class: 'row', click: () => show(p) },
        swatchOf(p), h('span', { class: 'name' }, p.label), h('span', { class: 'quiet' }, whereOf(model, p)),
        h('span', { class: p.status === 'failed' ? 'value bad' : 'value' }, verdict(p)));
}

export function overview(context: Context): HTMLElement {
    const { model, state } = context;
    const by = choice<ColourBy>('Colour by', Object.entries(COLOURINGS).map(([value, { label }]) => ({ value: value as ColourBy, text: label })),
        state.colourBy, (v) => {
            state.isolated.set(null);
            state.colourBy.set(v);
        });
    const key = h('div');
    effect(() => {
        by.update();
        if (state.tab() === 'overview') fill(key, legend(context, state.colouring()));
    });

    const ranked = model.physicals.toSorted((a, b) =>
        STATUS_ORDER.indexOf(a.status) - STATUS_ORDER.indexOf(b.status) || (b.ratio ?? 0) - (a.ratio ?? 0));
    const text = (p: Physical): string => [p.label, p.name, p.source, p.role, p.storey, model.doc.sections[p.section]!.name].join(' ').toLowerCase();
    const found = h('div');
    const search = h('input', {
        type: 'search', placeholder: 'Name, section, storey or identifier', 'aria-label': 'Find a member', autocomplete: 'off', spellcheck: 'false',
        input: () => list(),
    });
    const list = (): void => {
        const words = search.value.toLowerCase().split(/\s+/).filter(Boolean);
        const hits = words.length ? ranked.filter((p) => words.every((w) => text(p).includes(w))) : ranked;
        fill(found, longList(hits, (p) => memberRow(context, p), 'No member matches.', 12));
    };
    list();

    const { notes } = model.doc;
    return h('div', {},
        headline(context),
        h('section', {}, h('h2', {}, 'Colour by'), by.element, key),
        h('section', {}, h('h2', {}, 'Members, worst first'), search, found),
        h('section', {}, h('h2', {}, 'Assumptions'),
            notes.length ? h('ol', { class: 'notes' }, ...notes.map((n) => h('li', {}, n))) : h('p', { class: 'quiet' }, 'None were given.'),
            h('p', { class: 'quiet program' }, `Written by ${model.doc.program}.`)),
    );
}

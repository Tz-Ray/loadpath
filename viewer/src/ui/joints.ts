// How the drawn members were joined, the doubtful joints first.
import { byDoubt } from '../scene/layers.ts';
import { CONFIDENCE, confidenceClass, confidenceColour, FAILED, isLoose, LOOSE_CLASS } from '../scale/colour.ts';
import type { Decision } from '../data/types.ts';
import { fixed, plural, show as measure } from '../units.ts';
import { fill, h, swatch } from './dom.ts';
import { legend } from './overview.ts';
import { choice, type Context, longList } from './parts.ts';
import { effect, signal } from './signal.ts';

/** What was found at an end, in a few words. */
export function outcome({ model }: Pick<Context, 'model'>, d: Decision): string {
    if (isLoose(d)) return d.runnerUp ? `Joined to nothing; ${model.labelOf(d.runnerUp)} is near` : 'Joined to nothing';
    if (d.rule === 'Ground') return 'Stands on the ground';
    return d.joinedTo ? `To ${model.labelOf(d.joinedTo)}` : 'Joined';
}

export const jointSwatch = (d: Decision): HTMLElement =>
    swatch(confidenceColour(confidenceClass(d)), isLoose(d) ? 'ring' : 'solid');

export function joints(context: Context): HTMLElement {
    const { model, state, visit } = context;
    const { decisions } = model.doc;
    const order = byDoubt(model);
    const loose = decisions.filter(isLoose).length;
    const doubtful = decisions.filter((d) => !isLoose(d) && d.confidence < 0.5).length;
    const sure = decisions.length - loose - doubtful;

    const only = signal<'doubt' | 'loose' | 'all'>('doubt');
    const filter = choice('Which joints', [
        { value: 'doubt', text: 'Least sure first' }, { value: 'loose', text: 'Joined to nothing' },
    ] as const, () => (only() === 'loose' ? 'loose' : 'doubt'), (v) => only.set(v));
    const list = h('div');
    const row = (i: number): HTMLElement => {
        const d = decisions[i]!;
        const button = h('button', { type: 'button', class: 'row joint', 'data-joint': i, click: () => visit(i) },
            jointSwatch(d),
            h('span', { class: 'name' }, model.labelOf(d.source), h('span', { class: 'quiet' }, d.end === 'Start' ? ' start' : ' end')),
            h('span', { class: 'value' }, isLoose(d) ? 'loose' : fixed(d.confidence, 2)),
            h('span', { class: 'quiet wide' }, outcome(context, d), d.gap > 5e-4 && `, gap ${measure(d.gap, 'movement')}`));
        return button;
    };
    effect(() => {
        filter.update();
        const isolated = state.tab() === 'joints' ? state.isolated() : null;
        let shown = only() === 'loose' ? order.filter((i) => isLoose(decisions[i]!)) : order;
        if (isolated !== null) shown = shown.filter((i) => confidenceClass(decisions[i]!) === isolated);
        fill(list, longList(shown, row, 'There are none.'));
    });
    effect(() => {
        const active = state.joint();
        for (const b of list.querySelectorAll('[data-joint]')) b.setAttribute('aria-current', String(Number((b as HTMLElement).dataset.joint) === active));
    });

    const counts = decisions.reduce((c, d) => {
        c[confidenceClass(d)]!++;
        return c;
    }, new Array<number>(LOOSE_CLASS + 1).fill(0));
    const key = legend(context, {
        title: 'Confidence', counted: 'ends', of: new Uint8Array(),
        classes: [
            ...CONFIDENCE.map(({ label, colour }, i) => ({ label, colour, count: counts[i]! })),
            { label: 'Joined to nothing', colour: FAILED, count: counts[LOOSE_CLASS]! },
        ],
    });
    return h('div', {},
        h('p', { class: loose ? 'headline bad' : 'headline' }, loose ? `${plural(loose, 'end is', 'ends are')} joined to nothing.` : 'Every end is joined.'),
        h('p', {}, `The file draws members that stop short of each other. Of ${plural(decisions.length, 'end')}, ${sure.toLocaleString('en')} were joined with little doubt and ${doubtful.toLocaleString('en')} are doubtful: below 0.5.`),
        h('section', {}, h('h2', {}, 'Confidence'), key,
            h('p', { class: 'quiet' }, 'The share of the allowed gap that was not needed: 1 where the bodies touch, near 0 at the limit. It is not a probability.')),
        h('section', {}, h('h2', {}, 'Joints'), filter.element, list),
    );
}

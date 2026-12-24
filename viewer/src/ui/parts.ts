// Pieces of the page that more than one panel needs.
import type { Model, Physical, Status } from '../data/model.ts';
import type { Picture } from '../scene/picture.ts';
import type { State } from '../state.ts';
import { ratio } from '../units.ts';
import { type Child, h } from './dom.ts';

export interface Context {
    model: Model;
    state: State;
    picture: Picture;
    /** Selects a member and shows it in the picture. */
    show(physical: Physical): void;
    /** Looks at the joint of a decision. */
    visit(decision: number): void;
}

export const STATUS: Record<Status, string> = { failed: 'Fails', unchecked: 'Not checked', partly: 'Passes but for the force along it, which is not known', exempt: 'No check needed', passed: 'Passes' };

/** What to write where there is room for one number. */
export function verdict({ status, ratio: r }: Pick<Physical, 'status' | 'ratio'>): string {
    if (status === 'unchecked') return 'not checked';
    return r === null ? { failed: 'fails', partly: 'not checked', passed: 'passes', exempt: 'none needed' }[status] : status === 'partly' ? `${ratio(r)}, open` : ratio(r);
}

/** Section and storey, for a list. Many files name members after their section: once is enough. */
export function whereOf(model: Model, p: Physical, storey = true): string {
    const section = model.doc.sections[p.section]!.name;
    return [!p.label.includes(section) && section, storey && p.storey].filter(Boolean).join(' · ');
}

export function memberLink({ show }: Pick<Context, 'show'>, physical: Physical, text = physical.label): HTMLButtonElement {
    return h('button', { class: 'link', type: 'button', click: () => show(physical) }, text);
}

/** Identifiers of members in a sentence become names that can be clicked. */
export function mention(context: Pick<Context, 'show' | 'model'>, text: string): Child[] {
    return text.split(/([0-9A-Za-z_$]{4,})/).map((part) => {
        const physical = context.model.bySource.get(part);
        return physical ? memberLink(context, physical) : part;
    });
}

/** Long lists start short: ten thousand joints would hold up the page. */
export function longList<T>(items: readonly T[], row: (item: T) => HTMLElement, empty: string, step = 40): HTMLElement {
    if (!items.length) return h('p', { class: 'quiet' }, empty);
    const list = h('ul', { class: 'rows' });
    const more = h('button', { type: 'button', class: 'more' });
    let count = 0;
    const extend = (): void => {
        list.append(...items.slice(count, count + step).map((item) => h('li', {}, row(item))));
        count = Math.min(items.length, count + step);
        more.hidden = count === items.length;
        more.textContent = `Show ${Math.min(step, items.length - count)} more (${(items.length - count).toLocaleString('en')} left)`;
    };
    more.addEventListener('click', extend);
    extend();
    return h('div', {}, list, more);
}

/** One of a few, as buttons in a row. */
export function choice<T extends string>(
    label: string, options: readonly { value: T; text: string; hint?: string }[], value: () => T, set: (v: T) => void,
): { element: HTMLElement; update: () => void } {
    const buttons = options.map((o) => h('button', { type: 'button', title: o.hint, click: () => set(o.value) }, o.text));
    return {
        element: h('div', { class: 'choice', role: 'group', 'aria-label': label }, ...buttons),
        update: () => buttons.forEach((b, i) => b.setAttribute('aria-pressed', String(options[i]!.value === value()))),
    };
}

let ids = 0;
/** A control with its name in front of it. */
export function field(label: string, control: HTMLElement, ...after: Child[]): HTMLElement {
    control.id ||= `field-${++ids}`;
    return h('div', { class: 'field' }, h('label', { for: control.id }, label), control, ...after);
}

// The panels for what acts on the building, what goes on inside it, and how it moves.
import type { Mode, Result } from '../data/types.ts';
import { FORCES, type Force } from '../data/types.ts';
import { add, length, type Vec3 } from '../math.ts';
import { fromSlider, toSlider } from '../scale/auto.ts';
import type { Connected } from '../scene/connect.ts';
import { MOVEMENT } from '../scale/colour.ts';
import { balance, FORCE_NAMES, largestForce, reactionSum, total } from '../scene/layers.ts';
import { percent, show, significant, times } from '../units.ts';
import { fill, h, option } from './dom.ts';
import { choice, type Context, field, longList, whereOf } from './parts.ts';
import { effect } from './signal.ts';

/** Every result, load cases and combinations apart. */
export function resultPicker({ model, state }: Pick<Context, 'model' | 'state'>): HTMLSelectElement {
    const { results } = model.doc;
    const group = (label: string, wanted: (r: Result) => boolean): HTMLElement | null => {
        const options = results.flatMap((r, i) => (wanted(r) ? [option(String(i), model.resultName(i))] : []));
        return options.length ? h('optgroup', { label }, ...options) : null;
    };
    const select = h('select', { change: () => state.result.set(Number(select.value)) },
        group('Combinations', (r) => r.kind !== 'Case'), group('Load cases', (r) => r.kind === 'Case'));
    effect(() => void (select.value = String(state.result())));
    return select;
}

const none = (what: string): HTMLElement => h('p', { class: 'quiet' }, `The file holds no ${what}.`);

/** 1e-11 as a power of ten. */
export function power(value: number): string {
    const [first, exponent] = value.toExponential(0).split('e') as [string, string];
    const raised = [...exponent.replace('+', '')].map((c) => (c === '-' ? '⁻' : '⁰¹²³⁴⁵⁶⁷⁸⁹'[Number(c)])).join('');
    return `${first} × 10${raised}`;
}

function method({ secondOrder, residual }: Result): string {
    const left = residual === 0 ? 'No force is' : `At most ${power(residual)} of the load is`;
    return `${secondOrder ? 'Second-order' : 'First-order'} analysis. ${left} left unbalanced.`;
}

function vectorTable(rows: readonly { name: string; value: Vec3 }[], scale: number): HTMLElement {
    return h('table', { class: 'numbers' },
        h('thead', {}, h('tr', {}, h('th', { scope: 'col' }, h('span', { class: 'hidden' }, 'Sum')), ...['X', 'Y', 'Z'].map((a) => h('th', { scope: 'col' }, a)))),
        h('tbody', {}, ...rows.map(({ name, value }) =>
            h('tr', {}, h('th', { scope: 'row' }, name), ...value.map((v) => h('td', {}, show(v, 'force', scale)))))));
}

export function loads({ model, state }: Context): HTMLElement {
    const cases = model.doc.loads;
    if (!cases.length) return none('loads');
    const select = h('select', { change: () => state.loadCase.set(Number(select.value)) }, ...cases.map((c, i) => option(String(i), c.name)));
    const sums = h('div');
    effect(() => {
        const load = cases[state.loadCase()]!;
        select.value = String(state.loadCase());
        const applied = total(load, model.lengths);
        const result = model.doc.results.find((r) => r.name === load.name);
        const reactions = result && reactionSum(result);
        const scale = Math.max(length(applied), reactions ? length(reactions) : 0);
        const rows = [{ name: 'Loads', value: applied }];
        if (reactions) rows.push({ name: 'Reactions', value: reactions }, { name: 'Difference', value: add(applied, reactions) });
        fill(sums, vectorTable(rows, scale * 10),
            reactions && h('p', {}, balance(applied, reactions)),
            load.ownWeight ? h('p', { class: 'quiet' }, `The members’ own weight, ${show(load.ownWeight, 'force')}, is part of the loads and not drawn.`) : null,
            h('p', { class: 'quiet' }, `${load.lines.length.toLocaleString('en')} loads along members, ${load.nodes.length.toLocaleString('en')} at nodes.`));
    });
    return h('div', {}, field('Load case', select), h('section', {}, h('h2', {}, 'Sum of forces'), sums));
}

export function forces(context: Context): HTMLElement {
    const { model, state, picture } = context;
    const { results } = model.doc;
    if (!results.length) return none('results');
    const which = choice<Force>('Force to draw',
        (['my', 'vz', 'n', 'mz', 'vy', 't'] satisfies typeof FORCES[number][]).map((f) => ({ value: f, text: FORCE_NAMES[f].name, hint: FORCE_NAMES[f].long })),
        state.force, state.force.set);
    const size = h('input', { type: 'range', min: 0, max: 1, step: 0.01, input: () => state.forceSize.set(fromSlider(Number(size.value), 0.2, 5)) });
    const reactions = h('input', { type: 'checkbox', change: () => state.reactions.set(reactions.checked) });
    const about = h('p');
    const top = h('div');
    effect(() => {
        which.update();
        size.value = String(toSlider(state.forceSize(), 0.2, 5));
        reactions.checked = state.reactions();
    });
    effect(() => {
        const force = state.force();
        fill(about, `${FORCE_NAMES[force].long}${force === 'my' || force === 'mz' ? ', drawn on the side in tension.' : '.'}`);
    });
    effect(() => {
        if (state.tab() !== 'forces') return;
        const [force, result] = [state.force(), results[state.result()]!];
        const most = (pieces: number[]): number => Math.max(0, ...pieces.map((i) => largestForce({ ...result, members: [result.members[i]!] }, force, () => true)));
        const ranked = model.physicals.map((p) => ({ p, value: most(p.pieces) })).sort((a, b) => b.value - a.value);
        const scale = ranked[0]?.value ?? 0;
        fill(top, longList(ranked.filter((r) => r.value > 1e-3 * scale), ({ p, value }) => h('button', { type: 'button', class: 'row', click: () => context.show(p) },
            h('span', { class: 'name' }, p.label), h('span', { class: 'quiet' }, whereOf(model, p)),
            h('span', { class: 'value' }, show(value, FORCE_NAMES[force].quantity))), 'This force is zero everywhere.', 8));
    });
    const how = h('p', { class: 'quiet' });
    effect(() => fill(how, method(results[state.result()]!)));
    return h('div', {},
        field('Result', resultPicker(context)),
        which.element, about,
        field('Size', size),
        h('label', { class: 'check' }, reactions, ' Reactions at the supports'),
        h('section', {}, h('h2', {}, 'Largest'), top),
        how,
        picture.renderer === null && h('p', { class: 'quiet' }, 'The picture is not available in this browser.'));
}

/** The slowest vibrations are seldom the building's: most are of single slack members, and the name has to say so. */
export function modeName(mode: Mode, modes: readonly Mode[]): string {
    if (mode.extent === 'Building') return 'Sway of the building';
    const number = modes.filter((m) => m.kind === mode.kind && m.extent === mode.extent).indexOf(mode) + 1;
    return `${mode.extent === 'Local' ? 'Vibration of members' : mode.kind} ${number}`;
}

export function modeText(mode: Mode): string {
    return mode.kind === 'Vibration' ? `${significant(mode.value)} Hz` : `loads × ${significant(mode.value)}`;
}

function aboutMode(mode: Mode): string {
    if (mode.kind === 'Buckling') {
        const of = mode.combination ? `“${mode.combination}”` : 'the combination';
        const early = mode.value < 1 ? 'That is before they are reached: the frame does not stand up under them.' : '';
        return `The frame would buckle into this shape at ${significant(mode.value)} times the loads of ${of}, if it stayed elastic. ${early}`;
    }
    const shares = mode.share?.map((s, i) => (s > 0.005 ? `${percent(s)} along ${'XYZ'[i]}` : '')).filter(Boolean).join(', ');
    // The tallest towers swing once in about ten seconds.
    const slow = mode.value < 0.08 ? ' No building is so soft: what moves here is hardly held.' : '';
    const what = mode.extent === 'Local' ? ' Single members swing between joints that hardly move. This is not the building.'
        : mode.extent === 'Building' ? ' The building as a whole swings, with all of its mass gathered at the joints.' : '';
    return `One swing takes ${significant(1 / mode.value)} s.${what}${slow}${shares ? ` Share of the mass that takes part: ${shares}.` : ''}`;
}

/** Range of the magnification: from the true scale to far beyond the automatic one. */
export const largestMagnification = (automatic: number): number => Math.max(100, automatic * 20);

export function deflection(context: Context, { automatic, largest }: Pick<Connected, 'automatic' | 'largest'>): HTMLElement {
    const { model, state } = context;
    const { results, modes } = model.doc;
    if (!results.length && !modes.length) return none('results');
    const picker = resultPicker(context);
    picker.addEventListener('change', () => state.shape.set({ kind: 'result' }));

    const scale = h('input', {
        type: 'range', min: 0, max: 1, step: 0.005,
        input: () => state.magnification.set(fromSlider(Number(scale.value), 1, largestMagnification(automatic()))),
    });
    const value = h('output', { class: 'value' });
    const [auto, exact] = [
        h('button', { type: 'button', click: () => state.magnification.set(null) }, 'Automatic'),
        h('button', { type: 'button', click: () => state.magnification.set(1) }, 'True scale'),
    ];
    const play = h('button', { type: 'button', click: () => state.playing.set(!state.playing()) });
    const about = h('p', { class: 'quiet' });
    const beyond = h('p', { class: 'bad' }, 'Something moves by more than a fiftieth of the size of the building. It is most likely not held, and the shape says where.');
    const most = h('span');
    const ramp = h('div', { class: 'ramp', role: 'img', 'aria-label': 'Colour scale of the movement' });
    const key = h('div', { class: 'scale' }, h('span', {}, 'Movement'), h('span', {}, '0'), ramp, most);
    effect(() => {
        ramp.style.backgroundImage = `linear-gradient(90deg, ${MOVEMENT[state.dark() ? 'dark' : 'light'].join(', ')})`;
        most.textContent = state.shape().kind === 'mode' ? 'most' : show(largest(), 'movement');
        beyond.hidden = state.shape().kind === 'mode' || largest() < model.size / 50;
    });
    const shapes = [
        ...(results.length ? [{ at: -1, button: h('button', { type: 'button', class: 'row', click: () => state.shape.set({ kind: 'result' }) }, h('span', { class: 'name' }, 'Under load')) }] : []),
        ...modes.map((m, at) => ({
            at, button: h('button', { type: 'button', class: 'row', click: () => state.shape.set({ kind: 'mode', index: at }) },
                h('span', { class: 'name' }, modeName(m, modes)), h('span', { class: m.kind === 'Buckling' && m.value < 1 ? 'value bad' : 'value' }, modeText(m))),
        })),
    ];
    const resultField = results.length ? field('Result', picker) : null;
    effect(() => {
        const shape = state.shape();
        const mode = shape.kind === 'mode' ? modes[shape.index]! : null;
        const chosen = state.magnification();
        const factor = chosen ?? automatic();
        scale.value = String(toSlider(factor, 1, largestMagnification(automatic())));
        value.textContent = mode ? '' : `× ${times(factor)}`;
        exact.hidden = mode !== null;
        auto.setAttribute('aria-pressed', String(chosen === null));
        exact.setAttribute('aria-pressed', String(chosen === 1));
        play.hidden = mode === null;
        play.textContent = state.playing() ? 'Pause' : 'Play';
        if (resultField) resultField.hidden = mode !== null;
        shapes.forEach(({ at, button }) => button.setAttribute('aria-current', String(at === (shape.kind === 'mode' ? shape.index : -1))));
        fill(about, mode ? `${aboutMode(mode)} A mode has a shape but no size.` : results.length ? method(results[state.result()]!) : null);
    });
    return h('div', {},
        h('section', {}, h('h2', {}, 'Shape'), h('ul', { class: 'rows' }, ...shapes.map(({ button }) => h('li', {}, button)))),
        resultField,
        field('Drawn larger', scale, value),
        h('div', { class: 'buttons' }, auto, exact, play),
        key,
        beyond,
        about);
}

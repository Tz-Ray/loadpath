// Keeps the picture in step with what the reader has chosen.
import type { Severity } from '../data/types.ts';
import { GHOST, SHOWN, STRIPED } from '../render/shaders.ts';
import { heightScale, magnification } from '../scale/auto.ts';
import { confidenceClass, FAILED, isLoose, rgb, type Rgb } from '../scale/colour.ts';
import type { Model } from '../data/model.ts';
import type { Cut, State } from '../state.ts';
import { computed, effect } from '../ui/signal.ts';
import { show, significant, times } from '../units.ts';
import type { Label } from './labels.ts';
import {
    byDoubt, failures, FORCE_NAMES, forceDiagrams, jointMarks, jointStory, loadArrows, mostMoved, reactionArrows, type Shown, supports,
} from './layers.ts';
import { DARK, LIGHT } from './look.ts';
import type { Picture } from './picture.ts';
import { NO_CUT } from '../render/renderer.ts';

const FINDING: Record<Severity, string> = { Error: FAILED, Warning: '#e8913f', Note: '#86b0d3' };

export interface Connected {
    /** Times the true movement, before the reader chooses. */
    automatic: () => number;
    /** The largest movement in sight. */
    largest: () => number;
    /** One line that says what the picture shows. */
    caption: () => string;
    /** Points around a joint that must be in sight when it is looked at. */
    pointsOf: (decision: number) => ReturnType<typeof jointStory>['points'];
}

/** Where a cut is, about the centre. It can pass just beyond either end. */
export function cutPlace({ box }: Pick<Model, 'box'>, { axis, at }: Pick<Cut, 'axis' | 'at'>): number {
    const [low, high] = [box.min[axis], box.max[axis]];
    const air = 0.02 * (high - low) + 0.3;
    return low - air + (high - low + 2 * air) * at;
}

export function connect(model: Model, state: State, picture: Picture): Connected {
    const { doc, physicals } = model;
    const { renderer } = picture;
    const look = computed(() => (state.dark() ? DARK : LIGHT));
    const order = byDoubt(model);

    const shown = computed((): Shown => {
        const storey = state.storey();
        return storey === null ? () => true : (i) => doc.members[i]!.storey === storey;
    });
    const chosen = computed((): ReadonlySet<number> => {
        const selected = state.selected();
        return new Set(selected === null ? [] : physicals[selected]!.pieces);
    });
    const mode = computed(() => {
        const shape = state.shape();
        return shape.kind === 'mode' ? doc.modes[shape.index]! : null;
    });
    const result = computed(() => doc.results[state.result()]);
    const moved = computed(() => (result() ? mostMoved(model, result()!, shown()) : { label: null, largest: 0 }));
    const largest = computed(() => (mode() ? 1 : moved().largest));
    const automatic = computed(() => (mode() ? model.size / 25 : magnification(largest(), model.size)));

    const worstFinding = new Map<string, Severity>();
    for (const severity of ['Note', 'Warning', 'Error'] as const) {
        for (const f of doc.findings) if (f.severity === severity && f.subject) worstFinding.set(f.subject, severity);
    }

    effect(() => {
        picture.look = look();
        picture.shown = shown();
        picture.heights = model.heights(shown());
        // Beside a joint that is looked at, the feet of other columns would only be in the way.
        const active = state.tab() === 'joints' && state.joint() !== null ? doc.decisions[state.joint()!]!.source : null;
        const under = supports(model, look(), active === null ? shown() : (i) => doc.members[i]!.source === active);
        renderer?.setFill('supports', under, true);
        // A storey that hangs in the air would throw a shadow that belongs to nothing.
        picture.shadow = under.count > 0;
        picture.invalidate();
    });

    // Colour of every member, and whether it is there, faint, or striped.
    effect(() => {
        const [tab, plain, isolated] = [state.tab(), look().plain, state.isolated()];
        const active = tab === 'joints' && state.joint() !== null ? doc.decisions[state.joint()!]! : null;
        const { classes, of } = state.colouring();
        const colours = classes.map((c) => rgb(c.colour));
        const states = new Uint8Array(4 * doc.members.length);
        doc.members.forEach((m, i) => {
            let colour: Rgb = plain;
            let flags = shown()(i) ? SHOWN : 0;
            if (tab === 'overview') {
                const own = of[i]!;
                colour = colours[own]!;
                if (classes[own]!.striped) flags |= STRIPED;
                if (isolated !== null && isolated !== own) flags |= GHOST;
            } else if (active) {
                if (m.source === active.source) colour = look().own;
                else if (m.source === active.joinedTo) colour = look().other;
                else if (m.source === active.runnerUp) colour = look().runnerUp;
                else flags |= GHOST;
            } else if (tab === 'findings') {
                const severity = worstFinding.get(m.source);
                if (severity) colour = rgb(FINDING[severity]);
            }
            states.set([...colour, flags], 4 * i);
        });
        picture.setStates(states);
        // Members that only carry something else keep to the background.
        picture.quiet = tab === 'joints' || tab === 'loads' || tab === 'forces';
    });

    effect(() => {
        renderer?.single([...chosen()]);
        picture.invalidate();
    });

    effect(() => {
        const cut = state.cut();
        if (!cut) picture.cut = NO_CUT;
        else {
            const sign = cut.keep === 'low' ? 1 : -1;
            const normal: [number, number, number] = [0, 0, 0];
            normal[cut.axis] = sign;
            picture.cut = [...normal, sign * cutPlace(model, cut)];
        }
        picture.invalidate();
    });

    // How the building is bent.
    effect(() => {
        if (state.tab() === 'deflection') picture.setBend(mode() ? { kind: 'mode', mode: mode()! } : result() ? { kind: 'result', result: result()! } : null);
        else picture.setBend(null);
    });
    effect(() => {
        const on = state.tab() === 'deflection';
        picture.bend = on ? (state.magnification() ?? automatic()) : 0;
        picture.largest = on ? largest() : 0;
        picture.outline = on;
        picture.setSwing(on && mode() !== null && state.playing());
        picture.unbend();
        picture.invalidate();
    });

    const diagrams = computed(() => (result() ? forceDiagrams(model, result()!, state.force(), shown(), look()) : null));
    // Apart from the others, so that a click on a member of a large building does not have all of them built again.
    const ownDiagrams = computed(() => {
        const own = chosen();
        if (!result() || !own.size) return null;
        return forceDiagrams(model, result()!, state.force(), (i) => own.has(i) && shown()(i), look(), true, diagrams()!.largest);
    });
    const reactions = computed(() => (result() ? reactionArrows(model, result()!, shown(), look()) : null));
    const loads = computed(() => (doc.loads.length ? loadArrows(model, doc.loads[state.loadCase()]!, shown(), look()) : null));
    const marks = computed(() => {
        const isolated = state.isolated();
        const active = state.joint();
        const near = active === null ? null : doc.decisions[active]!.source;
        return jointMarks(model, order, (i) => {
            const d = doc.decisions[i]!;
            const p = model.bySource.get(d.source);
            if (p && !p.pieces.some(shown())) return false;
            // Beside the joint that is looked at, only its own member's other end stays marked.
            return (isolated === null || confidenceClass(d) === isolated) && (near === null || d.source === near);
        }, active);
    });
    const story = computed(() => (state.joint() === null ? null : jointStory(model, state.joint()!, look())));

    // One effect for each layer: a layer goes to the graphics card again only when it has changed itself.
    effect(() => {
        const d = state.tab() === 'forces' ? diagrams() : null;
        renderer?.setFill('diagrams', d?.fill ?? null);
        renderer?.setLines('diagrams', d?.lines ?? null);
        picture.invalidate();
    });
    effect(() => {
        const d = state.tab() === 'forces' ? ownDiagrams() : null;
        renderer?.setFill('own', d?.fill ?? null);
        renderer?.setLines('own', d?.lines ?? null);
        picture.invalidate();
    });
    const withReactions = computed(() => (state.tab() === 'forces' && state.reactions() ? reactions() : null));
    effect(() => {
        renderer?.setLines('reactions', withReactions()?.lines ?? null, 0.25);
        picture.below = withReactions()?.tall ?? 0;
        picture.invalidate();
    });
    effect(() => {
        renderer?.setLines('loads', state.tab() === 'loads' ? (loads()?.lines ?? null) : null);
        picture.invalidate();
    });
    effect(() => {
        const m = state.tab() === 'joints' ? marks() : null;
        renderer?.setMarks(m?.marks ?? null);
        renderer?.setLines('gaps', m?.lines ?? null, 0.35);
        picture.marks = m?.places ?? [];
        picture.invalidate();
    });
    effect(() => {
        renderer?.setLines('story', state.tab() === 'joints' ? (story()?.lines ?? null) : null, 0.6);
        picture.invalidate();
    });

    const labels = computed((): readonly Label[] => {
        switch (state.tab()) {
            case 'overview':
                return state.colourBy() === 'utilisation' ? failures(model, shown(), state.dark() ? rgb('#ff8a9b') : rgb(FAILED)) : [];
            case 'joints':
                return story()?.labels ?? [];
            case 'loads':
                return loads()?.labels ?? [];
            case 'forces':
                return [
                    ...(diagrams()?.labels ?? []).filter((l) => !chosen().has(l.piece)), ...(ownDiagrams()?.labels ?? []), ...(withReactions()?.labels ?? []),
                ];
            case 'deflection':
                return !mode() && moved().label ? [moved().label!] : [];
            case 'findings':
                return [];
        }
    });
    effect(() => {
        picture.labels = labels().toSorted((a, b) => b.weight - a.weight);
        picture.mostLabels = { overview: 30, joints: 6, loads: 14, forces: 20, deflection: 1, findings: 0 }[state.tab()];
        picture.invalidate();
    });
    effect(() => {
        // Only here: building the diagrams of a large building takes a moment, and nobody may want to see them.
        picture.grow = state.tab() === 'forces' ? heightScale(diagrams()?.largest ?? 0, model.size * 0.045) * state.forceSize() : 0;
        picture.invalidate();
    });

    effect(() => {
        const s = state.probe();
        const selected = state.selected();
        picture.probe = s === null || selected === null ? null : () => {
            const p = physicals[selected]!;
            const k = Math.max(0, p.offsets.findLastIndex((o) => o <= s));
            const piece = p.pieces[k]!;
            const at = model.point(piece, s - p.offsets[k]!);
            const move = picture.bend ? picture.moveOf(piece, s - p.offsets[k]!) : ([0, 0, 0] as const);
            return [at[0] + move[0] * picture.bend, at[1] + move[1] * picture.bend, at[2] + move[2] * picture.bend];
        };
        picture.invalidate();
    });

    const caption = computed((): string => {
        const name = result() ? model.resultName(state.result()) : '';
        switch (state.tab()) {
            case 'overview':
                return state.colourBy() === 'utilisation' ? 'Utilisation: demand over capacity. Above 1 fails.' : `Coloured by ${state.colouring().title.toLowerCase()}.`;
            case 'joints':
                if (state.joint() !== null) {
                    const d = doc.decisions[state.joint()!]!;
                    const what = isLoose(d) ? 'It is joined to nothing.'
                        : model.bySource.has(d.source) ? 'The dashed line runs from the drawn end to the node.'
                        : 'It has no piece in the analysis; the mark is at its node.';
                    return `${d.end} of ${model.labelOf(d.source)}. ${what}`;
                }
                return 'Members as long as they were drawn. A mark at each end shows how sure its joint is.';
            case 'loads':
                return doc.loads.length ? `${doc.loads[state.loadCase()]!.name}: the loads as they act on the members.` : 'No loads were given.';
            case 'forces':
                return result() ? `${name}: ${FORCE_NAMES[state.force()].name}, at most ${show(diagrams()!.largest, FORCE_NAMES[state.force()].quantity)}.` : 'No results were given.';
            case 'deflection': {
                const m = mode();
                if (m) return `${m.kind === 'Vibration' ? `${{ Building: 'The building sways', Local: 'Members vibrate' }[m.extent!] ?? 'Vibration'} at ${significant(m.value)} Hz` : `Buckling at ${significant(m.value)} times the loads`}. The size is not to scale.`;
                if (!result()) return 'No results were given.';
                const factor = state.magnification() ?? automatic();
                return `${name}: largest movement ${show(largest(), 'movement')}, drawn ${factor === 1 ? 'at true scale' : `${times(factor)} times larger`}.`;
            }
            case 'findings':
                return 'Members that a finding speaks of are coloured.';
        }
    });

    return { automatic, largest, caption, pointsOf: (i) => jointStory(model, i, look()).points };
}

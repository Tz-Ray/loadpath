// Everything the reader can choose. The page and the picture both follow from this and from the document.
import type { Model } from './data/model.ts';
import type { Force } from './data/types.ts';
import { type ColourBy, COLOURINGS, type Colouring } from './scale/colour.ts';
import { computed, signal } from './ui/signal.ts';

export const TABS = {
    overview: 'Overview',
    joints: 'Joints',
    loads: 'Loads',
    forces: 'Forces',
    deflection: 'Deflection',
    findings: 'Findings',
} as const;
export type Tab = keyof typeof TABS;

export interface Cut {
    axis: 0 | 1 | 2;
    /** Where the building is cut: 0 at its low end, 1 at its high end. */
    at: number;
    /** The side that stays. */
    keep: 'low' | 'high';
}

/** What bends the building: a result, or a mode. */
export type Shape = { kind: 'result' } | { kind: 'mode'; index: number };

export type ThemeChoice = 'auto' | 'light' | 'dark';

export function createState(model: Model) {
    const { doc, summary } = model;
    const combinations = doc.results.map((_, i) => i).filter((i) => doc.results[i]!.kind !== 'Case');
    const governing = summary.worst ? model.resultOf(model.piece(summary.worst.governing).check?.combination) : -1;
    const first = combinations.length ? model.resultOf(doc.results[combinations[0]!]!.name) : 0;
    const tab = signal<Tab>('overview');
    const colourBy = signal<ColourBy>(summary.unchecked < summary.members ? 'utilisation' : 'role');
    const state = {
        tab,
        colourBy,
        /** Class of the legend that is singled out. */
        isolated: signal<number | null>(null),
        storey: signal<string | null>(null),
        cut: signal<Cut | null>(null),
        /** Starts with the combination that governs the worst member. */
        result: signal(governing >= 0 ? governing : first),
        force: signal<Force>('my'),
        /** Times the automatic size. */
        forceSize: signal(1),
        reactions: signal(true),
        shape: signal<Shape>({ kind: 'result' }),
        /** Times the true movement, or null for the automatic choice. */
        magnification: signal<number | null>(null),
        playing: signal(true),
        loadCase: signal(0),
        /** Index of a physical member. */
        selected: signal<number | null>(null),
        /** Index of a decision. */
        joint: signal<number | null>(null),
        /** Where the reader points in a diagram of the selected member, in metres from its start. */
        probe: signal<number | null>(null),
        theme: signal<ThemeChoice>('auto'),
        dark: signal(false),
    };
    const made = new Map<ColourBy, Colouring>();
    const colouring = computed((): Colouring => {
        const by = state.tab() === 'joints' ? 'confidence' : state.colourBy();
        let c = made.get(by);
        if (!c) made.set(by, (c = COLOURINGS[by].make(model)));
        return c;
    });
    return { ...state, colouring };
}

export type State = ReturnType<typeof createState>;

// Every way to colour the members is a short list of named classes: a legend can then count them, and a click on it can
// single one out. Classes are easier to read off a shaded surface than a continuous ramp.
import type { Model } from '../data/model.ts';
import { statusOf } from '../data/model.ts';
import type { Decision } from '../data/types.ts';

export type Rgb = readonly [number, number, number];

export const rgb = (hex: string): Rgb => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16)) as unknown as Rgb;

export interface Class {
    label: string;
    colour: string;
    /** Drawn with stripes: the mark of what was not checked. */
    striped?: boolean;
    count: number;
}

export interface Colouring {
    title: string;
    /** What the counts are counts of. */
    counted: string;
    classes: Class[];
    /** Class of each piece. */
    of: Uint8Array;
}

/** Blue to yellow to orange stays in order for colour-blind eyes too; crimson is kept for what fails (see the tests). */
export const UTILISATION = [
    { upTo: 0.25, label: 'to 0.25', colour: '#4a7ab5' },
    { upTo: 0.5, label: '0.25 to 0.50', colour: '#86b0d3' },
    { upTo: 0.75, label: '0.50 to 0.75', colour: '#bcd5db' },
    { upTo: 0.9, label: '0.75 to 0.90', colour: '#efd272' },
    { upTo: 1, label: '0.90 to 1.00', colour: '#e8913f' },
] as const;
export const FAILED = '#b8123a';
export const UNCHECKED = '#a3a39c';
/** Passed all that was checked, but something was not. */
export const PARTLY = '#ccbc92';
const NEUTRAL = '#c4c6c4';

/** Confidence of a joint: the share of the allowed gap that was not needed. */
export const CONFIDENCE = [
    { from: 0.9, label: '0.9 to 1', colour: '#4a7ab5' },
    { from: 0.7, label: '0.7 to 0.9', colour: '#86b0d3' },
    { from: 0.5, label: '0.5 to 0.7', colour: '#bcd5db' },
    { from: 0.25, label: '0.25 to 0.5', colour: '#efd272' },
    { from: -Infinity, label: 'below 0.25', colour: '#e8913f' },
] as const;
export const LOOSE_CLASS = CONFIDENCE.length;

const ROLES: Record<string, string> = { Beam: '#3a7fc8', Column: '#e0773a', Brace: '#1fa78b' };
/** In an order in which neighbours can be told apart by colour-blind eyes. An eighth section and on share a grey. */
const SERIES = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2'];

export const isLoose = (d: Decision): boolean => d.rule === 'Loose';

/** Index into CONFIDENCE, or LOOSE_CLASS for an end joined to nothing: there, being sure is no comfort. */
export function confidenceClass(d: Decision): number {
    return isLoose(d) ? LOOSE_CLASS : CONFIDENCE.findIndex((c) => d.confidence >= c.from);
}

export const confidenceColour = (of: number): string => CONFIDENCE[of]?.colour ?? FAILED;

function colouring(title: string, counted: string, classes: Omit<Class, 'count'>[], of: number[]): Colouring {
    const counts = new Array<number>(classes.length).fill(0);
    for (const c of of) counts[c]!++;
    return { title, counted, classes: classes.map((c, i) => ({ ...c, count: counts[i]! })), of: Uint8Array.from(of) };
}

function byUtilisation({ doc }: Model): Colouring {
    const steps = UTILISATION.length;
    const classes = [
        ...UTILISATION.map(({ label, colour }) => ({ label, colour })),
        { label: 'Fails: above 1.00', colour: FAILED },
        { label: 'Passes but for one check', colour: PARTLY, striped: true },
        { label: 'Not checked', colour: UNCHECKED, striped: true },
        { label: 'No check needed', colour: NEUTRAL },
    ];
    return colouring('Utilisation', 'pieces', classes, doc.members.map(({ check }) => {
        const status = statusOf(check);
        if (status === 'failed') return steps;
        if (status === 'partly') return steps + 1;
        if (status === 'unchecked') return steps + 2;
        // A pass that gives no ratio cannot be put on the scale.
        if (status === 'exempt' || check?.ratio === undefined) return steps + 3;
        return UTILISATION.findIndex((u) => check.ratio! <= u.upTo);
    }));
}

function byName(title: string, names: string[], colours: (name: string, rank: number) => string | undefined): Colouring {
    const counts = new Map<string, number>();
    for (const n of names) counts.set(n, (counts.get(n) ?? 0) + 1);
    const ranked = [...counts].sort((a, b) => b[1] - a[1]).map(([name]) => name);
    const own = ranked.filter((name, i) => colours(name, i) !== undefined);
    const others = ranked.length - own.length;
    const classes = own.map((label) => ({ label, colour: colours(label, ranked.indexOf(label))! }));
    if (others) classes.push({ label: others === 1 ? '1 other' : `${others} others`, colour: NEUTRAL });
    const place = new Map(own.map((name, i) => [name, i]));
    return colouring(title, 'pieces', classes, names.map((n) => place.get(n) ?? own.length));
}

function byConfidence(model: Model): Colouring {
    const { doc } = model;
    const classes = [
        ...CONFIDENCE.map(({ label, colour }) => ({ label, colour })),
        { label: 'An end joined to nothing', colour: FAILED },
        { label: 'No decision given', colour: NEUTRAL },
    ];
    return colouring('Joint confidence, the less sure end', 'pieces', classes, doc.members.map((_, i) => {
        const ends = Object.values(model.owner[i]!.decisions).map((d) => confidenceClass(doc.decisions[d]!));
        return ends.length ? Math.max(...ends) : LOOSE_CLASS + 1;
    }));
}

export const COLOURINGS = {
    utilisation: { label: 'Utilisation', make: byUtilisation },
    role: { label: 'Role', make: ({ doc }: Model) => byName('Role', doc.members.map((m) => m.role), (name) => ROLES[name]) },
    section: {
        label: 'Section',
        make: ({ doc }: Model) => byName('Section', doc.members.map((m) => doc.sections[m.section]!.name), (_, rank) => SERIES[rank]),
    },
    confidence: { label: 'Joints', make: byConfidence },
} as const;
export type ColourBy = keyof typeof COLOURINGS;

/** Size of a movement, from none to the largest. Each theme runs away from its own background. */
export const MOVEMENT = {
    light: ['#d3dade', '#93bccf', '#4a8bb5', '#2c5293', '#2a2358'],
    dark: ['#56616b', '#3d7ea8', '#4fb0c4', '#a3dbac', '#fbf2ae'],
} as const;

// The document described in docs/viewer-data.md, format 1. SI units, Z up.
import type { Vec3 } from '../math.ts';

export type Outcome = 'Passed' | 'Failed' | 'NotChecked' | 'NotRequired';
export type Severity = 'Error' | 'Warning' | 'Note';
export type End = 'Start' | 'End';
export type YZ = readonly [number, number];

export interface Section {
    name: string;
    outline: YZ[];
    holes: YZ[][];
}

export interface Node {
    id: string;
    at: Vec3;
    /** Bits: 1 X, 2 Y, 4 Z, 8 about X, 16 about Y, 32 about Z. */
    fixed: number;
}

export interface Check {
    outcome: Outcome;
    ratio?: number;
    name: string;
    clause: string;
    equation?: string;
    combination: string;
    at: number;
    /** Everything but the force along the member was checked and passed. That force is not in the results. */
    butForAxialForce?: boolean;
    reason: string;
}

/** A piece between two nodes. A physical member may be several. */
export interface Member {
    id: string;
    source: string;
    name: string;
    role: string;
    storey?: string;
    section: number;
    material: string;
    start: number;
    end: number;
    from: Vec3;
    to: Vec3;
    axes: readonly [Vec3, Vec3, Vec3];
    releases: readonly [number, number];
    check?: Check;
}

export interface Decision {
    source: string;
    end: End;
    rule: string;
    joinedTo?: string;
    node?: number;
    gap: number;
    extension: number;
    offset: number;
    fixity: string;
    confidence: number;
    runnerUp?: string;
    runnerUpGap?: number;
    explanation: string;
}

export interface Finding {
    severity: Severity;
    code: string;
    subject?: string;
    message: string;
}

export interface LineLoad {
    member: number;
    from: number;
    to: number;
    a: Vec3;
    b: Vec3;
}

export interface LoadCase {
    name: string;
    /** Weight of all members, if it acts in this case. It is not among the other loads. */
    ownWeight?: number;
    nodes: { node: number; force: Vec3 }[];
    lines: LineLoad[];
}

export const FORCES = ['n', 'vy', 'vz', 't', 'my', 'mz'] as const;
export type Force = (typeof FORCES)[number];

export type MemberResult = { at: number[]; move: number[] } & Record<Force, number[]>;

export interface Reaction {
    node: number;
    force: Vec3;
    moment: Vec3;
}

export interface Result {
    name: string;
    kind: string;
    secondOrder: boolean;
    residual: number;
    /** In the order of the document's members; null for one that was not analysed. */
    members: (MemberResult | null)[];
    nodes: number[];
    reactions: Reaction[];
}

export interface Mode {
    kind: 'Vibration' | 'Buckling';
    /** Hertz for a vibration, a load factor for buckling. */
    value: number;
    /** What a vibration moves: the building as a whole, or single members between nodes that stay. */
    extent?: 'Building' | 'Local';
    share?: Vec3;
    combination?: string;
    members: number[][];
}

export interface Doc {
    format: 1;
    title: string;
    program: string;
    notes: string[];
    sections: Section[];
    nodes: Node[];
    members: Member[];
    decisions: Decision[];
    findings: Finding[];
    loads: LoadCase[];
    results: Result[];
    modes: Mode[];
}

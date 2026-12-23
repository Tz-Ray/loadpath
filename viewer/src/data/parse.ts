// Checks that a document has the shape of docs/viewer-data.md before anything is drawn from it, so that a mistake in the
// program that wrote it is named here, with its place, and not met later as an empty picture.
import type { Doc, Mode, Result } from './types.ts';

export class DataError extends Error {}

type Check = (value: unknown, path: string) => void;
type Fields = Record<string, Check | { optional: Check }>;

function describe(value: unknown): string {
    if (value === undefined) return 'missing';
    if (value === null) return 'null';
    if (Array.isArray(value)) return `a list of ${value.length}`;
    if (typeof value === 'object') return 'an object';
    const text = JSON.stringify(value);
    return text.length > 40 ? `${text.slice(0, 40)}…` : text;
}

function fail(path: string, wanted: string, value: unknown): never {
    throw new DataError(`${path} should be ${wanted}, but is ${describe(value)}.`);
}

const string: Check = (v, p) => void (typeof v === 'string' || fail(p, 'text', v));
const boolean: Check = (v, p) => void (typeof v === 'boolean' || fail(p, 'true or false', v));
const number: Check = (v, p) => void (Number.isFinite(v) || fail(p, 'a number', v));
const oneOf = (...allowed: string[]): Check => (v, p) => void (allowed.includes(v as string) || fail(p, `one of ${allowed.join(', ')}`, v));
const optional = (check: Check): { optional: Check } => ({ optional: check });

const index = (length: number, what: string): Check => (v, p) => {
    if (!Number.isInteger(v) || (v as number) < 0 || (v as number) >= length) fail(p, `an index into the ${length} ${what}`, v);
};

function items(value: unknown, path: string): unknown[] {
    return Array.isArray(value) ? value : fail(path, 'a list', value);
}

const list = (item: Check): Check => (v, p) => items(v, p).forEach((each, i) => item(each, `${p}[${i}]`));

/** Paths are only put together when something is wrong: a document can hold millions of numbers. */
const numbers = (count?: number): Check => (v, p) => {
    const all = items(v, p);
    if (count !== undefined && all.length !== count) fail(p, `a list of ${count} numbers`, v);
    for (let i = 0; i < all.length; i++) if (!Number.isFinite(all[i])) fail(`${p}[${i}]`, 'a number', all[i]);
};
const triples: Check = (v, p) => {
    numbers()(v, p);
    if ((v as number[]).length % 3 !== 0) fail(p, 'a list of x, y, z', v);
};
const vec3 = numbers(3);

const record = (fields: Fields): Check => {
    const entries = Object.entries(fields);
    return (v, p) => {
        if (typeof v !== 'object' || v === null || Array.isArray(v)) fail(p, 'an object', v);
        const object = v as Record<string, unknown>;
        for (const [name, check] of entries) {
            const path = p ? `${p}.${name}` : name;
            if (typeof check === 'function') check(object[name], path);
            else if (object[name] === null) delete object[name];
            else if (object[name] !== undefined) check.optional(object[name], path);
        }
    };
};

const outline = list(numbers(2));

function checkResult(result: Result, path: string, members: number, nodes: number): void {
    if (result.members.length !== members) fail(`${path}.members`, `a list with one entry for each of the ${members} members`, result.members);
    numbers(3 * nodes)(result.nodes, `${path}.nodes`);
    result.members.forEach((member, i) => {
        if (member === null) return;
        const count = member.at.length;
        for (const [name, values] of Object.entries(member)) {
            const wanted = name === 'move' ? 3 * count : count;
            if (Array.isArray(values) && values.length !== wanted) fail(`${path}.members[${i}].${name}`, `a list of ${wanted} numbers`, values);
        }
        // Stations are searched by halving, so they must be in order.
        for (let k = 1; k < count; k++) {
            if (member.at[k]! < member.at[k - 1]!) fail(`${path}.members[${i}].at[${k}]`, 'no less than the station before it', member.at[k]);
        }
    });
}

/** The document in `text`, or a DataError that says what is wrong with it and where. */
export function parse(text: string): Doc {
    let raw: unknown;
    try {
        raw = JSON.parse(text);
    } catch (e) {
        throw new DataError(`The data is not valid JSON: ${(e as Error).message}`);
    }
    if (typeof raw === 'string') throw new DataError('This is the empty viewer. The program loadpath fills it with a building.');
    if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) fail('The data', 'an object', raw);
    const format = (raw as { format?: unknown }).format;
    if (format !== 1) throw new DataError(`This page reads format 1, but the data is in format ${describe(format)}. Use the page that came with the program.`);

    const count = (name: string): number => items((raw as Record<string, unknown>)[name], name).length;
    const [nodeCount, memberCount] = [count('nodes'), count('members')];
    const node = index(nodeCount, 'nodes');
    const member = index(memberCount, 'members');
    const forces = Object.fromEntries(['at', 'n', 'vy', 'vz', 't', 'my', 'mz'].map((name) => [name, numbers()]));
    const memberResult = record({ ...forces, move: triples });

    record({
        title: string,
        program: string,
        notes: list(string),
        sections: list(record({ name: string, outline, holes: list(outline) })),
        nodes: list(record({ id: string, at: vec3, fixed: number })),
        members: list(
            record({
                id: string, source: string, name: string, role: string, storey: optional(string),
                section: index(count('sections'), 'sections'), material: string, start: node, end: node, from: vec3, to: vec3,
                axes: (v, p) => {
                    list(vec3)(v, p);
                    if ((v as unknown[]).length !== 3) fail(p, 'the three axes', v);
                },
                releases: numbers(2),
                check: optional(
                    record({
                        outcome: oneOf('Passed', 'Failed', 'NotChecked', 'NotRequired'), ratio: optional(number), name: string, clause: string,
                        equation: optional(string), combination: string, at: number, butForAxialForce: optional(boolean), reason: string,
                    }),
                ),
            }),
        ),
        decisions: list(
            record({
                source: string, end: oneOf('Start', 'End'), rule: string, joinedTo: optional(string), node: optional(node), gap: number,
                extension: number, offset: number, fixity: string, confidence: number, runnerUp: optional(string),
                runnerUpGap: optional(number), explanation: string,
            }),
        ),
        findings: list(record({ severity: oneOf('Error', 'Warning', 'Note'), code: string, subject: optional(string), message: string })),
        loads: list(
            record({
                name: string, ownWeight: optional(number),
                nodes: list(record({ node, force: vec3 })),
                lines: list(record({ member, from: number, to: number, a: vec3, b: vec3 })),
            }),
        ),
        results: list(
            record({
                name: string, kind: string, secondOrder: boolean, residual: number,
                members: list((v, p) => v === null || memberResult(v, p)),
                nodes: numbers(), reactions: list(record({ node, force: vec3, moment: vec3 })),
            }),
        ),
        modes: list(
            record({
                kind: oneOf('Vibration', 'Buckling'), value: number, extent: optional(oneOf('Building', 'Local')), share: optional(vec3), combination: optional(string),
                members: list(triples),
            }),
        ),
    })(raw, '');

    const doc = raw as Doc;
    doc.results.forEach((result, i) => checkResult(result, `results[${i}]`, memberCount, nodeCount));
    doc.modes.forEach((mode: Mode, i) => {
        if (mode.members.length !== memberCount) fail(`modes[${i}].members`, `a list with one entry for each of the ${memberCount} members`, mode.members);
    });
    return doc;
}

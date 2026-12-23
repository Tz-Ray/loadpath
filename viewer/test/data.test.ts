import assert from 'node:assert/strict';
import { test } from 'node:test';
import { frame, sizesFor } from '../sample/frame.mjs';
import { brief, hull, Model, statusOf, type Summary } from '../src/data/model.ts';
import { DataError, parse } from '../src/data/parse.ts';
import type { Check, Doc, Finding, Mode } from '../src/data/types.ts';
import { add, distance, length, median, scale, sub } from '../src/math.ts';
import { gapOf } from '../src/scene/gap.ts';
import { balance, byDoubt, forceDiagrams, jointStory, nearestOn, reactionArrows, reactionSum, supports, total } from '../src/scene/layers.ts';
import { LIGHT } from '../src/scene/look.ts';
import { createState } from '../src/state.ts';
import { alike } from '../src/ui/findings.ts';
import { outcome } from '../src/ui/overview.ts';
import { modeName } from '../src/ui/results.ts';

const text = JSON.stringify(frame({ baysX: 3, baysY: 2, storeys: 3 }));
const sample = (): Doc => JSON.parse(text) as Doc;
const near = (a: number, b: number, tolerance = 1e-6): void => assert.ok(Math.abs(a - b) <= tolerance, `${a} is not ${b}`);
/** The message about a sample in which something has been spoilt. */
function complaint(spoil: (doc: Doc & Record<string, unknown>) => void): string {
    const doc = sample() as Doc & Record<string, unknown>;
    spoil(doc);
    try {
        parse(JSON.stringify(doc));
    } catch (e) {
        assert.ok(e instanceof DataError, String(e));
        return e.message;
    }
    return 'accepted';
}

test('the sample follows the format', () => {
    const doc = parse(text);
    assert.match(doc.title, /made-up/);
    assert.equal(doc.members.length, sample().members.length);
});

test('a mistake is named with its place', () => {
    assert.equal(complaint((d) => delete (d.members[3] as Partial<Doc['members'][0]>).axes), 'members[3].axes should be a list, but is missing.');
    assert.equal(complaint((d) => (d.members[0]!.section = 99)), 'members[0].section should be an index into the 7 sections, but is 99.');
    assert.match(complaint((d) => (d.nodes[2]!.at = [1, 2] as never)), /^nodes\[2\]\.at should be a list of 3 numbers, but is a list of 2/);
    assert.match(complaint((d) => (d.members[0]!.check!.outcome = 'Fine' as never)), /members\[0\]\.check\.outcome should be one of Passed, Failed, NotChecked, NotRequired, but is "Fine"/);
    assert.match(complaint((d) => d.results[1]!.members.pop()), /^results\[1\]\.members should be a list with one entry for each/);
    assert.match(complaint((d) => d.results[0]!.members[4]!.my.pop()), /^results\[0\]\.members\[4\]\.my should be a list of \d+ numbers/);
    assert.match(complaint((d) => (d.results[0]!.members[4]!.at[2] = -1)), /^results\[0\]\.members\[4\]\.at\[2\] should be no less than the station before it/);
    assert.match(complaint((d) => (d.results[0]!.members[0]!.move[5] = null as never)), /^results\[0\]\.members\[0\]\.move\[5\] should be a number, but is null/);
    assert.match(complaint((d) => (d.modes[0]!.members = [])), /^modes\[0\]\.members should be/);
    assert.match(complaint((d) => (d.loads as unknown as string) = 'none' as never), /^loads should be a list, but is "none"/);
    assert.match(complaint((d) => (d.format = 2 as never)), /reads format 1, but the data is in format 2/);
});

test('what may be missing may be missing, or null', () => {
    assert.equal(complaint((d) => {
        delete d.members[0]!.check;
        delete d.members[1]!.storey;
        d.decisions[0]!.joinedTo = null as never;
        d.findings[0]!.subject = null as never;
        d.loads = [];
        d.results = [];
        d.modes = [];
    }), 'accepted');
});

test('an empty viewer and broken text say so', () => {
    assert.throws(() => parse('"LOADPATH_DATA"'), /empty viewer/);
    assert.throws(() => parse('{"format": 1'), /not valid JSON/);
    assert.throws(() => parse('[]'), /should be an object/);
});

test('an empty building is a building', () => {
    const doc = parse(JSON.stringify({ format: 1, title: '', program: '', notes: [], sections: [], nodes: [], members: [], decisions: [], findings: [], loads: [], results: [], modes: [] }));
    const model = new Model(doc);
    assert.deepEqual([model.summary.members, model.summary.worst, model.storeys.length], [0, null, 0]);
});

test('not checked is never passed', () => {
    const check = (outcome: string, ratio?: number): Check => ({ outcome, ratio, name: '', clause: '', combination: '', at: 0, reason: '' }) as Check;
    assert.equal(statusOf(undefined), 'unchecked');
    assert.equal(statusOf(check('NotChecked', 0.4)), 'unchecked');
    assert.equal(statusOf(check('NotRequired')), 'exempt');
    // A force that a rigid floor hides is told apart from checks that are missing for other reasons, but it is no pass.
    assert.equal(statusOf({ ...check('NotChecked', 0.4), butForAxialForce: true }), 'partly');
    assert.equal(statusOf({ ...check('NotChecked'), butForAxialForce: true }), 'unchecked');
    assert.equal(statusOf({ ...check('NotChecked', 1.2), butForAxialForce: true }), 'failed');
    assert.equal(statusOf(check('Passed', 1)), 'passed');
    assert.equal(statusOf(check('Failed')), 'failed');
    // Whatever the outcome says, more than the capacity is a failure.
    assert.equal(statusOf(check('Passed', 1.01)), 'failed');
});

test('the headline never claims more than was checked', () => {
    const say = (numbers: Partial<Summary>): string => outcome({ members: 10, pieces: 12, failed: 0, unchecked: 0, partly: 0, worst: null, ...numbers });
    assert.equal(say({}), 'Every member passes.');
    assert.equal(say({ failed: 1, partly: 3 }), '1 member fails a check.');
    assert.equal(say({ unchecked: 4 }), 'The 6 members that were checked pass. 4 were not checked.');
    assert.equal(say({ partly: 3 }), 'No check fails, but some are open.');
    assert.equal(say({ partly: 3, unchecked: 1 }), 'No check fails, but some are open. 1 was not checked.');
});

test('modes are named after what moves', () => {
    const mode = (kind: Mode['kind'], extent?: Mode['extent']): Mode => ({ kind, ...(extent && { extent }), value: 1, members: [] });
    const modes = [mode('Vibration', 'Building'), mode('Vibration', 'Local'), mode('Vibration'), mode('Vibration', 'Local'), mode('Buckling')];
    assert.deepEqual(modes.map((m) => modeName(m, modes)), ['Sway of the building', 'Vibration of members 1', 'Vibration 1', 'Vibration of members 2', 'Buckling 1']);
});

test('pieces of a member are gathered in order, whatever their order in the document', () => {
    const doc = sample();
    const girder = doc.members.find((m) => m.name.startsWith('Girder'))!.source;
    const forwards = new Model(doc).bySource.get(girder)!;
    assert.equal(forwards.pieces.length, 3);
    near(forwards.length, 6.5);
    // Swap the first two pieces.
    const other = sample();
    const [a, b] = [forwards.pieces[0]!, forwards.pieces[1]!];
    [other.members[a], other.members[b]] = [other.members[b]!, other.members[a]!];
    const swapped = new Model(other).bySource.get(girder)!;
    assert.deepEqual(swapped.pieces, [b, a, forwards.pieces[2]]);
    assert.deepEqual(swapped.offsets.map((o) => Math.round(o * 1e3)), forwards.offsets.map((o) => Math.round(o * 1e3)));
});

test('one failed piece fails the member, one without a check leaves it unchecked', () => {
    const doc = sample();
    const pieces = doc.members.flatMap((m, i) => (m.source === doc.members.find((k) => k.name.startsWith('Girder'))!.source ? [i] : []));
    const status = (): unknown => {
        const { status: s, governing, ratio } = new Model(doc).bySource.get(doc.members[pieces[0]!]!.source)!;
        return [s, governing, ratio];
    };
    pieces.forEach((i, k) => Object.assign(doc.members[i]!.check!, { outcome: 'Passed', ratio: 0.5 + 0.1 * k }));
    assert.deepEqual(status(), ['passed', pieces[2], 0.7]);
    delete doc.members[pieces[0]!]!.check;
    assert.deepEqual(status(), ['unchecked', pieces[2], 0.7]);
    Object.assign(doc.members[pieces[1]!]!.check!, { outcome: 'Failed', ratio: 0.6 });
    assert.deepEqual(status(), ['failed', pieces[1], 0.7]);
});

test('members are shown as long as they were drawn, and the gap lies between the drawn end and the node', () => {
    const model = new Model(sample());
    const { decisions } = model.doc;
    for (const d of decisions.filter((x) => x.rule === 'Frames' && x.extension > 0)) {
        const place = model.placeOf(d)!;
        near(distance(place.drawn, place.level), d.extension, 1e-5);
        near(distance(place.level, place.node), d.offset, 1e-5);
        near(length(sub(add(place.drawn, [0, 1, 2].map((i) => place.outward[i]! * d.extension) as never), place.level)), 0, 1e-5);
    }
    const i = decisions.findIndex((d) => d.gap > 0.05);
    assert.ok(jointStory(model, i, LIGHT).labels.some((l) => l.text.startsWith('gap ')));
});

/** Two members in the X-Z plane, joined to each other: a post along Z and a beam along X, with sections of 0.2 by 0.4. */
function pair(beamFrom: number, postTop: number, gap: number): Model {
    const outline = [[-0.1, -0.2], [0.1, -0.2], [0.1, 0.2], [-0.1, 0.2]];
    const piece = (source: string, from: number[], to: number[], axes: number[][]): object => ({
        id: `${source}/1`, source, name: source, role: 'Beam', section: 0, material: '', start: 0, end: 1, from, to, axes, releases: [0, 0],
    });
    const joint = (source: string, end: string, joinedTo: string): object => ({
        source, end, rule: 'Frames', joinedTo, node: 0, gap, extension: 0, offset: 0, fixity: 'Pinned', confidence: 1, explanation: '',
    });
    return new Model(parse(JSON.stringify({
        format: 1, title: '', program: '', notes: [], sections: [{ name: '', outline, holes: [] }], findings: [], loads: [], results: [], modes: [],
        nodes: [{ id: '0', at: [0, 0, 3], fixed: 0 }, { id: '1', at: [6, 0, 3], fixed: 0 }],
        members: [
            piece('beam', [beamFrom, 0, 3], [6, 0, 3], [[1, 0, 0], [0, 1, 0], [0, 0, 1]]),
            piece('post', [0, 0, 0], [0, 0, postTop], [[0, 0, 1], [0, 1, 0], [-1, 0, 0]]),
        ],
        decisions: [joint('beam', 'Start', 'post'), joint('post', 'End', 'beam')],
    })));
}

test('a gap is drawn where it was measured: ahead of a beam that is too short, behind the end of one that is too long', () => {
    // The post is 0.4 wide along the beam: its face is at x = 0.2.
    for (const [from, to, gap] of [[0.35, 0.2, 0.15], [-0.35, -0.2, 0.15]] as const) {
        const model = pair(from, 5, gap);
        // The same place for both: the post says that the beam comes to it.
        for (const d of model.doc.decisions) {
            const g = gapOf(model, d)!;
            near(distance(g.from, model.local([from, 0, 3])), 0);
            near(distance(g.to, model.local([to, 0, 3])), 0, 1e-5);
        }
    }
});

test('a gap under a beam lies along the post, whichever of the two is asked', () => {
    // The underside of the beam is at 2.8. The post stands within its length, and ends at 2.65.
    const model = pair(-1, 2.65, 0.15);
    for (const d of model.doc.decisions) {
        const g = gapOf(model, d)!;
        near(distance(g.from, model.local([0, 0, 2.65])), 0);
        near(distance(g.to, model.local([0, 0, 2.8])), 0, 1e-5);
    }
});

test('a gap that is at no end is not drawn at a wrong place, but its size is told', () => {
    const model = pair(0.35, 5, 0.31);
    assert.equal(gapOf(model, model.doc.decisions[0]!), null);
    assert.ok(jointStory(model, 0, LIGHT).labels.some((l) => l.text.startsWith('gap 310')));
});

test('every gap of the sample is found at the end that its explanation names', () => {
    const model = new Model(sample());
    let count = 0;
    for (const d of model.doc.decisions.filter((x) => x.gap > 5e-4)) {
        const g = gapOf(model, d);
        assert.ok(g, `${model.labelOf(d.source)} ${d.end}`);
        assert.equal(distance(g.from, model.placeOf(d)!.drawn) < 1e-6, d.explanation.startsWith('Its axis'), d.explanation);
        count++;
    }
    assert.ok(count > 100);
});

test('a runner-up is named where it comes nearest', () => {
    const model = new Model(sample());
    const beam = model.physicals.find((p) => p.pieces.length > 1)!;
    const beside = add(model.point(beam.pieces[1]!, 0.4), scale(model.piece(beam.pieces[1]!).axes[1], 2));
    near(distance(nearestOn(model, beam.source, beside)!, model.point(beam.pieces[1]!, 0.4)), 0);
    near(distance(nearestOn(model, beam.source, model.point(beam.pieces[0]!, -9))!, model.point(beam.pieces[0]!, 0)), 0);
    assert.equal(nearestOn(model, 'unknown', beside), null);
});

test('with one storey shown nothing hangs in the air', () => {
    const model = new Model(sample());
    const only = (storey: string) => (i: number): boolean => model.piece(i).storey === storey;
    const count = (storey: string): number => reactionArrows(model, model.doc.results[0]!, only(storey), LIGHT).labels.length;
    assert.ok(count('Ground') > 0);
    assert.equal(count('Roof'), 0);
    assert.ok(supports(model, LIGHT, only('Ground')).count > 0);
    assert.equal(supports(model, LIGHT, only('Roof')).count, 0);
});

test('coordinates far from the origin are brought to it', () => {
    const doc = sample();
    const far = [512_345.678, 5_412_345.678, 210] as const;
    for (const n of doc.nodes) n.at = add(n.at, far);
    for (const m of doc.members) [m.from, m.to] = [add(m.from, far), add(m.to, far)];
    const [here, there] = [new Model(sample()), new Model(doc)];
    assert.ok(length(there.box.max) < 100);
    near(distance(there.point(5, 1), here.point(5, 1)), 0, 1e-6);
});

test('the least sure joints come first', () => {
    const { doc } = new Model(sample());
    const order = byDoubt(new Model(doc));
    assert.equal(order.length, doc.decisions.length);
    assert.equal(doc.decisions[order[0]!]!.rule, 'Loose');
    const joined = order.map((i) => doc.decisions[i]!).filter((d) => d.rule !== 'Loose');
    joined.slice(1).forEach((d, k) => assert.ok(d.confidence >= joined[k]!.confidence));
});

test('an end joined to nothing comes first even if the program is sure of it', () => {
    const doc = sample();
    const last = doc.decisions.length - 1;
    Object.assign(doc.decisions[last]!, { rule: 'Loose', confidence: 1, joinedTo: undefined });
    const order = byDoubt(new Model(doc));
    const loose = doc.decisions.filter((d) => d.rule === 'Loose').length;
    assert.ok(order.indexOf(last) < loose);
});

test('storeys are in order, and heights are those of beams that can be seen', () => {
    const model = new Model(sample());
    assert.deepEqual(model.storeys, ['Ground', 'Level 2', 'Level 3', 'Roof']);
    const all = model.heights(() => true);
    // The feet of the columns, and three floors of beams.
    assert.equal(all.length, 4);
    near(all[0]!.level + model.centre[2], 0, 1e-6);
    all.slice(1).forEach((h, i) => assert.ok(h.level - all[i]!.level > 2.5));
    assert.ok(all.every((h) => h.corners.length >= 4));
    // Each is the height of some beam, not of a floor that the data does not have.
    const beams = model.doc.members.filter((m) => Math.abs(m.axes[0][2]) < 0.05).map((m) => m.from[2] - model.centre[2]);
    for (const h of all.slice(1)) assert.ok(beams.some((z) => Math.abs(z - h.level) < 1e-9));
    const one = model.heights((i) => model.piece(i).storey === 'Level 2');
    assert.ok(one.length >= 1 && one.length <= 2);
    assert.deepEqual(model.heights(() => false), []);
});

test('a median by weight follows the steel, not the number of members', () => {
    const at = (value: number, weight: number): { value: number; weight: number } => ({ value, weight });
    assert.equal(median([...Array.from({ length: 10 }, () => at(9, 3)), ...Array.from({ length: 6 }, () => at(12.4, 8))]), 12.4);
    assert.equal(median([at(1, 1), at(2, 1), at(3, 1)]), 2);
    assert.equal(median([at(5, 0)]), 5);
    assert.equal(median([]), 0);
});

test('long names are shortened to what tells members apart', () => {
    assert.equal(brief('M_W-Wide Flange:W460X60:W460X60:209372'), 'W460X60 209372');
    assert.equal(brief('Beam B12'), 'Beam B12');
    assert.equal(brief('Axis A:1'), 'Axis A:1');
    assert.equal(brief('a:b:c'), 'a:b:c');
    assert.equal(brief(''), '');
});

test('the outline of a plan', () => {
    assert.equal(hull([[0, 0], [1, 0], [1, 1], [0, 1], [0.5, 0.5], [0.5, 0]]).length, 4);
    assert.deepEqual(hull([[2, 3], [2, 3]]), [[2, 3]]);
});

test('in the sample every load case is in balance with its reactions', () => {
    const { doc, lengths } = new Model(sample());
    for (const load of doc.loads) {
        const applied = total(load, lengths);
        assert.ok(length(applied) > 0);
        near(length(add(applied, reactionSum(doc.results.find((r) => r.name === load.name)!))) / length(applied), 0, 1e-5);
    }
});

test('a check leads to the second-order result where there are two of one name', () => {
    const doc = sample();
    const [first] = doc.results.filter((r) => r.kind === 'Combination');
    const name = first!.name;
    first!.secondOrder = false;
    doc.results.push({ ...first!, secondOrder: true });
    const model = new Model(doc);
    const [a, b] = [doc.results.indexOf(first!), doc.results.length - 1];
    assert.equal(model.resultOf(name), b);
    assert.deepEqual([model.resultName(a), model.resultName(b)], [`${name}, first order`, `${name}, second order`]);
    assert.equal(model.resultName(0), doc.results[0]!.name);
    assert.equal(model.resultOf('something else'), -1);
    assert.equal(model.resultOf(undefined), -1);
    for (const m of doc.members) if (m.check) m.check.combination = name;
    assert.equal(createState(new Model(doc)).result(), b);
});

test('a member gets one number on each side, however many pieces it has', () => {
    const model = new Model(sample());
    const { labels } = forceDiagrams(model, model.doc.results.at(-1)!, 'my', () => true, LIGHT);
    const [girder] = model.physicals.filter((p) => p.pieces.length > 1 && labels.some((l) => p.pieces.includes(l.piece)));
    const own = labels.filter((l) => girder!.pieces.includes(l.piece));
    assert.ok(own.length >= 1 && own.length <= 2, String(own.length));
    assert.equal(new Set(own.map((l) => l.text[0] === '−')).size, own.length);
});

test('a difference between loads and reactions is explained, not called a mistake', () => {
    assert.match(balance([0, 0, -1000e3], [0, 0, 1000.2e3]), /balance/);
    // Data that does not give the members' own weight.
    assert.match(balance([0, 0, -8448.6e3], [0, 0, 17403.9e3]), /carry 8,955\u00a0kN more .* own weight/);
    assert.match(balance([10e3, 0, 0], [-4e3, 0, 0]), /differ by 6.00\u00a0kN/);
    assert.match(balance([0, 0, 0], [0, 0, 0]), /balance/);
    assert.deepEqual(total({ name: 'D', ownWeight: 70, nodes: [{ node: 0, force: [1, 0, -30] }], lines: [] }, []), [1, 0, -100]);
});

test('the sample can be made as large as asked', () => {
    const doc = frame({ ...sizesFor(900), light: true });
    assert.ok(doc.members.length >= 900 && doc.members.length < 2500, String(doc.members.length));
    parse(JSON.stringify(doc));
});

test('findings that say the same are put together, and none is lost', () => {
    const one = (subject: string, message: string, severity: Finding['severity'] = 'Warning'): Finding => ({ severity, code: 'c', subject, message });
    const given = [one('a', 'same'), one('b', 'other'), one('c', 'same'), one('d', 'same', 'Note')];
    const together = alike(given);
    assert.deepEqual(together.map((g) => g.map((f) => f.subject)), [['a', 'c'], ['b'], ['d']]);
    assert.equal(together.flat().length, given.length);
});

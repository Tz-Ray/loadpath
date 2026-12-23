// Writes a page with the made-up sample building in it, ready to be opened.
//
//   npm run build && npm run sample                       sample/out/sample.html
//   npm run sample -- --members 5000                      at least so many pieces, with fewer results
//   npm run sample -- --bays 6x4 --storeys 8 --seed 3     any size
//   npm run sample -- --json                              the document alone, sample/out/sample.json
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { parseArgs } from 'node:util';
import { fileURLToPath } from 'node:url';
import { frame, sizesFor } from './frame.mjs';

const { values } = parseArgs({
    options: { members: { type: 'string' }, bays: { type: 'string' }, storeys: { type: 'string' }, seed: { type: 'string' }, out: { type: 'string' }, json: { type: 'boolean' } },
});
const [baysX, baysY] = (values.bays ?? '4x3').split('x').map(Number);
const size = values.members ? { ...sizesFor(Number(values.members)), light: true } : { baysX, baysY, storeys: Number(values.storeys ?? 5) };
const doc = frame({ ...size, seed: Number(values.seed ?? 11) });

const here = (path) => fileURLToPath(new URL(path, import.meta.url));
const out = values.out ?? here(`out/sample${values.members ? `-${values.members}` : ''}.${values.json ? 'json' : 'html'}`);
if (!values.out) await mkdir(here('out'), { recursive: true });

/** As the program does it: nothing in the data can end the script it stands in. */
const data = JSON.stringify(doc).replaceAll('<', '\\u003c');
if (values.json) await writeFile(out, data);
else await writeFile(out, (await readFile(here('../dist/index.html'), 'utf8')).replace('"LOADPATH_DATA"', () => data));

const outcomes = Object.entries(Object.groupBy(doc.members, (m) => m.check.outcome)).map(([k, v]) => `${v.length} ${k}`).join(', ');
console.log(`${out}\n${doc.members.length} pieces (${outcomes}), ${doc.results.length} results, ${(data.length / 1e6).toFixed(1)} MB of data`);

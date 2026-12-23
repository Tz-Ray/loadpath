// Takes pictures of the page, to be looked at by a person.
//
//   npm run build && npm run sample && npm run shots -- [name ...]      sample/out/shots/*.png
//   PAGE=file:///... SHOTS=folder npm run shots -- [name ...]           of another page, to another folder
import { mkdir, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { launch } from './browser.mjs';

const at = (path) => fileURLToPath(new URL(path, import.meta.url));
const folder = process.env.SHOTS ?? at('../sample/out/shots');
const page = process.env.PAGE ?? new URL('../sample/out/sample.html', import.meta.url).href;
// Without the flights: each picture takes seconds without a graphics card.
const calm = { 'prefers-reduced-motion': 'reduce' };
const desktop = { media: calm };
const night = { media: { ...calm, 'prefers-color-scheme': 'dark' } };
const phone = { width: 390, height: 800, scale: 2, mobile: true, media: calm };

const s = 'loadpath.state', m = 'loadpath.model';
const tab = (name) => `document.getElementById('tab-${name}').click()`;
const pick = (label) => `${s}.selected.set(${m}.physicals.find((p) => p.label === '${label}').index)`;
const SHOTS = {
    overview: [desktop, ''],
    'overview-dark': [night, ''],
    member: [desktop, `loadpath.model.summary.worst && document.querySelector('.facts .link').click()`],
    'member-dark': [night, `document.querySelector('.facts .link').click()`],
    role: [desktop, `${s}.colourBy.set('role'); loadpath.picture.turn('front')`],
    section: [desktop, `${s}.colourBy.set('section'); ${s}.isolated.set(0)`],
    joints: [desktop, tab('joints')],
    'joints-dark': [night, tab('joints')],
    joint: [desktop, `${tab('joints')}; document.querySelectorAll('[data-joint]')[1].click()`],
    'joint-loose': [desktop, `${tab('joints')}; document.querySelectorAll('[data-joint]')[0].click()`],
    'joint-dark': [night, `${tab('joints')}; document.querySelectorAll('[data-joint]')[3].click()`],
    loads: [desktop, tab('loads')],
    wind: [desktop, `${tab('loads')}; ${s}.loadCase.set(2)`],
    forces: [desktop, tab('forces')],
    'forces-front': [desktop, `${tab('forces')}; loadpath.picture.turn('right')`],
    'forces-n': [night, `${tab('forces')}; ${s}.force.set('n')`],
    deflection: [desktop, tab('deflection')],
    'deflection-dark': [night, tab('deflection')],
    mode: [desktop, `${tab('deflection')}; ${s}.shape.set({ kind: 'mode', index: 2 }); ${s}.playing.set(false)`],
    buckling: [desktop, `${tab('deflection')}; ${s}.shape.set({ kind: 'mode', index: 4 }); ${s}.playing.set(false); loadpath.picture.turn('front')`],
    findings: [desktop, tab('findings')],
    storey: [desktop, `${s}.storey.set('Level 5'); loadpath.picture.fit()`],
    plan: [desktop, `${s}.storey.set('Level 5'); ${s}.colourBy.set('role'); loadpath.picture.turn('plan')`],
    cut: [desktop, `${s}.cut.set({ axis: 1, at: 0.45, keep: 'high' })`],
    phone: [phone, ''],
    'phone-member': [phone, `document.querySelector('.facts .link').click()`],
    'phone-joints': [phone, tab('joints')],
    'phone-forces': [{ ...phone, ...night }, tab('forces')],
};

const wanted = process.argv.slice(2);
await mkdir(folder, { recursive: true });
const browser = await launch();
try {
    for (const [name, [options, script]] of Object.entries(SHOTS)) {
        if (wanted.length && !wanted.includes(name)) continue;
        const p = await browser.open(page, options);
        await p.still();
        if (script) await p.evaluate(`void (() => { ${script} })()`);
        await p.still();
        await writeFile(`${folder}/${name}.png`, await p.screenshot());
        console.log(name, p.problems.length ? p.problems : '');
        await p.close();
    }
} finally {
    await browser.close();
}

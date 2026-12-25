// Uses the built page as a reader would, in a headless Chromium.
//
//   npm run build && npm run smoke -- [words of the names of the tests to run]
//
// CHROME names another browser, SMOKE_TIMEOUT how long to wait for one thing, in milliseconds.
import assert from 'node:assert/strict';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { frame } from '../sample/frame.mjs';
import { launch } from './browser.mjs';

const PLACE = '"LOADPATH_DATA"';
const empty = await readFile(new URL('../dist/index.html', import.meta.url), 'utf8');
const folder = await mkdtemp(join(tmpdir(), 'loadpath-smoke-'));
const escape = (text) => text.replaceAll('<', '\\u003c');

async function write(name, text) {
    const file = join(folder, `${name}.html`);
    await writeFile(file, empty.replace(PLACE, () => escape(text)));
    return pathToFileURL(file).href;
}

const doc = frame({ baysX: 3, baysY: 2, storeys: 3 });
const sample = await write('sample', JSON.stringify(doc));

const calm = { media: { 'prefers-reduced-motion': 'reduce' } };
const phone = { width: 390, height: 800, scale: 2, mobile: true, ...calm };
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const browser = await launch();
/** Opens a page, waits until it rests, and afterwards makes sure that nothing went wrong and nothing was fetched. */
async function using(options, use, url = sample) {
    const page = await browser.open(url, options);
    try {
        await page.still();
        await use(page);
        assert.deepEqual(page.problems, []);
        assert.deepEqual(page.requests, [url], 'the page fetched something');
    } finally {
        await page.close();
    }
}

const text = (page, selector) => page.evaluate(`document.querySelector(${JSON.stringify(selector)})?.innerText ?? null`);
const press = async (page, selector) => {
    await page.evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
    await page.still();
};
const pose = (page) => page.evaluate('loadpath.picture.pose');
const selected = (page) => page.evaluate('loadpath.state.selected()');
/** A member that can be seen, with its place in the window. */
const visible = (page) => page.evaluate(`(() => {
    const { picture, model } = loadpath;
    const box = picture.canvas.getBoundingClientRect();
    for (let i = 0; i < model.doc.members.length; i++) {
        const at = picture.placeOf(i);
        if (!at || at.y < 90 || at.x < 20) continue;
        const { piece, mark } = picture.under(at.x, at.y);
        const top = document.elementFromPoint(at.x + box.left, at.y + box.top);
        if (piece === i && mark === null && top === picture.canvas) return { x: at.x + box.left, y: at.y + box.top, index: model.owner[i].index, label: model.owner[i].label };
    }
})()`);
/** How many different colours the picture has. Read in the same frame in which it is drawn: later it is gone. */
const colours = (page) => page.evaluate(`(async () => {
    const { canvas } = loadpath.picture;
    loadpath.picture.invalidate();
    await new Promise((resolve) => requestAnimationFrame(resolve));
    const small = Object.assign(document.createElement('canvas'), { width: 200, height: 150 }).getContext('2d');
    small.drawImage(canvas, 0, 0, 200, 150);
    const seen = new Set(new Uint32Array(small.getImageData(0, 0, 200, 150).data.buffer));
    return seen.size;
})()`);

const TESTS = {
    'the built page has one place for the data, is small, and names no other file': async () => {
        assert.equal(empty.split('LOADPATH_DATA').length, 2);
        assert.ok(empty.includes(`<script type="application/json" id="data">${PLACE}</script>`));
        assert.ok(empty.length < 150_000, `${empty.length} bytes`);
        assert.doesNotMatch(empty, /<link|<script[^>]+src=|@import|url\(/);
        const addresses = new Set(empty.match(/https?:\/\/[^"'`\s)]+/g));
        assert.deepEqual([...addresses], ['http://www.w3.org/2000/svg']);
    },

    'it draws the building, and then rests': () => using(calm, async (page) => {
        assert.match(await page.evaluate('document.title'), /made-up/);
        assert.ok(await colours(page) > 200, 'the picture is nearly empty');
        await page.still();
        const before = await page.evaluate('loadpath.picture.drawn');
        await sleep(1500);
        assert.equal(await page.evaluate('loadpath.picture.drawn'), before, 'it draws although nothing moves');
    }),

    'a click selects a member, a click beside the building lets go': () => using(calm, async (page) => {
        const at = await visible(page);
        await page.mouse('mouseMoved', at.x, at.y, { button: 'none' });
        await page.until('the name beside the pointer', `document.querySelector('.tip b')?.textContent === ${JSON.stringify(at.label)}`);
        await page.click(at.x, at.y);
        await page.until('the member', `loadpath.state.selected() === ${at.index}`);
        assert.equal(await text(page, '.detail h2'), at.label);
        assert.match(await text(page, '.detail'), /How its ends were joined/);
        assert.ok(await page.evaluate(`document.querySelectorAll('.detail figure').length`) >= 4);
        await page.still();
        await page.click(330, 880);
        await page.until('letting go', 'loadpath.state.selected() === null');
        assert.equal(await page.evaluate(`document.querySelector('.detail').hidden`), true);
    }),

    'mouse and keys move the picture': () => using(calm, async (page) => {
        const start = await pose(page);
        await page.mouse('mousePressed', 900, 500, { buttons: 1 });
        await page.mouse('mouseMoved', 960, 520, { buttons: 1 });
        await page.mouse('mouseMoved', 1000, 530, { buttons: 1 });
        await page.mouse('mouseReleased', 1000, 530);
        await page.still();
        const turned = await pose(page);
        assert.notEqual(turned.yaw, start.yaw);
        assert.equal(await selected(page), null, 'a drag is not a click');
        await page.mouse('mouseWheel', 900, 500, { deltaX: 0, deltaY: -240, button: 'none' });
        await page.until('zooming in', `loadpath.picture.pose.span < ${turned.span}`);
        await page.still();

        await page.evaluate('loadpath.picture.canvas.focus()');
        const near = await pose(page);
        await page.key('ArrowLeft');
        await page.until('turning', `loadpath.picture.pose.yaw !== ${near.yaw}`);
        await page.key('-');
        await page.until('zooming out', `loadpath.picture.pose.span > ${near.span}`);
        await page.key('2');
        await page.until('the plan', 'loadpath.picture.pose.pitch > 1.57');
        await page.key('1');
        await page.until('the isometric view', `Math.abs(loadpath.picture.pose.pitch - ${start.pitch}) < 1e-9 && Math.abs(loadpath.picture.pose.span - ${start.span}) < 1e-6`);
        await page.evaluate('loadpath.state.selected.set(0)');
        await page.key('Escape');
        await page.until('letting go', 'loadpath.state.selected() === null');
    }),

    'the tabs can be walked with the keys, and each has something to show': () => using(calm, async (page) => {
        await page.evaluate(`document.getElementById('tab-overview').focus()`);
        for (const [tab, words] of [['joints', /joined to nothing/], ['loads', /balance/], ['forces', /Largest/], ['deflection', /Vibration/], ['findings', /findings/], ['overview', /Assumptions/]]) {
            await page.key('ArrowRight');
            await page.until(tab, `loadpath.state.tab() === '${tab}' && document.activeElement.id === 'tab-${tab}'`);
            await page.still();
            assert.match(await text(page, '#panel'), words);
        }
        // Whoever came by keyboard sees where they are.
        assert.notEqual(await page.evaluate('getComputedStyle(document.activeElement).outlineStyle'), 'none');
    }),

    'a panel that is opened again still follows what is chosen': () => using(calm, async (page) => {
        const pressed = (list) => page.evaluate(`document.querySelector('#panel > :not([hidden]) ${list} [aria-pressed="true"]')?.textContent`);
        const visit = async (...tabs) => {
            for (const tab of tabs) await press(page, `#tab-${tab}`);
        };
        await visit('forces', 'loads', 'forces');
        await press(page, '#panel > :not([hidden]) .choice button:nth-child(3)');
        assert.equal(await page.evaluate('loadpath.state.force()'), 'n');
        assert.equal(await pressed('.choice'), 'N');
        assert.match(await text(page, '#panel'), /Axial force/);

        await visit('overview');
        await press(page, '#panel > :not([hidden]) .choice button:nth-child(2)');
        assert.equal(await pressed('.choice'), 'Role');
        assert.match(await text(page, '#panel .legend'), /Beam/);

        await visit('deflection', 'loads', 'deflection');
        await page.evaluate(`loadpath.state.shape.set({ kind: 'mode', index: 0 })`);
        await page.still();
        assert.match(await text(page, '#panel > :not([hidden]) .row[aria-current="true"]'), /Sway of the building/);

        await visit('loads');
        await page.evaluate('loadpath.state.loadCase.set(1)');
        await page.still();
        assert.equal(await page.evaluate(`document.querySelector('#panel > :not([hidden]) select').value`), '1');
        assert.match(await text(page, '#panel'), new RegExp(`${doc.loads[1].lines.length.toLocaleString('en')} loads along members`));

        await visit('joints', 'findings', 'joints');
        const order = () => page.evaluate(`document.querySelector('#panel > :not([hidden]) [data-joint][aria-current="true"]')?.dataset.joint`);
        await page.evaluate(`document.querySelectorAll('[data-joint]')[2].click()`);
        await page.still();
        assert.equal(await order(), String(await page.evaluate('loadpath.state.joint()')));

        await visit('findings');
        await press(page, '#panel > :not([hidden]) .choice.several button:nth-child(3)');
        assert.equal(await page.evaluate(`document.querySelector('.choice.several button:nth-child(3)').getAttribute('aria-pressed')`), 'false');
    }),

    'numbers say what they count, and short names stay in one line': () => using(calm, async (page) => {
        assert.match(await text(page, '#panel .legend'), /Number of pieces/);
        await press(page, '#tab-joints');
        assert.match(await text(page, '#panel > :not([hidden]) .legend'), /Number of ends/);
        const crowded = structuredClone(doc);
        crowded.members.forEach((m, i) => {
            m.name = i % 2 ? m.name.slice(0, 2) : `W460X60 ${100000 + i}`;
            m.storey = 'A storey with a name that needs far more room than there is';
        });
        await using(calm, async (other) => {
            for (const tab of ['overview', 'forces', 'joints']) {
                await press(other, `#tab-${tab}`);
                const lines = await other.evaluate(`[...document.querySelectorAll('#panel > :not([hidden]) .row .name')].map((e) => {
                    const range = document.createRange();
                    range.selectNodeContents(e);
                    return new Set([...range.getClientRects()].map((r) => r.top)).size;
                })`);
                assert.ok(lines.length > 5 && lines.every((n) => n === 1), `${tab}: ${lines}`);
            }
        }, await write('crowded', JSON.stringify(crowded)));
    }),

    'a check whose forces were left out says so': async () => {
        const left = structuredClone(doc);
        const at = left.members.findIndex((m) => m.check?.combination);
        left.members[at].check.combination = '1.2D + 9W';
        await using(calm, async (page) => {
            await page.evaluate(`loadpath.state.selected.set(loadpath.model.owner[${at}].index)`);
            await page.still();
            assert.match(await text(page, '.detail'), /governed by 1\.2D \+ 9W, whose forces are not in this page/);
        }, await write('left', JSON.stringify(left)));
    },

    'the least sure joint comes first, and a click flies to it': () => using({}, async (page) => {
        await press(page, '#tab-joints');
        assert.match(await text(page, '[data-joint]'), /loose/);
        const before = await pose(page);
        const drawn = await page.evaluate('loadpath.picture.drawn');
        await page.evaluate(`document.querySelectorAll('[data-joint]')[1].click()`);
        await page.still();
        assert.ok((await pose(page)).span < before.span / 3, 'it did not go near');
        assert.ok(await page.evaluate('loadpath.picture.drawn') > drawn + 1, 'it jumped');
        const [index, story] = await page.evaluate(`[loadpath.state.joint(), document.querySelector('.detail .end.active').innerText]`);
        assert.match(story, /Gap/);
        assert.match(story, /Confidence/);
        assert.equal(await page.evaluate(`document.querySelectorAll('[data-joint]')[1].getAttribute('aria-current')`), 'true');
        assert.equal(await page.evaluate(`document.querySelectorAll('[data-joint]')[1].dataset.joint`), String(index));
    }),

    'findings can be filtered, and lead to their member': () => using(calm, async (page) => {
        await press(page, '#tab-findings');
        const count = () => page.evaluate(`document.querySelectorAll('.finding').length`);
        const all = await count();
        const kinds = (list) => new Set(list.map((f) => JSON.stringify([f.severity, f.code, f.message]))).size;
        assert.equal(all, kinds(doc.findings));
        await press(page, '.choice.several button:nth-child(3)');
        assert.equal(await count(), kinds(doc.findings.filter((f) => f.severity !== 'Note')));
        await press(page, '.finding .link');
        assert.notEqual(await selected(page), null);
    }),

    'a storey, a cut and the colours change the picture': () => using(calm, async (page) => {
        const choose = async (label, value) => {
            await page.evaluate(`(() => { const s = document.querySelector('select[aria-label="${label}"]'); s.value = '${value}'; s.dispatchEvent(new Event('change')); })()`);
            await page.still();
        };
        const shown = () => page.evaluate('loadpath.model.doc.members.filter((_, i) => loadpath.picture.shown(i)).length');
        const all = await shown();
        await choose('Storey', '1');
        assert.ok(await shown() < all / 2);
        await choose('Storey', '');
        assert.equal(await shown(), all);
        await choose('Section cut', 'z');
        assert.match(await text(page, '.toolbar output'), /\d\sm$/);
        assert.equal(await page.evaluate('loadpath.picture.cut.join()'), await page.evaluate('[0, 0, 1, loadpath.picture.cut[3]].join()'));
        await choose('Section cut', '');
        for (const n of [2, 3, 4, 1]) {
            await press(page, `.choice button:nth-child(${n})`);
            assert.ok(await page.evaluate(`document.querySelectorAll('.legend .class').length`) >= 3);
        }
    }),

    'a mode swings until it is stopped': () => using({}, async (page) => {
        await press(page, '#tab-deflection');
        await page.evaluate(`loadpath.state.shape.set({ kind: 'mode', index: 0 })`);
        const before = await page.evaluate('loadpath.picture.drawn');
        await page.until('swinging', `loadpath.picture.drawn > ${before + 3}`);
        await page.evaluate('loadpath.state.playing.set(false)');
        await page.still();
        const after = await page.evaluate('loadpath.picture.drawn');
        await sleep(1000);
        assert.equal(await page.evaluate('loadpath.picture.drawn'), after);
    }),

    'who wants less motion gets none': () => using(calm, async (page) => {
        await press(page, '#tab-deflection');
        await page.evaluate(`loadpath.state.shape.set({ kind: 'mode', index: 0 })`);
        await page.still();
        const drawn = await page.evaluate('loadpath.picture.drawn');
        await sleep(1000);
        assert.equal(await page.evaluate('loadpath.picture.drawn'), drawn);
        // No flight either: the first picture after a click is the last.
        await press(page, '#tab-joints');
        await page.evaluate(`document.querySelector('[data-joint]').click()`);
        assert.equal(await page.evaluate('loadpath.picture.flight'), null);
    }),

    'light and dark follow the system until somebody chooses': () => using({ media: { ...calm.media, 'prefers-color-scheme': 'dark' } }, async (page) => {
        const theme = () => page.evaluate('document.documentElement.dataset.theme');
        assert.equal(await theme(), 'dark');
        await page.evaluate(`(() => { const s = document.querySelector('select[aria-label="Light or dark"]'); s.value = 'light'; s.dispatchEvent(new Event('change')); })()`);
        assert.equal(await theme(), 'light');
        await page.evaluate(`localStorage.removeItem('loadpath-theme')`);
    }),

    'the list of keys opens and closes': () => using(calm, async (page) => {
        await press(page, '.tools button');
        assert.equal(await page.evaluate(`document.querySelector('dialog').open`), true);
        await press(page, 'dialog button');
        assert.equal(await page.evaluate(`document.querySelector('dialog').open`), false);
    }),

    'on a phone nothing sticks out, and a finger selects': () => using(phone, async (page) => {
        for (const tab of ['joints', 'loads', 'forces', 'deflection', 'findings', 'overview']) {
            await press(page, `#tab-${tab}`);
            const wide = await page.evaluate(`[...document.querySelectorAll('#app *')].filter((e) => {
                if (e.closest('.tabs, svg, .hidden')) return false;
                const r = e.getBoundingClientRect();
                return r.width && r.height && (r.right > innerWidth + 1 || r.left < -1);
            }).map((e) => e.tagName + '.' + e.className)`);
            assert.deepEqual(wide, [], tab);
        }
        const at = await visible(page);
        await page.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: at.x, y: at.y }] });
        await page.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
        await page.until('the member', `loadpath.state.selected() === ${at.index}`);
        const before = await pose(page);
        const finger = (type, ...points) => page.send('Input.dispatchTouchEvent', { type, touchPoints: points.map(([x, y], id) => ({ x, y, id })) });
        await press(page, '.detail .close');
        await finger('touchStart', [150, 250], [250, 250]);
        await finger('touchMove', [110, 250], [290, 250]);
        await finger('touchEnd');
        await page.until('two fingers apart', `loadpath.picture.pose.span < ${before.span * 0.8}`);
        await page.still();
    }),

    'a lost graphics card is taken up again': () => using(calm, async (page) => {
        await page.evaluate(`(async () => {
            const { canvas } = loadpath.picture;
            const card = canvas.getContext('webgl2').getExtension('WEBGL_lose_context');
            const wait = (name) => new Promise((resolve) => canvas.addEventListener(name, resolve, { once: true }));
            const [lost, back] = [wait('webglcontextlost'), wait('webglcontextrestored')];
            card.loseContext();
            await lost;
            await new Promise((resolve) => setTimeout(resolve, 100));
            card.restoreContext();
            await back;
        })()`);
        await page.still();
        assert.ok(await colours(page) > 200, 'the picture is nearly empty');
        page.problems.splice(0, Infinity, ...page.problems.filter((p) => !/context lost/i.test(p)));
    }),

    'long names and joints of members that vanished, as real files have them': async () => {
        const real = structuredClone(doc);
        for (const m of real.members) m.name = `Assembled Stair:A rather long type of member:${m.source} Stringer 4`;
        const gone = '0MOEoDTm9EnO9yKsXjjlg0';
        real.decisions.unshift({ ...real.decisions.find((d) => d.joinedTo), source: gone, end: 'Start', confidence: 0.01, explanation: 'It is told here why.' });
        real.findings.push({ severity: 'Warning', code: 'inside-joint', subject: gone, message: 'It has no piece of its own.' });
        await using(calm, async (page) => {
            for (const tab of ['overview', 'joints', 'forces', 'findings']) {
                await press(page, `#tab-${tab}`);
                const out = await page.evaluate(`[...document.querySelectorAll('#panel *')].filter((e) => {
                    const [r, all] = [e.getBoundingClientRect(), document.getElementById('panel').getBoundingClientRect()];
                    return !e.closest('svg, .hidden') && r.width && r.height && (r.right > all.right + 1 || r.left < all.left - 1);
                }).map((e) => e.tagName + '.' + e.className)`);
                assert.deepEqual(out, [], tab);
            }
            await press(page, '#tab-joints');
            await press(page, '[data-joint="0"]');
            const told = await text(page, '.detail');
            for (const words of [gone, 'no piece of its own', 'It is told here why.', 'inside-joint']) assert.ok(told.includes(words), words);
            assert.equal(await selected(page), null);
            await press(page, '.detail .close');
            assert.equal(await page.evaluate(`document.querySelector('.detail').hidden`), true);
        }, await write('real', JSON.stringify(real)));
    },

    'names in the building file stay text': async () => {
        const bad = `</script><img src="x" onerror="globalThis.owned = 1"><b>&amp;`;
        const own = new Set(['format', 'role', 'end', 'rule', 'fixity', 'outcome', 'severity', 'kind', 'extent', 'source', 'joinedTo', 'runnerUp', 'subject', 'combination']);
        const spoil = (value, key) => {
            if (typeof value === 'string') return own.has(key) ? value : `${bad}${value}`;
            if (Array.isArray(value)) return typeof value[0] === 'number' ? value : value.map((v) => spoil(v, key));
            if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, spoil(v, k)]));
            return value;
        };
        await using(calm, async (page) => {
            for (const tab of ['joints', 'loads', 'forces', 'deflection', 'findings', 'overview']) await press(page, `#tab-${tab}`);
            await press(page, '.facts .link');
            assert.ok((await text(page, 'h1')).startsWith(bad));
            assert.ok((await text(page, '.detail h2')).startsWith(bad));
            assert.deepEqual(await page.evaluate(`[document.querySelectorAll('img, b b, #app script').length, globalThis.owned ?? null]`), [0, null]);
        }, await write('hostile', JSON.stringify(spoil(doc))));
    },

    'data that cannot be read is named': async () => {
        const broken = structuredClone(doc);
        broken.members[2].section = 77;
        for (const [name, content, words] of [
            ['empty', PLACE, /empty viewer/],
            ['broken', JSON.stringify(broken), /members\[2\]\.section should be an index into the 7 sections, but is 77/],
            ['cut', JSON.stringify(doc).slice(0, 5000), /not valid JSON/],
        ]) {
            const page = await browser.open(await write(name, content), calm);
            await page.until('the message', `!!document.querySelector('.message h1')`);
            assert.match(await text(page, '.message'), words);
            await page.close();
        }
    },
};

const wanted = process.argv.slice(2);
let failed = 0;
try {
    for (const [name, run] of Object.entries(TESTS)) {
        if (wanted.length && !wanted.some((w) => name.includes(w))) continue;
        const start = performance.now();
        try {
            await run();
            console.log(`ok    ${name} (${((performance.now() - start) / 1000).toFixed(1)} s)`);
        } catch (e) {
            failed++;
            console.log(`FAIL  ${name}\n${e.stack}`);
        }
    }
} finally {
    await browser.close();
    await rm(folder, { recursive: true, force: true });
}
console.log(failed ? `${failed} failed` : 'all passed');
process.exitCode = failed ? 1 : 0;

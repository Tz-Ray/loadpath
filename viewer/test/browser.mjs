// Drives a headless Chromium over the DevTools protocol, without any package.
import { spawn, spawnSync } from 'node:child_process';
import { globSync } from 'node:fs';
import { mkdtemp, rm } from 'node:fs/promises';
import { homedir, tmpdir } from 'node:os';
import { join } from 'node:path';

/** Generous: the machine may be busy with other things, and draws without a graphics card. */
const TIMEOUT = Number(process.env.SMOKE_TIMEOUT ?? 180_000);

function findBrowser() {
    if (process.env.CHROME) return process.env.CHROME;
    const cached = globSync(join(homedir(), '.cache/ms-playwright/chromium*/*/{chrome-headless-shell,chrome}'));
    const installed = ['google-chrome', 'chromium', 'chromium-browser'].filter((name) => spawnSync(name, ['--version']).status === 0);
    const browser = [...cached, ...installed][0];
    if (!browser) throw new Error('no Chromium found; set CHROME');
    return browser;
}

export async function launch() {
    const profile = await mkdtemp(join(tmpdir(), 'loadpath-viewer-'));
    const flags = [
        '--headless', '--no-sandbox', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--hide-scrollbars',
        // Draws in software, the same on every machine.
        '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1440,900', 'about:blank',
    ];
    const child = spawn(findBrowser(), flags, { stdio: ['ignore', 'ignore', 'pipe'] });
    const address = await new Promise((resolve, reject) => {
        let output = '';
        child.stderr.on('data', (chunk) => {
            output += chunk;
            const m = /DevTools listening on (\S+)/.exec(output);
            if (m) resolve(m[1]);
        });
        child.on('error', reject);
        child.on('exit', (code) => reject(new Error(`the browser ended with ${code}: ${output}`)));
    });

    const socket = new WebSocket(address);
    await new Promise((resolve, reject) => {
        socket.onopen = resolve;
        socket.onerror = () => reject(new Error('cannot talk to the browser'));
    });
    let last = 0;
    const waiting = new Map();
    const listeners = [];
    socket.onmessage = ({ data }) => {
        const m = JSON.parse(data);
        if (!m.id) return listeners.forEach((f) => f(m));
        const { resolve, reject } = waiting.get(m.id);
        waiting.delete(m.id);
        if (m.error) reject(new Error(m.error.message));
        else resolve(m.result);
    };
    const send = (sessionId) => (method, params = {}) =>
        new Promise((resolve, reject) => {
            waiting.set(++last, { resolve, reject });
            socket.send(JSON.stringify({ id: last, method, params, sessionId }));
        });

    /** @param options.media Features to pretend, such as { 'prefers-color-scheme': 'dark' } */
    async function open(url, { width = 1440, height = 900, scale = 1, mobile = false, media = {} } = {}) {
        const { targetId } = await send()('Target.createTarget', { url: 'about:blank' });
        const { sessionId } = await send()('Target.attachToTarget', { targetId, flatten: true });
        const call = send(sessionId);
        const problems = [];
        const requests = [];
        listeners.push(({ method, params, sessionId: from }) => {
            if (from !== sessionId) return;
            if (method === 'Runtime.exceptionThrown') problems.push(`exception: ${params.exceptionDetails.exception?.description ?? params.exceptionDetails.text}`);
            if (method === 'Log.entryAdded' && params.entry.level === 'error') problems.push(`console: ${params.entry.text} ${params.entry.url ?? ''}`);
            if (method === 'Runtime.consoleAPICalled' && ['error', 'warning'].includes(params.type)) problems.push(`console: ${params.args.map((a) => a.value ?? a.description).join(' ')}`);
            if (method === 'Network.requestWillBeSent') requests.push(params.request.url);
        });
        for (const domain of ['Runtime', 'Log', 'Page', 'Network']) await call(`${domain}.enable`);
        await call('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: scale, mobile });
        if (mobile) await call('Emulation.setTouchEmulationEnabled', { enabled: true });
        await call('Emulation.setEmulatedMedia', { features: Object.entries(media).map(([name, value]) => ({ name, value })) });
        const evaluate = async (expression) => {
            const r = await call('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
            if (r.exceptionDetails) throw new Error(`${expression}: ${r.exceptionDetails.exception?.description}`);
            return r.result.value;
        };
        const until = async (what, expression) => {
            const deadline = Date.now() + TIMEOUT;
            for (;;) {
                const value = await evaluate(expression).catch(() => false); // the page may still be loading
                if (value) return value;
                if (Date.now() > deadline) throw new Error(`waited in vain: ${what}`);
                await new Promise((resolve) => setTimeout(resolve, 60));
            }
        };
        await call('Page.navigate', { url });
        const page = {
            send: call, evaluate, until, problems, requests,
            /** Until nothing moves any more. */
            still: () => until('the picture comes to rest', '!!globalThis.loadpath && !loadpath.picture.busy'),
            mouse: async (type, x, y, more = {}) => call('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: 1, ...more }),
            click: async (x, y) => {
                for (const type of ['mousePressed', 'mouseReleased']) await call('Input.dispatchMouseEvent', { type, x, y, button: 'left', buttons: 1, clickCount: 1 });
            },
            key: async (key, more = {}) => {
                for (const type of ['keyDown', 'keyUp']) await call('Input.dispatchKeyEvent', { type, key, ...more });
            },
            screenshot: async () => Buffer.from((await call('Page.captureScreenshot', { format: 'png' })).data, 'base64'),
            close: () => send()('Target.closeTarget', { targetId }),
        };
        return page;
    }

    async function close() {
        child.removeAllListeners('exit');
        if (child.exitCode === null) await new Promise((resolve) => child.on('exit', resolve).kill());
        await rm(profile, { recursive: true, force: true, maxRetries: 5 });
    }
    return { open, close };
}

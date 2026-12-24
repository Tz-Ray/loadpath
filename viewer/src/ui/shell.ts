// The frame of the page: title, tabs, the bar above the picture, and what a click or a key does.
import type { Model } from '../data/model.ts';
import { type Connected, cutPlace } from '../scene/connect.ts';
import type { Picture } from '../scene/picture.ts';
import { FORCE_NAMES } from '../scene/layers.ts';
import { type State, type Tab, TABS, type ThemeChoice } from '../state.ts';
import { fixed, show as measure } from '../units.ts';
import { type ViewName, VIEWS } from '../view/camera.ts';
import { detail } from './detail.ts';
import { fill, h, option } from './dom.ts';
import { findings } from './findings.ts';
import { joints, outcome } from './joints.ts';
import { overview } from './overview.ts';
import { type Context, verdict } from './parts.ts';
import { deflection, forces, loads } from './results.ts';
import { batch, effect, lasting } from './signal.ts';

const KEYS: readonly [string, string][] = [
    ['Drag', 'turn'],
    ['Right button or Shift + drag', 'move'],
    ['Wheel or pinch', 'zoom to the pointer'],
    ['Click, double click', 'select a member, go to it'],
    ['Arrow keys', 'turn; with Shift, move'],
    ['+ and −', 'zoom'],
    ['F', 'show the whole building'],
    ['1 to 6', 'isometric, plan, front, right, back, left'],
    ['Esc', 'let go of the selected member'],
];

export interface Shell {
    app: HTMLElement;
    canvas: HTMLCanvasElement;
    overlay: HTMLCanvasElement;
    build(model: Model, state: State, picture: Picture, connected: Connected): void;
}

function remember(theme: ThemeChoice): void {
    try {
        localStorage.setItem('loadpath-theme', theme);
    } catch {
        // A page opened from a file may not be allowed to store anything. The choice then lasts as long as the page.
    }
}

function remembered(): ThemeChoice {
    try {
        const theme = localStorage.getItem('loadpath-theme');
        return theme === 'light' || theme === 'dark' ? theme : 'auto';
    } catch {
        return 'auto';
    }
}

export function shell(root: HTMLElement): Shell {
    const canvas = h('canvas', { class: 'model', tabindex: 0, role: 'application', 'aria-label': 'The building in three dimensions', 'aria-describedby': 'keys-hint' });
    const overlay = h('canvas', { class: 'overlay', 'aria-hidden': 'true' });
    return {
        app: root, canvas, overlay,
        build(model, state, picture, connected): void {
            const { doc } = model;
            document.title = `${doc.title} – loadpath`;
            const still = matchMedia('(prefers-reduced-motion: reduce)');
            const night = matchMedia('(prefers-color-scheme: dark)');
            const small = matchMedia('(max-width: 760px)');

            const context: Context = {
                model, state, picture,
                show(p): void {
                    batch(() => {
                        state.joint.set(null);
                        state.selected.set(p.index);
                        // A member that a filter hides could not be shown.
                        if (state.storey() !== null && state.storey() !== p.storey) state.storey.set(null);
                    });
                    picture.showPieces(p.pieces);
                },
                visit(i): void {
                    const d = doc.decisions[i]!;
                    const p = model.bySource.get(d.source);
                    batch(() => {
                        if (state.tab() !== 'joints') state.isolated.set(null);
                        state.tab.set('joints');
                        state.joint.set(i);
                        state.selected.set(p?.index ?? null);
                        if (state.storey() !== null) state.storey.set(null);
                    });
                    const points = connected.pointsOf(i);
                    const size = Math.max(...doc.sections[p?.section ?? 0]!.outline.flat().map(Math.abs), 0.1);
                    if (points.length) picture.showJoint(points, p ? model.piece(p.pieces[0]!).axes[0] : [0, 0, 1], 2.4 * size);
                },
            };
            const letGo = (): void => batch(() => {
                state.joint.set(null);
                state.selected.set(null);
            });

            // Tabs, with the keys that a list of tabs is expected to have.
            const panels: Record<Tab, () => HTMLElement> = {
                overview: () => overview(context), joints: () => joints(context), loads: () => loads(context), forces: () => forces(context),
                deflection: () => deflection(context, connected), findings: () => findings(context),
            };
            const names = Object.keys(TABS) as Tab[];
            const panel = h('div', { class: 'panel', role: 'tabpanel', id: 'panel', tabindex: -1 });
            const made = new Map<Tab, HTMLElement>();
            const count: Partial<Record<Tab, number>> = { findings: doc.findings.filter((f) => f.severity !== 'Note').length };
            const tabs = names.map((name) => h('button', {
                type: 'button', role: 'tab', id: `tab-${name}`, 'aria-controls': 'panel',
                click: () => {
                    open(name);
                    if (small.matches) sheet.classList.remove('low');
                },
            }, TABS[name], count[name] ? h('span', { class: 'badge', title: 'Errors and warnings' }, count[name]!) : null));
            const open = (name: Tab): void => batch(() => {
                state.isolated.set(null);
                state.joint.set(null);
                state.tab.set(name);
            });
            const list = h('div', {
                class: 'tabs', role: 'tablist', 'aria-label': 'What to look at', keydown: (e: KeyboardEvent) => {
                    const step = { ArrowRight: 1, ArrowLeft: -1 }[e.key];
                    if (!step) return;
                    const next = (names.indexOf(state.tab()) + step + names.length) % names.length;
                    open(names[next]!);
                    tabs[next]!.focus();
                    e.preventDefault();
                },
            }, ...tabs);
            effect(() => {
                const tab = state.tab();
                tabs.forEach((b, i) => {
                    b.setAttribute('aria-selected', String(names[i] === tab));
                    b.tabIndex = names[i] === tab ? 0 : -1;
                });
                tabs[names.indexOf(tab)]!.scrollIntoView({ block: 'nearest', inline: 'nearest' });
                panel.setAttribute('aria-labelledby', `tab-${tab}`);
                // Built when it is first opened, and kept, so that it stays as it was left.
                if (!made.has(tab)) {
                    const element = lasting(panels[tab]);
                    made.set(tab, element);
                    panel.append(element);
                }
                for (const [name, element] of made) element.hidden = name !== tab;
                panel.scrollTop = 0;
            });

            const member = h('aside', { class: 'detail', 'aria-label': 'Selected member', hidden: true });
            detail(context, member, () => {
                letGo();
                canvas.focus();
            });

            // The bar above the picture.
            const views = (Object.keys(VIEWS) as ViewName[]).map((v) => ({ v, ...VIEWS[v] }));
            const viewList = h('select', { class: 'narrow', 'aria-label': 'View', change: () => {
                picture.turn(viewList.value as ViewName);
                viewList.value = '';
            } }, option('', 'View'), ...views.map(({ v, label }) => option(v, label)));
            const storey = h('select', { 'aria-label': 'Storey', change: () => {
                state.storey.set(storey.value === '' ? null : model.storeys[Number(storey.value)]!);
                picture.fit();
            } }, option('', 'All storeys'), ...model.storeys.map((s, i) => option(String(i), s)));
            effect(() => void (storey.value = state.storey() === null ? '' : String(model.storeys.indexOf(state.storey()!))));
            const AXES = [['z', 2, 'Cut across the height'], ['x', 0, 'Cut across X'], ['y', 1, 'Cut across Y']] as const;
            const cutAt = h('input', { type: 'range', min: 0, max: 1, step: 0.002, value: 0.5, 'aria-label': 'Place of the section cut', input: () => cut() });
            const cutAxis = h('select', { 'aria-label': 'Section cut', change: () => cut() }, option('', 'No section cut'), ...AXES.map(([k, , label]) => option(k, label)));
            const cutText = h('output');
            const cut = (): void => {
                const axis = AXES.find(([k]) => k === cutAxis.value)?.[1];
                if (axis === undefined) return state.cut.set(null);
                const before = state.cut();
                // What stands between the reader and the cut is taken away. It stays so while the building is turned.
                const keep = before?.axis === axis ? before.keep : axis !== 2 && picture.towards(axis) < 0 ? 'high' : 'low';
                state.cut.set({ axis, at: Number(cutAt.value), keep });
            };
            effect(() => {
                const c = state.cut();
                cutAt.hidden = cutText.hidden = c === null;
                cutAxis.value = AXES.find(([, axis]) => axis === c?.axis)?.[0] ?? '';
                if (!c) return;
                cutAt.value = String(c.at);
                cutText.textContent = measure(cutPlace(model, c) + model.centre[c.axis], 'length');
            });
            const bar = h('div', { class: 'toolbar', role: 'toolbar', 'aria-label': 'View' },
                h('button', { type: 'button', title: 'Show the whole building (F)', click: () => picture.fit() }, 'Fit'),
                h('div', { class: 'views' }, ...views.map(({ v, label, hint }) => h('button', { type: 'button', title: hint, click: () => picture.turn(v) }, label))),
                viewList, model.storeys.length > 1 && storey, cutAxis, cutAt, cutText);

            const caption = h('p', { class: 'caption', role: 'status' });
            effect(() => fill(caption, connected.caption()));

            const tip = h('div', { class: 'tip', hidden: true, 'aria-hidden': 'true' });
            const describe = ({ piece, mark }: { piece: number | null; mark: number | null }): readonly [string, string] | null => {
                if (mark !== null) {
                    const d = doc.decisions[mark]!;
                    return [`${model.labelOf(d.source)}, ${d.end.toLowerCase()}`, `${outcome(context, d)} · confidence ${fixed(d.confidence, 2)}`];
                }
                if (piece === null) return null;
                const p = model.owner[piece]!;
                const m = model.piece(piece);
                const section = doc.sections[m.section]!.name;
                const result = doc.results[state.result()]?.members[piece];
                if (state.tab() === 'forces' && result) {
                    const { name, quantity } = FORCE_NAMES[state.force()];
                    return [p.label, `${section} · ${name} up to ${measure(Math.max(...result[state.force()].map(Math.abs)), quantity)}`];
                }
                const own = p.pieces.length > 1 && m.check?.ratio !== undefined ? `, this piece ${verdict({ status: 'passed', ratio: m.check.ratio })}` : '';
                return [p.label, `${section} · ${verdict(p)}${own}`];
            };
            picture.onHover = (hit, at) => {
                const words = at && describe(hit);
                tip.hidden = !words;
                if (!at || !words) return;
                fill(tip, h('b', {}, words[0]), h('span', {}, words[1]));
                const { width, inset } = picture.frame;
                const flip = at.x + 16 + tip.offsetWidth > width - inset.right;
                tip.style.transform = `translate(${Math.round(flip ? at.x - 12 - tip.offsetWidth : at.x + 14)}px, ${Math.round(at.y + 14)}px)`;
            };
            picture.onClick = ({ piece, mark }, twice) => {
                if (mark !== null) return context.visit(mark);
                if (piece === null) return letGo();
                const p = model.owner[piece]!;
                if (twice) return context.show(p);
                batch(() => {
                    state.joint.set(null);
                    state.selected.set(p.index);
                });
            };
            picture.onKey = (key) => {
                const view = views[Number(key) - 1];
                if (view) picture.turn(view.v);
                else if (key.toLowerCase() === 'f') picture.fit();
                else if (key === 'Escape') letGo();
                else return false;
                return true;
            };

            const theme = h('select', { 'aria-label': 'Light or dark', change: () => {
                state.theme.set(theme.value as ThemeChoice);
                remember(state.theme());
            } }, option('auto', 'Theme: auto'), option('light', 'Theme: light'), option('dark', 'Theme: dark'));
            state.theme.set(remembered());
            const shade = (): void => state.dark.set(state.theme() === 'auto' ? night.matches : state.theme() === 'dark');
            effect(shade);
            night.addEventListener('change', shade);
            effect(() => {
                theme.value = state.theme();
                document.documentElement.dataset.theme = state.dark() ? 'dark' : 'light';
            });

            const help = h('dialog', { class: 'help', 'aria-labelledby': 'help-title' },
                h('h2', { id: 'help-title' }, 'Finding your way'),
                h('dl', {}, ...KEYS.map(([k, what]) => h('div', {}, h('dt', {}, k), h('dd', {}, what)))),
                h('p', { class: 'quiet' }, 'The keys work while the picture has the focus. Every member and joint can also be reached from the lists.'),
                h('form', { method: 'dialog' }, h('button', {}, 'Close')));

            const sheet = h('div', { class: 'sheet' }, panel);
            const fold = h('button', { type: 'button', class: 'fold', click: () => sheet.classList.toggle('low') }, 'Hide or show the panel');
            const stage = h('main', { class: 'stage' }, canvas, overlay, tip, bar, caption);
            fill(root,
                h('header', {},
                    h('div', { class: 'title' }, h('h1', { title: doc.title }, doc.title)),
                    h('div', { class: 'tools' }, theme, h('button', { type: 'button', click: () => help.showModal() }, 'Keys'))),
                list, stage, sheet, member, fold, help,
                h('p', { id: 'keys-hint', class: 'hidden' }, 'Arrow keys turn the building, plus and minus zoom, F shows all of it.'));
            if (!picture.renderer) {
                stage.append(h('p', { class: 'message' }, 'This browser cannot draw in three dimensions (WebGL 2 is off). The lists and diagrams still work.'));
            }

            // Panels lie over the picture. It keeps what matters in the part that is left free.
            const measureStage = (): void => {
                const covered = !member.hidden && !small.matches ? member.offsetWidth : 0;
                picture.resize(stage.clientWidth, stage.clientHeight, { left: 0, right: covered, top: bar.offsetHeight + 8, bottom: caption.offsetHeight + 8 });
            };
            new ResizeObserver(measureStage).observe(stage);
            effect(() => {
                // Either can open or close the panel of a member.
                state.selected();
                state.joint();
                measureStage();
            });

            const calm = (): void => {
                picture.calm = still.matches;
                if (still.matches) state.playing.set(false);
            };
            calm();
            still.addEventListener('change', calm);

            const wanted = location.hash.slice(1);
            if (wanted in TABS) state.tab.set(wanted as Tab);
            measureStage();
            const lively = picture.calm;
            picture.calm = true;
            picture.turn('iso');
            picture.calm = lively;
        },
    };
}

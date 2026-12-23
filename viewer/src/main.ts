import './style.css';
import { Model } from './data/model.ts';
import { DataError, parse } from './data/parse.ts';
import { connect } from './scene/connect.ts';
import { Picture } from './scene/picture.ts';
import { createState } from './state.ts';
import { fill, h } from './ui/dom.ts';
import { shell } from './ui/shell.ts';

const root = document.getElementById('app')!;

function start(): void {
    const source = document.getElementById('data')!;
    const model = new Model(parse(source.textContent ?? ''));
    // The text can be as large as everything else together, and is not needed again.
    source.remove();
    const state = createState(model);
    const frame = shell(root);
    const picture = new Picture(frame.canvas, frame.overlay, model);
    frame.build(model, state, picture, connect(model, state, picture));
    // A handle for the tests and for the curious. The page itself does not use it.
    Object.assign(globalThis, { loadpath: { model, state, picture } });
}

try {
    start();
} catch (e) {
    console.error(e);
    fill(root, h('div', { class: 'message', role: 'alert' },
        h('h1', {}, 'The building cannot be shown'),
        h('p', {}, e instanceof DataError ? e.message : `Something went wrong in this page: ${(e as Error).message}`)));
}

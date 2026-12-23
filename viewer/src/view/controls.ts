// Mouse, touch, pen and keyboard on the picture.

export interface Steered {
    /** Something is about to turn or zoom around this point. */
    grab(x: number, y: number): void;
    orbit(dx: number, dy: number): void;
    pan(dx: number, dy: number): void;
    zoom(factor: number, x: number, y: number): void;
    hover(at: { x: number; y: number } | null): void;
    click(x: number, y: number, twice: boolean): void;
    /** @returns whether the key means something here */
    key(name: string): boolean;
}

/** Pixels that a hand may tremble during a click. */
const STILL = 5;
const TURN = 0.007;

export function steer(canvas: HTMLElement, on: Steered): void {
    const held = new Map<number, { x: number; y: number }>();
    let moved = 0;
    let panning = false;
    let several = false;
    let last = { time: 0, x: 0, y: 0 };

    const place = (e: MouseEvent): { x: number; y: number } => {
        const box = canvas.getBoundingClientRect();
        return { x: e.clientX - box.left, y: e.clientY - box.top };
    };

    canvas.addEventListener('pointerdown', (e) => {
        canvas.setPointerCapture(e.pointerId);
        const at = place(e);
        held.set(e.pointerId, at);
        if (held.size === 1) {
            [moved, several] = [0, false];
            panning = e.button !== 0 || e.shiftKey || e.ctrlKey || e.metaKey;
        } else several = true;
        on.hover(null);
        on.grab(at.x, at.y);
    });

    canvas.addEventListener('pointermove', (e) => {
        const at = place(e);
        const before = held.get(e.pointerId);
        if (!before) {
            if (e.pointerType !== 'touch') on.hover(at);
            return;
        }
        const [dx, dy] = [at.x - before.x, at.y - before.y];
        moved += Math.hypot(dx, dy);
        if (held.size === 1) {
            held.set(e.pointerId, at);
            if (moved < STILL || several) return;
            if (panning) on.pan(dx, dy);
            else on.orbit(-dx * TURN, dy * TURN);
            return;
        }
        // Two fingers: what is between them follows them.
        const other = [...held].find(([id]) => id !== e.pointerId)![1];
        const [was, is] = [Math.hypot(before.x - other.x, before.y - other.y), Math.hypot(at.x - other.x, at.y - other.y)];
        held.set(e.pointerId, at);
        on.pan(dx / 2, dy / 2);
        if (was > 10 && is > 10) on.zoom(was / is, (at.x + other.x) / 2, (at.y + other.y) / 2);
    });

    const release = (e: PointerEvent): void => {
        if (!held.delete(e.pointerId) || held.size || several || moved >= STILL || e.type === 'pointercancel' || e.button !== 0) return;
        const at = place(e);
        const twice = e.timeStamp - last.time < 400 && Math.hypot(at.x - last.x, at.y - last.y) < 12;
        last = { time: twice ? 0 : e.timeStamp, ...at };
        on.click(at.x, at.y, twice);
    };
    canvas.addEventListener('pointerup', release);
    canvas.addEventListener('pointercancel', release);
    canvas.addEventListener('pointerleave', () => on.hover(null));
    canvas.addEventListener('contextmenu', (e) => e.preventDefault());

    canvas.addEventListener('wheel', (e) => {
        e.preventDefault();
        const at = place(e);
        // A wheel counts in lines or pixels; a pinch on a touchpad arrives as a wheel with Ctrl held, in small steps.
        const pixels = e.deltaMode === 1 ? e.deltaY * 30 : e.deltaY;
        on.grab(at.x, at.y);
        on.zoom(Math.exp(Math.max(-120, Math.min(120, pixels)) * (e.ctrlKey ? 0.01 : 0.0022)), at.x, at.y);
    }, { passive: false });

    canvas.addEventListener('keydown', (e) => {
        if (e.altKey || e.ctrlKey || e.metaKey) return;
        const arrows: Record<string, readonly [number, number]> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
        const arrow = arrows[e.key];
        const [x, y] = [canvas.clientWidth / 2, canvas.clientHeight / 2];
        let known = true;
        if (arrow && e.shiftKey) on.pan(-arrow[0] * 40, -arrow[1] * 40);
        else if (arrow) on.orbit(arrow[0] * 0.09, -arrow[1] * 0.09);
        else if (e.key === '+' || e.key === '=') on.zoom(0.85, x, y);
        else if (e.key === '-' || e.key === '_') on.zoom(1 / 0.85, x, y);
        else known = on.key(e.key);
        if (known) e.preventDefault();
    });
}

// Values that know who read them. A part of the page is written as an effect: it runs again when, and only when, a value
// that it used has changed.

interface Observer {
    sources: Set<Set<Observer>>;
    mark(): void;
}

let reading: Observer | null = null;
let batches = 0;
const waiting = new Set<() => void>();

function track(observers: Set<Observer>): void {
    if (!reading) return;
    observers.add(reading);
    reading.sources.add(observers);
}

function observe<T>(observer: Observer, run: () => T): T {
    for (const source of observer.sources) source.delete(observer);
    observer.sources.clear();
    const outer = reading;
    reading = observer;
    try {
        return run();
    } finally {
        reading = outer;
    }
}

function flush(): void {
    while (batches === 0 && waiting.size) {
        const [run] = waiting;
        waiting.delete(run!);
        run!();
    }
}

/** Changes several values and updates the page once. */
export function batch(run: () => void): void {
    batches++;
    try {
        run();
    } finally {
        batches--;
    }
    flush();
}

export interface Signal<T> {
    (): T;
    set(value: T): void;
}

export function signal<T>(initial: T): Signal<T> {
    let value = initial;
    const observers = new Set<Observer>();
    const read = (): T => {
        track(observers);
        return value;
    };
    return Object.assign(read, {
        set(next: T): void {
            if (Object.is(next, value)) return;
            value = next;
            batch(() => {
                for (const o of [...observers]) o.mark();
            });
        },
    });
}

/** Worked out when it is first read, and again when something it depends on has changed. */
export function computed<T>(compute: () => T): () => T {
    let value: T;
    let stale = true;
    const observers = new Set<Observer>();
    const self: Observer = {
        sources: new Set(),
        mark(): void {
            if (stale) return;
            stale = true;
            for (const o of [...observers]) o.mark();
        },
    };
    return () => {
        track(observers);
        if (stale) {
            value = observe(self, compute);
            stale = false;
        }
        return value;
    };
}

let owner: (() => void)[] | null = null;

/** Runs now and after every change. Effects made inside it end when it runs again. */
export function effect(run: () => void): void {
    let inner: (() => void)[] = [];
    const again = (): void => {
        for (const end of inner) end();
        inner = [];
        const outer = owner;
        owner = inner;
        try {
            observe(self, run);
        } finally {
            owner = outer;
        }
    };
    const self: Observer = { sources: new Set(), mark: () => void waiting.add(again) };
    owner?.push(() => {
        for (const end of inner) end();
        for (const source of self.sources) source.delete(self);
        waiting.delete(again);
    });
    again();
}

/** Makes something that outlives the effect in which it is made. What is read meanwhile does not make that effect run again. */
export function lasting<T>(make: () => T): T {
    const [outerOwner, outerReading] = [owner, reading];
    owner = reading = null;
    try {
        return make();
    } finally {
        [owner, reading] = [outerOwner, outerReading];
    }
}

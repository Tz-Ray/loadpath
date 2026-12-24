import assert from 'node:assert/strict';
import { test } from 'node:test';
import { batch, computed, effect, lasting, signal } from '../src/ui/signal.ts';

test('an effect runs again when what it read has changed, and only then', () => {
    const [a, b] = [signal(1), signal(10)];
    const seen: number[] = [];
    effect(() => void seen.push(a() < 3 ? a() : b()));
    b.set(11);
    a.set(2);
    a.set(2);
    a.set(3);
    b.set(12);
    a.set(4);
    assert.deepEqual(seen, [1, 2, 11, 12, 12]);
});

test('several changes in a batch count as one', () => {
    const [a, b] = [signal(1), signal(2)];
    const sum = computed(() => a() + b());
    const seen: number[] = [];
    effect(() => void seen.push(sum()));
    batch(() => {
        a.set(10);
        b.set(20);
        assert.equal(sum(), 30);
    });
    assert.deepEqual(seen, [3, 30]);
});

test('a computed value is worked out once, and only if somebody asks', () => {
    const a = signal(1);
    let runs = 0;
    const double = computed(() => (runs++, a() * 2));
    a.set(2);
    assert.equal(runs, 0);
    assert.equal(double() + double(), 8);
    assert.equal(runs, 1);
    a.set(3);
    assert.equal(double(), 6);
    assert.equal(runs, 2);
});

test('effects inside an effect end when it runs again', () => {
    const [outer, inner] = [signal(0), signal(0)];
    let runs = 0;
    effect(() => {
        outer();
        effect(() => {
            inner();
            runs++;
        });
    });
    for (let i = 1; i <= 5; i++) outer.set(i);
    runs = 0;
    inner.set(1);
    assert.equal(runs, 1);
});

test('what is made to last goes on after the effect that made it has run again', () => {
    const [tab, value] = [signal('a'), signal(0)];
    const seen: number[] = [];
    let made = false;
    let runs = 0;
    effect(() => {
        tab();
        runs++;
        if (made) return;
        made = true;
        lasting(() => {
            value();
            effect(() => void seen.push(value()));
        });
    });
    value.set(1);
    tab.set('b');
    value.set(2);
    assert.deepEqual(seen, [0, 1, 2]);
    assert.equal(runs, 2); // for the tab, not for what was read while making
});

// Makes elements. Text always goes in as text: names in a building file are not to be trusted with markup.

export type Child = Node | string | number | null | undefined | false;
type Value = string | number | boolean | undefined | ((event: never) => void);

function furnish(element: Element, attributes: Record<string, Value>, children: readonly Child[]): void {
    for (const [name, value] of Object.entries(attributes)) {
        if (typeof value === 'function') element.addEventListener(name, value as unknown as EventListener);
        else if (value === true) element.setAttribute(name, '');
        else if (value !== undefined && value !== false) element.setAttribute(name, String(value));
    }
    element.append(...present(children));
}

const present = (children: readonly Child[]): (Node | string)[] =>
    children.filter((c) => c !== null && c !== undefined && c !== false).map((c) => (typeof c === 'number' ? String(c) : c));

/** Functions are listeners: `{ click: () => ... }`. */
export function h<K extends keyof HTMLElementTagNameMap>(tag: K, attributes: Record<string, Value> = {}, ...children: Child[]): HTMLElementTagNameMap[K] {
    const element = document.createElement(tag);
    furnish(element, attributes, children);
    return element;
}

export function svg<K extends keyof SVGElementTagNameMap>(tag: K, attributes: Record<string, Value> = {}, ...children: Child[]): SVGElementTagNameMap[K] {
    const element = document.createElementNS('http://www.w3.org/2000/svg', tag);
    furnish(element, attributes, children);
    return element;
}

export const fill = (element: Element, ...children: Child[]): void => element.replaceChildren(...present(children));

/** A patch of the colour that stands for a class in the picture. */
export function swatch(colour: string, kind: 'solid' | 'striped' | 'ring' = 'solid'): HTMLElement {
    const patch = h('span', { class: `swatch is-${kind}`, 'aria-hidden': 'true' });
    patch.style.setProperty('--colour', colour);
    return patch;
}

export function option(value: string, label: string): HTMLOptionElement {
    return h('option', { value }, label);
}

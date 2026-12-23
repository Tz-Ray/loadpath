import { createHash } from 'node:crypto';
import { defineConfig, type Plugin } from 'vite';

const hash = (text: string): string => `'sha256-${createHash('sha256').update(text).digest('base64')}'`;

/** Shader sources lose their comments and indentation. A line that starts with # must keep a line of its own. */
const squeeze = (code: string): string =>
    code.replace(/(?<=`)[^`]*(?:gl_Position|colour = |void |uniform )[^`]*(?=`)/g, (glsl) =>
        glsl.replace(/^\s*\/\/.*$/gm, '').replace(/\n\s+/g, '\n').replace(/\n{2,}/g, '\n'));

/**
 * Puts script and style into the page, which then needs no other file. Only these two may run, and nothing may be fetched:
 * whatever a building file manages to smuggle into the data stays text.
 */
function single(): Plugin {
    return {
        name: 'single-file',
        enforce: 'post',
        transform: { filter: { id: /shaders\.ts$/ }, handler: (code) => squeeze(code) },
        generateBundle(_, bundle) {
            const files = Object.values(bundle);
            const page = files.find((f) => f.fileName === 'index.html');
            const script = files.find((f) => f.type === 'chunk');
            const style = files.find((f) => f.fileName.endsWith('.css'));
            if (page?.type !== 'asset' || script?.type !== 'chunk' || style?.type !== 'asset') throw new Error('expected one page, one script and one style');
            const code = script.code.trim().replaceAll('</script', '<\\/script').replaceAll('<!--', '<\\!--');
            const css = String(style.source).trim();
            const policy = `default-src 'none'; script-src ${hash(code)}; style-src ${hash(css)}; base-uri 'none'; form-action 'none'`;
            page.source = String(page.source)
                .replace(/\s*<script type="module"[^>]*><\/script>/, '')
                .replace(/\s*<link rel="stylesheet"[^>]*>/, '')
                .replace('<meta name="viewport"', () => `<meta http-equiv="Content-Security-Policy" content="${policy}">\n<meta name="viewport"`)
                .replace('</head>', () => `<style>${css}</style>\n</head>`)
                .replace('</body>', () => `<script type="module">${code}</script>\n</body>`);
            for (const f of [script, style]) delete bundle[f.fileName];
        },
    };
}

export default defineConfig({
    base: './',
    build: { target: 'es2023', modulePreload: false, assetsInlineLimit: 1e6 },
    plugins: [single()],
});

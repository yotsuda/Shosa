// Two bundles: the extension (Node, inside VS Code) and the preview (a browser page inside
// a webview). The preview carries three.js with it: a webview cannot load from a CDN.
import { copyFileSync, writeFileSync } from 'node:fs';
import { build } from 'esbuild';

const extension = await build({
  entryPoints: ['src/extension.ts'],
  bundle: true,
  platform: 'node',
  format: 'cjs',
  external: ['vscode'],
  outfile: 'dist/extension.js',
  sourcemap: true,
  metafile: true,
});

// The characters as a part of another program's page (DESIGN.md 152): src/preview/library.js, one script setting
// globalThis.ShosaCharacters. three.js, its GLTF loader and three-vrm are the page's own, taken from
// globalThis.ShosaCharactersDeps (set before the script is loaded): two copies of three.js in one scene do not mix.
const fromPage = {
  name: 'from-page',
  setup(b) {
    const deps = { 'three': 'three', 'three/examples/jsm/loaders/GLTFLoader.js': 'GLTFLoader', '@pixiv/three-vrm': 'vrm' };
    b.onResolve({ filter: /^(three|three\/examples\/jsm\/loaders\/GLTFLoader\.js|@pixiv\/three-vrm)$/ }, args => ({ path: deps[args.path], namespace: 'from-page' }));
    b.onLoad({ filter: /.*/, namespace: 'from-page' }, args => ({
      contents: `const d = globalThis.ShosaCharactersDeps; if (!d || !d[${JSON.stringify(args.path)}]) throw new Error('ShosaCharactersDeps.${args.path} is not set: set it before loading Shosa characters'); module.exports = d[${JSON.stringify(args.path)}];`,
      loader: 'js',
    }));
  },
};
await build({
  entryPoints: ['src/preview/library.js'],
  bundle: true,
  platform: 'browser',
  format: 'iife',
  globalName: 'ShosaCharacters',
  outfile: 'dist/characters.js',
  minify: true,
  plugins: [fromPage],
});

// What VS Code runs once when the extension is uninstalled (package.json's `vscode:uninstall`): Node alone, no `vscode`.
await build({
  entryPoints: ['src/uninstall.ts'],
  bundle: true,
  platform: 'node',
  format: 'cjs',
  outfile: 'dist/uninstall.js',
});

const preview = await build({
  entryPoints: ['src/preview/main.js'],
  bundle: true,
  platform: 'browser',
  format: 'iife',
  outfile: 'dist/preview.js',
  minify: true,
  metafile: true,
});

// The synthesiser's audio-thread half is a file of its own: the page hands it to audioWorklet.addModule.
copyFileSync('node_modules/spessasynth_lib/dist/spessasynth_processor.min.js', 'dist/spessasynth_processor.min.js');

// The packages whose code went into dist, for the third-party notices (tools\third-party-notices.ps1).
// Not shipped itself: tools\pack-extension.ps1 leaves *.packages.json out.
const packages = new Set(['node_modules/spessasynth_lib']);
for (const result of [extension, preview]) {
  for (const input of Object.keys(result.metafile.inputs)) {
    // The innermost package (a nested node_modules is another copy, maybe another version).
    const match = /^(.*node_modules\/(?:@[^/]+\/)?[^/]+)\//.exec(input);
    if (match) packages.add(match[1]);
  }
}
writeFileSync('dist/bundled.packages.json', JSON.stringify([...packages].sort(), null, 2) + '\n');

console.log(`built dist/extension.js, dist/preview.js and dist/spessasynth_processor.min.js (${packages.size} packages bundled)`);

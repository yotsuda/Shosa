// The MCP server's registration with Claude Code (src/aiSetupCore.ts, DESIGN.md 144): the commands, the lines
// shown to a user without the claude command, when to ask, and when an update registers the new `shosa`.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { transformSync } from 'esbuild';

const ts = readFileSync(new URL('../src/aiSetupCore.ts', import.meta.url), 'utf8');
const { code } = transformSync(ts, { loader: 'ts', format: 'esm' });
const core = await import('data:text/javascript,' + encodeURIComponent(code));

const exe = 'C:\\Users\\me\\.vscode\\extensions\\yotsuda.shosa-0.4.0-win32-x64\\server\\shosa.exe';

test('removed, then added at the user\'s level as "shosa", the program run with mcp', () => {
  assert.deepEqual(core.claudeMcpArgs(exe), {
    remove: ['mcp', 'remove', '--scope', 'user', 'shosa'],
    add: ['mcp', 'add', '--scope', 'user', 'shosa', '--', exe, 'mcp'],
  });
});

test('the lines for a user to run: quoted where a path holds a space', () => {
  assert.equal(core.claudeAddLine('C:\\Program Files\\shosa.exe'), 'claude mcp add --scope user shosa -- "C:\\Program Files\\shosa.exe" mcp');
  assert.equal(core.mcpServerLine(exe), `${exe} mcp`);
  assert.equal(core.claudeRemoveLine(), 'claude mcp remove --scope user shosa');
});

test('the keys are the ones Soro, Lily# and Kakiwari remember', () => {
  assert.equal(core.REGISTERED, 'mcp.claudeCode.registered');
  assert.equal(core.ASKED, 'mcp.claudeCode.asked');
});

test('asked when never answered, or put off in another version; never after Don\'t Ask Again', () => {
  assert.equal(core.mayAsk(undefined, '0.4.0'), true);
  assert.equal(core.mayAsk('0.3.0', '0.4.0'), true);
  assert.equal(core.mayAsk('0.4.0', '0.4.0'), false);
  assert.equal(core.mayAsk('never', '0.4.0'), false);
  assert.match(core.QUESTION, /^Shosa: add its MCP server to Claude Code\? /);
});

test('a server remembered as added is looked for on Claude Code\'s list at every start; otherwise only when a question may be asked', () => {
  assert.equal(core.needsLookup(true, 'never', '0.4.0'), true);
  assert.equal(core.needsLookup(false, undefined, '0.4.0'), true);
  assert.equal(core.needsLookup(false, 'never', '0.4.0'), false);
  assert.equal(core.needsLookup(false, '0.4.0', '0.4.0'), false);
});

test('forgets a server taken off Claude Code\'s list from outside, and asks again once', () => {
  // On the list: remembered if it was not, and kept current.
  assert.deepEqual(core.afterLookup(true, undefined, '0.4.0', true), { remember: false, forget: false, keepCurrent: true, ask: false });
  assert.deepEqual(core.afterLookup(false, undefined, '0.4.0', true), { remember: true, forget: false, keepCurrent: true, ask: false });
  // Remembered but gone (`claude mcp remove` by hand): forgotten, and asked as one who never answered.
  assert.deepEqual(core.afterLookup(true, undefined, '0.4.0', false), { remember: false, forget: true, keepCurrent: false, ask: true });
  // … unless they said never (the extension's own Remove says so too), or not now in this version.
  assert.deepEqual(core.afterLookup(true, 'never', '0.4.0', false), { remember: false, forget: true, keepCurrent: false, ask: false });
  assert.deepEqual(core.afterLookup(true, '0.4.0', '0.4.0', false), { remember: false, forget: true, keepCurrent: false, ask: false });
  // Never added, not on the list: the question, as before.
  assert.deepEqual(core.afterLookup(false, '0.3.0', '0.4.0', false), { remember: false, forget: false, keepCurrent: false, ask: true });
});

test('offer: claude is asked for before anything is remembered or forgotten', () => {
  const src = readFileSync(new URL('../src/aiSetup.ts', import.meta.url), 'utf8');
  const offer = src.slice(src.indexOf('async function offer('), src.indexOf('async function keepCurrent('));
  const version = offer.indexOf("run(['--version'])"), get = offer.indexOf("run(['mcp', 'get', MCP_NAME])");
  assert.ok(version >= 0 && version < get && get < offer.indexOf('globalState.update('));
});

test('after adding, a Claude Code already open is told to start again: it does not list a server added after it started', () => {
  // (The owner tried it, 2026-12-08: /mcp in an open Claude Code did not list it, so "then Reconnect" was wrong.)
  const src = readFileSync(new URL('../src/aiSetup.ts', import.meta.url), 'utf8');
  assert.ok(src.includes('A Claude Code started from now on uses it. Start one that is already open again.'));
  assert.ok(!src.includes('then Reconnect'));
});

test('the server runs from a place of its own, so a Claude Code running it never holds the extension\'s folder', () => {
  // (2026-12-08: two `shosa.exe mcp` from the extension's folder made `code --install-extension` fail with EPERM.)
  const src = readFileSync(new URL('../src/aiSetup.ts', import.meta.url), 'utf8');
  assert.equal(core.mcpPlace('C:\\Users\\me\\AppData\\Local', 'C:\\Users\\me', 'win32').replace(/\\/g, '/'), 'C:/Users/me/AppData/Local/Shosa/mcp');
  assert.match(src, /mcpPlace\(process\.env\.LOCALAPPDATA/);
  const add = src.slice(src.indexOf('async function add('), src.indexOf('async function remove('));
  assert.ok(add.indexOf('deploy(context, true)') >= 0 && add.indexOf('deploy(context, true)') < add.indexOf('await starts(shosa)'),
    'put in its place, then started, then registered');
  const remove = src.slice(src.indexOf('async function remove('), src.indexOf('async function offer('));
  assert.match(remove, /removePlace\(place\(context\)\.target\)/);
  // Registered from the extension's folder before: registered again at the place; at the place already: left.
  const dir = 'C:\\Users\\me\\.vscode\\extensions';
  const placed = 'C:\\Users\\me\\AppData\\Local\\Shosa\\mcp\\shosa.exe';
  assert.equal(core.needsRegisteringAgain(`${dir}\\yotsuda.shosa-0.3.0\\server\\shosa.exe`, placed, dir, 'yotsuda.shosa-'), true);
  assert.equal(core.needsRegisteringAgain(placed, placed, dir, 'yotsuda.shosa-'), false);
});

test('claude mcp get: the program it runs', () => {
  assert.equal(core.registeredCommand(`shosa:\n  Scope: User config\n  Type: stdio\n  Command: ${exe}\n  Args: mcp\n`), exe);
  assert.equal(core.registeredCommand('No MCP server found'), undefined);
});

test('registered again only from another version of this extension', () => {
  const dir = 'C:\\Users\\me\\.vscode\\extensions';
  const older = 'C:\\Users\\me\\.vscode\\extensions\\yotsuda.shosa-0.3.0-win32-x64\\server\\shosa.exe';
  assert.equal(core.needsRegisteringAgain(older, exe, dir, 'yotsuda.shosa-'), true);
  assert.equal(core.needsRegisteringAgain(exe, exe, dir, 'yotsuda.shosa-'), false);
  assert.equal(core.needsRegisteringAgain('C:\\MyProj\\Shosa\\Shosa.Cli\\bin\\Debug\\net10.0\\shosa.exe', exe, dir, 'yotsuda.shosa-'), false);
  assert.equal(core.needsRegisteringAgain(undefined, exe, dir, 'yotsuda.shosa-'), false);
});

test('package.json: starts with VS Code, and the two commands are there', () => {
  const pkg = JSON.parse(readFileSync(new URL('../package.json', import.meta.url), 'utf8'));
  assert.ok(pkg.activationEvents.includes('onStartupFinished'));
  const titles = Object.fromEntries(pkg.contributes.commands.map(c => [c.command, `${c.category}: ${c.title}`]));
  assert.equal(titles['shosa.addMcpServer'], 'Shosa: Add the MCP Server to Claude Code');
  assert.equal(titles['shosa.removeMcpServer'], 'Shosa: Remove the MCP Server from Claude Code');
});

test('uninstalled: a registration of the place is taken off Claude Code\'s list and the place deleted; another is left', () => {
  const pkg = JSON.parse(readFileSync(new URL('../package.json', import.meta.url), 'utf8'));
  assert.equal(pkg.scripts['vscode:uninstall'], 'node ./dist/uninstall.js');
  const src = readFileSync(new URL('../src/uninstall.ts', import.meta.url), 'utf8');
  assert.ok(!/from 'vscode'/.test(src), 'VS Code runs it under Node alone');
  assert.ok(src.indexOf('samePath(registered, placed)') < src.indexOf('claudeMcpArgs(\'\').remove'));
  assert.match(src, /removePlace\(target\)/);
  assert.equal(core.samePath('c:\\Users\\Me\\AppData\\Local\\Shosa\\mcp\\shosa.exe', 'C:/Users/me/AppData/Local/Shosa/mcp/shosa.exe'), true);
  assert.equal(core.samePath('C:\\MyProj\\Shosa\\Shosa.Cli\\bin\\Debug\\net10.0\\shosa.exe', 'C:/Users/me/AppData/Local/Shosa/mcp/shosa.exe'), false);
});

test('the server folder is copied to its place, and again only when it came from another server', async () => {
  const { build } = await import('esbuild');
  const { mkdtempSync, mkdirSync, writeFileSync: write, existsSync, utimesSync, readdirSync, rmSync } = await import('node:fs');
  const { join } = await import('node:path');
  const { tmpdir } = await import('node:os');
  const out = await build({ entryPoints: [new URL('../src/mcpServerPlace.ts', import.meta.url).pathname.replace(/^\/(\w:)/, '$1')], bundle: true, platform: 'node', format: 'esm', write: false });
  const place = await import('data:text/javascript,' + encodeURIComponent(out.outputFiles[0].text));
  const root = mkdtempSync(join(tmpdir(), 'shosa-place-'));
  try {
    const source = join(root, 'server'), target = join(root, 'mcp');
    mkdirSync(join(source, 'lib'), { recursive: true });
    write(join(source, 'shosa.exe'), 'one');
    write(join(source, 'lib', 'a.dll'), 'a');
    const exe = place.placeServer(source, target, 'shosa.exe');
    assert.equal(exe, join(target, 'shosa.exe'));
    assert.ok(existsSync(join(target, 'lib', 'a.dll')) && existsSync(join(target, '.copied-from')));
    // Nothing changed: not copied again (a file written there meanwhile stays).
    write(join(target, 'lib', 'a.dll'), 'touched');
    place.placeServer(source, target, 'shosa.exe');
    assert.equal(readFileSync(join(target, 'lib', 'a.dll'), 'utf8'), 'touched');
    // Another server with an OLDER time (as a VSIX may unpack it): copied again all the same.
    write(join(source, 'shosa.exe'), 'two!');
    utimesSync(join(source, 'shosa.exe'), new Date(2000, 0, 1), new Date(2000, 0, 1));
    place.placeServer(source, target, 'shosa.exe');
    assert.equal(readFileSync(join(target, 'shosa.exe'), 'utf8'), 'two!');
    assert.equal(readFileSync(join(target, 'lib', 'a.dll'), 'utf8'), 'a');
    // A file the server no longer has is taken away; the mark stays.
    write(join(target, 'stale.dll'), 'x');
    place.placeServer(source, target, 'shosa.exe');
    assert.ok(!readdirSync(target).includes('stale.dll') && readdirSync(target).includes('.copied-from'));
    place.removePlace(target);
    assert.ok(!existsSync(target));
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});


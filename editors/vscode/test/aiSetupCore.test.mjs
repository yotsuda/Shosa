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

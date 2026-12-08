// Shosa's tools for an AI app outside VS Code's chat (DESIGN.md 144): the bundled `shosa` serves them as an MCP
// server (`shosa mcp`), registered with Claude Code at the user's level. What is run and said is made here,
// apart from VS Code (test/aiSetupCore.test.mjs). The same shape as Lily#'s (its aiSetupCore.ts), Soro's and
// Kakiwari's.

import * as path from 'path';

/** The MCP server's name in an AI app's list. */
export const MCP_NAME = 'shosa';

/** The server's own place (%LOCALAPPDATA%\Shosa\mcp; elsewhere the user's application data), as Soro's is. */
export function mcpPlace(localAppData: string | undefined, home: string, platform: string): string {
  const base = localAppData ?? path.join(home, platform === 'darwin' ? 'Library/Application Support' : '.local/share');
  return path.join(base, 'Shosa', 'mcp');
}

/** Two paths of the same file, as Windows compares them (case and / or \ not counted). */
export function samePath(a: string, b: string): boolean {
  const norm = (p: string) => p.replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase();
  return norm(a) === norm(b);
}

/** Claude Code's commands: the old registration taken away (a path of another version), then this one. */
export function claudeMcpArgs(shosa: string): { remove: string[]; add: string[] } {
  return {
    remove: ['mcp', 'remove', '--scope', 'user', MCP_NAME],
    add: ['mcp', 'add', '--scope', 'user', MCP_NAME, '--', shosa, 'mcp'],
  };
}

/** An argument as a shell reads it: quoted where it holds a space or a quote. */
export function shellArg(arg: string): string {
  return /[\s"]/.test(arg) ? `"${arg.replace(/"/g, '\\"')}"` : arg;
}

/** The line to register the server with Claude Code by hand, where its command is not found. */
export function claudeAddLine(shosa: string): string {
  return ['claude', ...claudeMcpArgs(shosa).add].map(shellArg).join(' ');
}

/** The line another AI app registers as a stdio MCP server. */
export function mcpServerLine(shosa: string): string {
  return `${shellArg(shosa)} mcp`;
}

/** Claude Code's command to take the server off its list, by hand. */
export function claudeRemoveLine(): string {
  return ['claude', ...claudeMcpArgs('').remove].join(' ');
}

/** The program `claude mcp get` says the server runs (its `Command:` line), or undefined. */
export function registeredCommand(said: string): string | undefined {
  const m = /^\s*Command:\s*(.+?)\s*$/m.exec(said);
  return m ? m[1] : undefined;
}

/**
 * Whether the server is to be registered again: registered with another version's `shosa` of this extension
 * (the extension's folders are named by their version, side by side in VS Code's extensions folder: `prefix`
 * is this one's name up to its version, `yotsuda.shosa-`). A `shosa` registered from anywhere else — a build
 * of one's own — is left as it is.
 */
export function needsRegisteringAgain(registered: string | undefined, shosa: string | undefined, extensionsDir: string, prefix: string): boolean {
  if (registered === undefined || shosa === undefined || registered === shosa) {
    return false;
  }
  const norm = (p: string) => p.replace(/\\/g, '/').toLowerCase();
  const dir = norm(extensionsDir).replace(/\/+$/, '') + '/';
  return norm(registered).startsWith(dir + prefix.toLowerCase());
}

/** What is remembered of Claude Code, for this user on this machine (the same keys as Soro's, Lily#'s and Kakiwari's). */
export const REGISTERED = 'mcp.claudeCode.registered';
export const ASKED = 'mcp.claudeCode.asked';
/** The `shosa` registered, to register again when an update of the extension brings another. */
export const REGISTERED_PROGRAM = 'mcp.claudeCode.shosa';

/** Whether the question is to be asked: never answered, or put off in another version than this one. */
export function mayAsk(asked: string | undefined, version: string): boolean {
  return asked !== 'never' && asked !== version;
}

/**
 * Whether Claude Code is looked at when the extension starts: always for a server remembered as added (to keep it
 * current, or to find it taken off the list from outside), else only for a question that may be asked.
 */
export function needsLookup(registered: boolean, asked: string | undefined, version: string): boolean {
  return registered || mayAsk(asked, version);
}

/**
 * What follows from Claude Code's list (`claude mcp get shosa`), once claude has been found: a server on it is
 * remembered (if it was not) and kept current; one remembered but no longer on it is forgotten (owner's decision
 * 2026-12-08: taken off by hand, it was never asked about again), and then asked about as by one who never
 * answered — unless the answer was "never", or "not now" in this version.
 */
export function afterLookup(registered: boolean, asked: string | undefined, version: string, onList: boolean):
  { remember: boolean; forget: boolean; keepCurrent: boolean; ask: boolean } {
  if (onList) {
    return { remember: !registered, forget: false, keepCurrent: true, ask: false };
  }
  return { remember: false, forget: registered, keepCurrent: false, ask: mayAsk(asked, version) };
}

/** The question, five seconds after VS Code starts. */
export const QUESTION = 'Shosa: add its MCP server to Claude Code? Claude Code can then write, check and look at dances (.shosa) with Shosa\'s tools.';

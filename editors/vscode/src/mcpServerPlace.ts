// The MCP server's own place (DESIGN.md 144): the extension's `server` folder copied to %LOCALAPPDATA%\Shosa\mcp and
// registered from there, as Soro's, Lily#'s and Kakiwari's are. A Claude Code that is open runs the server it started
// with and holds its files; were they the extension's, VS Code could not move the extension's folder to update it
// (EPERM, "Please restart VS Code before reinstalling", 2026-12-08). No `vscode` here: what VS Code runs when the
// extension is uninstalled (uninstall.ts) uses it too. After Lily#'s mcpServerPlace.ts.

import { execFile } from 'child_process';
import * as fs from 'fs';
import * as path from 'path';
import { shellArg } from './aiSetupCore';

/** The file in the place that says which server it was copied from: copied again when that changes. */
const COPIED_FROM = '.copied-from';
const isAside = (name: string) => /\.old-\d+$/.test(name);
export const stamp = (): string => new Date().toISOString().replace(/\D/g, '').slice(0, 14);

/**
 * What tells a server folder from another: its folder and its program's size and time. (Not the time alone: a VSIX
 * unpacked may keep an older time than the copy, and the copy would never be made again.)
 */
function sourceMark(source: string, exeName: string): string {
  const s = fs.statSync(path.join(source, exeName));
  return `${source}|${s.size}|${Math.round(s.mtimeMs)}`;
}

/**
 * Makes `to` hold what `from` holds: its files copied over; a file in use there is renamed `*.old-<stamp>` first
 * (Windows will not write over it, but lets it be renamed), and old ones nothing holds now are deleted. What `from`
 * does not hold is taken away: the place is the server's alone.
 */
export function copyAside(from: string, to: string, when: string): void {
  fs.mkdirSync(to, { recursive: true });
  for (const entry of fs.readdirSync(to, { withFileTypes: true })) {
    if (entry.isFile() && isAside(entry.name)) {
      try {
        fs.unlinkSync(path.join(to, entry.name));
      } catch {
        // still held: next time
      }
    }
  }
  for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
    const source = path.join(from, entry.name);
    const target = path.join(to, entry.name);
    if (entry.isDirectory()) {
      copyAside(source, target, when);
      continue;
    }
    try {
      fs.copyFileSync(source, target);
    } catch {
      fs.renameSync(target, `${target}.old-${when}`);
      fs.copyFileSync(source, target);
    }
  }
  for (const name of left(from, to)) {
    const gone = path.join(to, name);
    try {
      fs.rmSync(gone, { recursive: true, force: true });
    } catch {
      try {
        fs.renameSync(gone, `${gone}.old-${when}`);
      } catch {
        // held, and not to be renamed: next time
      }
    }
  }
}

/** What `to` holds that `from` does not (but what was renamed aside, and the mark): to be taken away. */
export function left(from: string, to: string): string[] {
  if (!fs.existsSync(to)) {
    return [];
  }
  const kept = new Set(fs.readdirSync(from));
  return fs.readdirSync(to).filter(name => !kept.has(name) && !isAside(name) && name !== COPIED_FROM);
}

/**
 * The server put in its place, copied there when it is not there, was copied from another server (another version
 * of the extension), or the place holds more (`always`: copied whatever). Returns the program in the place.
 */
export function placeServer(source: string, target: string, exeName: string, always = false): string {
  const exe = path.join(target, exeName);
  const mark = sourceMark(source, exeName);
  const markFile = path.join(target, COPIED_FROM);
  const copied = fs.existsSync(markFile) ? fs.readFileSync(markFile, 'utf8') : undefined;
  if (always || !fs.existsSync(exe) || copied !== mark || left(source, target).length > 0) {
    copyAside(source, target, stamp());
    fs.writeFileSync(markFile, mark);
    if (process.platform !== 'win32') {
      try {
        fs.chmodSync(exe, 0o755);
      } catch {
        // left to show itself when the server is started
      }
    }
  }
  return exe;
}

/**
 * The place deleted: what a Claude Code still runs stays (Windows), and goes with the next removal. File by file:
 * `fs.rmSync` stops at the first file it cannot delete and leaves the ones after it (Lily#, 2026-12-13).
 */
export function removePlace(target: string): void {
  let entries: fs.Dirent[];
  try {
    entries = fs.readdirSync(target, { withFileTypes: true });
  } catch {
    return;
  }
  for (const entry of entries) {
    const p = path.join(target, entry.name);
    if (entry.isDirectory()) {
      removePlace(p);
      continue;
    }
    try {
      fs.unlinkSync(p);
    } catch {
      // held by a Claude Code that runs it
    }
  }
  try {
    fs.rmdirSync(target);
  } catch {
    // not empty: something in it is held
  }
}

/** Runs Claude Code's command: whether it succeeded, and what it said (its error's first line when it failed). */
export function runClaude(args: string[]): Promise<{ ok: boolean; text: string }> {
  // On Windows `claude` may be a .cmd shim, found through the shell.
  const shell = process.platform === 'win32';
  return new Promise(resolve => execFile('claude', shell ? args.map(shellArg) : args, { shell, timeout: 30000, windowsHide: true },
    (error, stdout, stderr) => resolve(error
      ? { ok: false, text: (stderr.trim() || error.message).split(/\r?\n/)[0] }
      : { ok: true, text: stdout })));
}

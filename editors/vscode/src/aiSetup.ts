// Shosa's MCP server for Claude Code (DESIGN.md 144): the grammar, the guide, the check, the song and the sheet
// through the bundled `shosa mcp`. The same shape as Soro's, Lily#'s and Kakiwari's: asked once, never added
// unasked (it would be in every Claude Code the user starts), kept current by itself once added, and taken
// off by a command.

import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import * as vscode from 'vscode';
import { spawn } from 'child_process';
import {
  afterLookup, ASKED, claudeAddLine, claudeMcpArgs, claudeRemoveLine, MCP_NAME, mcpPlace, mcpServerLine, needsLookup, needsRegisteringAgain,
  QUESTION, REGISTERED, REGISTERED_PROGRAM, registeredCommand,
} from './aiSetupCore';
import { placeServer, removePlace, runClaude as run } from './mcpServerPlace';

/** The `shosa` the package carries (tools\pack-extension.ps1 puts it in `server`); none when run from the repository. */
function program(context: vscode.ExtensionContext): string | undefined {
  const file = path.join(place(context).source, place(context).exeName);
  return fs.existsSync(file) ? file : undefined;
}

// The server runs from a place of its own that outlives the extension's updates, as Soro's does
// (%LOCALAPPDATA%\Shosa\mcp, mcpServerPlace.ts): registered from the extension's folder, a Claude Code running it held
// that folder, and the extension could not be installed again (EPERM on renaming yotsuda.shosa-0.3.0, 2026-12-08,
// DESIGN.md 144). Claude Code is pointed at the place once; an update copies the new server there.
function place(context: vscode.ExtensionContext): { source: string; target: string; exeName: string } {
  const exeName = process.platform === 'win32' ? 'shosa.exe' : 'shosa';
  return { source: path.join(context.extensionPath, 'server'), target: mcpPlace(process.env.LOCALAPPDATA, os.homedir(), process.platform), exeName };
}

/** Puts the server in its place (copied again when it came from another server); undefined without one to put. */
function deploy(context: vscode.ExtensionContext, always = false): string | undefined {
  const { source, target, exeName } = place(context);
  if (!fs.existsSync(path.join(source, exeName))) {
    const there = path.join(target, exeName);
    return fs.existsSync(there) ? there : undefined;
  }
  return placeServer(source, target, exeName, always);
}

export function registerAiSetup(context: vscode.ExtensionContext, output: () => vscode.OutputChannel): void {
  context.subscriptions.push(
    vscode.commands.registerCommand('shosa.addMcpServer', () => add(context, output)),
    vscode.commands.registerCommand('shosa.removeMcpServer', () => remove(context, output)));
  // (five seconds on: the start is not kept waiting)
  const timer = setTimeout(() => { void offer(context, output); }, 5000);
  context.subscriptions.push({ dispose: () => clearTimeout(timer) });
}

/** "Add the MCP Server to Claude Code": the server put in its place, and registered with Claude Code for the user. */
async function add(context: vscode.ExtensionContext, output: () => vscode.OutputChannel): Promise<void> {
  if (!program(context)) {
    void vscode.window.showErrorMessage('Shosa: this build has no shosa program, which runs the MCP server (build the package with tools\\pack-extension.ps1).');
    return;
  }
  let shosa: string | undefined;
  try {
    shosa = deploy(context, true);
  } catch (error) {
    void vscode.window.showErrorMessage(`Shosa: could not put the MCP server in ${place(context).target}: ${String(error)}`);
    return;
  }
  if (!shosa) {
    return;
  }
  const folder = path.dirname(shosa);
  // Started once before it is registered, as Soro's is: a server that does not start is registered for
  // nothing, and Claude Code says of it only that the connection was closed.
  const started = await starts(shosa);
  if (started !== true) {
    output().appendLine(`Add the MCP Server to Claude Code: the server does not start: ${started}`);
    void vscode.window.showErrorMessage(`Shosa: the MCP server is in ${folder}, but it does not start, so it was not registered with Claude Code: ${started}`);
    return;
  }
  const failure = await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: 'Shosa: adding the MCP server to Claude Code…' },
    () => register(shosa));
  if (failure !== undefined) {
    output().appendLine(`Add the MCP Server to Claude Code: ${failure}`);
    const line = claudeAddLine(shosa);
    const copy = 'Copy the command';
    const picked = await vscode.window.showWarningMessage(
      `Shosa: the MCP server is in ${folder}, but the claude command was not found. Register it by running this:\n${line}`, copy);
    if (picked === copy) {
      await vscode.env.clipboard.writeText(line);
    }
    return;
  }
  await remember(context, shosa);
  // (for another AI app: the stdio server's command)
  output().appendLine(`Shosa's MCP server added to Claude Code: ${mcpServerLine(shosa)}`);
  void vscode.window.showInformationMessage(
    `Shosa: the MCP server is in ${folder} and registered with Claude Code. A Claude Code started from now on uses it. Start one that is already open again.`);
}

/** "Remove the MCP Server from Claude Code": taken off Claude Code's list, and its place deleted; not asked about again. */
async function remove(context: vscode.ExtensionContext, output: () => vscode.OutputChannel): Promise<void> {
  const said = await run(claudeMcpArgs('').remove);
  removePlace(place(context).target);
  await context.globalState.update(REGISTERED, false);
  await context.globalState.update(REGISTERED_PROGRAM, undefined);
  await context.globalState.update(ASKED, 'never');
  if (said.ok) {
    void vscode.window.showInformationMessage('Shosa: the MCP server is removed from Claude Code. (A Claude Code that is open keeps it until it is started again.)');
    return;
  }
  output().appendLine(`Remove the MCP Server from Claude Code: ${said.text}`);
  const line = claudeRemoveLine();
  const copy = 'Copy the command';
  const picked = await vscode.window.showWarningMessage(
    `Shosa: Claude Code did not take the MCP server off its list (it was not on it, or the claude command was not found). To take it off, run this:\n${line}`, copy);
  if (picked === copy) {
    await vscode.env.clipboard.writeText(line);
  }
}

/**
 * When the extension starts (with VS Code): where the server is added already, registered again with this
 * version's `shosa` when an update brought another (without a word); else, for a user who has Claude Code and
 * has not said, the question whether to add it, once (put off, it is asked again after the next update;
 * "Don't Ask Again" is kept). What is remembered follows Claude Code's list (owner's decision 2026-12-08): a
 * server remembered as added that is no longer on it is forgotten, and asked about as by one who never answered.
 */
async function offer(context: vscode.ExtensionContext, output: () => vscode.OutputChannel): Promise<void> {
  // Not while the extension is being developed or tested: the question is for who installed it.
  if (context.extensionMode !== vscode.ExtensionMode.Production) {
    return;
  }
  if (!program(context)) {
    return;
  }
  const registered = context.globalState.get<boolean>(REGISTERED) === true;
  const version = String(context.extension.packageJSON.version ?? '');
  const asked = context.globalState.get<string>(ASKED);
  if (!needsLookup(registered, asked, version)) {
    return;
  }
  // No Claude Code here (or not found now): nothing is asked, and nothing remembered or forgotten (one installed
  // later is asked about at the next start).
  if (!(await run(['--version'])).ok) {
    return;
  }
  const got = await run(['mcp', 'get', MCP_NAME]);
  const next = afterLookup(registered, asked, version, got.ok);
  if (next.remember) {
    // Registered before this was remembered (by hand): remembered now, and kept current if it is the extension's own.
    await context.globalState.update(REGISTERED, true);
    await context.globalState.update(REGISTERED_PROGRAM, registeredCommand(got.text));
  }
  if (next.forget) {
    // Remembered as added, but taken off Claude Code's list from outside (`claude mcp remove` by hand, Claude Code
    // set up anew). Taken off by the extension's Remove command, it says "never" too, and is not asked about.
    await context.globalState.update(REGISTERED, false);
    await context.globalState.update(REGISTERED_PROGRAM, undefined);
  }
  if (next.keepCurrent) {
    await keepCurrent(context, output);
  }
  if (!next.ask) {
    return;
  }

  const yes = 'Add', later = 'Not Now', never = 'Don\'t Ask Again';
  const picked = await vscode.window.showInformationMessage(QUESTION, yes, later, never);
  if (picked === yes) {
    await add(context, output);
  } else {
    // Not Now, or the message closed: asked again after the next update.
    await context.globalState.update(ASKED, picked === never ? 'never' : version);
  }
}

/**
 * Once added: the server in its place brought up to this version's (without a word: Claude Code points at the
 * place), and registered again at the place where it was registered from a folder of this extension (as before
 * DESIGN.md 144's place). One registered from anywhere else — a build of one's own — is left as it is.
 */
async function keepCurrent(context: vscode.ExtensionContext, output: () => vscode.OutputChannel): Promise<void> {
  let shosa: string | undefined;
  try {
    shosa = deploy(context);
  } catch (error) {
    output().appendLine(`Shosa's MCP server could not be brought up to date in ${place(context).target}: ${String(error)}`);
    return;
  }
  const before = context.globalState.get<string>(REGISTERED_PROGRAM);
  if (!shosa || !needsRegisteringAgain(before, shosa, path.dirname(context.extensionPath), `${context.extension.id}-`)) {
    return;
  }
  const failure = await register(shosa);
  if (failure === undefined) {
    await remember(context, shosa);
    output().appendLine(`Shosa's MCP server added again to Claude Code: ${mcpServerLine(shosa)}`);
  } else {
    output().appendLine(`Shosa's MCP server could not be added again to Claude Code: ${failure}`);
  }
}

async function remember(context: vscode.ExtensionContext, shosa: string): Promise<void> {
  await context.globalState.update(REGISTERED, true);
  await context.globalState.update(REGISTERED_PROGRAM, shosa);
}

/** Registers the server with Claude Code; undefined when done, else what went wrong. */
async function register(shosa: string): Promise<string | undefined> {
  const args = claudeMcpArgs(shosa);
  await run(args.remove);   // none there yet is no failure
  const said = await run(args.add);
  return said.ok ? undefined : said.text;
}

/** Whether `shosa mcp` starts and answers an initialize: true, or what it said instead (its first lines). */
function starts(shosa: string): Promise<true | string> {
  return new Promise(resolve => {
    let said = '', over = false;
    const firstLines = () => said.split(/\r?\n/).filter(l => l.trim()).slice(0, 4).join(' ');
    const done = (result: true | string): void => {
      if (over) {
        return;
      }
      over = true;
      clearTimeout(timer);
      try {
        child.kill();
      } catch {
        // gone
      }
      resolve(result);
    };
    const child = spawn(shosa, ['mcp'], { windowsHide: true });
    const timer = setTimeout(() => done(firstLines() || 'no answer in 10 seconds'), 10000);
    child.stderr.on('data', (chunk: Buffer) => { said += chunk.toString(); });
    child.stdout.on('data', (chunk: Buffer) => {
      if (chunk.toString().includes('"result"')) {
        done(true);
      }
    });
    child.on('error', error => done(String(error)));
    child.on('exit', code => done(firstLines() || `it ended with ${code}`));
    child.stdin.on('error', () => { /* it ended before it was written to */ });
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: 1, method: 'initialize',
      params: { protocolVersion: '2024-11-05', capabilities: {}, clientInfo: { name: 'shosa-vscode', version: '1' } } }) + '\n');
  });
}

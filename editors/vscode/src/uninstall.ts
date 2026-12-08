// What VS Code runs once when the extension is uninstalled (package.json's `vscode:uninstall`, as dist/uninstall.js;
// it runs under Node, with no `vscode`, after VS Code has let the extension go, at the next start of VS Code).
// Owner's decision 2026-12-08: the MCP server's place is not left behind for the user to find (Claude Code would go
// on using it unseen) — a registration of the place is taken off Claude Code's list, and the place is deleted. A
// registration of anything else (a build of one's own) is left as it is. What a Claude Code that is still open
// runs cannot be deleted on Windows and stays. After Lily#'s uninstall.ts. DESIGN.md 144.

import * as os from 'os';
import * as path from 'path';
import { claudeMcpArgs, MCP_NAME, mcpPlace, registeredCommand, samePath } from './aiSetupCore';
import { removePlace, runClaude } from './mcpServerPlace';

async function main(): Promise<void> {
  const target = mcpPlace(process.env.LOCALAPPDATA, os.homedir(), process.platform);
  const placed = path.join(target, process.platform === 'win32' ? 'shosa.exe' : 'shosa');
  const got = await runClaude(['mcp', 'get', MCP_NAME]);
  const registered = got.ok ? registeredCommand(got.text) : undefined;
  if (registered !== undefined && samePath(registered, placed)) {
    await runClaude(claudeMcpArgs('').remove);
  }
  removePlace(target);
}

void main();

import { execFileSync } from 'node:child_process';
import { repoRoot, resetManualReadings } from './support/db';

const baseUrl = (process.env.E2E_BASE_URL ?? 'http://127.0.0.1:5173').replace(/\/$/, '');
const readyUrl = `${baseUrl}/health/ready`;
const mcpUrl = `${baseUrl}/api/mcp/tools`;

export default async function globalSetup(): Promise<void> {
  execFileSync('docker', ['compose', 'up', '-d', '--build', '--wait'], {
    cwd: repoRoot,
    stdio: 'inherit',
    timeout: 300_000,
  });

  await waitForReady();
  await waitForMcpCatalogue();
  resetManualReadings();
}

async function waitForMcpCatalogue(): Promise<void> {
  const deadline = Date.now() + 120_000;

  while (Date.now() < deadline) {
    try {
      const response = await fetch(mcpUrl);
      if (response.ok) {
        const body = (await response.json()) as { tools?: unknown[] };
        if (Array.isArray(body.tools) && body.tools.length > 0) {
          return;
        }
      }
    } catch {
      // The MCP sidecar is still warming up.
    }

    await new Promise((resolve) => setTimeout(resolve, 1_000));
  }

  throw new Error(`The MCP catalogue did not become ready at ${mcpUrl}`);
}

async function waitForReady(): Promise<void> {
  const deadline = Date.now() + 120_000;

  while (Date.now() < deadline) {
    try {
      const response = await fetch(readyUrl);
      if (response.ok) {
        return;
      }
    } catch {
      // The stack is still starting.
    }

    await new Promise((resolve) => setTimeout(resolve, 1_000));
  }

  throw new Error(`Meter Watch did not become ready at ${readyUrl}`);
}

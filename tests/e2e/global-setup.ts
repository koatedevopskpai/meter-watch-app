import { execFileSync } from 'node:child_process';
import { repoRoot, resetManualReadings } from './support/db';

const readyUrl = `${process.env.E2E_BASE_URL ?? 'http://localhost:5173'}/health/ready`;

export default async function globalSetup(): Promise<void> {
  execFileSync('docker', ['compose', 'up', '-d', '--build', '--wait'], {
    cwd: repoRoot,
    stdio: 'inherit',
    timeout: 300_000,
  });

  await waitForReady();
  resetManualReadings();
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

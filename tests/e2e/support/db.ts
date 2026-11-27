import { execFileSync } from 'node:child_process';
import path from 'node:path';

export const repoRoot = path.resolve(__dirname, '../..');

export function resetManualReadings(): void {
  execFileSync(
    'docker',
    [
      'compose',
      'exec',
      '-T',
      'db',
      'psql',
      '-U',
      'meterwatch',
      '-d',
      'meterwatch',
      '-c',
      'delete from meter_readings where source = 1;',
    ],
    { cwd: repoRoot, stdio: 'pipe' },
  );
}

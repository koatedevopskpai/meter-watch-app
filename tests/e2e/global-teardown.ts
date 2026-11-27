import { resetManualReadings } from './support/db';

export default function globalTeardown(): void {
  resetManualReadings();
}

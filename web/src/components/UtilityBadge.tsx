import type { UtilityType } from '../api';
import { utilityLetters } from '../lib/format';

export function UtilityBadge({ type }: { type: UtilityType }) {
  return (
    <span className={`utility-badge utility-${type.toLowerCase()}`} aria-hidden="true">
      {utilityLetters[type]}
    </span>
  );
}

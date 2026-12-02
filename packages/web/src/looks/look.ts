// The looks a session's screen is drawn in. Classic stays faithful to ACS; GreenGlow (light) and
// Night Shift (dark) restyle the same screen, in the colours of the session's theme
// (palettes.ts), which picks the look.

import type { ScreenSnapshot } from '../protocol/index.ts';
import { decorate, hotspots } from '../decorate/index.ts';
import type { Decorations, Target } from '../decorations.ts';

export type LookId = 'classic' | 'greenglow' | 'night-shift';

export interface Look {
  readonly id: LookId;
  /** Shown in the picker. */
  readonly name: string;
  /** Classes on the terminal, after `terminal`. Night Shift reuses GreenGlow's rules. */
  readonly classes: readonly string[];
  /** What the look draws over the text. Classic has none, so its rendering never changes. */
  readonly decorate?: (snapshot: ScreenSnapshot) => Decorations;
  /** For a look that doesn't decorate: what a click acts on, with nothing drawn. */
  readonly hotspots?: (snapshot: ScreenSnapshot) => readonly Target[];
}

export const LOOKS: readonly Look[] = [
  // Classic draws nothing, but its function-key legends are hotspots, as ACS's are.
  { id: 'classic', name: 'Classic', classes: ['classic'], hotspots },
  { id: 'greenglow', name: 'GreenGlow', classes: ['greenglow'], decorate },
  { id: 'night-shift', name: 'Night Shift', classes: ['greenglow', 'night'], decorate },
];

export function lookById(id: string | null | undefined): Look | undefined {
  return LOOKS.find((look) => look.id === id);
}

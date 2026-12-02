// Light or dark for the whole app, on every page: the user's choice (kept for them on the
// server, and in this browser so a page starts in it), or the system's. It sets data-appearance
// on the root, which style.css and the pages' sheets key their colours on, and each session's
// theme takes its light or dark palette from it (palettes.ts).

import type { Appearance } from './palettes.ts';

export type AppearanceChoice = Appearance | 'system';

const KEY = 'greenglow.appearance';
const LEGACY_LOOK = 'greenglow.look';

function stored(): Storage | undefined {
  try {
    return window.localStorage;
  } catch {
    return undefined;
  }
}

/**
 * The choice this browser last knew. Before there was one, the look chosen then decides: Night
 * Shift was the dark one, GreenGlow the light one.
 */
export function storedChoice(
  storage: Pick<Storage, 'getItem'> | undefined = stored(),
): AppearanceChoice {
  try {
    const saved = storage?.getItem(KEY);
    if (saved === 'light' || saved === 'dark' || saved === 'system') return saved;
    const look = storage?.getItem(LEGACY_LOOK);
    if (look === 'night-shift') return 'dark';
    if (look === 'greenglow') return 'light';
  } catch {
    // Storage blocked: the system's.
  }
  return 'system';
}

/** Whether this browser kept a choice, rather than going by the look chosen before there was one. */
export function choiceIsStored(storage: Pick<Storage, 'getItem'> | undefined = stored()): boolean {
  try {
    return storage?.getItem(KEY) != null;
  } catch {
    return false;
  }
}

const systemDark = (): MediaQueryList | undefined =>
  typeof window.matchMedia === 'function'
    ? window.matchMedia('(prefers-color-scheme: dark)')
    : undefined;

/** The appearance a choice gives now. */
export function resolve(choice: AppearanceChoice): Appearance {
  if (choice !== 'system') return choice;
  return systemDark()?.matches ? 'dark' : 'light';
}

/** The app's appearance: what the user chose, kept in step with the system when that is the choice. */
export class AppearanceState {
  #choice: AppearanceChoice;
  readonly #changed = new Set<(appearance: Appearance) => void>();

  constructor(choice: AppearanceChoice = storedChoice()) {
    this.#choice = choice;
    this.#apply();
    systemDark()?.addEventListener('change', () => {
      if (this.#choice === 'system') this.#apply();
    });
  }

  get choice(): AppearanceChoice {
    return this.#choice;
  }

  get current(): Appearance {
    return resolve(this.#choice);
  }

  /** Changes the choice here; `save` also keeps it in this browser. */
  set(choice: AppearanceChoice, save = true): void {
    if (save)
      try {
        stored()?.setItem(KEY, choice);
      } catch {
        // Storage blocked or full: it still applies to this page.
      }
    if (choice === this.#choice) return;
    this.#choice = choice;
    this.#apply();
  }

  /** Called with the appearance whenever it changes. */
  onChange(listener: (appearance: Appearance) => void): void {
    this.#changed.add(listener);
  }

  #apply(): void {
    const appearance = this.current;
    document.documentElement.dataset.appearance = appearance;
    for (const listener of this.#changed) listener(appearance);
  }
}

/** For the admin and help pages: the appearance this browser keeps, and the server's once known. */
export function followAppearance(): AppearanceState {
  const state = new AppearanceState();
  void fetch('api/me', { headers: { Accept: 'application/json' } })
    .then(async (response) => {
      if (!response.ok) return;
      const me = (await response.json()) as { appearance?: Appearance | null };
      state.set(me.appearance ?? 'system');
    })
    .catch(() => undefined);
  return state;
}

// How one session shows: its theme, rule line and screen size. Each tab has its own, starting
// from the connection's theme and the rule line and screen size last chosen in this browser; a
// saved session brings its own. A live session's view is kept in this browser by session ID, so
// a reload or another tab that joins it shows it the same way.

import type { RuleLine, ScreenSize } from './renderer.ts';

export interface SessionView {
  /** A theme's ID (palettes.ts). */
  theme: string;
  /** The user picked the theme for this session, so it no longer follows the connection's. */
  themeChosen: boolean;
  ruleLine: RuleLine;
  screen: ScreenSize['mode'];
  /** For a fixed screen size. */
  fontSize: number;
}

export const RULE_LINES: readonly { id: RuleLine; name: string }[] = [
  { id: 'off', name: 'Off' },
  { id: 'crosshair', name: 'Crosshair' },
  { id: 'horizontal', name: 'Row' },
  { id: 'vertical', name: 'Column' },
];

export const SCREEN_SIZES: readonly { id: ScreenSize['mode']; name: string }[] = [
  { id: 'scale', name: 'Scale' },
  { id: 'stretch', name: 'Stretch' },
  { id: 'fixed', name: 'Fixed' },
];

export const FONT_SIZES: readonly number[] = [
  10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 26, 28, 32,
];

export function sizeOf(view: SessionView): ScreenSize {
  return view.screen === 'fixed'
    ? { mode: 'fixed', fontSize: view.fontSize }
    : { mode: view.screen };
}

const RULE_LINE_KEY = 'greenglow.rule-line';
const SCREEN_SIZE_KEY = 'greenglow.screen-size';
const FONT_SIZE_KEY = 'greenglow.font-size';
const VIEWS_KEY = 'greenglow.views';
/** The most live sessions' views kept. */
const MAX_VIEWS = 40;

type Store = Pick<Storage, 'getItem' | 'setItem'> | undefined;

function read(storage: Store, key: string): string | null {
  try {
    return storage?.getItem(key) ?? null;
  } catch {
    return null;
  }
}

function write(storage: Store, key: string, value: string): void {
  try {
    storage?.setItem(key, value);
  } catch {
    // Storage blocked or full: it still applies to this page.
  }
}

/** A new session's view in this theme, with the rule line and screen size last chosen here. */
export function startingView(storage: Store, theme: string): SessionView {
  const rule = read(storage, RULE_LINE_KEY);
  const screen = read(storage, SCREEN_SIZE_KEY);
  const font = Number(read(storage, FONT_SIZE_KEY));
  return {
    theme,
    themeChosen: false,
    ruleLine: RULE_LINES.find((r) => r.id === rule)?.id ?? 'off',
    screen: SCREEN_SIZES.find((s) => s.id === screen)?.id ?? 'scale',
    fontSize: FONT_SIZES.includes(font) ? font : 16,
  };
}

/** The rule line and screen size the next new session starts with. */
export function rememberDefaults(storage: Store, view: SessionView): void {
  write(storage, RULE_LINE_KEY, view.ruleLine);
  write(storage, SCREEN_SIZE_KEY, view.screen);
  write(storage, FONT_SIZE_KEY, String(view.fontSize));
}

function views(storage: Store): [string, SessionView][] {
  try {
    const saved: unknown = JSON.parse(read(storage, VIEWS_KEY) ?? '[]');
    return Array.isArray(saved) ? (saved as [string, SessionView][]).filter(valid) : [];
  } catch {
    return [];
  }
}

function valid(entry: unknown): boolean {
  if (!Array.isArray(entry) || entry.length !== 2 || typeof entry[0] !== 'string') return false;
  const view = entry[1] as Partial<SessionView> | null;
  return (
    typeof view === 'object' &&
    view !== null &&
    typeof view.theme === 'string' &&
    RULE_LINES.some((r) => r.id === view.ruleLine) &&
    SCREEN_SIZES.some((s) => s.id === view.screen) &&
    typeof view.fontSize === 'number' &&
    FONT_SIZES.includes(view.fontSize)
  );
}

/** Keeps a live session's view, newest first. */
export function keepView(storage: Store, sessionId: string, view: SessionView): void {
  const rest = views(storage).filter(([id]) => id !== sessionId);
  write(storage, VIEWS_KEY, JSON.stringify([[sessionId, view], ...rest].slice(0, MAX_VIEWS)));
}

/** A live session's view as this browser last kept it. */
export function keptView(storage: Store, sessionId: string): SessionView | undefined {
  const found = views(storage).find(([id]) => id === sessionId)?.[1];
  return found ? { ...found, themeChosen: found.themeChosen === true } : undefined;
}

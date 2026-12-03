// Colour themes: each is a base colour, from which a light and a dark palette are derived for
// the screen (the GreenGlow look's structure) and the page around it. Green is the built-in
// GreenGlow (light) and Night Shift (dark) exactly; every other theme turns those colours to its
// own hue in OKLCH, keeping their lightness, so text keeps its contrast. The seven 5250 colours
// that carry meaning (red, yellow, pink, blue, turquoise) keep the look's own values. Classic is
// ACS's colours and has no palette. An administrator's fine-tuned colours go on top.

import type { LookId } from './looks/look.ts';

export type Appearance = 'light' | 'dark';

/**
 * The colours a user's own colours (themes.ts) and an administrator's fine-tuning set, in the
 * order the dialogs list them. Keep in step with ThemeCatalog.Tokens on the server.
 */
export const THEME_TOKENS = [
  { token: '--term-bg', label: 'Background' },
  { token: '--term-green', label: 'Green (normal text)' },
  { token: '--term-white', label: 'White (bright text)' },
  { token: '--term-red', label: 'Red' },
  { token: '--term-turquoise', label: 'Turquoise' },
  { token: '--term-yellow', label: 'Yellow' },
  { token: '--term-pink', label: 'Pink' },
  { token: '--term-blue', label: 'Blue' },
  { token: '--term-cursor', label: 'Cursor' },
  { token: '--term-rule-line', label: 'Rule line' },
  { token: '--term-status', label: 'Status line' },
  { token: '--gh-field', label: 'Input box', decorated: true },
  { token: '--gh-field-ink', label: 'Input box text', decorated: true },
  { token: '--gh-focus', label: 'Highlight', decorated: true },
] as const;

export type ThemeToken = (typeof THEME_TOKENS)[number]['token'];

/** A theme as /api/themes lists it. */
export interface ThemeDef {
  /** A built-in's name ("green"), or the ID of one an administrator added. */
  id: string;
  name: string;
  /** #rrggbb; null for Classic. */
  color: string | null;
  light: Readonly<Record<string, string>>;
  dark: Readonly<Record<string, string>>;
  builtIn: boolean;
}

export const CLASSIC = 'classic';
export const GREEN = 'green';

/** Keep in step with ThemeCatalog.BuiltIn on the server: the page uses these until the list loads. */
export const BUILT_IN: readonly ThemeDef[] = (
  [
    [CLASSIC, 'Classic', null],
    [GREEN, 'Green', '#1d4d2c'],
    ['blue', 'Blue', '#1f5fae'],
    ['teal', 'Teal', '#0f766e'],
    ['purple', 'Purple', '#6b3fa0'],
    ['pink', 'Pink', '#b83280'],
    ['red', 'Red', '#b3261e'],
    ['orange', 'Orange', '#c2561a'],
    ['gray', 'Gray', '#4b5563'],
  ] as const
).map(([id, name, color]) => ({ id, name, color, light: {}, dark: {}, builtIn: true }));

const GREEN_BASE = '#1d4d2c';

/** GreenGlow's colours that take a theme's hue (greenglow.css). */
const LIGHT: Readonly<Record<string, string>> = {
  '--term-bg': '#dde9da',
  '--term-green': '#3f5447',
  '--term-white': '#10201a',
  '--term-cursor': '#24603f',
  '--term-status': '#4d5f53',
  '--term-rule': '#bccbbd',
  '--term-message-rule': '#bccbbd',
  '--term-focus': '#24603f',
  '--gh-field': '#f4f8f2',
  '--gh-field-border': '#a7baa8',
  '--gh-field-ink': '#10201a',
  '--gh-focus': '#24603f',
  '--gh-accent': '#24603f',
  '--gh-pill': '#eef4ec',
  '--gh-pill-hover': '#e1ede0',
  '--gh-pill-border': '#a7baa8',
  '--gh-pill-ink': '#10201a',
  '--gh-card': '#ebf2e8',
  '--gh-card-border': '#aebfad',
  '--gh-backdrop': '#c7d4c4',
};

/** Night Shift's (night-shift.css). */
const DARK: Readonly<Record<string, string>> = {
  '--term-bg': '#0f1613',
  '--term-green': '#93ac9e',
  '--term-white': '#e8f1ea',
  '--term-cursor': '#7cd4a4',
  '--term-status': '#9db1a5',
  '--term-rule': '#2f443a',
  '--term-message-rule': '#2f443a',
  '--term-focus': '#7cd4a4',
  '--gh-field': '#16221c',
  '--gh-field-border': '#34493e',
  '--gh-field-ink': '#e8f1ea',
  '--gh-focus': '#7cd4a4',
  '--gh-accent': 'color-mix(in srgb, #7cd4a4 24%, #0f1613)',
  '--gh-on-accent': '#9fe3be',
  '--gh-pill': '#16221c',
  '--gh-pill-hover': '#1c2c24',
  '--gh-pill-border': '#34493e',
  '--gh-pill-ink': '#e8f1ea',
  '--gh-card': '#17241e',
  '--gh-card-border': '#3a5246',
  '--gh-backdrop': '#0a0f0d',
};

/** The page around a GreenGlow screen, light and dark (style.css had these as the looks' chrome). */
const PAGE_LIGHT: Readonly<Record<string, string>> = {
  '--page-bg': '#cddbca',
  '--page-fg': '#15201a',
  '--page-muted': '#4a5a50',
  '--page-panel': '#e6eee3',
  '--page-border': '#b5c6b3',
};
const PAGE_DARK: Readonly<Record<string, string>> = {
  '--page-bg': '#0e1310',
  '--page-fg': '#e3eae5',
  '--page-muted': '#97a89e',
  '--page-panel': '#151c18',
  '--page-border': '#2a352f',
};

/** The page tokens a theme may set; Classic sets none. */
export const PAGE_TOKENS: readonly string[] = Object.keys(PAGE_LIGHT);

export interface Palette {
  /** The look whose structure the screen uses. */
  look: LookId;
  /** Colours for the terminal element, over the look's own. */
  screen: Record<string, string>;
  /** Colours for the page's root; empty for Classic. */
  page: Record<string, string>;
}

/** The look and colours of a theme in light or dark. */
export function paletteOf(theme: ThemeDef | undefined, appearance: Appearance): Palette {
  if (!theme?.color) return { look: 'classic', screen: {}, page: {} };
  const dark = appearance === 'dark';
  const turn = turning(theme.color);
  const screen = turnAll(dark ? DARK : LIGHT, turn);
  const page = turnAll(dark ? PAGE_DARK : PAGE_LIGHT, turn);
  for (const [token, value] of Object.entries(dark ? theme.dark : theme.light))
    if (HEX.test(value)) screen[token] = value.toLowerCase();
  return { look: dark ? 'night-shift' : 'greenglow', screen, page };
}

const HEX = /^#[0-9a-f]{6}$/i;

/** How to turn Green's colours into a theme's: a hue shift and a chroma scale, or none for Green. */
interface Turn {
  hue: number;
  chroma: number;
}

function turning(base: string): Turn | undefined {
  if (base.toLowerCase() === GREEN_BASE) return undefined;
  const from = toOklch(GREEN_BASE);
  const to = toOklch(base);
  return { hue: to.h - from.h, chroma: Math.min(1.6, Math.max(0.15, to.c / from.c)) };
}

function turnAll(
  colors: Readonly<Record<string, string>>,
  turn: Turn | undefined,
): Record<string, string> {
  const result: Record<string, string> = {};
  for (const [token, value] of Object.entries(colors))
    result[token] = turn ? value.replace(/#[0-9a-f]{6}/gi, (hex) => turned(hex, turn)) : value;
  return result;
}

function turned(hex: string, turn: Turn): string {
  const { l, c, h } = toOklch(hex);
  return fromOklch(l, c * turn.chroma, h + turn.hue);
}

// OKLCH (Björn Ottosson's OKLab), for turning hues while keeping how light a colour looks.

function linear(channel: number): number {
  return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
}

function gamma(channel: number): number {
  return channel <= 0.0031308 ? channel * 12.92 : 1.055 * channel ** (1 / 2.4) - 0.055;
}

export function toOklch(hex: string): { l: number; c: number; h: number } {
  const n = parseInt(hex.slice(1), 16);
  const r = linear(((n >> 16) & 255) / 255);
  const g = linear(((n >> 8) & 255) / 255);
  const b = linear((n & 255) / 255);
  const l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
  const m = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
  const s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
  const L = 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s;
  const A = 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s;
  const B = 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s;
  return { l: L, c: Math.hypot(A, B), h: (Math.atan2(B, A) * 180) / Math.PI };
}

function rgbOf(L: number, c: number, h: number): [number, number, number] {
  const A = c * Math.cos((h * Math.PI) / 180);
  const B = c * Math.sin((h * Math.PI) / 180);
  const l = (L + 0.3963377774 * A + 0.2158037573 * B) ** 3;
  const m = (L - 0.1055613458 * A - 0.0638541728 * B) ** 3;
  const s = (L - 0.0894841775 * A - 1.291485548 * B) ** 3;
  return [
    4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
    -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
    -0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s,
  ];
}

/** A colour from OKLCH, its chroma reduced until it fits sRGB. */
export function fromOklch(L: number, c: number, h: number): string {
  let rgb = rgbOf(L, c, h);
  for (let chroma = c; rgb.some((v) => v < -0.0001 || v > 1.0001) && chroma > 0;) {
    chroma = Math.max(0, chroma - 0.005);
    rgb = rgbOf(L, chroma, h);
  }
  return `#${rgb
    .map((v) =>
      Math.round(Math.min(1, Math.max(0, gamma(Math.min(1, Math.max(0, v))))) * 255)
        .toString(16)
        .padStart(2, '0'),
    )
    .join('')}`;
}

/** WCAG contrast ratio between two #rrggbb colours. */
export function contrast(a: string, b: string): number {
  const luminance = (hex: string): number => {
    const n = parseInt(hex.slice(1), 16);
    const [r, g, bl] = [(n >> 16) & 255, (n >> 8) & 255, n & 255].map((v) => linear(v / 255));
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p);
  return (x + 0.05) / (y + 0.05);
}

/** The look's own colours a theme leaves as they are (greenglow.css, night-shift.css, terminal.css). */
const FIXED: Readonly<Record<Appearance, Readonly<Record<string, string>>>> = {
  light: {
    '--term-red': '#b80c08',
    '--term-turquoise': '#03656e',
    '--term-yellow': '#815103',
    '--term-pink': '#aa0a89',
    '--term-blue': '#035da2',
    '--term-rule-line': '#ff3b3b',
  },
  dark: {
    '--term-red': '#ff4040',
    '--term-turquoise': '#00ffff',
    '--term-yellow': '#ffff00',
    '--term-pink': '#ff00ff',
    '--term-blue': '#7890f0',
    '--term-rule-line': '#ff3b3b',
  },
};

/** Every colour a theme can fine-tune, as it is in light or dark: for the admin page's form and preview. */
export function tokenColors(theme: ThemeDef, appearance: Appearance): Record<ThemeToken, string> {
  const { screen } = paletteOf(theme, appearance);
  const colors = {} as Record<ThemeToken, string>;
  for (const { token } of THEME_TOKENS)
    colors[token] = screen[token] ?? FIXED[appearance][token] ?? '#000000';
  return colors;
}

/** The colours set on an element by `paint`, so the next paint can take them off. */
const painted = new WeakMap<HTMLElement, string[]>();

/** Sets colours on an element as custom properties, clearing those it set before. */
export function paint(element: HTMLElement, colors: Readonly<Record<string, string>>): void {
  for (const token of painted.get(element) ?? []) element.style.removeProperty(token);
  for (const [token, value] of Object.entries(colors)) element.style.setProperty(token, value);
  painted.set(element, Object.keys(colors));
}

import { describe, expect, it } from 'vitest';
import { LOOKS, lookById } from '../src/looks/look.ts';
import { storedChoice } from '../src/appearance.ts';
import {
  BUILT_IN,
  contrast,
  paletteOf,
  toOklch,
  tokenColors,
  type ThemeDef,
} from '../src/palettes.ts';
import { keepView, keptView, startingView } from '../src/view.ts';
import { ownColorsKey } from '../src/themes.ts';

function storage(entries: Record<string, string> = {}) {
  const items = new Map(Object.entries(entries));
  return {
    items,
    getItem: (key: string) => items.get(key) ?? null,
    setItem: (key: string, value: string) => void items.set(key, value),
  };
}

const blocked = {
  getItem: (): string | null => {
    throw new Error('blocked');
  },
  setItem: (): void => {
    throw new Error('blocked');
  },
};

const theme = (id: string): ThemeDef => BUILT_IN.find((t) => t.id === id) as ThemeDef;

describe('looks', () => {
  it('always offers Classic, and finds a look by name', () => {
    expect(LOOKS.map((look) => look.id)).toEqual(['classic', 'greenglow', 'night-shift']);
    expect(lookById('night-shift')?.classes).toEqual(['greenglow', 'night']);
    expect(lookById('bogus')).toBeUndefined();
  });
});

describe('themes', () => {
  it('draws Classic in its own colours, and Green as GreenGlow and Night Shift exactly', () => {
    expect(paletteOf(theme('classic'), 'dark')).toEqual({ look: 'classic', screen: {}, page: {} });
    const light = paletteOf(theme('green'), 'light');
    expect(light.look).toBe('greenglow');
    expect(light.screen['--term-bg']).toBe('#dde9da');
    expect(light.page['--page-bg']).toBe('#cddbca');
    const dark = paletteOf(theme('green'), 'dark');
    expect(dark.look).toBe('night-shift');
    expect(dark.screen['--term-bg']).toBe('#0f1613');
    expect(dark.screen['--gh-accent']).toBe('color-mix(in srgb, #7cd4a4 24%, #0f1613)');
  });

  it('turns every other theme to its own hue, keeping the 5250 colours that carry meaning', () => {
    const blue = paletteOf(theme('blue'), 'light');
    const hue = (hex: string) => toOklch(hex).h;
    expect(Math.abs(hue(blue.screen['--term-focus']) - hue('#1f5fae'))).toBeLessThan(12);
    for (const token of [
      '--term-red',
      '--term-yellow',
      '--term-pink',
      '--term-blue',
      '--term-turquoise',
    ])
      expect(blue.screen[token]).toBeUndefined();
  });

  it('keeps text readable on the screen in every built-in theme, light and dark', () => {
    for (const t of BUILT_IN.filter((b) => b.color))
      for (const mode of ['light', 'dark'] as const) {
        const { screen } = paletteOf(t, mode);
        for (const ink of ['--term-green', '--term-white', '--term-status', '--term-cursor'])
          expect(
            contrast(screen[ink], screen['--term-bg']),
            `${t.id} ${mode} ${ink}`,
          ).toBeGreaterThanOrEqual(4.5);
        expect(
          contrast(screen['--gh-field-ink'], screen['--gh-field']),
          `${t.id} ${mode} field`,
        ).toBeGreaterThanOrEqual(4.5);
      }
  });

  it('keeps the 5250 colours readable on the screen and a window’s card: 5:1 in light, 4.5:1 in dark (Classic’s)', () => {
    for (const t of BUILT_IN.filter((b) => b.color))
      for (const mode of ['light', 'dark'] as const) {
        const colors = tokenColors(t, mode);
        const { screen } = paletteOf(t, mode);
        for (const ink of [
          '--term-red',
          '--term-turquoise',
          '--term-yellow',
          '--term-pink',
          '--term-blue',
        ] as const)
          for (const ground of ['--term-bg', '--gh-card'])
            expect(
              contrast(colors[ink], screen[ground]),
              `${t.id} ${mode} ${ink} on ${ground}`,
            ).toBeGreaterThanOrEqual(mode === 'light' ? 5 : 4.5);
      }
  });

  it('puts an administrator’s fine-tuned colours on top, for light and dark apart', () => {
    const tuned: ThemeDef = {
      ...theme('teal'),
      id: 'x',
      light: { '--term-bg': '#FAFAFA' },
      dark: { '--gh-focus': '#00ffcc' },
    };
    expect(paletteOf(tuned, 'light').screen['--term-bg']).toBe('#fafafa');
    expect(paletteOf(tuned, 'dark').screen['--term-bg']).not.toBe('#fafafa');
    expect(paletteOf(tuned, 'dark').screen['--gh-focus']).toBe('#00ffcc');
  });

  it('keeps a user’s own colours where they were for Classic and Green, and apart for other themes', () => {
    expect(ownColorsKey('classic', 'classic')).toBe('greenglow.theme.classic');
    expect(ownColorsKey('green', 'night-shift')).toBe('greenglow.theme.night-shift');
    expect(ownColorsKey('orange', 'greenglow')).toBe('greenglow.theme.orange.greenglow');
  });
});

describe('appearance', () => {
  it('is the choice kept, else the look chosen before there were choices, else the system’s', () => {
    expect(storedChoice(storage({ 'greenglow.appearance': 'dark' }))).toBe('dark');
    expect(storedChoice(storage({ 'greenglow.look': 'night-shift' }))).toBe('dark');
    expect(storedChoice(storage({ 'greenglow.look': 'greenglow' }))).toBe('light');
    expect(storedChoice(storage({ 'greenglow.look': 'classic' }))).toBe('system');
    expect(storedChoice(blocked)).toBe('system');
  });
});

describe('session views', () => {
  it('start in a theme with the rule line and screen size last chosen', () => {
    expect(startingView(storage(), 'orange')).toEqual({
      theme: 'orange',
      themeChosen: false,
      ruleLine: 'off',
      screen: 'scale',
      fontSize: 16,
    });
    const chosen = storage({
      'greenglow.rule-line': 'crosshair',
      'greenglow.screen-size': 'fixed',
      'greenglow.font-size': '20',
    });
    expect(startingView(chosen, 'green')).toMatchObject({
      ruleLine: 'crosshair',
      screen: 'fixed',
      fontSize: 20,
    });
    expect(startingView(blocked, 'green').ruleLine).toBe('off');
  });

  it('are kept per live session, the newest forty', () => {
    const kept = storage();
    const view = { ...startingView(kept, 'red'), themeChosen: true };
    keepView(kept, 'one', view);
    expect(keptView(kept, 'one')).toEqual(view);
    for (let i = 0; i < 45; i++) keepView(kept, `s${i}`, view);
    expect(keptView(kept, 'one')).toBeUndefined();
    expect(keptView(kept, 's44')).toEqual(view);
    expect(keptView(storage({ 'greenglow.views': '[["x",{"theme":1}]]' }), 'x')).toBeUndefined();
    expect(() => keepView(blocked, 'x', view)).not.toThrow();
  });
});

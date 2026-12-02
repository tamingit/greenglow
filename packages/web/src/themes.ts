// A user's own colours on top of a session's theme (palettes.ts) in light or dark, kept per
// browser for that theme and appearance, and saved to or loaded from a file to share. They only
// set the look's colour tokens (--term-*, --gh-*) on the terminal; the look's structure and what
// it draws stay the same. Colours are #rrggbb only: a file can't carry anything else into the
// page. A file's base is the look (Classic, GreenGlow for light, Night Shift for dark), so one
// made for one theme loads onto another of the same kind.

import { button, h } from './admin/dom.ts';
import type { LookId } from './looks/look.ts';
import { closeOnBackdrop } from './notice.ts';
import { paint as paintColors } from './palettes.ts';
import './themes.css';

import { THEME_TOKENS, type ThemeToken } from './palettes.ts';

export { THEME_TOKENS };

export type { ThemeToken };

export interface Theme {
  name: string;
  /** The look it is made for. */
  base: LookId;
  colors: Partial<Record<ThemeToken, string>>;
}

/** The file a theme is saved as. */
interface ThemeFile {
  format: 'greenglow-theme';
  version: 1;
  name: string;
  base: LookId;
  colors: Partial<Record<ThemeToken, string>>;
}

const COLOR = /^#[0-9a-f]{6}$/i;
const LOOK_IDS: readonly LookId[] = ['classic', 'greenglow', 'night-shift'];

/** What kind of session a file's colours are for, by its base look. */
const KINDS: Record<LookId, string> = {
  classic: 'Classic',
  greenglow: 'a light theme',
  'night-shift': 'a dark theme',
};

/**
 * Where a user's own colours for a theme in a look are kept. Classic and Green keep the keys
 * they had when they were looks of their own, so colours saved then still apply.
 */
export function ownColorsKey(theme: string, look: LookId): string {
  return look === 'classic' || theme === 'green'
    ? `greenglow.theme.${look}`
    : `greenglow.theme.${theme}.${look}`;
}

/** A theme from untrusted JSON (a file or storage), or an error saying what is wrong. */
export function parseTheme(text: string): Theme | string {
  let data: unknown;
  try {
    data = JSON.parse(text);
  } catch {
    return 'This file isn’t a theme: it isn’t JSON.';
  }
  if (typeof data !== 'object' || data === null) return 'This file isn’t a theme.';
  const file = data as Partial<ThemeFile>;
  if (file.format !== 'greenglow-theme') return 'This file isn’t a GreenGlow theme.';
  if (file.version !== 1) return 'This theme is from a newer GreenGlow.';
  if (!LOOK_IDS.includes(file.base as LookId)) return 'This theme is for a look this page lacks.';
  const colors: Theme['colors'] = {};
  const given = (file.colors ?? {}) as Record<string, unknown>;
  for (const { token } of THEME_TOKENS) {
    const value = given[token];
    if (value === undefined) continue;
    if (typeof value !== 'string' || !COLOR.test(value)) return `${token} isn’t a #rrggbb colour.`;
    colors[token] = value.toLowerCase();
  }
  const name = typeof file.name === 'string' ? file.name.slice(0, 60).trim() : '';
  return { name: name || 'My theme', base: file.base as LookId, colors };
}

export function themeFile(theme: Theme): string {
  const file: ThemeFile = {
    format: 'greenglow-theme',
    version: 1,
    name: theme.name,
    base: theme.base,
    colors: theme.colors,
  };
  return JSON.stringify(file, null, 2) + '\n';
}

export function loadTheme(
  storage: Storage | undefined,
  key: string,
  look: LookId,
): Theme | undefined {
  try {
    const saved = storage?.getItem(key);
    if (!saved) return undefined;
    const theme = parseTheme(saved);
    return typeof theme === 'string' || theme.base !== look ? undefined : theme;
  } catch {
    return undefined;
  }
}

export function saveTheme(
  storage: Storage | undefined,
  key: string,
  theme: Theme | undefined,
): void {
  try {
    if (theme && Object.keys(theme.colors).length > 0) storage?.setItem(key, themeFile(theme));
    else storage?.removeItem(key);
  } catch {
    // Storage blocked or full: the theme still applies to this page.
  }
}

/**
 * Sets colours on a terminal, clearing any set before: the session theme's palette (`base`),
 * then the user's own on top.
 */
export function applyTheme(
  terminal: HTMLElement,
  theme: Theme | undefined,
  base: Readonly<Record<string, string>> = {},
): void {
  const colors: Record<string, string> = { ...base };
  for (const [token, value] of Object.entries(theme?.colors ?? {}))
    if (COLOR.test(value)) colors[token] = value;
  paintColors(terminal, colors);
}

/** A colour as #rrggbb, whatever CSS form it has (the look's own value, read from the page). */
function asHex(value: string): string {
  const context = document.createElement('canvas').getContext('2d');
  if (!context) return '#000000';
  context.fillStyle = '#000000';
  context.fillStyle = value.trim() || '#000000';
  const normal = context.fillStyle;
  if (COLOR.test(normal)) return normal;
  const rgb = /rgba?\((\d+),\s*(\d+),\s*(\d+)/.exec(normal);
  return rgb
    ? `#${rgb
        .slice(1, 4)
        .map((n) => Number(n).toString(16).padStart(2, '0'))
        .join('')}`
    : '#000000';
}

export interface ThemeDialogHost {
  terminal: HTMLElement;
  /** The look, named for the session's theme (Orange, Night Shift...). */
  look: { id: LookId; name: string; decorated: boolean };
  /** The theme's palette, which the user's colours go on top of. */
  base: Readonly<Record<string, string>>;
  /** The theme changed (edited, reset or imported): keep it. */
  changed(theme: Theme | undefined): void;
  closed(): void;
}

/** Customize colours: the current look's colours, each editable, with Reset, Save and Load. */
export function openThemeDialog(host: ThemeDialogHost, current: Theme | undefined): void {
  const { terminal, look, base } = host;
  let theme: Theme = current ?? { name: 'My theme', base: look.id, colors: {} };
  const status = h('p', { class: 'theme-status', role: 'status' });
  const name = h('input', {
    class: 'theme-name',
    type: 'text',
    value: theme.name,
    maxlength: '60',
    'aria-label': 'Theme name',
  });
  name.addEventListener('input', () => {
    theme = { ...theme, name: name.value.trim() || 'My theme' };
    host.changed(theme);
  });
  const list = h('div', { class: 'theme-colors' });

  function paint(): void {
    applyTheme(terminal, undefined, base);
    const styles = getComputedStyle(terminal);
    const defaults = new Map(
      THEME_TOKENS.map(({ token }) => [
        token,
        asHex(styles.getPropertyValue(token) || (token === '--term-rule-line' ? '#ff3b3b' : '')),
      ]),
    );
    applyTheme(terminal, theme, base);
    list.replaceChildren(
      ...THEME_TOKENS.filter((t) => look.decorated || !('decorated' in t)).map(
        ({ token, label }) => {
          const id = `theme${token}`;
          const input = h('input', {
            id,
            type: 'color',
            value: theme.colors[token] ?? defaults.get(token) ?? '#000000',
          });
          input.addEventListener('input', () => {
            theme = { ...theme, colors: { ...theme.colors, [token]: input.value.toLowerCase() } };
            applyTheme(terminal, theme, base);
            host.changed(theme);
          });
          return h(
            'div',
            { class: 'theme-color', 'data-changed': token in theme.colors },
            h('label', { for: id, text: label }),
            input,
          );
        },
      ),
    );
  }

  const file = h('input', { type: 'file', accept: '.json,application/json', hidden: true });
  file.addEventListener('change', () => {
    const chosen = file.files?.[0];
    file.value = '';
    if (!chosen) return;
    void chosen.text().then((text) => {
      const loaded = parseTheme(text);
      if (typeof loaded === 'string') {
        status.textContent = loaded;
        return;
      }
      if (loaded.base !== look.id) {
        status.textContent = `These colours are for ${KINDS[loaded.base]}, and this session isn’t. ${
          loaded.base === 'classic'
            ? 'Choose Classic for it first.'
            : `Choose a theme other than Classic, in ${loaded.base === 'night-shift' ? 'dark' : 'light'}, first.`
        }`;
        return;
      }
      theme = loaded;
      name.value = theme.name;
      host.changed(theme);
      paint();
      status.textContent = `Loaded ${theme.name}.`;
    });
  });

  const save = button(
    'Save to a file',
    () => {
      const link = h('a', {
        href: URL.createObjectURL(new Blob([themeFile(theme)], { type: 'application/json' })),
        download: `${theme.name.replace(/[^\w -]+/g, '').trim() || 'theme'}.greenglow-theme.json`,
      });
      link.click();
      setTimeout(() => URL.revokeObjectURL(link.href), 1000);
      status.textContent = 'Saved. Load the file on another browser to use the same colours.';
    },
    'theme-btn',
  );
  const load = button('Load from a file…', () => file.click(), 'theme-btn');
  const reset = button(
    'Use the theme’s own colours',
    () => {
      theme = { ...theme, colors: {} };
      host.changed(undefined);
      paint();
      status.textContent = `Back to the theme’s own colours.`;
    },
    'theme-btn',
  );
  const done = button('Done', () => dialog.close(), 'theme-btn theme-btn-primary');
  const dialog = h(
    'dialog',
    { class: 'theme-dialog', 'aria-labelledby': 'theme-title' },
    h('h2', { id: 'theme-title', text: `Customize ${look.name}` }),
    h('p', {
      class: 'theme-intro',
      text: 'Your colours apply to this theme in this browser. Save them to a file to use them elsewhere or share them.',
    }),
    h('label', { class: 'theme-name-row' }, h('span', { text: 'Name' }), name),
    list,
    status,
    h('div', { class: 'theme-row' }, reset, load, save, done, file),
  );
  dialog.addEventListener('close', () => {
    dialog.remove();
    host.closed();
  });
  // Keys typed here belong to the dialog, not the terminal under it.
  dialog.addEventListener('keydown', (event) => event.stopPropagation());
  closeOnBackdrop(dialog);
  document.body.append(dialog);
  paint();
  dialog.showModal();
}

// Themes: the colour themes users pick for a session. The built-in ones can be hidden (except
// Classic and Green, which sessions fall back to); administrators add their own from a base
// colour, the light and dark palettes derived from it as the page does (palettes.ts), and may
// fine-tune any colour of either. Each theme shows a preview of both.

import { api } from './api.ts';
import { button, h, notify } from './dom.ts';
import {
  THEME_TOKENS,
  paint,
  tokenColors,
  type Appearance,
  type ThemeDef,
  type ThemeToken,
} from '../palettes.ts';

interface AdminTheme extends ThemeDef {
  hidden: boolean;
}

/** Classic and Green: what a session falls back to, so they stay. */
const KEPT = new Set(['classic', 'green']);

/** A small screen in a theme: a title, a prompt, an input box and a function-key line. */
function preview(theme: ThemeDef, appearance: Appearance): HTMLElement {
  const colors = theme.color ? tokenColors(theme, appearance) : undefined;
  const box = h(
    'div',
    {
      class: 'admin-theme-preview',
      'data-classic': !theme.color,
      'aria-label': `${theme.name}, ${appearance}`,
      role: 'img',
    },
    h('span', { class: 'admin-theme-preview-title', text: 'Main Menu' }),
    h(
      'span',
      { class: 'admin-theme-preview-line' },
      h('span', { class: 'admin-theme-preview-text', text: 'Selection ' }),
      h('span', { class: 'admin-theme-preview-field', text: '1_' }),
    ),
    h('span', { class: 'admin-theme-preview-keys', text: 'F3=Exit' }),
  );
  if (colors) paint(box, colors);
  return box;
}

function swatch(color: string | null): HTMLElement {
  const node = h('span', { class: 'admin-swatch', 'aria-hidden': 'true', 'data-classic': !color });
  if (color) node.style.setProperty('--swatch', color);
  return node;
}

/**
 * The form for a theme an administrator adds or changes: name, base colour, and the colours
 * fine-tuned in light and dark. A colour counts as fine-tuned once changed, until reset.
 */
function themeForm(
  values: AdminTheme | undefined,
  prefix: string,
  save: (body: object) => Promise<void>,
): HTMLElement {
  const name = h('input', {
    class: 'admin-input',
    id: `${prefix}-name`,
    value: values?.name ?? '',
    maxlength: '40',
  });
  const color = h('input', {
    type: 'color',
    class: 'admin-color',
    id: `${prefix}-color`,
    value: values?.color ?? '#3a6ea5',
  });
  const tuned: Record<Appearance, Partial<Record<ThemeToken, string>>> = {
    light: { ...(values?.light ?? {}) },
    dark: { ...(values?.dark ?? {}) },
  };
  const previews = h('div', { class: 'admin-theme-previews' });
  const grid = h('div', { class: 'admin-theme-tune' });

  function draft(): ThemeDef {
    return {
      id: values?.id ?? 'new',
      name: name.value || 'New theme',
      color: color.value,
      light: tuned.light,
      dark: tuned.dark,
      builtIn: false,
    };
  }

  function paintForm(): void {
    const theme = draft();
    previews.replaceChildren(preview(theme, 'light'), preview(theme, 'dark'));
    const current = { light: tokenColors(theme, 'light'), dark: tokenColors(theme, 'dark') };
    grid.replaceChildren(
      h('span', { class: 'admin-label', text: 'Colour' }),
      h('span', { class: 'admin-label', text: 'Light' }),
      h('span', { class: 'admin-label', text: 'Dark' }),
      ...THEME_TOKENS.flatMap(({ token, label }) => [
        h('span', { text: label }),
        ...(['light', 'dark'] as const).map((mode) => {
          const input = h('input', {
            type: 'color',
            class: 'admin-color',
            value: current[mode][token],
            'aria-label': `${label}, ${mode}`,
          });
          input.addEventListener('change', () => {
            tuned[mode] = { ...tuned[mode], [token]: input.value };
            paintForm();
          });
          const reset = button(
            '↺',
            () => {
              const rest = { ...tuned[mode] };
              delete rest[token];
              tuned[mode] = rest;
              paintForm();
            },
            'admin-btn admin-theme-reset',
          );
          reset.title = 'Back to the colour derived from the base';
          reset.setAttribute('aria-label', `Reset ${label}, ${mode}`);
          reset.hidden = !(token in tuned[mode]);
          return h(
            'span',
            { class: 'admin-theme-cell', 'data-tuned': token in tuned[mode] },
            input,
            reset,
          );
        }),
      ]),
    );
  }
  color.addEventListener('input', paintForm);
  name.addEventListener('input', paintForm);
  paintForm();

  return h(
    'div',
    { class: 'admin-theme-form' },
    h(
      'div',
      { class: 'admin-row' },
      h(
        'div',
        { class: 'admin-field' },
        h('label', { for: name.id, class: 'admin-label', text: 'Name' }),
        name,
      ),
      h(
        'div',
        { class: 'admin-field' },
        h('label', { for: color.id, class: 'admin-label', text: 'Base colour' }),
        color,
      ),
      previews,
    ),
    h(
      'details',
      { class: 'admin-theme-details' },
      h('summary', { text: 'Fine-tune colours' }),
      h('p', {
        class: 'admin-intro',
        text: 'Each colour is derived from the base colour. Change one to fix it in light or dark; ↺ derives it again.',
      }),
      grid,
    ),
    h(
      'div',
      { class: 'admin-row' },
      button(
        values ? 'Save' : 'Add theme',
        () =>
          void save({
            name: name.value.trim(),
            color: color.value,
            light: tuned.light,
            dark: tuned.dark,
          }),
      ),
    ),
  );
}

export function themesPanel(): { element: HTMLElement; load(): Promise<void> } {
  const list = h('div', { class: 'admin-panel' });

  async function load(): Promise<void> {
    const { themes } = await api<{ themes: AdminTheme[] }>('GET', 'api/admin/themes');
    list.replaceChildren(
      h('p', {
        class: 'admin-intro',
        text:
          'Users pick a theme for each session; each connection can start new sessions in one (Connections). ' +
          'Light or dark is each user’s own choice, and every theme has both. Classic is ACS’s colours.',
      }),
      ...themes.map(card),
      addCard(),
    );
  }

  async function run(action: () => Promise<unknown>, done: string): Promise<void> {
    try {
      await action();
      notify(done);
      await load();
    } catch (error) {
      notify((error as Error).message, true);
    }
  }

  function card(theme: AdminTheme): HTMLElement {
    const actions: HTMLElement[] = [];
    if (theme.builtIn && !KEPT.has(theme.id))
      actions.push(
        button(
          theme.hidden ? 'Show to users' : 'Hide from users',
          () =>
            void run(
              () => api('PUT', `api/admin/themes/${theme.id}`, { hidden: !theme.hidden }),
              theme.hidden ? `${theme.name} is offered again.` : `${theme.name} is hidden.`,
            ),
        ),
      );
    if (!theme.builtIn)
      actions.push(
        button(
          'Remove',
          () => {
            if (
              !confirm(
                `Remove ${theme.name}? Sessions and connections in it go back to their default.`,
              )
            )
              return;
            void run(() => api('DELETE', `api/admin/themes/${theme.id}`), `Removed ${theme.name}.`);
          },
          'admin-btn admin-btn-danger',
        ),
      );
    const edit = theme.builtIn
      ? null
      : h(
          'details',
          { class: 'admin-theme-details' },
          h('summary', { text: 'Change' }),
          themeForm(theme, `t${theme.id}`, (body) =>
            run(() => api('PUT', `api/admin/themes/${theme.id}`, body), `Saved ${theme.name}.`),
          ),
        );
    return h(
      'section',
      { class: 'admin-card', 'aria-label': theme.name, 'data-theme': theme.id },
      h(
        'h2',
        {},
        swatch(theme.color),
        theme.name,
        theme.builtIn ? h('span', { class: 'admin-tag', text: 'built in' }) : null,
        theme.hidden
          ? h('span', { class: 'admin-tag', 'data-tone': 'warn', text: 'hidden' })
          : null,
      ),
      h(
        'div',
        { class: 'admin-row' },
        h(
          'div',
          { class: 'admin-theme-previews' },
          preview(theme, 'light'),
          preview(theme, 'dark'),
        ),
        ...actions,
      ),
      edit,
    );
  }

  function addCard(): HTMLElement {
    return h(
      'section',
      { class: 'admin-card', 'aria-label': 'Add a theme' },
      h('h2', { text: 'Add a theme' }),
      themeForm(undefined, 'new-theme', (body) =>
        run(() => api('POST', 'api/admin/themes', body), 'Theme added.'),
      ),
    );
  }

  return { element: list, load };
}

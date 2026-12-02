// Session options: how one session shows (its theme, rule line and screen size), the app's light
// or dark, and saving the session by name with, optionally, one of the user's saved logins. Each
// change shows on the screen behind at once. It is page chrome: nothing here reaches a host.

import { button, h } from './admin/dom.ts';
import { ApiError } from './admin/api.ts';
import type { AppearanceChoice } from './appearance.ts';
import { closeOnBackdrop } from './notice.ts';
import type { ThemeDef } from './palettes.ts';
import {
  addLogin,
  createSaved,
  deleteSaved,
  listLogins,
  listMacros,
  updateSaved,
  type SavedLogin,
  type SavedSession,
} from './saved.ts';
import { FONT_SIZES, RULE_LINES, SCREEN_SIZES, type SessionView } from './view.ts';
import './sessionoptions.css';

export interface SessionOptionsHost {
  /** The session's name (its screen's title) and its system's label. */
  title: string;
  system: string;
  /** The system's name, which a saved session is for. */
  connection: string;
  themes: readonly ThemeDef[];
  view: SessionView;
  appearance: AppearanceChoice;
  /** The saved session this tab was opened from or saved as, if any. */
  saved: SavedSession | undefined;
  /** Saved logins can be offered (not in demo mode). */
  logins: boolean;
  /** The view changed: show it and keep it. */
  change(view: SessionView): void;
  setAppearance(choice: AppearanceChoice): void;
  /** Customize colours for this session's theme. */
  customize(): void;
  /** The tab's saved session was saved, changed or removed (undefined). */
  savedChanged(saved: SavedSession | undefined): void;
  /** Ends the tab's session; absent when it has none. */
  disconnect?: () => void;
  closed(): void;
}

const APPEARANCES: readonly { id: AppearanceChoice; name: string }[] = [
  { id: 'light', name: 'Light' },
  { id: 'dark', name: 'Dark' },
  { id: 'system', name: 'Auto' },
];

let open: HTMLDialogElement | undefined;

/** Opens the dialog; if it is open already, it closes (the shortcut toggles it). */
export function openSessionOptions(host: SessionOptionsHost): void {
  if (open) {
    open.close();
    return;
  }
  let view = { ...host.view };
  let saved = host.saved;
  const status = h('p', { class: 'so-status', role: 'status' });

  function changed(next: Partial<SessionView>): void {
    view = { ...view, ...next };
    host.change(view);
  }

  // Theme: a swatch per theme, in the server's order.
  const themes = radios(
    'Theme',
    'so-theme',
    host.themes.map((theme) => {
      const swatch = h('span', { class: 'so-swatch', 'aria-hidden': 'true' });
      if (theme.color) swatch.style.setProperty('--swatch', theme.color);
      else swatch.dataset.classic = '';
      return { id: theme.id, label: theme.name, extra: swatch };
    }),
    view.theme,
    (id) => changed({ theme: id, themeChosen: true }),
  );
  const customize = button(
    'Customize colours…',
    () => {
      dialog.close();
      host.customize();
    },
    'theme-btn so-small',
  );

  const appearance = radios(
    'Light or dark (every session)',
    'so-appearance',
    APPEARANCES.map((a) => ({ id: a.id, label: a.name })),
    host.appearance,
    (id) => host.setAppearance(id as AppearanceChoice),
  );

  const rule = radios(
    'Rule line',
    'so-rule',
    RULE_LINES.map((r) => ({ id: r.id, label: r.name })),
    view.ruleLine,
    (id) => changed({ ruleLine: id as SessionView['ruleLine'] }),
  );

  const fontSize = h('select', { class: 'so-select', 'aria-label': 'Font size' });
  for (const size of FONT_SIZES)
    fontSize.append(
      h('option', { value: String(size), text: `${size} px`, selected: size === view.fontSize }),
    );
  fontSize.addEventListener('change', () => changed({ fontSize: Number(fontSize.value) }));
  const fontRow = h('label', { class: 'so-font' }, h('span', { text: 'Font size' }), fontSize);
  fontRow.hidden = view.screen !== 'fixed';
  const size = radios(
    'Screen size',
    'so-size',
    SCREEN_SIZES.map((s) => ({ id: s.id, label: s.name })),
    view.screen,
    (id) => {
      fontRow.hidden = id !== 'fixed';
      changed({ screen: id as SessionView['screen'] });
    },
  );
  size.append(fontRow);

  // Saving: a name, and optionally a saved login to sign on with.
  const name = h('input', {
    class: 'so-input',
    type: 'text',
    maxlength: '60',
    value: saved?.name ?? host.title,
    'aria-label': 'Name',
    autocomplete: 'off',
  });
  const login = h('select', { class: 'so-select', 'aria-label': 'Sign on as' });
  const addUser = h('input', {
    class: 'so-input',
    type: 'text',
    maxlength: '10',
    'aria-label': 'IBM i user',
    autocomplete: 'off',
    spellcheck: 'false',
  });
  const addPassword = h('input', {
    class: 'so-input',
    type: 'password',
    maxlength: '128',
    'aria-label': 'Password',
    autocomplete: 'off',
  });
  const remember = h('input', { type: 'checkbox' });
  const rememberRow = h(
    'label',
    { class: 'so-check' },
    remember,
    h('span', { text: 'Remember the password' }),
  );
  const addButton = button('Check and add', () => void add(), 'theme-btn so-small');
  const adding = h(
    'div',
    { class: 'so-adding' },
    h('label', { class: 'so-field' }, h('span', { text: 'IBM i user' }), addUser),
    h('label', { class: 'so-field' }, h('span', { text: 'Password' }), addPassword),
    rememberRow,
    h('div', { class: 'so-row' }, addButton),
  );
  adding.hidden = true;
  let logins: SavedLogin[] = [];
  const ADD = '+add';

  function fillLogins(chosen: string | null): void {
    login.replaceChildren(
      h('option', { value: '', text: 'No one: sign on at the sign-on screen' }),
      ...logins.map((l) =>
        h('option', {
          value: l.id,
          text: `${l.ibmUser}${l.remembered ? '' : ' (password not kept: sign on at the screen)'}`,
        }),
      ),
      h('option', { value: ADD, text: 'Add a login…' }),
    );
    login.value = chosen && logins.some((l) => l.id === chosen) ? chosen : '';
  }
  login.addEventListener('change', () => {
    adding.hidden = login.value !== ADD;
    if (!adding.hidden) addUser.focus();
  });

  async function add(): Promise<void> {
    const user = addUser.value.trim().toUpperCase();
    if (!user || !addPassword.value) {
      status.textContent = 'Type the IBM i user and its password.';
      return;
    }
    addButton.disabled = true;
    status.textContent = `Checking ${user} with the IBM i…`;
    try {
      const added = await addLogin(host.connection, user, addPassword.value, remember.checked);
      logins = [...logins.filter((l) => l.id !== added.id), added];
      fillLogins(added.id);
      adding.hidden = true;
      status.textContent = `${added.ibmUser} is saved as a login for ${host.system}.`;
    } catch (error) {
      status.textContent =
        error instanceof ApiError ? error.message : 'The login couldn’t be checked.';
    } finally {
      // The password goes no further than that one check.
      addPassword.value = '';
      addButton.disabled = false;
    }
  }

  if (host.logins)
    void listLogins(host.connection)
      .then((list) => {
        logins = list.logins;
        rememberRow.hidden = !list.canRemember;
        fillLogins(saved?.login ?? null);
      })
      .catch(() => fillLogins(null));

  // A macro to play once the session is past the sign-on screen, as if ▶ were pressed.
  const macro = h('select', { class: 'so-select', 'aria-label': 'After sign-on, play' });
  function fillMacros(list: readonly { id: string; name: string }[]): void {
    macro.replaceChildren(
      h('option', { value: '', text: 'Nothing' }),
      ...list.map((m) => h('option', { value: m.id, text: m.name })),
    );
    macro.value = saved?.macro && list.some((m) => m.id === saved?.macro) ? saved.macro : '';
  }
  fillMacros([]);
  void listMacros()
    .then(fillMacros)
    .catch(() => undefined);

  const saveButton = button('', () => void save(false), 'theme-btn theme-btn-primary');
  const saveNew = button('Save as new', () => void save(true), 'theme-btn');
  const remove = button('Remove saved session', () => void forget(), 'theme-btn so-danger');

  function paintSaved(): void {
    saveButton.textContent = saved ? 'Save changes' : 'Save';
    saveNew.hidden = !saved;
    remove.hidden = !saved;
  }

  function change(): Parameters<typeof updateSaved>[1] {
    return {
      name: name.value.trim(),
      connection: host.connection,
      theme: view.theme,
      ruleLine: view.ruleLine,
      screenSize: view.screen,
      fontSize: view.fontSize,
      login: host.logins && login.value !== ADD ? login.value : '',
      macro: macro.value,
    };
  }

  async function save(asNew: boolean): Promise<void> {
    const body = change();
    if (!body.name) {
      status.textContent = 'Give it a name.';
      name.focus();
      return;
    }
    try {
      saved =
        saved && !asNew
          ? await updateSaved(saved.id, body)
          : await createSaved({ ...body, name: body.name, connection: host.connection });
      host.savedChanged(saved);
      paintSaved();
      status.textContent = `Saved as ${saved.name}. Open it from the card of a new tab (Alt+N).`;
    } catch (error) {
      status.textContent = error instanceof ApiError ? error.message : 'It couldn’t be saved.';
    }
  }

  async function forget(): Promise<void> {
    if (!saved) return;
    try {
      await deleteSaved(saved.id);
      status.textContent = `${saved.name} is no longer saved.`;
      saved = undefined;
      host.savedChanged(undefined);
      paintSaved();
    } catch (error) {
      status.textContent = error instanceof ApiError ? error.message : 'It couldn’t be removed.';
    }
  }
  paintSaved();

  const saving = h(
    'fieldset',
    { class: 'so-group so-save' },
    h('legend', { text: 'Save this session' }),
    h('p', {
      class: 'so-note',
      text: `Keeps ${host.system} with this theme, rule line and screen size, to open again from a new tab. It can sign on as a saved login, and play a macro once signed on.`,
    }),
    h('label', { class: 'so-field' }, h('span', { text: 'Name' }), name),
    host.logins
      ? h('label', { class: 'so-field' }, h('span', { text: 'Sign on as' }), login)
      : null,
    host.logins ? adding : null,
    h('label', { class: 'so-field' }, h('span', { text: 'After sign-on, play' }), macro),
    h('div', { class: 'so-row' }, remove, saveNew, saveButton),
  );

  const done = button('Done', () => dialog.close(), 'theme-btn theme-btn-primary');
  const disconnect = host.disconnect
    ? button(
        'Disconnect',
        () => {
          dialog.close();
          host.disconnect?.();
        },
        'theme-btn so-danger',
      )
    : null;
  const dialog = h(
    'dialog',
    { class: 'theme-dialog so-dialog', 'aria-labelledby': 'so-title' },
    h('h2', { id: 'so-title', text: 'Session options' }),
    h('p', { class: 'theme-intro', text: `${host.title} · ${host.system}` }),
    themes,
    h('div', { class: 'so-row so-row-start' }, customize),
    appearance,
    rule,
    size,
    saving,
    status,
    h('div', { class: 'theme-row so-end' }, disconnect, done),
  );
  dialog.addEventListener('close', () => {
    open = undefined;
    dialog.remove();
    host.closed();
  });
  // Keys typed here belong to the dialog, not the terminal under it; Alt+O closes it again.
  dialog.addEventListener('keydown', (event) => {
    event.stopPropagation();
    if (event.altKey && !event.ctrlKey && !event.metaKey && event.code === 'KeyO') {
      event.preventDefault();
      dialog.close();
    }
  });
  closeOnBackdrop(dialog);
  document.body.append(dialog);
  open = dialog;
  dialog.showModal();
  themes.querySelector<HTMLInputElement>('input:checked')?.focus();
}

/** A group of radio buttons; arrows move between them, as the browser does. */
function radios(
  legend: string,
  name: string,
  options: readonly { id: string; label: string; extra?: HTMLElement }[],
  chosen: string,
  choose: (id: string) => void,
): HTMLFieldSetElement {
  const group = h('fieldset', { class: `so-group ${name}` }, h('legend', { text: legend }));
  const list = h('div', { class: 'so-options' });
  for (const option of options) {
    const input = h('input', {
      type: 'radio',
      name,
      value: option.id,
      id: `${name}-${option.id}`,
      checked: option.id === chosen,
    });
    input.addEventListener('change', () => {
      if (input.checked) choose(option.id);
    });
    list.append(
      h(
        'label',
        { class: 'so-option', for: input.id },
        input,
        option.extra ?? null,
        h('span', { text: option.label }),
      ),
    );
  }
  group.append(list);
  return group;
}

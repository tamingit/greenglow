// The IBM i sign-on a session's extensions, files and printing use: asked for before the session
// when an extension enabled for it needs the IBM i, or when something needs it later. The server
// checks it with the IBM i, keeps the password in memory while the user is signed in, and in its
// database only if they tick "remember". The page never keeps it: it goes to the server once, and
// the fields are cleared. An expired password is changed here.

import { ApiError, api } from './admin/api.ts';
import { button, h } from './admin/dom.ts';
import { closeOnBackdrop } from './notice.ts';
import './notice.css';

export interface SignOnLogin {
  id: string;
  ibmUser: string;
}

interface LoginList {
  canRemember: boolean;
  logins: (SignOnLogin & { ready: boolean; default: boolean })[];
}

export function listLogins(connection: string): Promise<LoginList> {
  return api<LoginList>('GET', `api/logins/${encodeURIComponent(connection)}`);
}

let showing: Promise<SignOnLogin | undefined> | undefined;

/**
 * Asks for the IBM i sign-on for a system. `user` fills the user in, and `locked` keeps it (the
 * session's own login). `makeDefault`: it becomes the one sessions without a login use. Resolves
 * with the login, or undefined when the user chose not to.
 */
export function askSignOn(options: {
  connection: string;
  system: string;
  reason: string;
  user?: string | null;
  locked?: boolean;
  makeDefault: boolean;
}): Promise<SignOnLogin | undefined> {
  showing ??= open(options).finally(() => (showing = undefined));
  return showing;
}

async function open(o: Parameters<typeof askSignOn>[0]): Promise<SignOnLogin | undefined> {
  const list = await listLogins(o.connection).catch(
    () => ({ canRemember: false, logins: [] }) as LoginList,
  );
  const suggested = o.user ?? list.logins.find((l) => l.default)?.ibmUser ?? '';
  return new Promise((resolve) => {
    let result: SignOnLogin | undefined;
    let expired = false;
    const user = h('input', {
      class: 'notice-input',
      type: 'text',
      maxlength: '10',
      value: suggested,
      autocomplete: 'off',
      spellcheck: 'false',
      'aria-label': 'IBM i user',
      readonly: o.locked === true,
    });
    const password = h('input', {
      class: 'notice-input',
      type: 'password',
      maxlength: '128',
      'aria-label': 'Password',
      autocomplete: 'off',
    });
    const fresh = h('input', {
      class: 'notice-input',
      type: 'password',
      maxlength: '128',
      'aria-label': 'New password',
      autocomplete: 'off',
    });
    const again = h('input', {
      class: 'notice-input',
      type: 'password',
      maxlength: '128',
      'aria-label': 'New password again',
      autocomplete: 'off',
    });
    const remember = h('input', { type: 'checkbox' });
    const changing = h(
      'div',
      { class: 'notice-fields' },
      h('p', { text: 'The IBM i password has expired: choose a new one.' }),
      h('label', { class: 'notice-field' }, h('span', { text: 'New password' }), fresh),
      h('label', { class: 'notice-field' }, h('span', { text: 'New password again' }), again),
    );
    changing.hidden = true;
    const status = h('p', { class: 'notice-status', role: 'status' });
    const signOn = button('Sign on', () => void submit(), 'notice-btn notice-btn-primary');
    const later = button('Not now', () => dialog.close(), 'notice-btn');
    const form = h(
      'form',
      { class: 'notice-form' },
      h('label', { class: 'notice-field' }, h('span', { text: 'IBM i user' }), user),
      h('label', { class: 'notice-field' }, h('span', { text: 'Password' }), password),
      changing,
      list.canRemember
        ? h(
            'label',
            { class: 'notice-check' },
            remember,
            h('span', { text: 'Remember the password' }),
          )
        : null,
      status,
      h('div', { class: 'notice-row' }, later, signOn),
    );
    form.addEventListener('submit', (event) => {
      event.preventDefault();
      void submit();
    });
    const dialog = h(
      'dialog',
      { class: 'notice-dialog', 'aria-labelledby': 'signon-title' },
      h('h2', { id: 'signon-title', text: `Sign on to ${o.system}` }),
      h('p', { text: o.reason }),
      form,
    );

    async function submit(): Promise<void> {
      const name = user.value.trim().toUpperCase();
      if (!name || !password.value) {
        status.textContent = 'Type the IBM i user and its password.';
        return;
      }
      if (expired && (!fresh.value || fresh.value !== again.value)) {
        status.textContent = 'Type the same new password twice.';
        return;
      }
      signOn.disabled = true;
      status.textContent = 'Checking with the IBM i…';
      const base = `api/logins/${encodeURIComponent(o.connection)}`;
      const body = {
        user: name,
        password: password.value,
        remember: remember.checked,
        default: o.makeDefault,
      };
      try {
        const saved = expired
          ? await api<SignOnLogin>('POST', `${base}/change`, { ...body, newPassword: fresh.value })
          : await api<SignOnLogin>('POST', base, body);
        result = { id: saved.id, ibmUser: saved.ibmUser };
        dialog.close();
      } catch (error) {
        if (error instanceof ApiError && error.code === 'password-expired') {
          expired = true;
          changing.hidden = false;
          fresh.focus();
        }
        status.textContent =
          error instanceof ApiError ? error.message : 'The IBM i couldn’t be asked.';
      } finally {
        signOn.disabled = false;
      }
    }

    dialog.addEventListener('close', () => {
      // The page keeps no password.
      for (const input of [password, fresh, again]) input.value = '';
      dialog.remove();
      resolve(result);
    });
    dialog.addEventListener('keydown', (event) => event.stopPropagation());
    closeOnBackdrop(dialog);
    document.body.append(dialog);
    dialog.showModal();
    (o.locked || suggested ? password : user).focus();
  });
}

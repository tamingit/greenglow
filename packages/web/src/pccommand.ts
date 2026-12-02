// STRPCCMD: a program on the IBM i asks the display to run a command on the PC. When the command
// runs a web browser on an http or https address (a browser by name, or start, explorer,
// rundll32 url.dll,FileProtocolHandler or the bare address, which use the default one), the page
// opens it at once: in a new tab, or a new window in the installed app. Anything else is shown
// in a dialog for the user to copy into a Run prompt (Windows+R), with a button to open a web
// address it holds; so is a page the browser wouldn't let open by itself. No PC program ever
// runs. The engine has already answered the IBM i with Enter, as ACS does, so the program goes
// on meanwhile.
//
// Only http and https addresses are opened, never file: or a PC program.

import { button, h } from './admin/dom.ts';
import { closeOnBackdrop } from './notice.ts';
import './notice.css';

/**
 * The web address a PC command opens, or undefined when it opens none. The first http or
 * https address in the command counts; cmd's caret escapes (^&) are undone.
 */
export function webAddress(command: string): string | undefined {
  const found = /\bhttps?:\/\/[^\s"'<>|]+/i.exec(command);
  if (!found) return undefined;
  const text = found[0].replace(/\^(.)/g, '$1').replace(/[).,;]+$/, '');
  try {
    const url = new URL(text);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return undefined;
    return url.href;
  } catch {
    return undefined;
  }
}

/**
 * Whether a command runs a web browser: one by name, or a way of handing an address to the
 * default one (start, explorer, rundll32 url.dll,FileProtocolHandler, or the address alone).
 */
export function runsBrowser(command: string): boolean {
  const browser =
    /(^|[\\/"\s])(chrome|msedge|microsoft-edge|iexplore|firefox|opera|brave|vivaldi|chromium)(\.exe)?(["\s:]|$)/i;
  const handOver =
    /^\s*(cmd(\.exe)?\s+\/[ck]\s+)?(start|explorer(\.exe)?)\b|url\.dll,\s*FileProtocolHandler|^\s*"?https?:\/\//i;
  return browser.test(command) || handOver.test(command);
}

/** Whether the page runs as the installed app, in a window of its own. */
function installed(): boolean {
  return ['standalone', 'window-controls-overlay', 'minimal-ui'].some(
    (mode) => typeof matchMedia === 'function' && matchMedia(`(display-mode: ${mode})`).matches,
  );
}

/**
 * Opens a web page a PC command asked for: a new tab, or a new window in the installed app.
 * False when the browser refused (it lets a page open one only just after a key or a click).
 */
export function openPage(url: string): boolean {
  if (installed()) return openWindow(url);
  // The server's Cross-Origin-Opener-Policy keeps the new page from reaching this one.
  return window.open(url, '_blank') !== null;
}

/** Opens a page in a window of its own, most of the size of the screen. */
function openWindow(url: string): boolean {
  const width = Math.round(screen.availWidth * 0.8);
  const height = Math.round(screen.availHeight * 0.8);
  const left = Math.round((screen.availWidth - width) / 2);
  const top = Math.round((screen.availHeight - height) / 2);
  // The server's Cross-Origin-Opener-Policy keeps the new page from reaching this one.
  return (
    window.open(url, '_blank', `popup,width=${width},height=${height},left=${left},top=${top}`) !==
    null
  );
}

/**
 * Shows a PC command in a dialog: the command to copy into a Run prompt and, when it holds a
 * web address, a button that opens it in a new window. `label` names the session. Returns
 * the web address found, if any.
 */
export function showPcCommand(command: string, label: string): string | undefined {
  const url = webAddress(command);
  const text = h('textarea', {
    class: 'notice-command',
    readonly: true,
    rows: '3',
    spellcheck: 'false',
    'aria-label': 'Command',
  });
  text.value = command;
  const copied = h('span', { class: 'notice-copied', role: 'status' });
  const copy = button(
    'Copy',
    () => {
      void copyCommand(text).then((ok) => {
        copied.textContent = ok ? 'Copied.' : 'Press Ctrl+C to copy.';
      });
    },
    'notice-btn notice-btn-quiet',
  );
  const close = button('Close', () => dialog.close(), 'notice-btn');
  const open = url
    ? button(
        'Click here to open the URL in a new window',
        () => {
          openWindow(url);
          dialog.close();
        },
        'notice-btn notice-btn-wide',
      )
    : undefined;
  const dialog = h(
    'dialog',
    {
      class: 'notice-dialog notice-dialog-wide',
      role: 'alertdialog',
      'aria-labelledby': 'pc-command-title',
      'aria-describedby': 'pc-command-message',
    },
    h('h2', { id: 'pc-command-title', text: 'PC command' }),
    h(
      'div',
      { id: 'pc-command-message' },
      h('p', { text: `The terminal (${label}) is trying to execute this command:` }),
    ),
    text,
    h('div', { class: 'notice-copy-row' }, copy, copied),
    h('p', { text: 'Copy and paste it into a Run prompt (Windows key+R) to execute it.' }),
    url &&
      h(
        'div',
        { class: 'notice-url-box' },
        h('p', { class: 'notice-url-found', text: 'A URL has been detected:' }),
        h('p', { class: 'notice-url', text: url }),
        open,
      ),
    h('div', { class: 'notice-row' }, close),
  );
  dialog.addEventListener('close', () => dialog.remove());
  // Keys typed here belong to the dialog, not the terminal under it.
  dialog.addEventListener('keydown', (event) => event.stopPropagation());
  closeOnBackdrop(dialog);
  document.body.append(dialog);
  dialog.showModal();
  (open ?? copy).focus();
  return url;
}

/** Copies the command; without the clipboard API, selects it for Ctrl+C. */
async function copyCommand(text: HTMLTextAreaElement): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text.value);
    return true;
  } catch {
    text.select();
    return document.execCommand('copy');
  }
}

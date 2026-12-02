// Documents an extension gave the user (server Extensions/Documents.cs): each PDF opens in a
// new tab, or a new window in the installed app, in the browser's own PDF viewer, where it can be
// saved or printed; any other file downloads. The server keeps them for their owner a while.

import { button, h } from './admin/dom.ts';
import { closeOnBackdrop } from './notice.ts';
import { openPage } from './pccommand.ts';
import './notice.css';

export interface OfferedDocument {
  id: string;
  name: string;
  /** A PDF to show; else a file to download. */
  show: boolean;
}

function address(document: OfferedDocument): string {
  return new URL(`api/documents/${encodeURIComponent(document.id)}`, location.href).href;
}

function download(offered: OfferedDocument): void {
  const link = h('a', { href: address(offered), download: offered.name });
  document.body.append(link);
  link.click();
  link.remove();
}

/** Opens or downloads each; those the browser wouldn't open by itself get a button. */
export function openDocuments(documents: readonly OfferedDocument[], closed: () => void): void {
  const blocked = documents.filter((d) => {
    if (!d.show) {
      download(d);
      return false;
    }
    return !openPage(address(d));
  });
  if (blocked.length === 0) return;
  const dialog = h(
    'dialog',
    { class: 'notice-dialog', 'aria-labelledby': 'documents-title' },
    h('h2', { id: 'documents-title', text: 'Document ready' }),
    h('p', { text: 'The browser didn’t let it open by itself.' }),
    ...blocked.map((d) =>
      button(
        `Open ${d.name}`,
        () => {
          openPage(address(d));
          dialog.close();
        },
        'notice-btn notice-btn-wide',
      ),
    ),
    h(
      'div',
      { class: 'notice-row' },
      button('Close', () => dialog.close(), 'notice-btn'),
    ),
  );
  dialog.addEventListener('close', () => {
    dialog.remove();
    closed();
  });
  dialog.addEventListener('keydown', (event) => event.stopPropagation());
  closeOnBackdrop(dialog);
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelector<HTMLButtonElement>('button')?.focus();
}

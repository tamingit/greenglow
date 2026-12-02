// Extensions: the packages (.ggx) this server keeps, uploaded here or taken from a node's
// extensions folder and synced to every node, each with what it declares (the screens it works
// with, what makes it act, what it may change on a screen and why, the IFS folders it may read and
// write, and the queries it may run), for review; they can't be edited, being the extension's own.
// Each is enabled per connection, for users and groups; a new build of it waits until it is
// enabled again.

import { api, type DirectoryEntry } from './api.ts';
import { button, h, notify } from './dom.ts';
import { picker } from './picker.ts';

interface Condition {
  text?: string | null;
  row?: number | null;
  column?: number | null;
  length?: number;
  hidden?: boolean;
}

interface Manifest {
  id: string;
  name: string;
  version: string;
  description: string;
  screens: Record<string, { description: string; match: Condition[] }>;
  triggers: { screen: string; description: string }[];
  changes: {
    screen: string;
    keys: string[];
    fields: { row: number; column: number; description: string }[];
    reason: string;
  }[];
  ifs: { read: string[]; write: string[] } | null;
  queries: Record<string, { sql: string; tables: string[]; description: string }>;
}

interface Grant {
  type: 'user' | 'group';
  id: string;
  name: string;
}

interface Enabled {
  connectionId: string;
  connection: string;
  current: boolean;
  enabledBy: string;
  enabledAt: string;
  grants: Grant[];
}

interface Extension {
  id: string | null;
  version: string | null;
  source: string;
  loaded: boolean;
  problems: string[];
  manifest: Manifest | null;
  enabled: Enabled[];
}

interface Connection {
  id: string;
  name: string;
  label: string;
}

function condition(c: Condition): string {
  const where = c.row ? ` at ${c.row},${c.column}` : ' anywhere';
  const kind = c.hidden ? 'hidden text' : 'text';
  return c.text
    ? `${kind} “${c.text}”${where}`
    : `${kind} that isn’t blank${where}, ${c.length} long`;
}

/** What an extension declares, as the administrator reviews it. */
function review(m: Manifest): HTMLElement {
  const section = (title: string, ...items: (HTMLElement | string)[]) =>
    h(
      'section',
      { class: 'admin-review' },
      h('h3', { text: title }),
      items.length === 0
        ? h('p', { class: 'admin-intro', text: 'None.' })
        : h('ul', {}, ...items.map((i) => h('li', {}, i))),
    );
  return h(
    'div',
    { class: 'admin-review-all' },
    section(
      'Screens it works with',
      ...Object.entries(m.screens).map(([name, s]) =>
        h(
          'span',
          {},
          h('strong', { text: name }),
          `: ${s.description || 'no description'} (${s.match.map(condition).join('; ')})`,
        ),
      ),
    ),
    section(
      'What makes it act',
      ...m.triggers.map((t) => `When “${t.screen}” appears: ${t.description}`),
    ),
    section(
      'What it changes on a screen',
      ...m.changes.map(
        (c) =>
          `On “${c.screen}”: ${[
            c.keys.length ? `presses ${c.keys.join(', ')}` : '',
            c.fields.length
              ? `fills ${c.fields.map((f) => `${f.row},${f.column}${f.description ? ` (${f.description})` : ''}`).join(', ')}`
              : '',
          ]
            .filter(Boolean)
            .join('; ')}. Why: ${c.reason}`,
      ),
    ),
    section(
      'IFS, as the user',
      ...(m.ifs
        ? [
            ...m.ifs.read.map((p) => `Reads everything under ${p}`),
            ...m.ifs.write.map((p) => `Writes under ${p}`),
          ]
        : []),
    ),
    section(
      'Tables it may query, read only, as the user',
      ...Object.entries(m.queries).map(([name, q]) =>
        h(
          'span',
          {},
          h('strong', { text: name }),
          `: ${q.tables.join(', ')}${q.description ? ` (${q.description})` : ''} `,
          h('code', { text: q.sql }),
        ),
      ),
    ),
  );
}

export function extensionsPanel(): { element: HTMLElement; load(): Promise<void> } {
  const list = h('div', { class: 'admin-panel' });

  async function load(): Promise<void> {
    const { extensions, connections } = await api<{
      extensions: Extension[];
      connections: Connection[];
    }>('GET', 'api/admin/extensions');
    list.replaceChildren(
      h('p', {
        class: 'admin-intro',
        text:
          'Extension packages this server keeps, on every node. Review what each declares, then enable it for a connection and ' +
          'the people it is for; with no one named, it is for administrators only. Nothing runs where it isn’t enabled.',
      }),
      upload(),
      ...(extensions.length === 0
        ? [h('p', { class: 'admin-intro', text: 'This server has no extensions.' })]
        : extensions.map((e) => card(e, connections))),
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

  /** Upload a .ggx: it replaces the extension's package on every node, an older version too. */
  function upload(): HTMLElement {
    const file = h('input', {
      class: 'admin-input',
      id: 'extension-package',
      type: 'file',
      accept: '.ggx,application/zip',
    });
    file.addEventListener('change', () => {
      const picked = file.files?.[0];
      file.value = '';
      if (!picked) return;
      void (async () => {
        try {
          const stored = await api<{ id: string; version: string; outcome: string }>(
            'POST',
            'api/admin/extensions',
            picked,
          );
          notify(`${stored.id}: ${stored.outcome}. The other nodes have it within a minute.`);
          await load();
        } catch (error) {
          notify((error as Error).message, true);
        }
      })();
    });
    return h(
      'div',
      { class: 'admin-row' },
      h('label', { for: 'extension-package', text: 'Upload a package (.ggx)' }),
      file,
    );
  }

  function remove(id: string, name: string): HTMLButtonElement {
    return button(
      'Remove',
      () => {
        if (
          !confirm(
            `Remove ${name} from every node? Where it is enabled, it is disabled. ` +
              'If a node’s extensions folder holds it, take it out there too, or that node adds it again when it starts.',
          )
        )
          return;
        void run(
          () => api('DELETE', `api/admin/extensions/${encodeURIComponent(id)}`),
          `${name} is removed.`,
        );
      },
      'admin-btn admin-btn-danger',
    );
  }

  function card(e: Extension, connections: Connection[]): HTMLElement {
    const m = e.manifest;
    const title = m ? `${m.name} ${m.version}` : (e.id ?? 'A package');
    const from = h('p', { class: 'admin-intro', text: `Added by ${e.source}.` });
    if (!e.loaded || !m)
      return h(
        'section',
        { class: 'admin-card', 'aria-label': title },
        h(
          'h2',
          {},
          title,
          h('span', { class: 'admin-tag', 'data-tone': 'warn', text: 'not loaded' }),
        ),
        from,
        h('ul', {}, ...e.problems.map((p) => h('li', { text: p }))),
        e.id ? h('div', { class: 'admin-row' }, remove(e.id, title)) : null,
      );
    return h(
      'section',
      { class: 'admin-card', 'aria-label': title, 'data-extension': m.id },
      h('h2', {}, title, h('span', { class: 'admin-tag', text: m.id })),
      m.description ? h('p', { class: 'admin-intro', text: m.description }) : null,
      from,
      h('div', { class: 'admin-row' }, remove(m.id, m.name)),
      review(m),
      h('h3', { text: 'Enabled for' }),
      ...connections.map((c) =>
        connectionRow(
          m,
          c,
          e.enabled.find((x) => x.connectionId === c.id),
        ),
      ),
    );
  }

  function connectionRow(m: Manifest, c: Connection, enabled: Enabled | undefined): HTMLElement {
    let grants: Grant[] = [...(enabled?.grants ?? [])];
    const chips = h('ul', {
      class: 'admin-chips',
      'aria-label': `Who ${m.name} is for on ${c.label}`,
    });
    function paint(): void {
      chips.replaceChildren(
        ...grants.map((g) =>
          h(
            'li',
            { class: 'admin-chip' },
            h('span', { text: `${g.type === 'group' ? 'Group' : 'User'}: ${g.name}` }),
            button(
              '×',
              () => {
                grants = grants.filter((x) => x !== g);
                paint();
              },
              'admin-chip-remove',
            ),
          ),
        ),
      );
      for (const remove of chips.querySelectorAll('button'))
        remove.setAttribute('aria-label', 'Remove');
    }
    paint();
    const add = (type: Grant['type']) => (entry: DirectoryEntry) => {
      if (!grants.some((g) => g.type === type && g.id === entry.id))
        grants.push({ type, id: entry.id, name: entry.upn ?? entry.name });
      paint();
    };
    const enable = () =>
      run(
        () => api('PUT', `api/admin/extensions/${m.id}/connections/${c.id}`, { grants }),
        `${m.name} is enabled on ${c.label}.`,
      );
    const status = !enabled
      ? h('span', { class: 'admin-tag', text: 'not enabled' })
      : enabled.current
        ? h('span', {
            class: 'admin-tag',
            'data-tone': 'live',
            text: `enabled by ${enabled.enabledBy}`,
          })
        : h('span', {
            class: 'admin-tag',
            'data-tone': 'warn',
            text: 'a new build: review it and enable it again',
          });
    return h(
      'div',
      { class: 'admin-extension-connection', 'data-connection': c.name },
      h('h4', {}, c.label, ' ', status),
      chips,
      grants.length === 0
        ? h('p', { class: 'admin-intro', text: 'No one named: administrators only.' })
        : null,
      h(
        'div',
        { class: 'admin-row' },
        picker({
          label: 'Add a group',
          placeholder: 'Group name',
          search: async (q) =>
            (
              await api<{ groups: DirectoryEntry[] }>(
                'GET',
                `api/admin/directory/groups?q=${encodeURIComponent(q)}`,
              )
            ).groups,
          pick: add('group'),
        }),
        picker({
          label: 'Add a person',
          placeholder: 'Name or UPN',
          search: async (q) =>
            (
              await api<{ users: DirectoryEntry[] }>(
                'GET',
                `api/directory/users?q=${encodeURIComponent(q)}`,
              )
            ).users,
          pick: add('user'),
        }),
      ),
      h(
        'div',
        { class: 'admin-row' },
        button(
          enabled ? (enabled.current ? 'Save' : 'Enable this build') : 'Enable',
          () => void enable(),
        ),
        enabled
          ? button(
              'Disable',
              () =>
                void run(
                  () => api('DELETE', `api/admin/extensions/${m.id}/connections/${c.id}`),
                  `${m.name} is disabled on ${c.label}.`,
                ),
              'admin-btn admin-btn-danger',
            )
          : null,
      ),
    );
  }

  return { element: list, load };
}

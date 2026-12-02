// Tiling: several session tabs on the screen at once, up to 3 wide and 3 tall. The active tab's
// tile holds the page's one terminal (#stage moves into it), so keys, the pointer, selection and
// the Disconnected card work there exactly as they do with one session. The other tiles show
// their sessions' latest screens, painted by a renderer of their own; they take no keys, and a
// click on one makes it the active tab. It is page chrome: nothing here reaches a host.

import type { ScreenSnapshot } from './protocol/index.ts';
import type { Look } from './looks/look.ts';
import { Renderer, type ScreenSize } from './renderer.ts';
import { paint as paintColors } from './palettes.ts';
import { closeButton, lock, optionsButton, type TabView } from './tabs.ts';

/** How the tiles are laid out: fitted to the sessions and the window, or columns × rows. */
export type TileLayout = 'auto' | '2x1' | '1x2' | '3x1' | '2x2' | '3x2' | '3x3';

export const TILE_LAYOUTS: readonly { id: TileLayout; name: string; title: string }[] = [
  { id: 'auto', name: 'Auto', title: 'A grid for the number of sessions' },
  { id: '2x1', name: '2×1', title: 'Two side by side' },
  { id: '1x2', name: '1×2', title: 'Two, one above the other' },
  { id: '3x1', name: '3×1', title: 'Three side by side' },
  { id: '2x2', name: '2×2', title: 'Two rows of two' },
  { id: '3x2', name: '3×2', title: 'Two rows of three' },
  { id: '3x3', name: '3×3', title: 'Three rows of three' },
];

/** At most 3 tiles wide and 3 tall. */
export const MAX_COLUMNS = 3;
export const MAX_ROWS = 3;
export const MAX_TILES = MAX_COLUMNS * MAX_ROWS;

export interface Grid {
  columns: number;
  rows: number;
}

/**
 * Auto's grid for `count` sessions: 1 alone, 2 side by side, 3 or 4 in two rows of two, 5 or 6 in
 * two rows of three, and 7 or more in three rows of three. A fixed layout is what it says.
 */
export function gridFor(layout: TileLayout, count: number): Grid {
  if (layout !== 'auto') {
    const [columns, rows] = layout.split('x').map(Number);
    return { columns, rows };
  }
  if (count <= 1) return { columns: 1, rows: 1 };
  if (count === 2) return { columns: 2, rows: 1 };
  if (count <= 4) return { columns: 2, rows: 2 };
  if (count <= 6) return { columns: 3, rows: 2 };
  return { columns: MAX_COLUMNS, rows: MAX_ROWS };
}

/**
 * Which tabs the tiles show, when there are more tabs than cells: the `cells` used most
 * recently (`recent`, latest first), always the active one among them, in tab order (`order`).
 */
export function shownTabs(
  order: readonly number[],
  recent: readonly number[],
  cells: number,
): number[] {
  if (order.length <= cells) return [...order];
  const chosen = new Set(recent.filter((id) => order.includes(id)).slice(0, cells));
  for (const id of order) if (chosen.size < cells) chosen.add(id);
  return order.filter((id) => chosen.has(id));
}

/** What a tile shows for a tab. */
export interface TileView {
  id: number;
  title: string;
  system: string;
  color: string | undefined;
  connected: boolean;
  /** Its session's latest screen, if it has one. */
  screen: ScreenSnapshot | undefined;
  /** How its system's connection is protected, for the lock in its title bar. */
  security: TabView['security'];
  /** How its session shows: its theme's look and colours, and its screen size. */
  look: Look;
  colors: Readonly<Record<string, string>>;
  size: ScreenSize;
}

export interface TileActions {
  /** Make a tab the active one, its tile taking the keys. */
  select(id: number): void;
  /** A new session, from an empty cell. */
  add(): void;
  /** Close a tab, from its tile's ×. */
  close(id: number): void;
  /** A tab's Session options, from its tile's ⋮. */
  options(id: number): void;
}

/** One cell of the grid, kept and reused: its own renderer paints whichever tab it shows. */
interface Slot {
  root: HTMLElement;
  head: HTMLElement;
  title: HTMLElement;
  system: HTMLElement;
  /** The lock, ⋮ and ×, at the title bar's end. */
  tools: HTMLElement;
  body: HTMLElement;
  stage: HTMLElement;
  screen: HTMLElement;
  note: HTMLElement;
  add: HTMLButtonElement;
  renderer: Renderer;
  /** The tab it shows, if any. */
  id: number | undefined;
  /** The snapshot waiting for the next frame. */
  latest: ScreenSnapshot | undefined;
}

export class Tiles {
  readonly #workspace: HTMLElement;
  readonly #stage: HTMLElement;
  readonly #grid: HTMLElement;
  readonly #actions: TileActions;
  readonly #slots: Slot[] = [];
  #look: Look;
  #on = false;
  #layout: TileLayout = 'auto';
  #last: { views: readonly TileView[]; active: number; recent: readonly number[] } | undefined;

  /**
   * `workspace` holds `stage`, the active tab's terminal, which moves into its tile. `look` is
   * the one a new tile's renderer starts in, until it shows a session.
   */
  constructor(workspace: HTMLElement, stage: HTMLElement, look: Look, actions: TileActions) {
    this.#workspace = workspace;
    this.#stage = stage;
    this.#look = look;
    this.#actions = actions;
    this.#grid = document.createElement('div');
    this.#grid.className = 'tiles';
    this.#grid.hidden = true;
    workspace.append(this.#grid);
  }

  get on(): boolean {
    return this.#on;
  }

  get layout(): TileLayout {
    return this.#layout;
  }

  /** Tiles on or off; off, the active tab fills the workspace alone. */
  set on(on: boolean) {
    this.#on = on;
    this.#workspace.toggleAttribute('data-tiled', on);
    this.#paint();
  }

  set layout(layout: TileLayout) {
    this.#layout = layout;
    this.#paint();
  }

  /** The tabs (in order), the active one, and the tab ids used most recently first. */
  show(views: readonly TileView[], active: number, recent: readonly number[]): void {
    this.#last = { views, active, recent };
    this.#paint();
  }

  /** A new screen for a tab that isn't the active one: its tile repaints, if it shows. */
  paint(id: number, snapshot: ScreenSnapshot): void {
    const slot = this.#slots.find((s) => s.id === id && !s.screen.hidden);
    if (!slot) return;
    // At most once a frame, with the latest screen.
    if (slot.latest === undefined)
      requestAnimationFrame(() => {
        if (slot.latest && slot.id === id) slot.renderer.render(slot.latest);
        slot.latest = undefined;
      });
    slot.latest = snapshot;
  }

  #paint(): void {
    const last = this.#last;
    if (!this.#on || !last) {
      this.#grid.hidden = true;
      for (const slot of this.#slots) slot.id = undefined;
      if (this.#stage.parentElement !== this.#workspace) this.#workspace.prepend(this.#stage);
      return;
    }
    const { views, active, recent } = last;
    const grid = gridFor(this.#layout, views.length);
    const cells = grid.columns * grid.rows;
    // The active tab always has a tile: it holds the terminal.
    const ids = shownTabs(
      views.map((v) => v.id),
      [active, ...recent.filter((id) => id !== active)],
      cells,
    );
    this.#grid.hidden = false;
    this.#grid.style.setProperty('--tile-columns', String(grid.columns));
    this.#grid.style.setProperty('--tile-rows', String(grid.rows));
    while (this.#slots.length < cells) this.#slots.push(this.#slot());
    this.#slots.forEach((slot, i) => {
      slot.root.hidden = i >= cells;
      const view = views.find((v) => v.id === ids[i]);
      this.#fill(slot, i < cells ? view : undefined, view?.id === active);
    });
  }

  /** Shows a tab in a slot: the terminal itself if it is the active tab, else its screen. */
  #fill(slot: Slot, view: TileView | undefined, isActive: boolean): void {
    const was = slot.id;
    slot.id = view?.id;
    slot.root.toggleAttribute('data-empty', !view);
    slot.root.toggleAttribute('data-active', isActive);
    slot.head.hidden = !view;
    slot.add.hidden = view !== undefined;
    if (!view) {
      slot.stage.hidden = true;
      slot.note.hidden = true;
      return;
    }
    slot.title.textContent = view.title;
    slot.system.textContent = view.system;
    const id = view.id;
    slot.tools.replaceChildren(
      ...(view.security ? [lock(view.security)] : []),
      optionsButton(() => this.#actions.options(id), 'tile-tool'),
      closeButton(view.title, () => this.#actions.close(id), 'tile-tool'),
    );
    slot.root.title = isActive ? '' : `${view.title} · ${view.system}: click to use it`;
    if (view.color) slot.root.style.setProperty('--system-color', view.color);
    else slot.root.style.removeProperty('--system-color');
    slot.root.toggleAttribute('data-colored', view.color !== undefined);
    if (isActive) {
      slot.stage.hidden = true;
      slot.note.hidden = true;
      if (this.#stage.parentElement !== slot.body) slot.body.append(this.#stage);
      return;
    }
    // Each session in its own theme and size.
    slot.renderer.setLook(view.look);
    slot.renderer.setSize(view.size);
    paintColors(slot.screen, view.colors);
    const screen = view.connected ? view.screen : undefined;
    slot.stage.hidden = screen === undefined;
    slot.note.hidden = screen !== undefined;
    slot.note.textContent = view.connected ? 'Connecting…' : 'Not connected';
    if (screen && (was !== view.id || slot.latest === undefined)) slot.renderer.render(screen);
  }

  #slot(): Slot {
    const root = element('div', 'tile');
    const head = element('div', 'tile-head');
    const title = element('span', 'tile-title');
    const system = element('span', 'tile-system');
    const tools = element('span', 'tile-tools');
    // Its buttons act on their own: a press there doesn't first make the tile active.
    tools.addEventListener('mousedown', (event) => event.stopPropagation());
    head.append(title, system, tools);
    const body = element('div', 'tile-body');
    const stage = element('div', 'tile-stage');
    const screen = element('div', 'tile-screen');
    // The other tiles are pictures of their sessions; the tab strip is how keys reach them.
    screen.setAttribute('aria-hidden', 'true');
    stage.append(screen);
    const note = element('p', 'tile-note');
    const add = document.createElement('button');
    add.type = 'button';
    add.className = 'tile-add';
    add.tabIndex = -1;
    add.textContent = 'New session';
    add.title = 'New session (Alt+N)';
    add.addEventListener('click', () => this.#actions.add());
    body.append(stage, note, add);
    root.append(head, body);
    this.#grid.append(root);
    const renderer = new Renderer(screen, stage, this.#look);
    const slot: Slot = {
      root,
      head,
      title,
      system,
      tools,
      body,
      stage,
      screen,
      note,
      add,
      renderer,
      id: undefined,
      latest: undefined,
    };
    // A press anywhere on another session's tile makes it the active tab, and nothing more:
    // the press isn't passed on, and the focus stays on the terminal until it moves there.
    root.addEventListener('mousedown', (event) => {
      if (event.button !== 0 || slot.id === undefined || root.hasAttribute('data-active')) return;
      event.preventDefault();
      this.#actions.select(slot.id);
    });
    return slot;
  }
}

function element(tag: string, className: string): HTMLElement {
  const node = document.createElement(tag);
  node.className = className;
  return node;
}

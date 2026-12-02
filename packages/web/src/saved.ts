// Sessions a user saved by name (/api/saved-sessions): a connection, how the session shows and,
// optionally, one of their saved logins for it, which signs the session on during negotiation,
// and a macro to play once it is past the sign-on screen.
// The card offers them to open; Session options saves them.

import { api } from './admin/api.ts';
import type { RuleLine, ScreenSize } from './renderer.ts';

export interface SavedSession {
  id: string;
  name: string;
  /** The connection's name. */
  connection: string;
  /** The theme, or null for the connection's. */
  theme: string | null;
  ruleLine: RuleLine;
  screenSize: ScreenSize['mode'];
  fontSize: number | null;
  /** A saved login's ID, and its IBM i user; null when there is none. */
  login: string | null;
  ibmUser: string | null;
  /** A macro's ID, and its name, to play after sign-on; null when there is none. */
  macro: string | null;
  macroName: string | null;
}

/** What a save sends: any of these; a theme or login of '' takes it away. */
export interface SavedChange {
  name?: string;
  connection?: string;
  theme?: string;
  ruleLine?: RuleLine;
  screenSize?: ScreenSize['mode'];
  fontSize?: number;
  login?: string;
  macro?: string;
}

/** One of the user's saved logins for a system (/api/logins/{connection}). */
export interface SavedLogin {
  id: string;
  ibmUser: string;
  remembered: boolean;
  /** Its password is to hand: a session signs on with it without asking. */
  ready: boolean;
}

/** The macros the user may play: their own and those shared with them. */
export async function listMacros(): Promise<{ id: string; name: string }[]> {
  return (await api<{ macros: { id: string; name: string }[] }>('GET', 'api/macros')).macros;
}

export async function listSaved(): Promise<SavedSession[]> {
  return (await api<{ saved: SavedSession[] }>('GET', 'api/saved-sessions')).saved;
}

export function createSaved(
  change: SavedChange & { name: string; connection: string },
): Promise<SavedSession> {
  return api<SavedSession>('POST', 'api/saved-sessions', change);
}

export function updateSaved(id: string, change: SavedChange): Promise<SavedSession> {
  return api<SavedSession>('PUT', `api/saved-sessions/${encodeURIComponent(id)}`, change);
}

export async function deleteSaved(id: string): Promise<void> {
  await api<unknown>('DELETE', `api/saved-sessions/${encodeURIComponent(id)}`);
}

export interface LoginList {
  canRemember: boolean;
  logins: SavedLogin[];
}

export function listLogins(connection: string): Promise<LoginList> {
  return api<LoginList>('GET', `api/logins/${encodeURIComponent(connection)}`);
}

/** Saves a login after the IBM i accepted its password; the password goes no further. */
export function addLogin(
  connection: string,
  user: string,
  password: string,
  remember: boolean,
): Promise<SavedLogin> {
  return api<SavedLogin>('POST', `api/logins/${encodeURIComponent(connection)}`, {
    user,
    password,
    remember,
  });
}

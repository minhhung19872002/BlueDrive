/** Where a notification leads in the app. Links are addresses of the web app; what has no screen here opens in the browser. */
export type NotificationTarget =
  | { kind: 'file'; id: string }
  | { kind: 'folder'; workspaceId: string | null; folderId: string | null }
  | { kind: 'shared' }
  | { kind: 'web'; url: string }
  | null;

const ID = '([0-9a-fA-F-]{36})';

export function notificationTarget(link: string | null | undefined, server: string): NotificationTarget {
  if (!link) return null;
  if (/^https?:\/\//i.test(link)) return { kind: 'web', url: link };
  if (!link.startsWith('/')) return null;
  const path = link.split(/[?#]/)[0];
  const folderId = new RegExp(`[?&]folder=${ID}`).exec(link)?.[1] ?? null;
  const file = new RegExp(`^/files/${ID}$`).exec(path);
  if (file) return { kind: 'file', id: file[1] };
  const space = new RegExp(`^/workspaces/${ID}$`).exec(path);
  if (space) return { kind: 'folder', workspaceId: space[1], folderId };
  if (path === '/my-drive') return { kind: 'folder', workspaceId: null, folderId };
  if (path === '/shared') return { kind: 'shared' };
  return { kind: 'web', url: server + link };
}

/** What the server put into a pushed notification. */
export function pushedContent(data: Record<string, unknown> | null | undefined): { id: string | null; link: string | null } {
  const text = (v: unknown) => (typeof v === 'string' && v ? v : null);
  return { id: text(data?.id), link: text(data?.link) };
}

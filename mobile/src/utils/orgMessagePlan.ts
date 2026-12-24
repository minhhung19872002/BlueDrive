export interface OrgMessage {
  id: string;
  title: string;
  body: string | null;
  buttonText: string | null;
  buttonUrl: string | null;
  urgent: boolean;
  endAt: string | null;
}

export const MESSAGES_REFRESH = 5 * 60_000;

/** When to read the messages again: after five minutes, or as soon as one of them ends. */
export function nextMessagesRefresh(items: readonly Pick<OrgMessage, 'endAt'>[] | undefined, now: number): number {
  const ends = (items ?? []).map((m) => (m.endAt ? Date.parse(m.endAt) - now : NaN)).filter((ms) => ms > 0);
  return Math.max(1000, Math.min(MESSAGES_REFRESH, ...ends.map((ms) => ms + 500)));
}

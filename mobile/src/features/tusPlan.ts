/** The steps of a resumable upload (tus 1.0, OD-039), without the network: what to send next, and what an answer means. */

export interface TusTransport {
  /** Starts an upload at the server; its id. */
  create(): Promise<string>;
  /** Bytes the server has; null when it no longer knows the upload (a day has passed, or it was finished). */
  offset(id: string): Promise<number | null>;
  /** Sends the bytes from `from` up to `to`; the server's new offset, null as above. */
  send(id: string, from: number, to: number): Promise<number | null>;
  /** Waits before trying again; rejects when the person gave up. */
  wait(ms: number): Promise<void>;
  /** Remembers the upload, to go on after the app was closed. */
  save(id: string): void;
  progress(sent: number): void;
}

/** Failures in a row before giving up: about five minutes without a connection. */
export const TUS_TRIES = 10;

export function retryDelay(failures: number): number {
  return Math.min(60_000, 1_000 * 2 ** failures);
}

/** A failure that another try can cure: no connection, a busy or restarting server, a chunk that arrived twice. */
export function worthRetrying(status: number | undefined): boolean {
  return status === undefined || status === 0 || status === 408 || status === 409 || status === 423 || status === 429 || status >= 500;
}

/** Sends everything; returns the id of the complete upload. `saved`: an upload of the same file that was interrupted. */
export async function runTus(size: number, chunk: number, transport: TusTransport, saved: string | null, statusOf: (e: unknown) => number | undefined): Promise<string> {
  let id = saved;
  let at: number | null = null;
  let failures = 0;
  let restarts = 0;
  for (;;) {
    try {
      if (id !== null && at === null) {
        at = await transport.offset(id);
        if (at === null) id = null;
      }
      if (id === null) {
        if (restarts++ > 2) throw new Error('The server does not keep the upload.');
        id = await transport.create();
        transport.save(id);
        at = 0;
      }
      while (at !== null && at < size) {
        transport.progress(at);
        at = await transport.send(id, at, Math.min(size, at + chunk));
        failures = 0;
      }
      if (at !== null) {
        transport.progress(size);
        return id;
      }
      id = null;
    } catch (e) {
      if ((e as Error)?.name === 'AbortError' || !worthRetrying(statusOf(e)) || ++failures >= TUS_TRIES || restarts > 3) throw e;
      // Part of the chunk may have arrived: the server says where to go on.
      at = null;
      await transport.wait(retryDelay(failures));
    }
  }
}

/** tus metadata: "key base64(utf-8),key base64(utf-8)". */
export function tusMetadata(values: Record<string, string | null | undefined>): string {
  return Object.entries(values)
    .filter((e): e is [string, string] => !!e[1])
    .map(([k, v]) => `${k} ${base64(new TextEncoder().encode(v))}`)
    .join(',');
}

const ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';

function base64(bytes: Uint8Array): string {
  let out = '';
  for (let i = 0; i < bytes.length; i += 3) {
    const [a, b, c] = [bytes[i], bytes[i + 1], bytes[i + 2]];
    out += ALPHABET[a >> 2] + ALPHABET[((a & 3) << 4) | ((b ?? 0) >> 4)];
    out += b === undefined ? '=' : ALPHABET[((b & 15) << 2) | ((c ?? 0) >> 6)];
    out += c === undefined ? '=' : ALPHABET[c & 63];
  }
  return out;
}

/** Tells one file from another of the same name and size, from its first and last bytes (a picked file is a copy with a new date). */
export function sampleHash(...parts: Uint8Array[]): string {
  let h = 0x811c9dc5;
  for (const part of parts) for (const byte of part) h = Math.imul(h ^ byte, 0x01000193) >>> 0;
  return h.toString(16);
}

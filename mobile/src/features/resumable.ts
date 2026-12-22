import { Directory, File, FileMode, Paths, UploadType } from 'expo-file-system';

import { api, ApiError, getValidAccessToken, refreshTokens, serverUrl, USER_AGENT } from '@/api/client';
import type { UploadResult } from '@/api/types';
import { t, useLanguage } from '@/i18n';
import { useAuth } from '@/store/auth';
import { newTransferId } from '@/store/transfers';
import { runTus, sampleHash, tusMetadata } from './tusPlan';

/** From this size a file goes in pieces, so a lost connection does not start it over. */
export const RESUMABLE_FROM = 32 * 1024 * 1024;
const CHUNK = 8 * 1024 * 1024;
const SAMPLE = 64 * 1024;
/** The server keeps an unfinished upload for a day after its last piece. */
const KEEP_MS = 23 * 3600_000;

type Saved = Record<string, { id: string; at: number }>;

const savedFile = () => new File(Paths.document, 'unfinished-uploads.json');

function readSaved(): Saved {
  try {
    const all = JSON.parse(savedFile().textSync()) as Saved;
    return Object.fromEntries(Object.entries(all).filter(([, v]) => Date.now() - v.at < KEEP_MS));
  } catch {
    return {};
  }
}

function writeSaved(change: (all: Saved) => void) {
  const all = readSaved();
  change(all);
  try {
    const file = savedFile();
    file.create({ overwrite: true, intermediates: true });
    file.writeSync(JSON.stringify(all));
  } catch {
    // Only going on after the app was closed is lost.
  }
}

const abortError = () => Object.assign(new Error('Aborted'), { name: 'AbortError' });

/** Uploads a large file in pieces (tus): goes on where it stopped after a lost connection, or when the same file is sent again within a day. */
export async function uploadResumable(
  file: File, name: string, target: { workspaceId: string; folderId: string | null }, extra: Record<string, string>, signal: AbortSignal, onProgress: (part: number) => void,
): Promise<UploadResult> {
  const size = file.size;
  const base = `${serverUrl()}/tus`;
  const dir = new Directory(Paths.cache, 'uploads', newTransferId());
  dir.create({ intermediates: true, idempotent: true });
  const input = file.open(FileMode.ReadOnly);
  try {
    const read = (from: number, length: number) => {
      input.offset = from;
      return input.readBytesSync(length);
    };
    const key = [useAuth.getState().user?.id, base, target.workspaceId, target.folderId, JSON.stringify(extra), name, size, sampleHash(read(0, SAMPLE), read(Math.max(0, size - SAMPLE), SAMPLE))].join('|');

    const authorized = async <R extends { status: number }>(run: (headers: Record<string, string>) => Promise<R>): Promise<R> => {
      const headers = (token: string) => ({
        Authorization: `Bearer ${token}`, 'User-Agent': USER_AGENT, 'Accept-Language': useLanguage.getState().lang, 'Tus-Resumable': '1.0.0',
      });
      if (signal.aborted) throw abortError();
      const res = await run(headers(await getValidAccessToken(5 * 60_000)));
      return res.status === 401 ? run(headers(await refreshTokens())) : res;
    };
    const request = async (url: string, method: string, headers: Record<string, string>) => {
      try {
        return await fetch(url, { method, headers, signal });
      } catch (e) {
        if (signal.aborted) throw abortError();
        throw new ApiError(t('common.networkError'), 0, { detail: String(e) });
      }
    };
    // tus answers in plain text, already in the person's language.
    const refuse = (status: number, text: string) => new ApiError(text && text.length < 500 && !text.startsWith('<') ? text : `${t('common.error')} (HTTP ${status})`, status);

    const id = await runTus(size, CHUNK, {
      create: async () => {
        const res = await authorized((h) =>
          request(base, 'POST', { ...h, 'Upload-Length': String(size), 'Upload-Metadata': tusMetadata({ filename: name, workspaceId: target.workspaceId, folderId: target.folderId, ...extra }) }));
        const made = res.headers.get('location')?.split('/').pop();
        if (res.status !== 201 || !made) throw refuse(res.status, await res.text());
        return made;
      },
      offset: async (upload) => {
        const res = await authorized((h) => request(`${base}/${upload}`, 'HEAD', h));
        if (res.status === 404 || res.status === 410) return null;
        if (!res.ok) throw refuse(res.status, '');
        return Number(res.headers.get('upload-offset'));
      },
      send: async (upload, from, to) => {
        const piece = new File(dir, 'piece');
        piece.create({ overwrite: true });
        piece.writeSync(read(from, to - from));
        const res = await authorized(async (h) => {
          const task = piece.createUploadTask(`${base}/${upload}`, {
            httpMethod: 'PATCH',
            uploadType: UploadType.BINARY_CONTENT,
            headers: { ...h, 'Upload-Offset': String(from), 'Content-Type': 'application/offset+octet-stream' },
            signal,
            onProgress: ({ bytesSent }) => onProgress((from + Math.min(bytesSent, to - from)) / size),
          });
          try {
            return await task.uploadAsync();
          } catch (e) {
            if (signal.aborted) throw abortError();
            throw new ApiError(t('common.networkError'), 0, { detail: String(e) });
          } finally {
            task.release();
          }
        });
        if (res.status === 404 || res.status === 410) return null;
        if (res.status !== 204 && res.status !== 200) throw refuse(res.status, res.body);
        return to;
      },
      wait: (ms) =>
        new Promise<void>((resolve, reject) => {
          const stop = () => {
            clearTimeout(timer);
            reject(abortError());
          };
          const timer = setTimeout(() => {
            signal.removeEventListener('abort', stop);
            resolve();
          }, ms);
          signal.addEventListener('abort', stop);
        }),
      save: (upload) => writeSaved((all) => { all[key] = { id: upload, at: Date.now() }; }),
      progress: (sent) => onProgress(sent / size),
    }, readSaved()[key]?.id ?? null, (e) => (e instanceof ApiError ? e.status : -1));

    // The server puts the file together and checks it: minutes for several gigabytes.
    const result = await api<UploadResult>(`/uploads/${encodeURIComponent(id)}/complete`, {
      method: 'POST', body: { fileName: name, workspaceId: target.workspaceId, folderId: target.folderId, relativePath: extra.relativePath ?? null, failOnConflict: extra.conflict === 'fail' }, signal, timeoutMs: 15 * 60_000,
    });
    writeSaved((all) => { delete all[key]; });
    return result;
  } finally {
    input.close();
    try {
      dir.delete();
    } catch {
      // best effort
    }
  }
}

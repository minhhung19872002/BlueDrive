import assert from 'node:assert/strict';
import { test } from 'node:test';

import { runTus, sampleHash, tusMetadata, TUS_TRIES } from '../src/features/tusPlan.ts';

const failure = (status, name = 'ApiError') => Object.assign(new Error('failed'), { status, name });

/** A server that keeps bytes; `faults`: what goes wrong at each send, in order. */
function server(faults = []) {
  const uploads = new Map();
  const log = [];
  let n = 0;
  return {
    uploads, log,
    transport: {
      create: async () => { const id = `u${++n}`; uploads.set(id, 0); log.push('create'); return id; },
      offset: async (id) => { log.push('offset'); return uploads.get(id) ?? null; },
      send: async (id, from, to) => {
        const fault = faults.shift();
        if (fault?.forget) uploads.delete(id);
        if (!uploads.has(id)) return null;
        assert.equal(from, uploads.get(id), 'a piece starts where the server is');
        if (fault?.arrived) uploads.set(id, from + fault.arrived);
        if (fault?.status !== undefined) throw failure(fault.status, fault.name);
        uploads.set(id, to);
        log.push(`${from}-${to}`);
        return to;
      },
      wait: async (ms) => { log.push(`wait ${ms}`); },
      save: (id) => { log.push(`save ${id}`); },
      progress: () => {},
    },
  };
}
const run = (s, size, saved = null) => runTus(size, 10, s.transport, saved, (e) => e.status);

test('a file goes in pieces', async () => {
  const s = server();
  assert.equal(await run(s, 25), 'u1');
  assert.deepEqual(s.log, ['create', 'save u1', '0-10', '10-20', '20-25']);
});

test('after a lost connection it goes on from what the server has, even part of a piece', async () => {
  const s = server([{}, { status: 0, arrived: 4 }]);
  await run(s, 25);
  assert.deepEqual(s.log, ['create', 'save u1', '0-10', 'wait 2000', 'offset', '14-24', '24-25']);
});

test('an interrupted upload of the same file goes on; one the server forgot starts again', async () => {
  const s = server();
  s.uploads.set('old', 20);
  assert.equal(await run(s, 25, 'old'), 'old');
  assert.deepEqual(s.log, ['offset', '20-25']);
  const forgotten = server();
  assert.equal(await run(forgotten, 5, 'gone'), 'u1');
  const lost = server([{}, { forget: true }]);
  assert.equal(await run(lost, 25), 'u2');
});

test('a complete upload is not sent again', async () => {
  const s = server();
  s.uploads.set('old', 25);
  assert.equal(await run(s, 25, 'old'), 'old');
  assert.deepEqual(s.log, ['offset']);
});

test('a refusal ends it at once, no connection after some tries, cancelling at once', async () => {
  const refused = server([{ status: 413 }]);
  await assert.rejects(run(refused, 25), { status: 413 });
  assert.ok(!refused.log.some((l) => l.startsWith('wait')));
  const offline = server(Array.from({ length: 50 }, () => ({ status: 0 })));
  await assert.rejects(run(offline, 25), { status: 0 });
  assert.equal(offline.log.filter((l) => l.startsWith('wait')).length, TUS_TRIES - 1);
  const cancelled = server([{ status: 0, name: 'AbortError' }]);
  await assert.rejects(run(cancelled, 25), { name: 'AbortError' });
});

test('a server that forgets every time does not make it go on for ever', async () => {
  const s = server(Array.from({ length: 50 }, () => ({ forget: true })));
  await assert.rejects(run(s, 25));
});

test('metadata is UTF-8 in base64, without empty values', () => {
  const text = tusMetadata({ filename: 'Báo cáo năm.mp4', workspaceId: 'w', folderId: null });
  assert.equal(text, `filename ${Buffer.from('Báo cáo năm.mp4').toString('base64')},workspaceId ${Buffer.from('w').toString('base64')}`);
});

test('the sample tells files apart', () => {
  assert.notEqual(sampleHash(new Uint8Array([1, 2]), new Uint8Array([3])), sampleHash(new Uint8Array([1, 2]), new Uint8Array([4])));
});

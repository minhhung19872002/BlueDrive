import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

import { cameraPath, pendingAssets, reachesStart, uploadOutcome } from '../src/features/cameraPlan.ts';

const at = (...parts) => new Date(...parts).getTime();
const asset = (id, creationTime, more = {}) => ({ id, filename: `${id}.jpg`, mediaType: 'image', creationTime, modificationTime: creationTime, ...more });

test('only new photos and videos are taken, oldest first', () => {
  const since = at(2026, 11, 1);
  const library = [
    asset('newest', at(2026, 11, 3)),
    asset('done', at(2026, 11, 2)),
    asset('clip', at(2026, 11, 2), { mediaType: 'video' }),
    asset('song', at(2026, 11, 2), { mediaType: 'audio' }),
    asset('undated', null),
    asset('copied', null, { modificationTime: at(2026, 11, 4) }),
    asset('old', at(2026, 10, 30)),
  ];
  assert.deepEqual(pendingAssets(library, since, new Set(['done'])).map((a) => a.id), ['clip', 'newest', 'copied']);
  assert.equal(reachesStart(library, since), true);
  assert.equal(reachesStart(library.slice(0, 6), since), false);
});

test('the capture time makes the name unique and picks the month folder', () => {
  const taken = at(2026, 0, 5, 7, 8, 9);
  assert.equal(cameraPath(asset('a', taken, { filename: 'IMG_0001.HEIC' })), '2026/01/20260105_070809_IMG_0001.HEIC');
  assert.equal(cameraPath(asset('a', taken, { filename: null, mediaType: 'video' })), '2026/01/20260105_070809_video.mp4');
  assert.equal(cameraPath(asset('a', null, { modificationTime: taken })), '2026/01/20260105_070809_a.jpg');
  assert.equal(cameraPath(asset('a', taken, { filename: 'a/b:c.jpg' })), '2026/01/20260105_070809_a_b_c.jpg');
});

test('a picture already there counts as uploaded; a full drive or no network waits', () => {
  assert.equal(uploadOutcome(200), 'done');
  assert.equal(uploadOutcome(409), 'done');
  assert.equal(uploadOutcome(400, 'file_type_blocked'), 'skip');
  assert.equal(uploadOutcome(413, 'file_too_large'), 'skip');
  assert.equal(uploadOutcome(413, 'quota_exceeded'), 'stop');
  for (const status of [0, 401, 403, 413, 429, 500, 507]) assert.equal(uploadOutcome(status), 'stop');
});

test('the background task is defined when the app starts, not when a screen opens', () => {
  const read = (path) => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');
  assert.equal(JSON.parse(read('package.json')).main, 'index.ts');
  assert.match(read('index.ts'), /^import '\.\/src\/features\/cameraUpload';/m);
});

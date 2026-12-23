import assert from 'node:assert/strict';
import { test } from 'node:test';

import { notificationTarget, pushedContent } from '../src/utils/notificationPlan.ts';

const server = 'https://drive.test';
const a = '11111111-1111-4111-8111-111111111111';
const b = '22222222-2222-4222-8222-222222222222';
const to = (link) => notificationTarget(link, server);

test('files and folders open in the app', () => {
  assert.deepEqual(to(`/files/${a}`), { kind: 'file', id: a });
  assert.deepEqual(to(`/files/${a}?comment=${b}#x`), { kind: 'file', id: a });
  assert.deepEqual(to(`/workspaces/${a}?folder=${b}`), { kind: 'folder', workspaceId: a, folderId: b });
  assert.deepEqual(to(`/workspaces/${a}`), { kind: 'folder', workspaceId: a, folderId: null });
  assert.deepEqual(to(`/my-drive?folder=${b}`), { kind: 'folder', workspaceId: null, folderId: b });
  assert.deepEqual(to('/shared'), { kind: 'shared' });
});

test('what has no screen here opens on the web, on the same server', () => {
  for (const link of ['/trash', `/sites/ke-toan/pages/${a}`, `/ownership/${a}`, '/s/abc', `/files/${a}/edit`, `/workspaces/${a}/settings`])
    assert.deepEqual(to(link), { kind: 'web', url: server + link });
  assert.deepEqual(to('https://tin.test/x'), { kind: 'web', url: 'https://tin.test/x' });
});

test('a notification may lead nowhere', () => {
  for (const link of [null, undefined, '', 'javascript:alert(1)']) assert.equal(to(link), null);
});

test('what a pushed notification carries', () => {
  assert.deepEqual(pushedContent({ id: a, link: `/files/${b}` }), { id: a, link: `/files/${b}` });
  for (const data of [null, undefined, {}, { id: 5, link: null }, { id: '', link: '' }]) assert.deepEqual(pushedContent(data), { id: null, link: null });
});

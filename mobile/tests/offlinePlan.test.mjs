import assert from 'node:assert/strict';
import { test } from 'node:test';

import { offlineStep } from '../src/features/offlinePlan.ts';

const file = (more = {}) => ({ kind: 'file', versionId: 'v1', canDownload: true, blocked: false, deleted: false, ...more });

test('a copy follows the current version', () => {
  assert.equal(offlineStep('v1', file()), 'keep');
  assert.equal(offlineStep('v1', file({ versionId: 'v2' })), 'refresh');
});

test('a copy goes with the file or the right to download it', () => {
  assert.equal(offlineStep('v1', file({ deleted: true })), 'remove');
  assert.equal(offlineStep('v1', file({ canDownload: false })), 'remove');
  assert.equal(offlineStep('v1', file({ blocked: true, versionId: 'v2' })), 'remove');
  assert.equal(offlineStep('v1', { kind: 'error', status: 404 }), 'remove');
  assert.equal(offlineStep('v1', { kind: 'error', status: 403 }), 'remove');
});

test('a copy stays when the answer is not about the file', () => {
  for (const answer of [
    { kind: 'error', status: 0 },
    { kind: 'error', status: 401 },
    { kind: 'error', status: 503 },
    { kind: 'error', status: 403, code: 'network_location' },
    { kind: 'error', status: 403, code: 'not_licensed' },
  ])
    assert.equal(offlineStep('v1', answer), 'keep');
});

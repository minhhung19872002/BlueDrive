import assert from 'node:assert/strict';
import { test } from 'node:test';

import { MESSAGES_REFRESH, nextMessagesRefresh } from '../src/utils/orgMessagePlan.ts';

test('messages are read again after five minutes, or when the first of them ends', () => {
  const now = Date.parse('2026-12-24T00:00:00Z');
  const ends = (seconds) => ({ endAt: new Date(now + seconds * 1000).toISOString() });
  assert.equal(nextMessagesRefresh(undefined, now), MESSAGES_REFRESH);
  assert.equal(nextMessagesRefresh([{ endAt: null }, ends(3600)], now), MESSAGES_REFRESH);
  assert.equal(nextMessagesRefresh([ends(60), ends(20)], now), 20_500);
  // Over already, or not a date: neither asks without pause.
  assert.equal(nextMessagesRefresh([ends(-60), { endAt: 'soon' }], now), MESSAGES_REFRESH);
  assert.equal(nextMessagesRefresh([ends(0.1)], now), 1000);
});

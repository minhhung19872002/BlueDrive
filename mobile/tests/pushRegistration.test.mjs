import assert from 'node:assert/strict';
import { test } from 'node:test';

import { tokenSender } from '../src/utils/pushRegistration.ts';

test('the same token is told to the server once, a new one again', async () => {
  const sent = [];
  const tell = tokenSender(async (t) => sent.push(t));
  await Promise.all([tell('a'), tell('a')]);
  await tell('a');
  assert.deepEqual(sent, ['a']);
  await tell('b');
  assert.deepEqual(sent, ['a', 'b']);
});

test('a token the server did not get is told again', async () => {
  let online = false;
  const sent = [];
  const tell = tokenSender(async (t) => {
    if (!online) throw new Error('offline');
    sent.push(t);
  });
  await assert.rejects(tell('a'));
  online = true;
  await tell('a');
  assert.deepEqual(sent, ['a']);
});

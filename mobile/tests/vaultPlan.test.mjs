import assert from 'node:assert/strict';
import { test } from 'node:test';

import { AWAY_MS, closesAfter, samePerson, tokenPerson } from '../src/features/vaultPlan.ts';

const token = (claims) => `h.${Buffer.from(JSON.stringify(claims)).toString('base64url')}.s`;

test('signing in again must be the same person', () => {
  assert.equal(tokenPerson(token({ sub: 'a', name: 'Nguyễn Thị Phương' })), 'a');
  assert.ok(samePerson(token({ sub: 'a', sid: '1' }), token({ sub: 'a', sid: '2' })));
  assert.ok(!samePerson(token({ sub: 'a' }), token({ sub: 'b' })));
});

test('tokens that cannot be read are nobody', () => {
  for (const bad of [null, undefined, '', 'x', 'a.%%%.c', token({})]) assert.equal(tokenPerson(bad), null);
  assert.ok(!samePerson(null, token({ sub: 'a' })));
  assert.ok(!samePerson('x', 'x'));
});

test('a short look at another app keeps it open', () => {
  assert.ok(!closesAfter(AWAY_MS - 1));
  assert.ok(closesAfter(AWAY_MS));
});

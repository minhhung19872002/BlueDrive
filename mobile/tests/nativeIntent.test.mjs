import assert from 'node:assert/strict';
import { test } from 'node:test';

import { redirectSystemPath } from '../src/app/+native-intent.ts';

const open = (path) => redirectSystemPath({ path, initial: true });

test('what another app shares opens the save screen', () => {
  assert.equal(open('vn.bluestar.bluedrive://expo-sharing'), '/share-in');
  assert.equal(open('bluedrive://expo-sharing/x?y=1'), '/share-in');
});

test('other addresses, the BlueID sign-in among them, are left alone', () => {
  for (const path of ['vn.bluestar.bluedrive:/oauth?code=abc&state=1', 'bluedrive://folder/1', '/recent', '']) assert.equal(open(path), path);
});

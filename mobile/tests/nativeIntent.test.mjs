import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

import { redirectSystemPath } from '../src/app/+native-intent.ts';

const open = (path) => redirectSystemPath({ path, initial: true });

test('what another app shares opens the save screen', () => {
  assert.equal(open('vn.bluestar.bluedrive://expo-sharing'), '/share-in');
  assert.equal(open('bluedrive://expo-sharing/x?y=1'), '/share-in');
  // As Android hands it over.
  assert.equal(open('vn.bluestar.bluedrive:///expo-sharing'), '/share-in');
});

test('the answer of the BlueID sign-in is not a screen of the app', () => {
  // As the server configures it, and as Android's browser hands it over.
  for (const path of ['vn.bluestar.bluedrive:/oauth?code=abc&state=1', 'vn.bluestar.bluedrive:///oauth?code=abc&state=1']) {
    assert.equal(open(path), '/');
    // While the app runs, the screen that asked stays.
    assert.equal(redirectSystemPath({ path, initial: false }), null);
  }
});

test('other addresses are left alone', () => {
  for (const path of ['bluedrive://folder/oauth', 'bluedrive://folder/1', '/recent', '']) assert.equal(open(path), path);
});

test('the app has one scheme', () => {
  // expo-sharing writes it as it is into the app: a list became "a,b://expo-sharing" on Android and stops the share extension on iOS.
  const { expo } = JSON.parse(readFileSync(new URL('../app.json', import.meta.url), 'utf8'));
  assert.equal(expo.scheme, 'vn.bluestar.bluedrive');
});

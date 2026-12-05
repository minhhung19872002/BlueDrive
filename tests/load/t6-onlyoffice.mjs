// T6 - ONLYOFFICE co-editing: SESSIONS (default 25) editors each open their own new Word document in a real Chromium page and keep
// it open for HOLD_S seconds. ONLYOFFICE Docs Community Edition accepts 20 simultaneous editor connections; the run records
// for each session the time until the editor iframe has loaded and whether the Document Server raised a warning or error
// (the web app shows them as a notification), plus a screenshot. Run with node from the repository root:
//   node tests/load/t6-onlyoffice.mjs   (BASE_URL, PERF_ID_URL, PERF_ID_TLS_PORT, SESSIONS, HOLD_S; Chromium from web/node_modules)
// Each page signs in through BlueID like a person: the stack's test BlueID answers its authorize request at once for the perf person
// chosen with /perf/as (deploy/docker-compose.perf.yml); the browser keeps only the BlueDrive session cookie.
import { createRequire } from 'node:module';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const { chromium } = createRequire(path.join(here, '../../web/package.json'))('@playwright/test');

const BASE = (process.env.BASE_URL || 'http://localhost:8091').replace(/\/$/, '');
const ID = (process.env.PERF_ID_URL || 'http://127.0.0.1:8092').replace(/\/$/, '');
const ID_TLS_PORT = process.env.PERF_ID_TLS_PORT || '8493';
const SESSIONS = parseInt(process.env.SESSIONS || '25', 10);
const HOLD_S = parseInt(process.env.HOLD_S || '120', 10);
const FIRST_EDITOR = 34;
const outDir = path.join(here, 'results', 't6-onlyoffice');
mkdirSync(outDir, { recursive: true });

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function api(method, url, token, body) {
  const r = await fetch(`${BASE}${url}`, {
    method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  if (!r.ok) throw new Error(`${method} ${url}: ${r.status} ${await r.text()}`);
  return r.status === 204 ? null : r.json();
}

// https://id.blue.test (the test BlueID's certificate comes from its own CA) is published on 127.0.0.1:PERF_ID_TLS_PORT.
const browser = await chromium.launch({ args: [`--host-resolver-rules=MAP id.blue.test:443 127.0.0.1:${ID_TLS_PORT}`] });

/** A BlueID access token of the perf person (for the API calls that prepare the document). */
async function token(username) {
  const r = await fetch(`${ID}/perf/token?username=${encodeURIComponent(username)}`, { method: 'POST' });
  if (!r.ok) throw new Error(`BlueID token ${username}: ${r.status}`);
  return (await r.json()).access_token;
}
const results = [];
const pages = [];
try {
  for (let i = 0; i < SESSIONS; i++) {
    const username = `perf${String(FIRST_EDITOR + i).padStart(3, '0')}`;
    const access = await token(username);
    const me = await api('GET', '/api/v1/auth/me', access);
    const doc = await api('POST', '/api/v1/office/new', access, { workspaceId: me.personalWorkspaceId, kind: 'docx', name: `Soạn thảo đồng thời ${i + 1}` });
    const context = await browser.newContext({ locale: 'vi-VN', viewport: { width: 1366, height: 800 }, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    // Choose who signs in at the test BlueID; opening the editor then goes through BlueID and back (BFF cookie).
    await page.goto(`https://id.blue.test/perf/as?username=${username}`);
    const started = Date.now();
    await page.goto(`${BASE}/files/${doc.fileId}/edit`);
    const result = { session: i + 1, username, fileId: doc.fileId, loadMs: null, notice: null, editorText: null };
    try {
      const frame = page.frameLocator('iframe[name="frameEditor"]');
      // The editor is usable once its toolbar is rendered inside the Document Server iframe.
      await frame.locator('#toolbar, .toolbar').first().waitFor({ state: 'attached', timeout: 90_000 });
      result.loadMs = Date.now() - started;
    } catch (e) {
      result.notice = `Không mở được trình soạn thảo trong 90 giây: ${e.message.split('\n')[0]}`;
    }
    await sleep(5000); // limit warnings arrive just after the document opens
    const notice = page.locator('.ant-notification-notice');
    if (await notice.count()) result.notice = (await notice.first().innerText()).replace(/\s+/g, ' ');
    const editorFrame = page.frames().find((f) => f.name() === 'frameEditor');
    if (editorFrame) {
      const text = await editorFrame.locator('body').innerText().catch(() => '');
      const hit = text.split('\n').find((l) => /connection|kết nối|giới hạn|limit|chỉ xem|view only/i.test(l));
      result.editorText = hit ? hit.trim() : null;
    }
    await page.screenshot({ path: path.join(outDir, `phien-${String(i + 1).padStart(2, '0')}.png`) });
    results.push(result);
    pages.push(page);
    console.log(`${result.session}. ${username}: ${result.loadMs ?? '-'} ms ${result.notice ?? ''} ${result.editorText ?? ''}`);
  }
  console.log(`Giữ ${SESSIONS} phiên mở ${HOLD_S} giây...`);
  await sleep(HOLD_S * 1000);
} finally {
  await browser.close();
  writeFileSync(path.join(outDir, 'ket-qua.json'), JSON.stringify(results, null, 1));
}
const opened = results.filter((r) => r.loadMs !== null && !r.notice && !r.editorText);
const loads = results.filter((r) => r.loadMs !== null).map((r) => r.loadMs).sort((a, b) => a - b);
console.log(`\nMở được bình thường: ${opened.length}/${SESSIONS}; thời gian mở trung vị ${loads[Math.floor(loads.length / 2)] ?? '-'} ms, lớn nhất ${loads.at(-1) ?? '-'} ms.`);
for (const r of results.filter((x) => x.notice || x.editorText)) console.log(`  Phiên ${r.session}: ${r.notice ?? ''} ${r.editorText ?? ''}`);

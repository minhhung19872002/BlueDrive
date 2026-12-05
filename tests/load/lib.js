// Shared helpers for the BlueDrive load tests (tests/load/t*.js, docs/bao-cao-kiem-thu-tai.md).
// Environment: BASE_URL (default http://localhost:8091 = perf stack through the shaped "edge" link), PERF_USERS (100),
// PERF_ID_URL (default http://127.0.0.1:8092 = the stack's test BlueID, deploy/docker-compose.perf.yml).
// Sign-in is BlueID's: a perf person's access token comes from the test BlueID (as BlueID issues it after sign-in), then every call carries it
// like BlueDrive Desktop and the mobile app do. A token is used until two minutes before it expires, then a new one is fetched.
import http from 'k6/http';
import { check, fail } from 'k6';
import exec from 'k6/execution';

export const BASE = (__ENV.BASE_URL || 'http://localhost:8091').replace(/\/$/, '');
export const USERS = parseInt(__ENV.PERF_USERS || '100', 10);
const ID = (__ENV.PERF_ID_URL || 'http://127.0.0.1:8092').replace(/\/$/, '');

export function userName(i) {
  return 'perf' + String(i).padStart(3, '0');
}

/** A BlueID access token of the perf person, then who they are in BlueDrive (the first call also creates them, as a first sign-in does). */
export function login(username, tags) {
  const t = http.post(`${ID}/perf/token?username=${encodeURIComponent(username)}`, null, { tags: { name: 'BlueID token', kind: 'auth' } });
  if (t.status !== 200) return { status: t.status, body: t.body };
  const token = t.json().access_token;
  const me = http.get(`${BASE}/api/v1/auth/me`, {
    headers: { Authorization: `Bearer ${token}` }, tags: Object.assign({ name: 'GET /auth/me', kind: 'auth' }, tags || {}),
  });
  if (me.status !== 200) return { status: me.status, body: me.body };
  const b = me.json();
  return { status: 200, username, token, expires: Date.now() + t.json().expires_in * 1000, userId: b.id, personalWs: b.personalWorkspaceId };
}

/** Every perf user's first call once (setup). */
export function loginAll(count) {
  const sessions = [];
  for (let i = 1; i <= (count || USERS); i++) {
    const s = login(userName(i));
    if (s.status !== 200) fail(`Đăng nhập ${userName(i)} lỗi ${s.status}: ${s.body}`);
    sessions.push(s);
  }
  return sessions;
}

// Per-VU session: VU n uses user n (mod count); a new BlueID token two minutes before the current one expires.
let mine = null;
export function session(data) {
  const vu = exec.vu.idInTest - 1;
  if (!mine) mine = Object.assign({}, data.sessions[vu % data.sessions.length]);
  if (mine.expires - Date.now() < 120000) {
    const s = login(mine.username);
    if (check(s, { 'token 200': (x) => x.status === 200 })) mine = s;
  }
  return mine;
}

export function params(s, name, kind, extra) {
  return Object.assign({ headers: { Authorization: `Bearer ${s.token}`, 'Content-Type': 'application/json' }, tags: { name, kind } }, extra || {});
}

export function get(s, path, name, kind) {
  return http.get(`${BASE}${path}`, params(s, name, kind || 'read'));
}

export function post(s, path, body, name, kind) {
  return http.post(`${BASE}${path}`, body === null ? null : JSON.stringify(body), params(s, name, kind || 'write'));
}

export function put(s, path, body, name, kind) {
  return http.put(`${BASE}${path}`, JSON.stringify(body), params(s, name, kind || 'write'));
}

export function ok(res, label) {
  return check(res, { [label]: (r) => r.status >= 200 && r.status < 300 });
}

export function pick(arr) {
  return arr[Math.floor(Math.random() * arr.length)];
}

export const SEARCH_TERMS = ['dan so', 'già hóa', 'ke hoach truyen thong', 'áp phích', 'video phong su', 'bao cao tong ket', 'Nghệ An', 'tap huan',
  'infographic', 'sàng lọc sơ sinh', 'tu van tien hon nhan', 'chat luong dan so', 'Cà Mau', 'bản tin'];

/** Thresholds of the HSMT non-functional requirements: p95 < 2 s, no request over 10 s, < 1 % errors. */
export const HSMT_THRESHOLDS = {
  'http_req_duration{kind:read}': ['p(95)<2000', 'max<10000'],
  'http_req_duration{kind:write}': ['p(95)<2000', 'max<10000'],
  http_req_failed: ['rate<0.01'],
  checks: ['rate>0.99'],
};

export function summaryTo(name) {
  return function (data) {
    const out = {};
    out[`tests/load/results/${name}.json`] = JSON.stringify(data, null, 1);
    out.stdout = textSummary(data);
    return out;
  };
}

function textSummary(data) {
  const m = data.metrics;
  const line = (k) => {
    const v = m[k] && m[k].values;
    if (!v) return '';
    switch (m[k].type) {
      case 'trend': {
        const u = m[k].contains === 'time' ? ' ms' : '';
        const f = (x) => (m[k].contains === 'time' ? (x || 0).toFixed(0) : (x || 0).toFixed(1));
        return `${k}: avg ${f(v.avg)}${u}, med ${f(v.med)}${u}, p95 ${f(v['p(95)'])}${u}, p99 ${f(v['p(99)'])}${u}, max ${f(v.max)}${u}\n`;
      }
      case 'rate': return `${k}: ${(v.rate * 100).toFixed(2)} %\n`;
      case 'counter': return `${k}: ${v.count} (${v.rate.toFixed(2)}/s)\n`;
      case 'gauge': return `${k}: ${v.value} (min ${v.min}, max ${v.max})\n`;
      default: return '';
    }
  };
  let s = '\n';
  for (const k of Object.keys(m).sort()) s += line(k);
  const failed = Object.entries(data.metrics).filter(([, v]) => v.thresholds && Object.values(v.thresholds).some((t) => !t.ok)).map(([k]) => k);
  s += failed.length ? `\nKHÔNG ĐẠT ngưỡng: ${failed.join(', ')}\n` : '\nĐạt tất cả ngưỡng.\n';
  return s;
}

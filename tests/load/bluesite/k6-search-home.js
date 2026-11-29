// BlueSite Phase 12 (spec 8): unified search p95 < 1 s, site home (cached) p95 < 200 ms, under concurrent users.
// Run (no local install): docker run --rm -i --network host -e BASE_URL=http://host.docker.internal:5299 -e BD_USERNAME=admin -e BD_PASSWORD=... \
//   -e SITE_ALIAS=... -e VUS=50 grafana/k6 run - < tests/load/bluesite/k6-search-home.js
import http from 'k6/http'
import { check, sleep } from 'k6'

const BASE = (__ENV.BASE_URL || 'http://localhost:5299').replace(/\/$/, '')
const VUS = Number(__ENV.VUS || 50)

export const options = {
  scenarios: {
    search: { executor: 'constant-vus', vus: Math.ceil(VUS / 2), duration: __ENV.DURATION || '60s', exec: 'search' },
    home: { executor: 'constant-vus', vus: Math.floor(VUS / 2), duration: __ENV.DURATION || '60s', exec: 'home' },
  },
  thresholds: {
    'http_req_duration{scenario:search}': ['p(95)<1000'],
    'http_req_duration{scenario:home}': ['p(95)<200'],
    http_req_failed: ['rate<0.01'],
  },
}

// Words of the seeded data (lists-1m-seed.sql titles "Item n", statuses) and Vietnamese words without accents.
const TERMS = ['item 42', 'active', 'item 7', 'closed', 'bao cao', 'ke hoach', 'item 123', 'pending', 'item 99', 'dan so']

export function setup() {
  const r = http.post(`${BASE}/api/v1/auth/login`, JSON.stringify({ username: __ENV.BD_USERNAME, password: __ENV.BD_PASSWORD }), {
    headers: { 'Content-Type': 'application/json' },
  })
  check(r, { 'login ok': (x) => x.status === 200 })
  return { token: r.json('accessToken') }
}

export function search(data) {
  const q = TERMS[Math.floor(Math.random() * TERMS.length)]
  const r = http.post(`${BASE}/api/v1/search/all`, JSON.stringify({ q, vertical: 'all', pageSize: 20 }), {
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${data.token}` },
    tags: { name: 'search' },
  })
  check(r, { 'search 200': (x) => x.status === 200 })
  sleep(1)
}

export function home(data) {
  const headers = { Authorization: `Bearer ${data.token}` }
  const r = http.get(`${BASE}/api/v1/sites/by-alias/${__ENV.SITE_ALIAS}`, { headers, tags: { name: 'site' } })
  check(r, { 'site 200': (x) => x.status === 200 })
  const site = r.json('site')
  if (site && site.homePageId) {
    const p = http.get(`${BASE}/api/v1/pages/${site.homePageId}`, { headers, tags: { name: 'home page' } })
    check(p, { 'home 200': (x) => x.status === 200 })
  }
  sleep(1)
}

// BlueSite Phase 12 (spec 8): unified search p95 < 1 s, site home (cached) p95 < 200 ms, under concurrent users.
// Run on the load-test stack (sign-in through its test BlueID, deploy/docker-compose.perf.yml), no local install:
//   docker run --rm -i --network host -e BASE_URL=http://localhost:8091 -e PERF_ID_URL=http://127.0.0.1:8092 \
//   -e SITE_ALIAS=... -e VUS=500 -e THINK=5 -e SEARCH_SHARE=0.3 [-e USERS=300] grafana/k6 run - < tests/load/bluesite/k6-search-home.js
import http from 'k6/http'
import { check, sleep } from 'k6'

const BASE = (__ENV.BASE_URL || 'http://localhost:5299').replace(/\/$/, '')
const VUS = Number(__ENV.VUS || 50)
// Seconds a user waits between two actions (reading a page, typing the next query). 1 s is a stress test; people at work act every few seconds.
const THINK = Number(__ENV.THINK || 1)
// Share of the users who search (the others open site home pages).
const SEARCH_SHARE = Number(__ENV.SEARCH_SHARE || 0.5)

export const options = {
  setupTimeout: '10m',
  scenarios: {
    search: { executor: 'constant-vus', vus: Math.round(VUS * SEARCH_SHARE), duration: __ENV.DURATION || '60s', exec: 'search' },
    home: { executor: 'constant-vus', vus: VUS - Math.round(VUS * SEARCH_SHARE), duration: __ENV.DURATION || '60s', exec: 'home' },
  },
  thresholds: {
    'http_req_duration{scenario:search}': ['p(95)<1000'],
    'http_req_duration{scenario:home}': ['p(95)<200'],
    http_req_failed: ['rate<0.01'],
  },
}

// Words of the seeded data (lists-1m-seed.sql titles "Item n", statuses) and Vietnamese words without accents.
const TERMS = ['item 42', 'active', 'item 7', 'closed', 'bao cao', 'ke hoach', 'item 123', 'pending', 'item 99', 'dan so']

// One person per virtual user (perf001…perfUSERS of the test BlueID): each has their own permissions, caches and "recent" rows, as
// people do. Without USERS every virtual user is perf001 (row locks on its rows skew the numbers).
const USERS = Number(__ENV.USERS || 0)

const ID = (__ENV.PERF_ID_URL || 'http://127.0.0.1:8092').replace(/\/$/, '')

/** A BlueID access token of the perf person (as BlueID issues it after sign-in), then BlueDrive's first call with it. */
function login(username) {
  const t = http.post(`${ID}/perf/token?username=${encodeURIComponent(username)}`, null, { tags: { name: 'BlueID token' } })
  if (!check(t, { 'token ok': (x) => x.status === 200 })) return null
  const token = t.json('access_token')
  const me = http.get(`${BASE}/api/v1/auth/me`, { headers: { Authorization: `Bearer ${token}` }, tags: { name: 'login' } })
  check(me, { 'login ok': (x) => x.status === 200 })
  return me.status === 200 ? token : null
}

export function setup() {
  if (USERS === 0) return { tokens: [login('perf001')] }
  const tokens = []
  for (let i = 1; i <= USERS; i++) tokens.push(login(`perf${String(i).padStart(3, '0')}`))
  return { tokens: tokens.filter(Boolean) }
}

const tokenOf = (data) => data.tokens[(__VU - 1) % data.tokens.length]

export function search(data) {
  const q = TERMS[Math.floor(Math.random() * TERMS.length)]
  const r = http.post(`${BASE}/api/v1/search/all`, JSON.stringify({ q, vertical: 'all', pageSize: 20 }), {
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${tokenOf(data)}` },
    tags: { name: 'search' },
  })
  check(r, { 'search 200': (x) => x.status === 200 })
  sleep(THINK * (0.5 + Math.random()))
}

export function home(data) {
  const headers = { Authorization: `Bearer ${tokenOf(data)}` }
  const r = http.get(`${BASE}/api/v1/sites/by-alias/${__ENV.SITE_ALIAS}`, { headers, tags: { name: 'site' } })
  check(r, { 'site 200': (x) => x.status === 200 })
  const site = r.json('site')
  if (site && site.homePageId) {
    const p = http.get(`${BASE}/api/v1/pages/${site.homePageId}`, { headers, tags: { name: 'home page' } })
    check(p, { 'home 200': (x) => x.status === 200 })
  }
  sleep(THINK * (0.5 + Math.random()))
}

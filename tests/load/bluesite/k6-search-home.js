// BlueSite Phase 12 (spec 8): unified search p95 < 1 s, site home (cached) p95 < 200 ms, under concurrent users.
// Run (no local install): docker run --rm -i --network host -e BASE_URL=http://host.docker.internal:5299 -e BD_USERNAME=admin -e BD_PASSWORD=... \
//   -e SITE_ALIAS=... -e VUS=500 -e THINK=5 -e SEARCH_SHARE=0.3 [-e USERS_PREFIX=lt -e USERS=500 -e USERS_PASSWORD=...] \
//   grafana/k6 run - < tests/load/bluesite/k6-search-home.js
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

// One account per virtual user (USERS_PREFIX + 001…USERS, password USERS_PASSWORD): each has its own permissions, caches and "recent"
// rows, as people do. Without USERS_PREFIX every virtual user shares the BD_USERNAME account (row locks on its rows skew the numbers).
const USERS = Number(__ENV.USERS || 0)

function login(username, password) {
  const r = http.post(`${BASE}/api/v1/auth/login`, JSON.stringify({ username, password }), { headers: { 'Content-Type': 'application/json' }, tags: { name: 'login' } })
  check(r, { 'login ok': (x) => x.status === 200 })
  return r.status === 200 ? r.json('accessToken') : null
}

export function setup() {
  if (!__ENV.USERS_PREFIX || USERS === 0) return { tokens: [login(__ENV.BD_USERNAME, __ENV.BD_PASSWORD)] }
  const tokens = []
  for (let i = 1; i <= USERS; i++) tokens.push(login(`${__ENV.USERS_PREFIX}${String(i).padStart(3, '0')}`, __ENV.USERS_PASSWORD))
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

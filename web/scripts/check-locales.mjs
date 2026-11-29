// The English and Vietnamese files of each feature have exactly the same keys (BlueSite: spec 11 "phép thử đủ khoá ở cả hai").
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const dir = join(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'locales')
const keys = (obj, prefix = '') =>
  Object.entries(obj).flatMap(([k, v]) => (typeof v === 'object' && v !== null ? keys(v, `${prefix}${k}.`) : [`${prefix}${k}`]))
let failed = false
for (const pair of [['en.sites.json', 'vi.sites.json']]) {
  const [a, b] = pair.map((f) => new Set(keys(JSON.parse(readFileSync(join(dir, f), 'utf8')))))
  const onlyA = [...a].filter((k) => !b.has(k))
  const onlyB = [...b].filter((k) => !a.has(k))
  if (onlyA.length || onlyB.length) {
    failed = true
    console.error(`${pair[0]} / ${pair[1]} differ:`, { [`only in ${pair[0]}`]: onlyA, [`only in ${pair[1]}`]: onlyB })
  }
}
if (failed) process.exit(1)
console.log('locales OK')

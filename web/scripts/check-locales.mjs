// The English and Vietnamese files of each feature have exactly the same keys (BlueSite: spec 11 "phép thử đủ khoá ở cả hai"),
// and every key written literally in the code exists (a missing one shows the key itself on screen, e.g. "pages.pane.url").
import { readFileSync, readdirSync, statSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const dir = join(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'locales')
const keys = (obj, prefix = '') =>
  Object.entries(obj).flatMap(([k, v]) => (typeof v === 'object' && v !== null ? keys(v, `${prefix}${k}.`) : [`${prefix}${k}`]))
let failed = false
for (const pair of [['en.json', 'vi.json'], ['en.collab.json', 'vi.collab.json'], ['en.ops.json', 'vi.ops.json'], ['en.sites.json', 'vi.sites.json']]) {
  const [a, b] = pair.map((f) => new Set(keys(JSON.parse(readFileSync(join(dir, f), 'utf8')))))
  const onlyA = [...a].filter((k) => !b.has(k))
  const onlyB = [...b].filter((k) => !a.has(k))
  if (onlyA.length || onlyB.length) {
    failed = true
    console.error(`${pair[0]} / ${pair[1]} differ:`, { [`only in ${pair[0]}`]: onlyA, [`only in ${pair[1]}`]: onlyB })
  }
}

// Literal keys in the code: t('a.b'), and the label/title/description/placeholder fields of tables such as the web part registry.
const known = new Set(readdirSync(dir).filter((f) => f.startsWith('en') && f.endsWith('.json'))
  .flatMap((f) => keys(JSON.parse(readFileSync(join(dir, f), 'utf8')))).map((k) => k.replace(/_(zero|one|few|many|other)$/, '')))
const src = join(dir, '..')
const files = (d) => readdirSync(d).flatMap((n) => {
  const p = join(d, n)
  return statSync(p).isDirectory() ? files(p) : /\.tsx?$/.test(n) ? [p] : []
})
const literal = /(?:\bt\(|label:\s*|title:\s*|description:\s*|placeholder:\s*)['"]([a-zA-Z]\w*(?:\.\w+)+)['"]/g
/** Labels quoted in the help articles: [[a.b]]. */
const quoted = /\[\[([a-zA-Z]\w*(?:\.\w+)+)\]\]/g
const missing = new Map()
for (const file of files(src)) {
  const code = readFileSync(file, 'utf8')
  for (const m of [...code.matchAll(literal), ...code.matchAll(quoted)]) {
    if (!known.has(m[1])) missing.set(m[1], file.slice(src.length + 1))
  }
}
if (missing.size) {
  failed = true
  console.error('keys used in the code but missing from the English files:', Object.fromEntries(missing))
}
if (failed) process.exit(1)
console.log('locales OK')

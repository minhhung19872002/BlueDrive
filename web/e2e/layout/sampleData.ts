import { join } from 'node:path'
import ts from 'typescript'

/**
 * Sample answers for every GET the web code makes, built from the TypeScript type it expects: `api.get<T>('/path')` in src
 * gives the path and T, and T is filled field by field (long names and titles, big numbers, dates, nested rows) so screens
 * render with content as wide as real data, not empty states.
 */

const WEB = join(import.meta.dirname, '..', '..')
const LONG_TEXT = 'Quarterly budget review for the provincial population data centre — final revised version'
const PERSON = 'Nguyễn Thị Phương Thảo (Phòng Kế hoạch – Tài chính)'
const NOW = '2026-12-14T03:00:00Z'

export interface SampleEndpoint {
  pattern: RegExp
  body: unknown
  /** GET, or POST for the read-only queries sent as POST (`…/query`: list items, searches with a body). */
  method: 'GET' | 'POST'
}

let counter = 0
const uuid = () => `00000000-0000-4000-8000-${String(++counter).padStart(12, '0')}`

function stringFor(name: string): string {
  const n = name.toLowerCase()
  if (/(^|[a-z])id$/i.test(name) || n === 'id' || n.endsWith('ids')) return uuid()
  if (/(at|date|time|until|since|expires|from|to)$/i.test(name) || n.startsWith('date')) return NOW
  if (n.includes('email')) return 'phuongthao.nguyen@population-data-centre.example.org'
  if (/logo|image|thumbnail|avatar|banner|photo|picture/.test(n)) return '/logo.svg'
  if (n.includes('url') || n.includes('href') || n.includes('link')) return '/'
  if (n.includes('color') || n.includes('colour')) return '#0b5394'
  if (n.includes('icon') || n.includes('emoji')) return '📁'
  if (n === 'extension' || n === 'ext') return 'docx'
  if (n.includes('mime') || n.includes('contenttype')) return 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
  if (n.includes('alias') || n.includes('slug') || n.includes('key') || n.includes('code') || n === 'lang' || n === 'language') return 'intranet'
  if (n.includes('by') || n.includes('owner') || n.includes('person') || n.includes('user') || n.includes('author') || n.includes('fullname'))
    return PERSON
  if (n.includes('size') || n.includes('version')) return '1.0'
  return LONG_TEXT
}

function numberFor(name: string): number {
  const n = name.toLowerCase()
  if (n.includes('bytes') || n === 'size' || n.endsWith('size')) return 7_345_678_901
  if (n.includes('percent') || n.includes('ratio')) return 73
  if (n === 'page') return 1
  if (n === 'pagesize') return 50
  if (n.includes('level')) return 3
  return 128
}

const FALSE_FLAGS = /^(is|has)?(guest|disabled|deleted|locked|readonly|archived|revoked|hidden|expired|blocked|suspended|inherited|empty|error|failed|loading|personal)/i

function sample(checker: ts.TypeChecker, type: ts.Type, name: string, depth: number, at: ts.Node): unknown {
  // Deep (recursive) types end in empty lists, not nulls the screens would trip on.
  if (depth > 5) return checker.isArrayType(type) ? [] : type.isUnion() || type.flags & ts.TypeFlags.Object ? {} : null
  const flags = type.flags
  if (flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown)) return {}
  if (type.isStringLiteral()) return type.value
  if (type.isNumberLiteral()) return type.value
  if (flags & ts.TypeFlags.BooleanLiteral) return (type as unknown as { intrinsicName: string }).intrinsicName === 'true'
  if (type.isUnion()) {
    const members = type.types.filter((t) => !(t.flags & (ts.TypeFlags.Undefined | ts.TypeFlags.Null)))
    if (members.length === 0) return null
    if (members.every((t) => t.flags & ts.TypeFlags.BooleanLiteral)) return !FALSE_FLAGS.test(name)
    return sample(checker, members[0], name, depth, at)
  }
  if (flags & ts.TypeFlags.String) return stringFor(name)
  if (flags & ts.TypeFlags.Number) return numberFor(name)
  if (flags & ts.TypeFlags.Boolean) return !FALSE_FLAGS.test(name)
  if (flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined | ts.TypeFlags.Void)) return null
  if (checker.isTupleType(type)) return checker.getTypeArguments(type as ts.TypeReference).map((t, i) => sample(checker, t, `${name}${i}`, depth + 1, at))
  if (checker.isArrayType(type)) {
    const element = checker.getTypeArguments(type as ts.TypeReference)[0]
    const count = depth > 3 ? 0 : name === 'items' || depth === 0 ? 6 : 3
    return Array.from({ length: count }, () => sample(checker, element, name.replace(/s$/, ''), depth + 1, at))
  }
  const symbolName = type.getSymbol()?.getName()
  if (symbolName === 'Blob' || symbolName === 'ArrayBuffer') return {}
  if (symbolName === 'Date') return NOW
  const out: Record<string, unknown> = {}
  const index = checker.getIndexInfosOfType(type)[0]
  if (index) out.sample = sample(checker, index.type, 'value', depth + 1, at)
  for (const prop of checker.getPropertiesOfType(type)) {
    const propType = checker.getTypeOfSymbolAtLocation(prop, at)
    if (propType.getCallSignatures().length > 0) continue
    out[prop.getName()] = sample(checker, propType, prop.getName(), depth + 1, at)
  }
  return out
}

function pathPattern(arg: ts.Expression): RegExp | null {
  const escape = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  let source: string
  if (ts.isStringLiteral(arg) || ts.isNoSubstitutionTemplateLiteral(arg)) source = escape(arg.text)
  else if (ts.isTemplateExpression(arg)) source = escape(arg.head.text) + arg.templateSpans.map((s) => '[^/]+' + escape(s.literal.text)).join('')
  else return null
  return new RegExp(`^/api/v1${source.split('\\?')[0]}$`)
}

export function buildSamples(): SampleEndpoint[] {
  const config = ts.getParsedCommandLineOfConfigFile(join(WEB, 'tsconfig.app.json'), {}, { ...ts.sys, onUnRecoverableConfigFileDiagnostic: () => {} })
  if (!config) throw new Error('tsconfig.app.json could not be read')
  const program = ts.createProgram({ rootNames: config.fileNames, options: { ...config.options, noEmit: true } })
  const checker = program.getTypeChecker()
  const endpoints: SampleEndpoint[] = []
  for (const file of program.getSourceFiles()) {
    if (file.isDeclarationFile || !file.fileName.includes('/src/')) continue
    const visit = (node: ts.Node) => {
      if (
        ts.isCallExpression(node) &&
        ts.isPropertyAccessExpression(node.expression) &&
        (node.expression.name.text === 'get' || node.expression.name.text === 'post') &&
        ts.isIdentifier(node.expression.expression) &&
        node.expression.expression.text === 'api' &&
        node.arguments.length > 0
      ) {
        const method = node.expression.name.text === 'get' ? 'GET' : 'POST'
        const pattern = pathPattern(node.arguments[0])
        const typeArg = node.typeArguments?.[0]
        if (pattern && (method === 'GET' || /query\$$/.test(pattern.source))) {
          const body = typeArg ? sample(checker, checker.getTypeFromTypeNode(typeArg), 'root', 0, node) : {}
          endpoints.push({ pattern, body, method })
        }
      }
      ts.forEachChild(node, visit)
    }
    visit(file)
  }
  // Most specific first: a literal path beats one with holes.
  const literal = (p: RegExp) => p.source.replace(/\[\^\/\]\+/g, '').length
  return endpoints.sort((a, b) => literal(b.pattern) - literal(a.pattern))
}

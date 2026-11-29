import { useState } from 'react'
import { Select, Spin, Tree, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import type { DataNode } from 'antd/es/tree'
import { branch, getTermSet, searchTerms, termLabel, type Term } from '@/api/taxonomy'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'

function toTree(terms: Term[], parent: string | null, lang: string): DataNode[] {
  return terms
    .filter((t) => (t.parentId ?? null) === parent && !t.isDeprecated)
    .map((t) => ({ key: t.id, title: termLabel(t, lang), children: toTree(terms, t.id, lang) }))
}

/**
 * Metadata navigation (spec 6.6): the term tree of a term/catalog column; choosing a term selects it with every term below it.
 * Used beside list views and document libraries.
 */
export default function MetadataTree({ setId, title, onSelect }: { setId: string; title: string; onSelect: (termIds: string[] | null) => void }) {
  const { t, i18n } = useTranslation()
  const set = useQuery({ queryKey: ['term-sets', setId], queryFn: () => getTermSet(setId) })
  const [selected, setSelected] = useState<string | null>(null)
  if (set.isLoading) return <Spin size="small" />
  if (!set.data) return null
  const terms = set.data.terms
  return (
    <nav className="bs-metadata-nav" aria-label={title}>
      <Typography.Text strong>{title}</Typography.Text>
      <Tree
        blockNode
        defaultExpandAll
        selectedKeys={selected ? [selected] : []}
        treeData={[{ key: '__all', title: t('taxonomy.all') }, ...toTree(terms, null, i18n.language)]}
        onSelect={(keys) => {
          const k = keys[0] as string | undefined
          if (!k || k === '__all') {
            setSelected(null)
            onSelect(null)
          } else {
            setSelected(k)
            onSelect(branch(terms, k))
          }
        }}
      />
    </nav>
  )
}

/** Picks terms of a set (labels in the reader's language, synonyms found, deprecated terms not offered). */
export function TermPicker({ setId, value, onChange, multiple, label }: { setId: string; value: string | string[] | null; onChange: (v: unknown) => void; multiple: boolean; label: string }) {
  const { t, i18n } = useTranslation()
  const [q, setQ] = useState('')
  const term = useDebouncedValue(q)
  const found = useQuery({ queryKey: ['term-search', setId, term, i18n.language], queryFn: () => searchTerms(setId, term, i18n.language) })
  const all = useQuery({ queryKey: ['term-sets', setId], queryFn: () => getTermSet(setId) })
  const ids = Array.isArray(value) ? value : value ? [value] : []
  const options = new Map<string, string>()
  ids.forEach((id) => {
    const known = all.data?.terms.find((x) => x.id === id)
    options.set(id, known ? termLabel(known, i18n.language) : id)
  })
  ;(found.data ?? []).forEach((m) => options.set(m.id, m.path))
  return (
    <Select
      mode={multiple ? 'multiple' : undefined}
      allowClear
      showSearch
      filterOption={false}
      onSearch={setQ}
      value={multiple ? ids : ids[0]}
      onChange={(v) => onChange(v ?? null)}
      placeholder={t('taxonomy.searchTerm')}
      options={[...options].map(([v, l]) => ({ value: v, label: l }))}
      style={{ width: '100%' }}
      aria-label={label}
    />
  )
}

import { useState } from 'react'
import { Select } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { suggestKeywords } from '@/api/catalogs'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'

interface KeywordInputProps {
  value: string[]
  onChange: (value: string[] | null) => void
  label: string
  size?: 'small' | 'middle'
  autoFocus?: boolean
}

/** Tags of a list item or a file: any word, with the organisation's keywords offered while typing (SP-242). */
export default function KeywordInput({ value, onChange, label, size, autoFocus }: KeywordInputProps) {
  const [q, setQ] = useState('')
  const term = useDebouncedValue(q.trim())
  const found = useQuery({ queryKey: ['keywords', term], queryFn: () => suggestKeywords(term), staleTime: 30_000 })
  return (
    <Select
      mode="tags"
      size={size}
      autoFocus={autoFocus}
      aria-label={label}
      style={{ width: '100%' }}
      showSearch={{ filterOption: false, onSearch: setQ }}
      value={value}
      onChange={(v: string[]) => {
        setQ('')
        onChange(v.length ? v : null)
      }}
      options={(found.data ?? []).map((k) => ({ value: k, label: k }))}
    />
  )
}

import { useState } from 'react'
import { Select } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { lookupUsers } from '@/api/users'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'

/** One user (the manager in the directory), searched on the server. */
export default function ManagerPicker({ value, onChange, exclude }: { value: string | null; onChange: (v: string | null) => void; exclude?: string }) {
  const { t } = useTranslation()
  const [q, setQ] = useState('')
  const term = useDebouncedValue(q)
  const found = useQuery({ queryKey: ['users', 'lookup', term], queryFn: () => lookupUsers(term, 20) })
  const options = (found.data ?? []).filter((u) => u.id !== exclude).map((u) => ({ value: u.id, label: `${u.fullName} (${u.username})` }))
  if (value && !options.some((o) => o.value === value)) options.unshift({ value, label: t('news.currentManager') })
  return (
    <Select allowClear showSearch filterOption={false} onSearch={setQ} value={value ?? undefined} onChange={(v) => onChange(v ?? null)} options={options}
      placeholder={t('news.noManager')} aria-label={t('news.manager')} />
  )
}

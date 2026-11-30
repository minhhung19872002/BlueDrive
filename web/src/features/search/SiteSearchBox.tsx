import { useState } from 'react'
import { AutoComplete, Button, Input } from 'antd'
import { SearchOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { searchSuggest } from '@/api/unifiedSearch'

interface Props {
  /** The site the box sits on: its results default to that site (spec 6.8 scope). */
  siteId?: string
  className?: string
  initial?: string
}

/** BlueSite search box with suggestions while typing; Enter opens the results page. */
export default function SiteSearchBox({ siteId, className, initial }: Props) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [text, setText] = useState(initial ?? '')
  const term = text.trim()
  const suggestions = useQuery({ queryKey: ['search-suggest', term], queryFn: () => searchSuggest(term), enabled: term.length >= 2, staleTime: 30_000 })
  const go = (q: string) => {
    if (!q.trim()) return
    const params = new URLSearchParams({ q: q.trim() })
    if (siteId) {
      params.set('scope', 'site')
      params.set('siteId', siteId)
    }
    navigate(`/sites/search?${params.toString()}`)
  }
  const open = (url: string) => {
    if (/^https?:/.test(url)) window.open(url, '_blank', 'noopener')
    else navigate(url)
  }
  return (
    <AutoComplete
      className={className}
      value={text}
      onChange={setText}
      popupMatchSelectWidth={360}
      options={(term.length >= 2 ? (suggestions.data ?? []) : []).map((s) => ({
        value: `${s.kind}:${s.id}`,
        label: (
          <span>
            <span className="bs-search-kind">{t(`siteSearch.kinds.${s.kind}`)}</span> {s.title}
          </span>
        ),
        url: s.url,
      }))}
      onSelect={(_, option) => {
        setText('')
        open((option as { url: string }).url)
      }}
    >
      <Input.Search placeholder={siteId ? t('siteSearch.placeholderSite') : t('siteSearch.placeholder')} aria-label={t('siteSearch.title')} allowClear onSearch={go}
        enterButton={<Button icon={<SearchOutlined aria-hidden />} aria-label={t('siteSearch.title')} />} />
    </AutoComplete>
  )
}

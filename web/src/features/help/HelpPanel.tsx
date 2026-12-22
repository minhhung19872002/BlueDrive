import { useMemo, useState } from 'react'
import { Button, Drawer, Empty, Flex, Input, Space, Typography } from 'antd'
import { ArrowLeftOutlined, CustomerServiceOutlined, MessageOutlined, RightOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { useLocation, useNavigate } from 'react-router-dom'
import { normalizeText } from '@/utils/tree'
import { HELP_ARTICLES, type HelpArticle } from './articles'
import './help.css'

const LABEL = /\[\[([\w.]+)\]\]/g

interface Props {
  /** Articles about sites and lists are for people with the BlueSite licence. */
  sites: boolean
  onClose: () => void
  onFeedback: () => void
}

/** OneDrive's "?" panel (OD-019): short articles, the ones about the open screen first, a search, then support and feedback. */
export default function HelpPanel({ sites, onClose, onFeedback }: Props) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const [query, setQuery] = useState('')
  const [openId, setOpenId] = useState<string>()
  const lang = i18n.language.startsWith('vi') ? 'vi' : 'en'

  const plain = (line: string) => line.replace(LABEL, (_, key: string) => t(key))
  const articles = useMemo(() => HELP_ARTICLES.filter((a) => sites || !a.sites), [sites])
  const here = (a: HelpArticle) => a.screens.some((s) => (s === '/' ? pathname === '/' : pathname === s.replace(/\/$/, '') || pathname.startsWith(s.endsWith('/') ? s : `${s}/`)))
  const words = normalizeText(query).split(/\s+/).filter(Boolean)
  const found = articles.filter((a) => {
    const text = normalizeText([a[lang].title, ...a[lang].lines.map(plain)].join(' '))
    return words.every((w) => text.includes(w))
  })
  const groups =
    words.length > 0
      ? [{ key: 'found', title: t('help.results'), items: found }]
      : [
          { key: 'here', title: t('help.here'), items: articles.filter(here) },
          { key: 'all', title: t('help.all'), items: articles.filter((a) => !here(a)) },
        ].filter((g) => g.items.length > 0)
  const article = articles.find((a) => a.id === openId)

  const go = (path: string) => {
    onClose()
    navigate(path)
  }

  return (
    <Drawer
      open
      size={400}
      title={t('help.title')}
      onClose={onClose}
      footer={
        <Space wrap>
          <Button icon={<CustomerServiceOutlined />} onClick={() => go('/support')}>
            {t('help.contact')}
          </Button>
          <Button
            icon={<MessageOutlined />}
            onClick={() => {
              onClose()
              onFeedback()
            }}
          >
            {t('feedback.menu')}
          </Button>
        </Space>
      }
    >
      {article ? (
        <Flex vertical gap={12}>
          <div>
            <Button type="link" autoFocus icon={<ArrowLeftOutlined />} style={{ padding: 0 }} onClick={() => setOpenId(undefined)}>
              {t('help.back')}
            </Button>
          </div>
          <Typography.Title level={5} style={{ margin: 0 }}>
            {article[lang].title}
          </Typography.Title>
          {article[lang].lines.map((line) => (
            <Typography.Paragraph key={line} style={{ margin: 0 }}>
              {/* split() with a group: every second part is a label's key. */}
              {line.split(LABEL).map((part, i) => (i % 2 ? <strong key={i}>{t(part)}</strong> : part))}
            </Typography.Paragraph>
          ))}
          {article.open && article.open !== pathname && (
            <div>
              <Button type="primary" onClick={() => go(article.open!)}>
                {t('help.takeMe')}
              </Button>
            </div>
          )}
        </Flex>
      ) : (
        <Flex vertical gap={16}>
          <Input.Search allowClear value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t('help.search')} aria-label={t('help.search')} />
          {groups.map((g) => (
            <section key={g.key} aria-label={g.title}>
              <Typography.Text type="secondary">{g.title}</Typography.Text>
              {g.items.length === 0 ? (
                <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('help.none')} />
              ) : (
                <ul className="bd-help-list">
                  {g.items.map((a) => (
                    <li key={a.id}>
                      <button type="button" className="bd-help-item" onClick={() => setOpenId(a.id)}>
                        <span>{a[lang].title}</span>
                        <RightOutlined aria-hidden />
                      </button>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          ))}
        </Flex>
      )}
    </Drawer>
  )
}

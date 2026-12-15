import { useEffect, useRef, useState } from 'react'
import { Button, Flex, Modal, Segmented, Tooltip, Typography } from 'antd'
import { PauseOutlined, SoundOutlined, StopOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { ReaderBlock as Block } from './readableBlocks'

type Size = 's' | 'm' | 'l' | 'xl'
type Look = 'light' | 'sepia' | 'dark'

const SIZES: Record<Size, number> = { s: 18, m: 22, l: 28, xl: 36 }
const LOOKS: Record<Look, { background: string; color: string }> = {
  light: { background: '#ffffff', color: '#1f1f1f' },
  sepia: { background: '#f6efdc', color: '#3b2f1e' },
  dark: { background: '#1b1b1f', color: '#ececec' },
}
const KEY = 'bs.reader'

function load(): { size: Size; look: Look; wide: boolean } {
  try {
    const v = JSON.parse(localStorage.getItem(KEY) ?? '{}') as { size?: Size; look?: Look; wide?: boolean }
    return { size: v.size && v.size in SIZES ? v.size : 'm', look: v.look && v.look in LOOKS ? v.look : 'light', wide: !!v.wide }
  } catch {
    return { size: 'm', look: 'light', wide: false }
  }
}

/**
 * SharePoint's Immersive Reader (SP-325): the page's text alone, larger, with chosen spacing and colours, read aloud paragraph by
 * paragraph with the browser's voice (the paragraph read is highlighted).
 */
export default function ImmersiveReader({ title, blocks, onClose }: { title: string; blocks: Block[]; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const [prefs, setPrefs] = useState(load)
  const [reading, setReading] = useState<number | null>(null)
  const [paused, setPaused] = useState(false)
  const refs = useRef<(HTMLElement | null)[]>([])
  const speech = typeof window !== 'undefined' && 'speechSynthesis' in window ? window.speechSynthesis : null
  const all: Block[] = [{ tag: 'h', text: title }, ...blocks]

  const save = (next: Partial<typeof prefs>) => {
    const v = { ...prefs, ...next }
    setPrefs(v)
    try {
      localStorage.setItem(KEY, JSON.stringify(v))
    } catch {
      // Private mode: the choice holds for this visit.
    }
  }

  const stop = () => {
    speech?.cancel()
    setReading(null)
    setPaused(false)
  }

  const readFrom = (index: number) => {
    if (!speech) return
    speech.cancel()
    const next = (i: number) => {
      if (i >= all.length) return stop()
      const u = new SpeechSynthesisUtterance(all[i].text)
      u.lang = i18n.language.startsWith('vi') ? 'vi-VN' : 'en-US'
      u.onend = () => next(i + 1)
      setReading(i)
      refs.current[i]?.scrollIntoView({ block: 'center', behavior: 'smooth' })
      speech.speak(u)
    }
    setPaused(false)
    next(index)
  }

  // Leaving the reader stops the voice.
  useEffect(() => () => speech?.cancel(), [speech])

  const look = LOOKS[prefs.look]
  return (
    <Modal
      open
      onCancel={() => {
        stop()
        onClose()
      }}
      footer={null}
      width="100%"
      centered
      title={t('pages.reader.title')}
      className="bs-reader-modal"
      styles={{ body: { padding: 0 } }}
      destroyOnHidden
    >
      <Flex wrap gap={12} align="center" className="bs-reader-tools">
        <Segmented<Size>
          aria-label={t('pages.reader.size')}
          value={prefs.size}
          onChange={(size) => save({ size })}
          options={(['s', 'm', 'l', 'xl'] as const).map((s) => ({ value: s, label: <span style={{ fontSize: 10 + (SIZES[s] - 18) / 2 }}>A</span> }))}
        />
        <Segmented<Look>
          aria-label={t('pages.reader.colours')}
          value={prefs.look}
          onChange={(l) => save({ look: l })}
          options={(['light', 'sepia', 'dark'] as const).map((l) => ({ value: l, label: t(`pages.reader.look.${l}`) }))}
        />
        <Segmented<'normal' | 'wide'>
          aria-label={t('pages.reader.spacing')}
          value={prefs.wide ? 'wide' : 'normal'}
          onChange={(v) => save({ wide: v === 'wide' })}
          options={[
            { value: 'normal', label: t('pages.reader.normal') },
            { value: 'wide', label: t('pages.reader.wide') },
          ]}
        />
        {speech && (
          <Flex gap={4}>
            {reading === null || paused ? (
              <Button
                type="primary"
                icon={<SoundOutlined />}
                onClick={() => {
                  if (paused) {
                    speech.resume()
                    setPaused(false)
                  } else readFrom(0)
                }}
              >
                {t('pages.reader.readAloud')}
              </Button>
            ) : (
              <Button
                icon={<PauseOutlined />}
                onClick={() => {
                  speech.pause()
                  setPaused(true)
                }}
              >
                {t('pages.reader.pause')}
              </Button>
            )}
            {reading !== null && (
              <Tooltip title={t('pages.reader.stop')}>
                <Button icon={<StopOutlined />} aria-label={t('pages.reader.stop')} onClick={stop} />
              </Tooltip>
            )}
          </Flex>
        )}
      </Flex>
      <div className="bs-reader" style={{ background: look.background, color: look.color }}>
        <article
          className="bs-reader-text"
          lang={i18n.language}
          style={{ fontSize: SIZES[prefs.size], lineHeight: prefs.wide ? 2.1 : 1.6, letterSpacing: prefs.wide ? '0.06em' : undefined, wordSpacing: prefs.wide ? '0.2em' : undefined }}
        >
          {all.map((b, i) => {
            const Tag = i === 0 ? 'h1' : b.tag === 'h' ? 'h2' : 'p'
            return (
              <Tag
                key={i}
                ref={(el: HTMLElement | null) => {
                  refs.current[i] = el
                }}
                className={reading === i ? 'bs-reader-current' : undefined}
                onClick={speech ? () => readFrom(i) : undefined}
                style={{ color: 'inherit', fontSize: i === 0 ? '1.5em' : b.tag === 'h' ? '1.2em' : undefined }}
              >
                {b.tag === 'li' ? `• ${b.text}` : b.text}
              </Tag>
            )
          })}
          {blocks.length === 0 && <Typography.Paragraph style={{ color: 'inherit' }}>{t('pages.reader.empty')}</Typography.Paragraph>}
        </article>
      </div>
    </Modal>
  )
}

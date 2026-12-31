import { useEffect, useState } from 'react'
import { App, Button, Input, Radio, Select, Typography } from 'antd'
import { CloseOutlined } from '@ant-design/icons'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { FEEDBACK_AREAS, type FeedbackArea } from '@/api/feedback'
import { answerNps, askNps } from '@/api/nps'
import { useNpsStore } from '@/stores/nps'

const CHECKED_KEY = 'bd.nps.checked'
/** Not on arrival: the person came to do something. */
const DELAY_MS = 60_000
const SCORES = Array.from({ length: 11 }, (_, n) => n)

function checkedToday(user: string): boolean {
  const key = `${user}:${new Date().toISOString().slice(0, 10)}`
  try {
    if (localStorage.getItem(CHECKED_KEY) === key) return true
    localStorage.setItem(CHECKED_KEY, key)
  } catch {
    // Without storage the server is asked at each visit; it alone decides.
  }
  return false
}

/** "Would you recommend BlueDrive?" (BlueAdmin contract 10.5): a card in the corner, seldom, that can be closed. */
export default function NpsSurvey({ userId }: { userId: string }) {
  const { open, setOpen } = useNpsStore()
  useEffect(() => {
    const timer = window.setInterval(() => {
      if (document.hidden) return
      window.clearInterval(timer)
      if (checkedToday(userId)) return
      askNps().then((ask) => ask && setOpen(true), () => undefined)
    }, DELAY_MS)
    return () => window.clearInterval(timer)
  }, [userId, setOpen])
  return open ? <Card onClose={() => setOpen(false)} /> : null
}

function Card({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [score, setScore] = useState<number>()
  const [area, setArea] = useState<FeedbackArea>()
  const [comment, setComment] = useState('')
  const send = useMutation({
    mutationFn: (value: number) => answerNps({ score: value, area: area ?? null, comment: comment.trim() || null }),
    onSuccess: () => {
      void message.success(t('nps.sent'))
      onClose()
    },
    onError: (e) => void message.error(getErrorMessage(e)),
  })
  return (
    <section className="bd-nps no-print" aria-label={t('nps.label')}>
      <div className="bd-nps-head">
        <Typography.Text strong>{t('nps.question')}</Typography.Text>
        <Button type="text" size="small" icon={<CloseOutlined />} aria-label={t('nps.close')} onClick={onClose} />
      </div>
      <Radio.Group className="bd-nps-scores" optionType="button" buttonStyle="solid" aria-label={t('nps.question')} value={score}
        onChange={(e) => setScore(e.target.value as number)} options={SCORES.map((n) => ({ value: n, label: n }))} />
      <div className="bd-nps-ends">
        <Typography.Text type="secondary">{t('nps.low')}</Typography.Text>
        <Typography.Text type="secondary">{t('nps.high')}</Typography.Text>
      </div>
      {score !== undefined && (
        <>
          <Select allowClear style={{ width: '100%' }} aria-label={t('nps.area')} placeholder={t('nps.area')} value={area} onChange={setArea}
            options={FEEDBACK_AREAS.map((a) => ({ value: a, label: t(`feedback.areas.${a}`) }))} />
          <Input.TextArea rows={3} maxLength={4000} aria-label={t('nps.comment')} placeholder={t('nps.comment')} value={comment}
            onChange={(e) => setComment(e.target.value)} />
          <Typography.Text type="secondary">{t('nps.anonymous')}</Typography.Text>
          <Button type="primary" loading={send.isPending} onClick={() => send.mutate(score)}>{t('nps.send')}</Button>
        </>
      )}
    </section>
  )
}

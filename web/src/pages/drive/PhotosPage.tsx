import { useMemo, useState } from 'react'
import { Button, Checkbox, Empty, Result, Select, Space, Spin, Typography, type MenuProps } from 'antd'
import { MoreOutlined, PlayCircleFilled, ReloadOutlined } from '@ant-design/icons'
import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { listPhotoMonths, listPhotos, photosOnThisDay, type Photo } from '@/api/drive'
import { getErrorMessage } from '@/api/errors'
import { qk } from '@/api/queryKeys'
import PageHeader from '@/components/PageHeader'
import { useDriveActions } from '@/features/drive/actions/useDriveActions'
import FitDropdown from '@/features/drive/components/FitDropdown'
import Thumbnail from '@/features/drive/components/Thumbnail'
import type { DriveItem } from '@/types/drive'
import { parseUtc } from '@/utils/format'

/** The date a photo stands under: the camera's clock as written, else the upload in the viewer's own zone. */
const dayOf = (p: Photo) => (p.takenAt ? dayjs(p.takenAt) : parseUtc(p.item.createdAt)).format('YYYY-MM-DD')

const duration = (seconds: number) => {
  const s = Math.round(seconds)
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}

/** "Photos" (OD-009): photos and videos of "My files" on a timeline, with those of this day in earlier years on top (OD-011). */
export default function PhotosPage() {
  const { t } = useTranslation()
  const [month, setMonth] = useState<string | null>(null)
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const today = dayjs().format('YYYY-MM-DD')
  const photos = useInfiniteQuery({
    queryKey: [...qk.photos, month],
    initialPageParam: null as string | null,
    queryFn: ({ pageParam }) => listPhotos(month, pageParam),
    getNextPageParam: (last) => last.nextCursor ?? undefined,
  })
  const months = useQuery({ queryKey: [...qk.photos, 'months'], queryFn: listPhotoMonths })
  const memories = useQuery({ queryKey: [...qk.photos, 'on-this-day', today], queryFn: () => photosOnThisDay(today) })

  const all = useMemo(() => photos.data?.pages.flatMap((p) => p.items) ?? [], [photos.data])
  const days = useMemo(() => {
    const byDay = new Map<string, Photo[]>()
    for (const p of all) byDay.set(dayOf(p), [...(byDay.get(dayOf(p)) ?? []), p])
    return [...byDay].sort(([a], [b]) => b.localeCompare(a))
  }, [all])
  const past = useMemo(() => {
    const byYear = new Map<number, Photo[]>()
    for (const p of memories.data ?? []) byYear.set(dayjs(p.takenAt).year(), [...(byYear.get(dayjs(p.takenAt).year()) ?? []), p])
    return [...byYear].sort(([a], [b]) => b - a)
  }, [memories.data])

  // The viewer's previous / next follow the order on the page.
  const siblings = useMemo(() => [...new Set([...past.flatMap(([, ps]) => ps), ...days.flatMap(([, ps]) => ps)].map((p) => p.item.id))], [past, days])
  const actions = useDriveActions({ siblingFileIds: siblings })
  const picked = all.filter((p) => selected.has(p.item.id)).map((p) => p.item)
  const menuOf = (items: DriveItem[]): MenuProps => ({
    items: actions.menuItems(items),
    onClick: ({ key, domEvent }) => {
      domEvent.stopPropagation()
      actions.run(key, items)
    },
  })

  const tile = (p: Photo, selectable: boolean) => {
    const { item } = p
    const isSelected = selectable && selected.has(item.id)
    return (
      <div key={item.id} role="listitem" className={`bd-tile bd-photo ${isSelected ? 'bd-tile-selected' : ''}`} title={item.name}>
        {selectable && (
          <Checkbox className="bd-tile-check" checked={isSelected} aria-label={item.name}
            onChange={(e) => {
              const next = new Set(selected)
              if (e.target.checked) next.add(item.id)
              else next.delete(item.id)
              setSelected(next)
            }}
          />
        )}
        <span className="bd-row-actions bd-tile-menu">
          <FitDropdown menu={menuOf([item])}>
            <Button type="text" size="small" icon={<MoreOutlined />} aria-label={t('common.actions')} />
          </FitDropdown>
        </span>
        <button type="button" className="bd-photo-open" onClick={() => actions.open(item)} aria-label={item.name}>
          <Thumbnail item={item} />
          {item.mediaType === 'video' && (
            <span className="bd-photo-video">
              <PlayCircleFilled /> {p.durationSeconds ? duration(p.durationSeconds) : null}
            </span>
          )}
        </button>
      </div>
    )
  }

  return (
    <>
      <PageHeader
        title={t('menu.photos')}
        description={t('photos.hint')}
        extra={
          <Space wrap>
            <Select
              allowClear
              showSearch={{ optionFilterProp: 'label' }}
              style={{ width: 220 }}
              placeholder={t('photos.jump')}
              aria-label={t('photos.jump')}
              loading={months.isLoading}
              value={month}
              onChange={(v: string | undefined) => {
                setMonth(v ?? null)
                setSelected(new Set())
              }}
              options={(months.data ?? []).map((m) => {
                const value = `${m.year}-${String(m.month).padStart(2, '0')}`
                return { value, label: t('photos.month', { month: dayjs(`${value}-01`).format('MMMM YYYY'), count: m.count }) }
              })}
            />
            <Button
              icon={<ReloadOutlined />}
              loading={photos.isRefetching}
              onClick={() => {
                void photos.refetch()
                void months.refetch()
                void memories.refetch()
              }}
            >
              {t('common.refresh')}
            </Button>
          </Space>
        }
      />
      {picked.length > 0 && (
        <div className="bd-photo-bar">
          <Typography.Text strong>{t('photos.selected', { count: picked.length })}</Typography.Text>
          <FitDropdown menu={menuOf(picked)} align="left">
            <Button icon={<MoreOutlined />}>{t('common.actions')}</Button>
          </FitDropdown>
          <Button type="text" onClick={() => setSelected(new Set())}>
            {t('photos.clear')}
          </Button>
        </div>
      )}
      {!month && past.length > 0 && (
        <section aria-label={t('photos.onThisDay')} className="bd-photo-memories">
          <Typography.Title level={4}>{t('photos.onThisDay')}</Typography.Title>
          {past.map(([year, ps]) => (
            <div key={year}>
              <Typography.Text type="secondary">{t('photos.yearsAgo', { count: dayjs().year() - year })}</Typography.Text>
              <div className="bd-photo-grid" role="list">
                {ps.map((p) => tile(p, false))}
              </div>
            </div>
          ))}
        </section>
      )}
      {photos.isError ? (
        <Result status="warning" title={t('viewer.loadFailed')} subTitle={getErrorMessage(photos.error)} />
      ) : photos.isLoading ? (
        <Spin style={{ display: 'block', margin: '48px auto' }} />
      ) : days.length === 0 ? (
        <Empty description={t('photos.empty')} style={{ padding: '48px 0' }} />
      ) : (
        days.map(([day, ps]) => (
          <section key={day} aria-label={dayjs(day).format('LL')}>
            <Typography.Title level={5} className="bd-photo-day">
              {dayjs(day).format('LL')}
            </Typography.Title>
            <div className="bd-photo-grid" role="list">
              {ps.map((p) => tile(p, true))}
            </div>
          </section>
        ))
      )}
      {photos.hasNextPage && (
        <div style={{ textAlign: 'center', padding: 16 }}>
          <Button loading={photos.isFetchingNextPage} onClick={() => void photos.fetchNextPage()}>
            {t('photos.more')}
          </Button>
        </div>
      )}
      {actions.dialogs}
    </>
  )
}

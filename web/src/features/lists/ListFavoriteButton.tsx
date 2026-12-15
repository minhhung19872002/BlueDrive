import { Button, Tooltip } from 'antd'
import { StarFilled, StarOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { FAVORITE_LISTS_KEY, listFavoriteLists, setListFavorite } from '@/api/lists'
import { useApiMutation } from '@/hooks/useApiMutation'

/** The star of a list (SP-230): its favourites show on "Danh sách của tôi". */
export default function ListFavoriteButton({ listId, size }: { listId: string; size?: 'small' | 'middle' }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const favorites = useQuery({ queryKey: FAVORITE_LISTS_KEY, queryFn: listFavoriteLists, staleTime: 30_000 })
  const on = !!favorites.data?.some((l) => l.id === listId)
  const toggle = useApiMutation((favorite: boolean) => setListFavorite(listId, favorite), {
    successMessage: (_, favorite) => (favorite ? t('lists.recent.favorited') : t('lists.recent.unfavorited')),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists', 'recent'] }).then(() => qc.invalidateQueries({ queryKey: FAVORITE_LISTS_KEY })),
  })
  const label = on ? t('lists.recent.unfavorite') : t('lists.recent.favorite')
  return (
    <Tooltip title={label}>
      <Button
        type="text"
        size={size}
        icon={on ? <StarFilled style={{ color: '#faad14' }} /> : <StarOutlined />}
        aria-label={label}
        aria-pressed={on}
        loading={toggle.isPending}
        disabled={!favorites.isSuccess}
        onClick={() => toggle.mutate(!on)}
      />
    </Tooltip>
  )
}

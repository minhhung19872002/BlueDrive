import { Skeleton, Switch, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getNotificationPreferences, saveNotificationPreferences } from '@/api/auth'
import { useApiMutation } from '@/hooks/useApiMutation'

const KEY = ['notification-preferences']

/** OneDrive's notification settings (OD-171): emails the person may turn off or on (daily summary); in-app notifications stay. */
export default function NotificationSettings() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const prefs = useQuery({ queryKey: KEY, queryFn: getNotificationPreferences })
  const save = useApiMutation(saveNotificationPreferences, {
    successMessage: t('profile.notifications.saved'),
    onSuccess: (data) => queryClient.setQueryData(KEY, data),
  })
  if (!prefs.data) return <Skeleton active paragraph={{ rows: 3 }} />
  const data = prefs.data
  const option = (key: 'emailOnShare' | 'emailOnMassDelete' | 'emailOnSharedEdit' | 'dailyDigest', id: string) => (
    <div style={{ display: 'flex', gap: 12, alignItems: 'flex-start' }}>
      <Switch id={id} checked={data[key]} loading={save.isPending} onChange={(on) => save.mutate({ ...data, [key]: on })} />
      <label htmlFor={id} style={{ minWidth: 0 }}>
        <Typography.Text>{t(`profile.notifications.${key}`)}</Typography.Text>
        <br />
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {t(`profile.notifications.${key}Hint`)}
        </Typography.Text>
      </label>
    </div>
  )
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      {option('emailOnShare', 'email-on-share')}
      {option('emailOnSharedEdit', 'email-on-shared-edit')}
      {option('emailOnMassDelete', 'email-on-mass-delete')}
      {option('dailyDigest', 'email-daily-digest')}
    </div>
  )
}

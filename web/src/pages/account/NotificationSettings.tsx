import { Skeleton, Switch, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getNotificationPreferences, saveNotificationPreferences } from '@/api/auth'
import { useApiMutation } from '@/hooks/useApiMutation'

const KEY = ['notification-preferences']

/** OneDrive's notification settings (OD-171): emails the person may turn off; in-app notifications stay. */
export default function NotificationSettings() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const prefs = useQuery({ queryKey: KEY, queryFn: getNotificationPreferences })
  const save = useApiMutation(saveNotificationPreferences, {
    successMessage: t('profile.notifications.saved'),
    onSuccess: (data) => queryClient.setQueryData(KEY, data),
  })
  if (!prefs.data) return <Skeleton active paragraph={{ rows: 1 }} />
  return (
    <div style={{ display: 'flex', gap: 12, alignItems: 'flex-start' }}>
      <Switch
        id="email-on-share"
        checked={prefs.data.emailOnShare}
        loading={save.isPending}
        onChange={(emailOnShare) => save.mutate({ emailOnShare })}
      />
      <label htmlFor="email-on-share" style={{ minWidth: 0 }}>
        <Typography.Text>{t('profile.notifications.emailOnShare')}</Typography.Text>
        <br />
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {t('profile.notifications.emailOnShareHint')}
        </Typography.Text>
      </label>
    </div>
  )
}

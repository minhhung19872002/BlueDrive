import { useQuery } from '@tanstack/react-query';
import { router } from 'expo-router';
import * as Notifications from 'expo-notifications';
import * as WebBrowser from 'expo-web-browser';
import { useEffect } from 'react';

import { errorMessage, serverUrl } from '@/api/client';
import { driveApi, notificationApi } from '@/api/endpoints';
import type { AppNotification } from '@/api/types';
import { queryClient } from '@/store/query';
import { toast } from '@/store/toast';
import { openFileViewer, openFolder } from '@/utils/navigation';
import { notificationTarget } from '@/utils/notificationPlan';

export const NOTIFICATIONS = ['notifications'] as const;

/** Unread notifications, for the badge on the bell and on the app's icon. */
export function useUnreadCount(): number {
  const q = useQuery({ queryKey: [...NOTIFICATIONS, 'count'], queryFn: notificationApi.unreadCount, refetchInterval: 120_000 });
  const count = q.data?.count;
  useEffect(() => {
    if (count !== undefined) Notifications.setBadgeCountAsync(count).catch(() => undefined);
  }, [count]);
  return count ?? 0;
}

/** Opens what a notification is about. */
export async function openNotificationLink(link: string | null | undefined): Promise<void> {
  const target = notificationTarget(link, serverUrl());
  try {
    switch (target?.kind) {
      case 'file':
        openFileViewer(target.id);
        break;
      case 'folder': {
        const workspaceId = target.workspaceId ?? (await driveApi.workspaces('personal'))[0]?.id;
        if (workspaceId) openFolder(workspaceId, target.folderId);
        break;
      }
      case 'shared':
        router.navigate('/shared');
        break;
      case 'web':
        await WebBrowser.openBrowserAsync(target.url);
        break;
    }
  } catch (e) {
    toast.error(errorMessage(e));
  }
}

export async function markRead(n: Pick<AppNotification, 'id' | 'isRead'> | null): Promise<void> {
  if (n?.isRead) return;
  try {
    await notificationApi.markRead(n ? [n.id] : []);
  } catch (e) {
    toast.error(errorMessage(e));
  }
  await queryClient.invalidateQueries({ queryKey: NOTIFICATIONS });
}

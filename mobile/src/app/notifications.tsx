import { Stack } from 'expo-router';
import { ActivityIndicator, FlatList, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';

import { errorMessage } from '@/api/client';
import { notificationApi } from '@/api/endpoints';
import { EmptyState, ErrorState, Icon, LoadingView, type IconName } from '@/components/ui';
import { markRead, NOTIFICATIONS, openNotificationLink } from '@/features/notifications';
import { usePagedList } from '@/hooks/usePagedList';
import { useRefresh } from '@/hooks/useRefresh';
import { t } from '@/i18n';
import { useColors } from '@/theme';
import { formatDate } from '@/utils/format';

const ICONS: Record<string, IconName> = {
  share: 'account-multiple-outline',
  mention: 'at',
  comment: 'comment-text-outline',
  shared_edit: 'file-document-edit-outline',
  folder_alert: 'folder-alert-outline',
  mass_delete: 'delete-alert-outline',
  mass_encryption: 'shield-alert-outline',
  access_request: 'account-key-outline',
  permission_expiry: 'clock-alert-outline',
  approval: 'check-decagram-outline',
  file_request: 'tray-arrow-down',
  quota: 'database-alert-outline',
  device: 'laptop',
};

/** Notifications of the person (the web's bell), newest first. */
export default function NotificationsScreen() {
  const c = useColors();
  const q = usePagedList([...NOTIFICATIONS, 'list'], notificationApi.list);
  const { refreshing, onRefresh } = useRefresh(q.refetch);
  if (q.isLoading) return <LoadingView />;
  const unread = q.items.some((n) => !n.isRead);
  return (
    <>
      <Stack.Screen
        options={{
          headerRight: () =>
            unread ? (
              <Pressable onPress={() => markRead(null)} hitSlop={10} accessibilityRole="button" accessibilityLabel={t('notifications.markAllRead')} style={styles.action}>
                <Icon name="check-all" color={c.primary} />
              </Pressable>
            ) : null,
        }}
      />
      <FlatList
        data={q.isError ? [] : q.items}
        keyExtractor={(n) => n.id}
        renderItem={({ item: n }) => (
          <Pressable
            onPress={() => {
              markRead(n);
              openNotificationLink(n.link);
            }}
            accessibilityRole="button"
            accessibilityLabel={[n.isRead ? null : t('notifications.unread'), n.title, n.body, formatDate(n.createdAt)].filter(Boolean).join('. ')}
            style={({ pressed }) => [styles.row, { backgroundColor: pressed ? c.surfaceAlt : c.surface, borderBottomColor: c.border }]}
          >
            <Icon name={ICONS[n.type] ?? 'bell-outline'} color={n.isRead ? c.textMuted : c.primary} />
            <View style={styles.text}>
              <Text style={{ color: c.text, fontSize: 15, fontWeight: n.isRead ? '400' : '700' }}>{n.title}</Text>
              {n.body ? (
                <Text style={{ color: c.textMuted, marginTop: 2 }} numberOfLines={3}>
                  {n.body}
                </Text>
              ) : null}
              <Text style={{ color: c.textMuted, fontSize: 12, marginTop: 4 }}>{formatDate(n.createdAt)}</Text>
            </View>
            {n.isRead ? null : <View style={[styles.dot, { backgroundColor: c.primary }]} />}
          </Pressable>
        )}
        ListEmptyComponent={
          q.isError ? <ErrorState message={errorMessage(q.error)} onRetry={onRefresh} /> : <EmptyState icon="bell-outline" title={t('notifications.empty')} hint={t('notifications.emptyHint')} />
        }
        ListFooterComponent={q.isFetchingNextPage ? <ActivityIndicator color={c.primary} style={{ padding: 16 }} /> : <View style={{ height: 24 }} />}
        refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} colors={[c.primary]} tintColor={c.primary} />}
        onEndReached={q.loadMore}
        onEndReachedThreshold={0.4}
        style={{ backgroundColor: c.background }}
      />
    </>
  );
}

const styles = StyleSheet.create({
  action: { paddingHorizontal: 12 },
  row: { flexDirection: 'row', alignItems: 'flex-start', paddingHorizontal: 16, paddingVertical: 12, borderBottomWidth: StyleSheet.hairlineWidth },
  text: { flex: 1, marginLeft: 14 },
  dot: { width: 9, height: 9, borderRadius: 5, marginLeft: 10, marginTop: 6 },
});

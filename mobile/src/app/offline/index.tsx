import { useState } from 'react';
import { FlatList, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';

import { ItemThumb } from '@/components/ItemRow';
import { EmptyState, Icon } from '@/components/ui';
import { checkOffline, openOffline, removeOffline } from '@/features/offline';
import { t } from '@/i18n';
import { useOffline } from '@/store/offline';
import { useColors } from '@/theme';
import { formatBytes, formatDate } from '@/utils/format';

/** OD-198: the files kept on this device; they open without a connection. */
export default function OfflineScreen() {
  const c = useColors();
  const files = useOffline((s) => s.files);
  const [refreshing, setRefreshing] = useState(false);
  const refresh = async () => {
    setRefreshing(true);
    await checkOffline();
    setRefreshing(false);
  };
  const total = files.reduce((sum, f) => sum + f.sizeBytes, 0);
  return (
    <FlatList
      data={files}
      keyExtractor={(f) => f.id}
      style={{ backgroundColor: c.background }}
      contentContainerStyle={{ paddingBottom: 24, flexGrow: 1 }}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={refresh} colors={[c.primary]} tintColor={c.primary} />}
      ListEmptyComponent={<EmptyState icon="cloud-download-outline" title={t('offline.empty')} hint={t('offline.emptyHint')} />}
      ListHeaderComponent={
        files.length > 0 ? <Text style={[styles.header, { color: c.textMuted }]}>{t('offline.summary', { count: files.length, size: formatBytes(total) })}</Text> : undefined
      }
      renderItem={({ item }) => (
        <Pressable
          onPress={() => void openOffline(item)}
          accessibilityLabel={item.name}
          style={({ pressed }) => [styles.row, { backgroundColor: pressed ? c.surfaceAlt : c.surface, borderBottomColor: c.border }]}
        >
          <ItemThumb item={{ type: 'file', mediaType: item.mediaType, extension: item.extension }} />
          <View style={{ flex: 1, marginLeft: 12 }}>
            <Text numberOfLines={1} style={{ color: c.text, fontSize: 15, fontWeight: '500' }}>
              {item.name}
            </Text>
            <Text numberOfLines={1} style={{ color: c.textMuted, fontSize: 12, marginTop: 3 }}>
              {`${formatBytes(item.sizeBytes)} • ${formatDate(item.savedAt)}`}
            </Text>
          </View>
          <Pressable hitSlop={12} onPress={() => removeOffline(item.id)} style={{ padding: 6 }} accessibilityLabel={t('offline.remove')}>
            <Icon name="cloud-off-outline" color={c.textMuted} />
          </Pressable>
        </Pressable>
      )}
    />
  );
}

const styles = StyleSheet.create({
  header: { fontSize: 12, paddingHorizontal: 16, paddingVertical: 10 },
  row: { flexDirection: 'row', alignItems: 'center', paddingHorizontal: 14, paddingVertical: 10, borderBottomWidth: StyleSheet.hairlineWidth },
});

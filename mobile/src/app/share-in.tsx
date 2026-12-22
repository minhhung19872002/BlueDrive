import { router } from 'expo-router';
import { useEffect, useState } from 'react';
import { FlatList, StyleSheet, Text, View } from 'react-native';

import { errorMessage } from '@/api/client';
import { FolderPickerModal } from '@/components/FolderPickerModal';
import { Button, EmptyState, ErrorState, Icon, LoadingView } from '@/components/ui';
import { clearIncoming, readIncoming } from '@/features/incoming';
import { uploadFiles, type UploadSource } from '@/features/upload';
import { t } from '@/i18n';
import { useColors } from '@/theme';
import { formatBytes } from '@/utils/format';
import { openFolder } from '@/utils/navigation';

const pad = (n: number) => String(n).padStart(2, '0');

function noteName(): string {
  const d = new Date();
  return `${t('incoming.note')} ${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}${pad(d.getMinutes())}.txt`;
}

const leave = () => (router.canGoBack() ? router.back() : router.replace('/'));

/** OD-203: what another app shared, and where in BlueDrive it is saved. */
export default function ShareInScreen() {
  const c = useColors();
  const [files, setFiles] = useState<UploadSource[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [picking, setPicking] = useState(false);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    readIncoming(noteName()).then(setFiles, (e) => setError(errorMessage(e)));
  }, []);

  const save = async (workspaceId: string, folderId: string | null) => {
    setSaving(true);
    const failed = await uploadFiles(files ?? [], workspaceId, folderId);
    setSaving(false);
    if (failed.length > 0) {
      // The rest is saved; these can be tried again, or in another folder.
      setFiles(failed);
      return;
    }
    clearIncoming();
    leave();
    openFolder(workspaceId, folderId);
  };

  if (error) return <ErrorState message={error} />;
  if (!files) return <LoadingView />;
  return (
    <View style={{ flex: 1, backgroundColor: c.background }}>
      <FlatList
        data={files}
        keyExtractor={(f, i) => `${i}-${f.uri}`}
        contentContainerStyle={{ flexGrow: 1 }}
        ListEmptyComponent={<EmptyState icon="file-question-outline" title={t('incoming.empty')} />}
        renderItem={({ item }) => (
          <View style={[styles.row, { backgroundColor: c.surface, borderBottomColor: c.border }]}>
            <Icon name="file-outline" color={c.textMuted} />
            <Text numberOfLines={1} style={{ flex: 1, color: c.text, fontSize: 15 }}>
              {item.name ?? item.uri.split('/').pop()}
            </Text>
            {item.size ? <Text style={{ color: c.textMuted, fontSize: 12 }}>{formatBytes(item.size)}</Text> : null}
          </View>
        )}
      />
      <View style={[styles.actions, { borderTopColor: c.border, backgroundColor: c.surface }]}>
        <Button
          title={t('common.cancel')}
          variant="secondary"
          disabled={saving}
          onPress={() => {
            clearIncoming();
            leave();
          }}
          style={{ flex: 1 }}
        />
        <Button title={t('incoming.choose')} icon="folder-outline" loading={saving} disabled={files.length === 0} onPress={() => setPicking(true)} style={{ flex: 2 }} />
      </View>
      <FolderPickerModal
        visible={picking}
        title={t('incoming.where')}
        onClose={() => setPicking(false)}
        onPick={async ({ workspaceId, folderId }) => {
          setPicking(false);
          void save(workspaceId, folderId);
        }}
      />
    </View>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingHorizontal: 16, paddingVertical: 12, borderBottomWidth: StyleSheet.hairlineWidth },
  actions: { flexDirection: 'row', gap: 10, padding: 16, borderTopWidth: StyleSheet.hairlineWidth },
});

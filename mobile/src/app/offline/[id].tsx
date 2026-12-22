import { useQuery } from '@tanstack/react-query';
import { Stack, useLocalSearchParams } from 'expo-router';
import { ScrollView, Text, View } from 'react-native';

import { AudioPlayerView, VideoPlayerView } from '@/components/preview/MediaPlayers';
import { ZoomableImage } from '@/components/preview/ZoomableImage';
import { ErrorState, LoadingView } from '@/components/ui';
import { t } from '@/i18n';
import { offlineFile, useOffline, type OfflineFile } from '@/store/offline';
import { useColors } from '@/theme';
import { previewKind } from '@/utils/format';

function OfflineText({ file }: { file: OfflineFile }) {
  const c = useColors();
  const text = useQuery({ queryKey: ['offline-text', file.id, file.versionId], queryFn: () => offlineFile(file).text(), networkMode: 'always', gcTime: 0 });
  if (text.isLoading) return <LoadingView />;
  if (text.isError) return <ErrorState message={t('common.error')} />;
  return (
    <ScrollView style={{ flex: 1, backgroundColor: c.surface }} contentContainerStyle={{ padding: 14 }}>
      <Text selectable style={{ color: c.text, fontFamily: 'monospace', fontSize: 13, lineHeight: 19 }}>
        {text.data}
      </Text>
    </ScrollView>
  );
}

/** A kept file shown from the device: nothing here asks the server. */
export default function OfflineViewerScreen() {
  const c = useColors();
  const { id } = useLocalSearchParams<{ id: string }>();
  const file = useOffline((s) => s.files.find((f) => f.id === id));
  if (!file) return <ErrorState message={t('offline.gone')} />;
  const kind = previewKind(file);
  const uri = offlineFile(file).uri;
  return (
    <View style={{ flex: 1, backgroundColor: kind === 'image' || kind === 'video' ? '#000' : c.background }}>
      <Stack.Screen options={{ title: file.name }} />
      {kind === 'image' ? <ZoomableImage uri={uri} /> : null}
      {kind === 'video' ? <VideoPlayerView uri={uri} /> : null}
      {kind === 'audio' ? (
        <View style={{ flex: 1, justifyContent: 'center' }}>
          <AudioPlayerView uri={uri} title={file.name} />
        </View>
      ) : null}
      {kind === 'text' ? <OfflineText file={file} /> : null}
    </View>
  );
}

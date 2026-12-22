import { useState } from 'react';
import { Alert, ScrollView, Switch, Text } from 'react-native';

import { errorMessage } from '@/api/client';
import { ListRow, SectionHeader } from '@/components/ui';
import { disableCameraUpload, enableCameraUpload, runCameraUpload } from '@/features/cameraUpload';
import { t } from '@/i18n';
import { useCameraUpload } from '@/store/cameraUpload';
import { toast } from '@/store/toast';
import { useColors } from '@/theme';

/** OD-196: photos and videos of the camera go to "Camera roll" in My Drive by themselves. */
export default function CameraUploadScreen() {
  const c = useColors();
  const { enabled, wifiOnly, uploaded, problem, change } = useCameraUpload();
  const [busy, setBusy] = useState(false);

  const enable = async (withExisting: boolean) => {
    setBusy(true);
    try {
      if (!(await enableCameraUpload(withExisting))) toast.error(t('cameraUpload.noPermission'));
    } catch (e) {
      toast.error(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  const toggle = (on: boolean) => {
    if (!on) {
      void disableCameraUpload().catch((e) => toast.error(errorMessage(e)));
      return;
    }
    Alert.alert(t('cameraUpload.which'), undefined, [
      { text: t('cameraUpload.fromNow'), onPress: () => void enable(false) },
      { text: t('cameraUpload.everything'), onPress: () => void enable(true) },
      { text: t('common.cancel'), style: 'cancel' },
    ]);
  };

  return (
    <ScrollView style={{ backgroundColor: c.background }} contentContainerStyle={{ paddingBottom: 32 }}>
      <SectionHeader title="" />
      <ListRow
        icon="camera-outline"
        title={t('cameraUpload.title')}
        subtitle={t('cameraUpload.hint')}
        right={<Switch value={enabled} onValueChange={toggle} disabled={busy} trackColor={{ true: c.primary }} accessibilityLabel={t('cameraUpload.title')} />}
      />
      <ListRow
        icon="wifi"
        title={t('cameraUpload.wifiOnly')}
        subtitle={t('cameraUpload.wifiOnlyHint')}
        right={
          <Switch
            value={wifiOnly}
            onValueChange={(on) => {
              change({ wifiOnly: on });
              if (!on) void runCameraUpload();
            }}
            trackColor={{ true: c.primary }}
            accessibilityLabel={t('cameraUpload.wifiOnly')}
          />
        }
      />
      {enabled ? <ListRow icon="cloud-check-outline" title={t('cameraUpload.uploaded', { count: uploaded })} subtitle={problem ?? undefined} /> : null}
      <Text style={{ color: c.textMuted, fontSize: 12, padding: 16 }}>{t('cameraUpload.background')}</Text>
    </ScrollView>
  );
}

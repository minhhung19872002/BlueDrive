import { useState } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';

import { errorMessage } from '@/api/client';
import { unlockVault } from '@/features/vault';
import { t } from '@/i18n';
import { useVault } from '@/store/vault';
import { useColors } from '@/theme';
import { Button, Icon } from './ui';

/** The closed Personal Vault (OD-013): what it is, and the way in. */
export function VaultLocked() {
  const c = useColors();
  const isNew = useVault((s) => !s.vault?.workspaceId);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const unlock = async () => {
    setBusy(true);
    setError(null);
    try {
      await unlockVault();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <ScrollView style={{ backgroundColor: c.background }} contentContainerStyle={styles.page}>
      <Icon name="shield-lock-outline" size={72} color={c.primary} />
      <Text accessibilityRole="header" style={[styles.title, { color: c.text }]}>
        {isNew ? t('vault.title') : t('vault.isLocked')}
      </Text>
      <Text style={[styles.text, { color: c.textMuted }]}>{isNew ? t('vault.intro') : t('vault.unlockHint')}</Text>
      {isNew ? (
        <View style={styles.points}>
          {[t('vault.pointTwoSteps'), t('vault.pointLocks'), t('vault.pointPrivate')].map((p) => (
            <View key={p} style={styles.point}>
              <Icon name="check" size={18} color={c.primary} />
              <Text style={{ color: c.text, flex: 1, marginLeft: 8, lineHeight: 20 }}>{p}</Text>
            </View>
          ))}
        </View>
      ) : null}
      {error ? <Text style={[styles.text, { color: c.danger }]}>{error}</Text> : null}
      <Button title={isNew ? t('vault.setUp') : t('vault.unlock')} icon="lock-open-outline" loading={busy} onPress={() => void unlock()} style={{ minWidth: 200 }} />
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  page: { flexGrow: 1, alignItems: 'center', justifyContent: 'center', padding: 24, gap: 16 },
  title: { fontSize: 20, fontWeight: '700', textAlign: 'center' },
  text: { fontSize: 14, textAlign: 'center', lineHeight: 20 },
  points: { gap: 10, alignSelf: 'stretch' },
  point: { flexDirection: 'row', alignItems: 'flex-start' },
});

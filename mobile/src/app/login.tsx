import { useState } from 'react';
import { KeyboardAvoidingView, Platform, ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';

import { APP_VERSION, errorMessage } from '@/api/client';
import { Button, TextField } from '@/components/ui';
import { fetchBlueIdConfig, signInWithBlueId } from '@/features/blueid';
import { completeBlueIdSignIn } from '@/features/bootstrap';
import { t } from '@/i18n';
import { normalizeServerUrl, useAuth } from '@/store/auth';
import { useColors } from '@/theme';

/** Đăng nhập: địa chỉ máy chủ (được ghi nhớ), rồi đăng nhập ở BlueID (bước B5; BlueDrive không còn đăng nhập riêng). */
export default function LoginScreen() {
  // The router mounts this screen before the saved session is read: wait, or the form starts without the saved address.
  const ready = useAuth((s) => s.status !== 'loading');
  return ready ? <LoginForm /> : null;
}

function LoginForm() {
  const c = useColors();
  const savedServer = useAuth((s) => s.serverUrl);
  // First launch: the server baked in at build time (scripts/build-apk.ps1 -DefaultServer), if any.
  const [server, setServer] = useState(savedServer || process.env.EXPO_PUBLIC_DEFAULT_SERVER_URL || '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [fieldErr, setFieldErr] = useState<{ server?: string }>({});

  const validServer = (url: string) => /^https?:\/\/[^\s/]+(\/[^\s]*)?$/i.test(url);

  const submit = async () => {
    const url = normalizeServerUrl(server);
    const errs: typeof fieldErr = {};
    if (!url) errs.server = t('login.serverRequired');
    else if (!validServer(url)) errs.server = t('login.serverInvalid');
    setFieldErr(errs);
    setError(null);
    if (Object.keys(errs).length) return;

    setBusy(true);
    try {
      await useAuth.getState().setServerUrl(url);
      setServer(url);
      // GET /api/v1/auth/mobile: BlueID's public client for this server. A server from before BlueID does not answer it.
      const cfg = await fetchBlueIdConfig(url);
      await useAuth.getState().setBlueId(cfg);
      if (!cfg) {
        setError(t('login.serverWithoutBlueId'));
        return;
      }
      const tokens = await signInWithBlueId(cfg, useAuth.getState().pendingClaims);
      await completeBlueIdSignIn(tokens);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: c.background }}>
      <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={{ flex: 1 }}>
        <ScrollView contentContainerStyle={styles.container} keyboardShouldPersistTaps="handled">
          <View style={styles.brand}>
            <View style={[styles.logo, { backgroundColor: c.primary }]}>
              <Text style={styles.logoText}>B</Text>
            </View>
            <Text style={[styles.appName, { color: c.text }]}>{t('app.name')}</Text>
            <Text style={{ color: c.textMuted }}>{t('app.tagline')}</Text>
          </View>

          <View style={[styles.card, { backgroundColor: c.surface, borderColor: c.border }]}>
            <Text style={[styles.title, { color: c.text }]}>{t('login.title')}</Text>
            <TextField
              label={t('login.server')}
              placeholder={t('login.serverPlaceholder')}
              value={server}
              onChangeText={setServer}
              autoCapitalize="none"
              autoCorrect={false}
              keyboardType="url"
              textContentType="URL"
              returnKeyType="go"
              onSubmitEditing={submit}
              error={fieldErr.server}
            />
            <Text style={{ color: c.textMuted, marginBottom: 12 }}>{t('login.blueIdHint')}</Text>
            {error ? <Text style={[styles.error, { color: c.danger }]}>{error}</Text> : null}
            <Button
              title={busy ? t('login.submitting') : t('login.blueIdSubmit')}
              onPress={submit}
              loading={busy}
              icon="login"
            />
            <Text style={{ color: c.textMuted, fontSize: 12, marginTop: 12 }}>{t('login.serverHint')}</Text>
          </View>
          <Text style={{ color: c.textMuted, textAlign: 'center', marginTop: 20, fontSize: 12 }}>
            {t('settings.version')} {APP_VERSION}
          </Text>
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  container: { flexGrow: 1, justifyContent: 'center', padding: 20 },
  brand: { alignItems: 'center', marginBottom: 24 },
  logo: { width: 76, height: 76, borderRadius: 18, alignItems: 'center', justifyContent: 'center', marginBottom: 12 },
  logoText: { color: '#fff', fontSize: 46, fontWeight: '900' },
  appName: { fontSize: 26, fontWeight: '800' },
  card: { borderRadius: 16, borderWidth: StyleSheet.hairlineWidth, padding: 20 },
  title: { fontSize: 20, fontWeight: '700', marginBottom: 16 },
  error: { marginBottom: 12, fontSize: 14 },
});

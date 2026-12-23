import { QueryClientProvider } from '@tanstack/react-query';
import { DarkTheme, DefaultTheme, router, Stack, ThemeProvider } from 'expo-router';
import * as SplashScreen from 'expo-splash-screen';
import { StatusBar } from 'expo-status-bar';
import { useCallback, useEffect, useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { GestureHandlerRootView } from 'react-native-gesture-handler';
import { SafeAreaProvider } from 'react-native-safe-area-context';

import { TransferBanner } from '@/components/TransferBanner';
import { Button, Icon, ToastHost } from '@/components/ui';
import { bootstrapSession, signOut } from '@/features/bootstrap';
import { useCameraRounds } from '@/features/cameraUpload';
import { ItemActionsProvider } from '@/features/ItemActions';
import { LockScreen, useAutoLock } from '@/features/LockScreen';
import { hasIncoming } from '@/features/incoming';
import { useOfflineChecks } from '@/features/offline';
import { usePush } from '@/features/push';
import { useVaultWatch } from '@/features/vault';
import { loadLanguage, t, useLanguage } from '@/i18n';
import { useAuth } from '@/store/auth';
import { queryClient } from '@/store/query';
import { useVault } from '@/store/vault';
import { useColors } from '@/theme';

SplashScreen.preventAutoHideAsync().catch(() => undefined);

function BootError({ message, onRetry }: { message: string; onRetry: () => void }) {
  const c = useColors();
  return (
    <View style={[StyleSheet.absoluteFill, styles.boot, { backgroundColor: c.background }]}>
      <Icon name="cloud-off-outline" size={64} color={c.textMuted} />
      <Text style={{ color: c.text, fontSize: 16, textAlign: 'center', marginVertical: 16 }}>{message}</Text>
      <Button title={t('common.retry')} onPress={onRetry} icon="refresh" style={{ minWidth: 200 }} />
      <Button title={t('settings.logout')} variant="ghost" onPress={() => signOut()} style={{ marginTop: 8 }} />
    </View>
  );
}

export default function RootLayout() {
  const c = useColors();
  const status = useAuth((s) => s.status);
  const locked = useAuth((s) => s.locked);
  const [bootError, setBootError] = useState<string | null>(null);
  // Screens read strings through t(); remounting the stack on a language change redraws them all.
  const lang = useLanguage((s) => s.lang);

  const [startOffline, setStartOffline] = useState(false);

  const runBoot = useCallback(
    () =>
      loadLanguage().then(bootstrapSession).then((r) => {
        setBootError(r.error ?? null);
        if (r.offline) setStartOffline(true);
        SplashScreen.hideAsync().catch(() => undefined);
      }),
    [],
  );

  useEffect(() => {
    runBoot();
  }, [runBoot]);

  const boot = () => {
    setBootError(null);
    runBoot();
  };

  useAutoLock();

  const signedIn = status === 'signedIn';
  useOfflineChecks(signedIn);
  useCameraRounds(signedIn);
  useVaultWatch(signedIn);
  usePush();
  // Started without a connection: straight to what can be opened.
  useEffect(() => {
    if (signedIn && startOffline) router.push('/offline');
  }, [signedIn, startOffline]);
  // Shared from another app before the sign-in was there (OD-203); with a session the link itself opens the screen.
  useEffect(() => {
    if (signedIn && hasIncoming()) router.navigate('/share-in');
  }, [signedIn]);
  const base = c.dark ? DarkTheme : DefaultTheme;
  const theme = {
    ...base,
    colors: { ...base.colors, primary: c.primary, background: c.background, card: c.surface, text: c.text, border: c.border },
  };

  return (
    <GestureHandlerRootView style={{ flex: 1 }} onTouchStart={useVault.getState().touch}>
      <SafeAreaProvider>
        <QueryClientProvider client={queryClient}>
          <ThemeProvider value={theme}>
            <ItemActionsProvider>
              <StatusBar style={c.dark ? 'light' : 'dark'} />
              <Stack
                key={lang}
                screenOptions={{
                  headerStyle: { backgroundColor: c.surface },
                  headerTintColor: c.text,
                  headerTitleStyle: { fontWeight: '600' },
                  headerBackButtonDisplayMode: 'minimal',
                  contentStyle: { backgroundColor: c.background },
                }}
              >
                <Stack.Protected guard={status !== 'signedIn'}>
                  <Stack.Screen name="login" options={{ headerShown: false }} />
                </Stack.Protected>
                <Stack.Protected guard={signedIn}>
                  <Stack.Screen name="(tabs)" options={{ headerShown: false }} />
                  <Stack.Screen name="folder/[workspaceId]" options={{ title: '' }} />
                  <Stack.Screen name="vault" options={{ title: t('vault.title') }} />
                  <Stack.Screen name="tree/[workspaceId]" options={{ title: t('titles.tree') }} />
                  <Stack.Screen name="file/[id]" options={{ title: t('titles.fileDetail') }} />
                  <Stack.Screen name="viewer/[id]" options={{ title: t('titles.viewer') }} />
                  <Stack.Screen name="offline/index" options={{ title: t('titles.offline') }} />
                  <Stack.Screen name="offline/[id]" options={{ title: '' }} />
                  <Stack.Screen name="share-in" options={{ title: t('titles.shareIn') }} />
                  <Stack.Screen name="recent" options={{ title: t('titles.recent') }} />
                  <Stack.Screen name="search" options={{ title: t('titles.search') }} />
                  <Stack.Screen name="starred" options={{ title: t('titles.starred') }} />
                  <Stack.Screen name="camera-upload" options={{ title: t('titles.cameraUpload') }} />
                  <Stack.Screen name="notifications" options={{ title: t('titles.notifications') }} />
                  <Stack.Screen name="settings" options={{ title: t('titles.settings') }} />
                  <Stack.Screen name="feedback" options={{ title: t('titles.feedback') }} />
                </Stack.Protected>
              </Stack>
              <TransferBanner />
              <ToastHost />
              {bootError && status === 'loading' ? <BootError message={bootError} onRetry={boot} /> : null}
              {locked && signedIn ? <LockScreen /> : null}
            </ItemActionsProvider>
          </ThemeProvider>
        </QueryClientProvider>
      </SafeAreaProvider>
    </GestureHandlerRootView>
  );
}

const styles = StyleSheet.create({
  boot: { alignItems: 'center', justifyContent: 'center', padding: 24, zIndex: 90 },
});

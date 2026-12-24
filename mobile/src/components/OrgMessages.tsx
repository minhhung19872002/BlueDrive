import { useQuery } from '@tanstack/react-query';
import { useIsFocused } from 'expo-router';
import * as WebBrowser from 'expo-web-browser';
import { useEffect } from 'react';
import { AppState, Pressable, StyleSheet, Text, View } from 'react-native';

import { orgMessageApi } from '@/api/endpoints';
import { t, useLanguage } from '@/i18n';
import { useAuth } from '@/store/auth';
import { queryClient } from '@/store/query';
import { useColors } from '@/theme';
import { nextMessagesRefresh, type OrgMessage } from '@/utils/orgMessagePlan';
import { Icon } from './ui';

/** Messages already counted since the app started. */
const reported = new Set<string>();

/** Short messages the organization's administrator wrote in BlueAdmin (P-DRIVE-16): text only, nothing when there are none. */
export function OrgMessages() {
  const c = useColors();
  const lang = useLanguage((s) => s.lang);
  const userId = useAuth((s) => s.user?.id);
  const locked = useAuth((s) => s.locked);
  const focused = useIsFocused();
  const key = ['org-messages', userId, lang];
  const { data } = useQuery({
    queryKey: key,
    queryFn: orgMessageApi.list,
    enabled: !!userId,
    refetchInterval: (q) => nextMessagesRefresh(q.state.data, Date.now()),
    retry: false,
  });
  const ids = (data ?? []).map((m) => m.id).join(' ');

  // Counted once really on screen: this tab in front, the app open and not locked.
  useEffect(() => {
    if (!ids || !focused || locked) return;
    const report = () => {
      if (AppState.currentState !== 'active') return;
      for (const id of ids.split(' ')) {
        if (reported.has(`${userId} ${id}`)) continue;
        reported.add(`${userId} ${id}`);
        orgMessageApi.report(id, 'SHOWN');
      }
    };
    report();
    const state = AppState.addEventListener('change', report);
    return () => state.remove();
  }, [ids, focused, locked, userId]);

  const close = (id: string) => {
    orgMessageApi.report(id, 'DISMISSED');
    // In every language read so far.
    queryClient.setQueriesData<OrgMessage[]>({ queryKey: ['org-messages', userId] }, (old) => old?.filter((m) => m.id !== id));
  };

  const open = (m: OrgMessage) => {
    orgMessageApi.report(m.id, 'CLICKED');
    if (m.buttonUrl) void WebBrowser.openBrowserAsync(m.buttonUrl).catch(() => undefined);
  };

  return (data ?? []).map((m) => (
    <View key={m.id} style={[styles.card, { backgroundColor: c.surface, borderColor: m.urgent ? c.warning : c.border }]}>
      <Icon name={m.urgent ? 'alert-outline' : 'bullhorn-outline'} color={m.urgent ? c.warning : c.primary} />
      <View style={styles.text}>
        <Text style={{ color: c.text, fontSize: 15, fontWeight: '700' }}>{m.title}</Text>
        {m.body ? <Text style={{ color: c.textMuted, marginTop: 2 }}>{m.body}</Text> : null}
        {m.buttonUrl ? (
          <Pressable accessibilityRole="link" onPress={() => open(m)} hitSlop={8} style={{ marginTop: 8, alignSelf: 'flex-start' }}>
            <Text style={{ color: c.primary, fontWeight: '600' }}>{m.buttonText}</Text>
          </Pressable>
        ) : null}
      </View>
      <Pressable accessibilityRole="button" accessibilityLabel={t('home.closeMessage', { title: m.title })} onPress={() => close(m.id)} hitSlop={12}>
        <Icon name="close" color={c.textMuted} />
      </Pressable>
    </View>
  ));
}

const styles = StyleSheet.create({
  card: { flexDirection: 'row', alignItems: 'flex-start', marginHorizontal: 16, marginTop: 12, padding: 12, borderRadius: 12, borderWidth: 1 },
  text: { flex: 1, marginHorizontal: 12 },
});

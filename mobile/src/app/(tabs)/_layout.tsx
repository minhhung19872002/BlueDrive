import { router } from 'expo-router';
import { Tabs } from 'expo-router/js-tabs';
import { Pressable, StyleSheet, Text, View, type ColorValue } from 'react-native';

import { Icon, type IconName } from '@/components/ui';
import { useUnreadCount } from '@/features/notifications';
import { t } from '@/i18n';
import { useColors } from '@/theme';

function tabIcon(name: IconName, focusedName: IconName) {
  return function TabIcon({ color, focused, size }: { color: ColorValue; focused: boolean; size: number }) {
    return <Icon name={focused ? focusedName : name} color={color} size={size} />;
  };
}

export default function TabsLayout() {
  const c = useColors();
  const unread = useUnreadCount();
  const headerButtons = () => (
    <View style={styles.buttons}>
      <Pressable
        onPress={() => router.push('/notifications')}
        hitSlop={10}
        style={styles.button}
        accessibilityRole="button"
        accessibilityLabel={unread > 0 ? t('notifications.bell', { n: unread }) : t('titles.notifications')}
      >
        <Icon name="bell-outline" color={c.text} />
        {unread > 0 ? (
          <View style={[styles.badge, { backgroundColor: c.danger }]}>
            <Text style={styles.badgeText}>{unread > 99 ? '99+' : unread}</Text>
          </View>
        ) : null}
      </Pressable>
      <Pressable onPress={() => router.push('/search')} hitSlop={10} style={styles.button} accessibilityRole="button" accessibilityLabel={t('titles.search')}>
        <Icon name="magnify" color={c.text} />
      </Pressable>
    </View>
  );
  return (
    <Tabs
      screenOptions={{
        tabBarActiveTintColor: c.primary,
        tabBarInactiveTintColor: c.textMuted,
        tabBarStyle: { backgroundColor: c.surface, borderTopColor: c.border },
        headerStyle: { backgroundColor: c.surface },
        headerTintColor: c.text,
        headerRight: headerButtons,
      }}
    >
      <Tabs.Screen name="index" options={{ title: t('tabs.home'), headerTitle: t('app.name'), tabBarIcon: tabIcon('home-outline', 'home') }} />
      <Tabs.Screen name="files" options={{ title: t('tabs.files'), headerTitle: t('titles.myFiles'), tabBarIcon: tabIcon('folder-outline', 'folder') }} />
      <Tabs.Screen name="shared" options={{ title: t('tabs.shared'), headerTitle: t('titles.shared'), tabBarIcon: tabIcon('account-multiple-outline', 'account-multiple') }} />
      <Tabs.Screen name="groups" options={{ title: t('tabs.groups'), headerTitle: t('titles.groups'), tabBarIcon: tabIcon('account-group-outline', 'account-group') }} />
      <Tabs.Screen name="more" options={{ title: t('tabs.more'), headerTitle: t('titles.more'), tabBarIcon: tabIcon('dots-horizontal-circle-outline', 'dots-horizontal-circle') }} />
    </Tabs>
  );
}

const styles = StyleSheet.create({
  buttons: { flexDirection: 'row', paddingRight: 8 },
  button: { paddingHorizontal: 10 },
  badge: { position: 'absolute', top: -5, right: 2, minWidth: 17, height: 17, borderRadius: 9, paddingHorizontal: 4, alignItems: 'center', justifyContent: 'center' },
  badgeText: { color: '#fff', fontSize: 10, fontWeight: '700' },
});

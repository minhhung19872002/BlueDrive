import * as Application from 'expo-application';
import * as Notifications from 'expo-notifications';
import { AndroidImportance } from 'expo-notifications';
import { useEffect } from 'react';
import { AppState, Platform } from 'react-native';

import { pushApi } from '@/api/endpoints';
import { t, useLanguage } from '@/i18n';
import { useAuth } from '@/store/auth';
import { queryClient } from '@/store/query';
import { pushedContent } from '@/utils/notificationPlan';
import { tokenSender } from '@/utils/pushRegistration';
import { markRead, NOTIFICATIONS, openNotificationLink } from './notifications';

const CHANNEL = 'default';

Notifications.setNotificationHandler({
  handleNotification: async () => ({ shouldShowBanner: true, shouldShowList: true, shouldPlaySound: false, shouldSetBadge: true }),
});

/** Tells the server where to reach this phone (OD-172). Asks for permission only when the server can send, and the system asks only once. False when this phone gets none. */
async function allowed() {
  const available = await pushApi.available();
  if (!available[Platform.OS === 'ios' ? 'ios' : 'android']) return false;
  // Android 13 shows its question only when the app has a channel.
  if (Platform.OS === 'android')
    await Notifications.setNotificationChannelAsync(CHANNEL, { name: t('titles.notifications'), importance: AndroidImportance.HIGH });
  let permission = await Notifications.getPermissionsAsync();
  if (!permission.granted && permission.canAskAgain) permission = await Notifications.requestPermissionsAsync();
  return permission.granted;
}

async function send(token: string) {
  const sandbox = Platform.OS === 'ios' && (await Application.getIosPushNotificationServiceEnvironmentAsync()) === 'development';
  await pushApi.register({ platform: Platform.OS === 'ios' ? 'ios' : 'android', token, language: useLanguage.getState().lang, sandbox });
}

const quietly = (work: Promise<unknown>) => void work.catch((e: unknown) => console.info('push', e));

/** Before signing out, while the server still knows the person. Without a connection the token itself is given up (see usePush). */
export const forgetPush = () => pushApi.remove().catch(() => undefined);

export function usePush() {
  const signedIn = useAuth((s) => s.status === 'signedIn');
  const signedOut = useAuth((s) => s.status === 'signedOut');
  const locked = useAuth((s) => s.locked);
  const lang = useLanguage((s) => s.lang);
  const response = Notifications.useLastNotificationResponse();

  useEffect(() => {
    if (!signedIn) return;
    const tell = tokenSender(send);
    let ready = false;
    quietly((async () => {
      ready = await allowed();
      // Fails in an app built without google-services.json: it works without notifications.
      if (ready) await tell(String((await Notifications.getDevicePushTokenAsync()).data));
    })());
    // A new token while the app runs. Never ask for the token in here: asking calls this listener.
    const token = Notifications.addPushTokenListener(({ data }) => {
      if (ready) quietly(tell(String(data)));
    });
    const received = Notifications.addNotificationReceivedListener(() => void queryClient.invalidateQueries({ queryKey: NOTIFICATIONS }));
    const state = AppState.addEventListener('change', (s) => {
      if (s === 'active') void queryClient.invalidateQueries({ queryKey: NOTIFICATIONS });
    });
    return () => {
      token.remove();
      received.remove();
      state.remove();
    };
  }, [signedIn, lang]);

  // Signed out here, or the session ended by itself: this phone shows nobody's notifications any more.
  useEffect(() => {
    if (!signedOut) return;
    Notifications.unregisterForNotificationsAsync().catch(() => undefined);
    Notifications.dismissAllNotificationsAsync().catch(() => undefined);
    Notifications.setBadgeCountAsync(0).catch(() => undefined);
  }, [signedOut]);

  // Tapped, also when that started the app: opens once the person is in.
  useEffect(() => {
    if (!response || !signedIn || locked) return;
    Notifications.clearLastNotificationResponse();
    const { id, link } = pushedContent(response.notification.request.content.data);
    if (id) void markRead({ id, isRead: false });
    void openNotificationLink(link);
  }, [response, signedIn, locked]);
}

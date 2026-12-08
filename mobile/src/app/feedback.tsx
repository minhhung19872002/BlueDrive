import { router } from 'expo-router';
import { useState } from 'react';
import { Platform, Pressable, ScrollView, Switch, Text, View } from 'react-native';

import { APP_VERSION } from '@/api/client';
import { FEEDBACK_AREAS, feedbackApi, type FeedbackArea, type FeedbackKind } from '@/api/endpoints';
import { Button, Icon, SectionHeader, TextField } from '@/components/ui';
import { t } from '@/i18n';
import { toast } from '@/store/toast';
import { useColors } from '@/theme';

const MAX_TEXT = 4000;
const KINDS: FeedbackKind[] = ['praise', 'problem', 'suggestion'];

/** Góp ý về sản phẩm (hợp đồng BlueAdmin 11.1): quản trị viên đọc ở BlueAdmin › Tình trạng › Góp ý. */
export default function FeedbackScreen() {
  const c = useColors();
  const [kind, setKind] = useState<FeedbackKind>('suggestion');
  const [rating, setRating] = useState(0);
  const [area, setArea] = useState<FeedbackArea>('mobile');
  const [text, setText] = useState('');
  const [contact, setContact] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [sending, setSending] = useState(false);

  const chip = (selected: boolean, label: string, onPress: () => void, key: string) => (
    <Pressable
      key={key}
      accessibilityRole="radio"
      accessibilityState={{ selected }}
      onPress={onPress}
      style={{
        paddingHorizontal: 12, paddingVertical: 8, borderRadius: 16, borderWidth: 1, marginRight: 8, marginBottom: 8,
        borderColor: selected ? c.primary : c.border, backgroundColor: selected ? c.primary : c.surface,
      }}
    >
      <Text style={{ color: selected ? c.primaryText : c.text }}>{label}</Text>
    </Pressable>
  );

  const send = async () => {
    if (!text.trim()) {
      setError(t('feedback.textRequired'));
      return;
    }
    setSending(true);
    try {
      await feedbackApi.send({
        kind, rating: rating || null, text: text.trim(), area, platform: Platform.OS === 'ios' ? 'ios' : 'android', appVersion: APP_VERSION, contactAllowed: contact,
      });
      toast.success(t('feedback.sent'));
      router.back();
    } catch (e) {
      toast.error(e instanceof Error ? e.message : String(e));
    } finally {
      setSending(false);
    }
  };

  return (
    <ScrollView style={{ backgroundColor: c.background }} contentContainerStyle={{ paddingBottom: 32 }} keyboardShouldPersistTaps="handled">
      <SectionHeader title={t('feedback.kind')} />
      <View accessibilityRole="radiogroup" style={{ flexDirection: 'row', flexWrap: 'wrap', paddingHorizontal: 16 }}>
        {KINDS.map((k) => chip(kind === k, t(`feedback.${k}`), () => setKind(k), k))}
      </View>
      <SectionHeader title={t('feedback.rating')} />
      <View style={{ flexDirection: 'row', paddingHorizontal: 16 }}>
        {[1, 2, 3, 4, 5].map((n) => (
          <Pressable
            key={n}
            accessibilityRole="radio"
            accessibilityLabel={t('feedback.star', { n })}
            accessibilityState={{ selected: rating === n }}
            onPress={() => setRating(rating === n ? 0 : n)}
            hitSlop={6}
            style={{ marginRight: 8 }}
          >
            <Icon name={n <= rating ? 'star' : 'star-outline'} size={32} color={n <= rating ? '#f2a600' : c.textMuted} />
          </Pressable>
        ))}
      </View>
      <SectionHeader title={t('feedback.area')} />
      <View accessibilityRole="radiogroup" style={{ flexDirection: 'row', flexWrap: 'wrap', paddingHorizontal: 16 }}>
        {FEEDBACK_AREAS.map((a) => chip(area === a, t(`feedback.areas.${a}`), () => setArea(a), a))}
      </View>
      <View style={{ paddingHorizontal: 16, marginTop: 12 }}>
        <TextField
          label={t('feedback.text')}
          accessibilityLabel={t('feedback.text')}
          value={text}
          onChangeText={(v) => {
            setText(v);
            if (error) setError(null);
          }}
          placeholder={t('feedback.textPlaceholder')}
          multiline
          maxLength={MAX_TEXT}
          style={{ minHeight: 120, textAlignVertical: 'top' }}
          error={error}
        />
        <Text style={{ color: c.textMuted, alignSelf: 'flex-end', marginTop: -10, marginBottom: 10, fontSize: 12 }}>{text.length}/{MAX_TEXT}</Text>
        <View style={{ flexDirection: 'row', alignItems: 'center', marginBottom: 4 }}>
          <Text style={{ color: c.text, flex: 1 }}>{t('feedback.contact')}</Text>
          <Switch value={contact} onValueChange={setContact} accessibilityLabel={t('feedback.contact')} />
        </View>
        <Text style={{ color: c.textMuted, fontSize: 12, marginBottom: 16 }}>{t('feedback.contactHint')}</Text>
        <Button title={t('feedback.send')} icon="send" onPress={() => void send()} loading={sending} />
      </View>
    </ScrollView>
  );
}

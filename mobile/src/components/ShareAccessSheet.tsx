import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Switch, Text, TextInput, View } from 'react-native';

import { errorMessage } from '@/api/client';
import { driveApi } from '@/api/endpoints';
import type { DriveItem, ItemPermission, PermissionLevel, ShareTarget } from '@/api/types';
import { t } from '@/i18n';
import { toast } from '@/store/toast';
import { useColors } from '@/theme';
import { Sheet } from './Sheet';
import { Button, Icon } from './ui';

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** Who was picked to invite: a person or group from the directory, or an email typed in (a person or a BlueID guest of the tenant). */
interface Invitee {
  key: string;
  label: string;
  target?: ShareTarget;
  email?: string;
}

function Chip({ label, active, onPress }: { label: string; active: boolean; onPress: () => void }) {
  const c = useColors();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected: active }}
      onPress={onPress}
      style={[styles.chip, { borderColor: active ? c.primary : c.border, backgroundColor: active ? c.primary : 'transparent' }]}
    >
      <Text numberOfLines={1} style={{ color: active ? c.primaryText : c.text }}>
        {label}
      </Text>
    </Pressable>
  );
}

function LevelChips({ levels, value, onChange }: { levels: PermissionLevel[]; value?: string; onChange: (id: string) => void }) {
  return (
    <View style={styles.chips}>
      {levels.map((l) => (
        <Chip key={l.id} label={l.name} active={l.id === value} onPress={() => onChange(l.id)} />
      ))}
    </View>
  );
}

/** One row of "who has access": tap a row you may change to pick another level or remove it. */
function AccessRow({ itemId, entry, levels, open, onToggle }: { itemId: string; entry: ItemPermission; levels: PermissionLevel[]; open: boolean; onToggle: () => void }) {
  const c = useColors();
  const qc = useQueryClient();
  const [busy, setBusy] = useState(false);
  const act = async (fn: () => Promise<void>, done: string) => {
    setBusy(true);
    try {
      await fn();
      toast.success(done);
      await qc.invalidateQueries({ queryKey: ['item-permissions', itemId] });
      onToggle();
    } catch (e) {
      toast.error(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };
  const sub = [entry.detail, entry.origin === 'direct' ? null : entry.originLabel].filter(Boolean).join(' · ');
  return (
    <View style={[styles.row, { borderBottomColor: c.border }]}>
      <Pressable accessibilityRole="button" disabled={!entry.editable} onPress={onToggle} style={styles.rowHead}>
        <Icon name={entry.principalKind === 'user' || entry.principalKind === 'guest' ? 'account-outline' : 'account-group-outline'} color={c.textMuted} />
        <View style={{ flex: 1, marginLeft: 12 }}>
          <Text numberOfLines={1} style={{ color: c.text, fontSize: 15 }}>
            {entry.principalName}
          </Text>
          {sub ? (
            <Text numberOfLines={1} style={{ color: c.textMuted, fontSize: 12 }}>
              {sub}
            </Text>
          ) : null}
        </View>
        <Text numberOfLines={1} style={{ color: c.textMuted, marginLeft: 8, maxWidth: '35%' }}>
          {entry.levelName}
        </Text>
        {entry.editable ? <Icon name={open ? 'chevron-up' : 'chevron-down'} size={20} color={c.textMuted} /> : null}
      </Pressable>
      {open ? (
        <View style={{ paddingBottom: 12 }}>
          <LevelChips
            levels={levels}
            value={entry.levelId}
            onChange={(id) => id !== entry.levelId && void act(() => driveApi.changeLevel(itemId, entry.id, id), t('access.changed'))}
          />
          <View style={{ flexDirection: 'row', justifyContent: 'flex-end', marginTop: 10 }}>
            <Button
              title={t('access.remove')}
              variant="ghost"
              icon="account-remove-outline"
              loading={busy}
              onPress={() => void act(() => driveApi.revoke(itemId, entry.id), t('access.removed'))}
            />
          </View>
        </View>
      ) : null}
    </View>
  );
}

function ShareAccessBody({ item, onClose }: { item: DriveItem; onClose: () => void }) {
  const c = useColors();
  const qc = useQueryClient();
  const key = ['item-permissions', item.id];
  const access = useQuery({ queryKey: key, queryFn: () => driveApi.itemPermissions(item.id) });
  const levelsQuery = useQuery({ queryKey: ['permission-levels'], queryFn: driveApi.permissionLevels, staleTime: 5 * 60_000 });
  const levels = useMemo(
    () => [...(levelsQuery.data ?? [])].filter((l) => l.code !== 'owner').sort((a, b) => a.sortOrder - b.sortOrder),
    [levelsQuery.data],
  );

  const [term, setTerm] = useState('');
  const [debounced, setDebounced] = useState('');
  useEffect(() => {
    const h = setTimeout(() => setDebounced(term.trim()), 250);
    return () => clearTimeout(h);
  }, [term]);
  const people = useQuery({
    queryKey: ['users', 'lookup', debounced],
    queryFn: ({ signal }) => driveApi.lookupUsers(debounced, signal),
    enabled: debounced.length >= 2,
  });
  const groups = useQuery({
    queryKey: ['user-groups', 'search', debounced],
    queryFn: ({ signal }) => driveApi.lookupGroups(debounced, signal),
    enabled: debounced.length >= 2,
  });
  const searching = people.isFetching || groups.isFetching;
  const noMatch = (people.data ?? []).length === 0 && (groups.data?.items ?? []).length === 0;

  const [invitees, setInvitees] = useState<Invitee[]>([]);
  const [levelId, setLevelId] = useState<string | undefined>();
  const [notify, setNotify] = useState(true);
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [openRow, setOpenRow] = useState<string | null>(null);
  const chosenLevel = levelId ?? levels.find((l) => l.code === 'viewer')?.id ?? levels[0]?.id;

  const add = (inv: Invitee) => {
    setInvitees((p) => (p.some((x) => x.key === inv.key) ? p : [...p, inv]));
    setTerm('');
    setDebounced('');
  };
  const typedEmail = EMAIL.test(term.trim()) ? term.trim().toLowerCase() : null;

  const send = async () => {
    if (!chosenLevel || invitees.length === 0) return;
    setBusy(true);
    try {
      const r = await driveApi.grant(
        item.id,
        invitees.flatMap((i) => (i.target ? [i.target] : [])),
        invitees.flatMap((i) => (i.email ? [i.email] : [])),
        chosenLevel,
        notify,
        message.trim() || null,
      );
      toast.success(t('access.shared', { count: r.granted }));
      setInvitees([]);
      setMessage('');
      await qc.invalidateQueries({ queryKey: key });
    } catch (e) {
      toast.error(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  if (access.isPending) return <ActivityIndicator style={{ margin: 24 }} color={c.primary} />;
  if (access.isError)
    return (
      <View style={styles.body}>
        <Text style={{ color: c.danger }}>{errorMessage(access.error)}</Text>
        <View style={styles.actions}>
          <Button title={t('common.close')} variant="ghost" onPress={onClose} />
        </View>
      </View>
    );
  const data = access.data;

  return (
    <ScrollView style={{ flexGrow: 0 }} contentContainerStyle={styles.body} keyboardShouldPersistTaps="handled">
      {data.canShare ? (
        <>
          <TextInput
            value={term}
            onChangeText={setTerm}
            placeholder={t('access.addPlaceholder')}
            placeholderTextColor={c.textMuted}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="email-address"
            returnKeyType="done"
            onSubmitEditing={() => typedEmail && add({ key: `email:${typedEmail}`, label: typedEmail, email: typedEmail })}
            style={[styles.input, { color: c.text, borderColor: c.border }]}
          />
          {typedEmail ? (
            <Pressable accessibilityRole="button" onPress={() => add({ key: `email:${typedEmail}`, label: typedEmail, email: typedEmail })} style={styles.hit}>
              <Icon name="email-plus-outline" color={c.primary} />
              <Text numberOfLines={1} style={{ color: c.text, marginLeft: 10, flex: 1 }}>
                {t('access.addEmail', { email: typedEmail })}
              </Text>
            </Pressable>
          ) : null}
          {debounced.length >= 2 && searching ? <ActivityIndicator color={c.primary} style={{ marginVertical: 6 }} /> : null}
          {debounced.length >= 2 && !searching && noMatch && !typedEmail ? (
            <Text style={{ color: c.textMuted, marginVertical: 6 }}>{t('access.noMatch')}</Text>
          ) : null}
          {debounced.length >= 2
            ? (people.data ?? []).slice(0, 6).map((u) => (
                <Pressable key={u.id} accessibilityRole="button" onPress={() => add({ key: `user:${u.id}`, label: u.fullName || u.username, target: { kind: 'user', id: u.id } })} style={styles.hit}>
                  <Icon name="account-plus-outline" color={c.primary} />
                  <View style={{ flex: 1, marginLeft: 10 }}>
                    <Text numberOfLines={1} style={{ color: c.text }}>
                      {u.fullName || u.username}
                    </Text>
                    <Text numberOfLines={1} style={{ color: c.textMuted, fontSize: 12 }}>
                      {[u.username, u.organizationName].filter(Boolean).join(' · ')}
                    </Text>
                  </View>
                </Pressable>
              ))
            : null}
          {debounced.length >= 2
            ? (groups.data?.items ?? []).slice(0, 4).map((g) => (
                <Pressable key={g.id} accessibilityRole="button" onPress={() => add({ key: `group:${g.id}`, label: g.name, target: { kind: 'group', id: g.id } })} style={styles.hit}>
                  <Icon name="account-multiple-plus-outline" color={c.primary} />
                  <View style={{ flex: 1, marginLeft: 10 }}>
                    <Text numberOfLines={1} style={{ color: c.text }}>
                      {g.name}
                    </Text>
                    <Text numberOfLines={1} style={{ color: c.textMuted, fontSize: 12 }}>
                      {t('access.group')}
                    </Text>
                  </View>
                </Pressable>
              ))
            : null}
          {invitees.length > 0 ? (
            <>
              <View style={[styles.chips, { marginTop: 8 }]}>
                {invitees.map((i) => (
                  <Pressable
                    key={i.key}
                    accessibilityRole="button"
                    accessibilityLabel={t('access.unpick', { name: i.label })}
                    onPress={() => setInvitees((p) => p.filter((x) => x.key !== i.key))}
                    style={[styles.chip, styles.picked, { borderColor: c.primary }]}
                  >
                    <Text numberOfLines={1} style={{ color: c.text, flexShrink: 1 }}>
                      {i.label}
                    </Text>
                    <Icon name="close" size={16} color={c.textMuted} style={{ marginLeft: 4 }} />
                  </Pressable>
                ))}
              </View>
              <Text style={[styles.label, { color: c.textMuted }]}>{t('access.level')}</Text>
              <LevelChips levels={levels} value={chosenLevel} onChange={setLevelId} />
              <View style={styles.switchRow}>
                <Text style={{ color: c.text, flex: 1 }}>{t('access.notify')}</Text>
                <Switch value={notify} onValueChange={setNotify} trackColor={{ true: c.primary }} />
              </View>
              {notify ? (
                <TextInput
                  value={message}
                  onChangeText={setMessage}
                  placeholder={t('access.message')}
                  placeholderTextColor={c.textMuted}
                  multiline
                  style={[styles.input, { color: c.text, borderColor: c.border, minHeight: 60 }]}
                />
              ) : null}
              <View style={styles.actions}>
                <Button title={t('access.send')} icon="send" loading={busy} disabled={!chosenLevel} onPress={() => void send()} />
              </View>
            </>
          ) : null}
        </>
      ) : (
        <Text style={{ color: c.textMuted, marginBottom: 8 }}>{t('access.cannotShare')}</Text>
      )}

      <Text style={[styles.label, { color: c.textMuted, marginTop: 16 }]}>{t('access.whoHasAccess')}</Text>
      {data.ownerName ? (
        <View style={[styles.row, styles.rowHead, { borderBottomColor: c.border }]}>
          <Icon name="account-star-outline" color={c.textMuted} />
          <Text numberOfLines={1} style={{ color: c.text, fontSize: 15, flex: 1, marginLeft: 12 }}>
            {data.ownerName}
          </Text>
          <Text style={{ color: c.textMuted }}>{t('access.owner')}</Text>
        </View>
      ) : null}
      {data.entries.map((e) => (
        <AccessRow key={e.id} itemId={item.id} entry={e} levels={levels} open={openRow === e.id} onToggle={() => setOpenRow((p) => (p === e.id ? null : e.id))} />
      ))}
      <View style={styles.actions}>
        <Button title={t('common.close')} variant="ghost" onPress={onClose} />
      </View>
    </ScrollView>
  );
}

/** OD-199: share with people from the phone (invite by name or email, change or remove access), like the web share dialog. */
export function ShareAccessSheet({ item, onClose }: { item: DriveItem | null; onClose: () => void }) {
  return (
    <Sheet visible={!!item} onClose={onClose} title={item ? t('access.title', { name: item.name }) : undefined}>
      {item ? <ShareAccessBody key={item.id} item={item} onClose={onClose} /> : null}
    </Sheet>
  );
}

const styles = StyleSheet.create({
  body: { paddingHorizontal: 20, paddingTop: 12, paddingBottom: 8 },
  input: { borderWidth: 1, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, fontSize: 15, marginBottom: 6 },
  hit: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: { borderWidth: 1, borderRadius: 16, paddingHorizontal: 12, paddingVertical: 6, maxWidth: '100%' },
  picked: { flexDirection: 'row', alignItems: 'center' },
  label: { fontSize: 13, marginTop: 14, marginBottom: 6 },
  switchRow: { flexDirection: 'row', alignItems: 'center', marginVertical: 12 },
  row: { borderBottomWidth: StyleSheet.hairlineWidth },
  rowHead: { flexDirection: 'row', alignItems: 'center', paddingVertical: 12 },
  actions: { flexDirection: 'row', justifyContent: 'flex-end', gap: 10, marginTop: 14 },
});

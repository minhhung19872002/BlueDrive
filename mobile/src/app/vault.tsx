import { Stack } from 'expo-router';
import { Pressable } from 'react-native';

import { errorMessage } from '@/api/client';
import { FolderBrowser } from '@/components/FolderBrowser';
import { Icon } from '@/components/ui';
import { VaultLocked } from '@/components/VaultLocked';
import { lockVault } from '@/features/vault';
import { t } from '@/i18n';
import { toast } from '@/store/toast';
import { useVault } from '@/store/vault';
import { useColors } from '@/theme';

/** Personal Vault (OD-013): locked until the person signs in again with two steps, then a drive like My files. */
export default function VaultScreen() {
  const c = useColors();
  const vault = useVault((s) => s.vault);
  if (!vault?.open || !vault.workspaceId) return <VaultLocked />;
  return (
    <>
      <Stack.Screen
        options={{
          headerRight: () => (
            <Pressable
              hitSlop={10}
              accessibilityRole="button"
              accessibilityLabel={t('vault.lock')}
              onPress={() => {
                lockVault()
                  .then(() => toast.success(t('vault.locked')))
                  .catch((e) => toast.error(errorMessage(e)));
              }}
            >
              <Icon name="lock-outline" color={c.text} />
            </Pressable>
          ),
        }}
      />
      <FolderBrowser workspaceId={vault.workspaceId} folderId={null} />
    </>
  );
}

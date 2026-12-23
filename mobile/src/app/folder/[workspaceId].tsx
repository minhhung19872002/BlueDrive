import { useQuery } from '@tanstack/react-query';
import { Stack, useLocalSearchParams } from 'expo-router';

import { driveApi } from '@/api/endpoints';
import { FolderBrowser } from '@/components/FolderBrowser';
import { VaultLocked } from '@/components/VaultLocked';
import { useVault } from '@/store/vault';

/** Duyệt thư mục bất kỳ (cá nhân #71, nhóm #74, thư mục được chia sẻ #72). */
export default function FolderScreen() {
  const { workspaceId, folderId, name } = useLocalSearchParams<{ workspaceId: string; folderId?: string; name?: string }>();
  const fid = folderId ? folderId : null;
  const locked = useVault((s) => s.vault?.workspaceId === workspaceId && !s.vault.open);
  const info = useQuery({ queryKey: ['folder-info', workspaceId, fid], queryFn: () => driveApi.folderInfo(workspaceId, fid), enabled: !locked });
  const title = info.data?.name ?? name ?? '';
  if (locked) return <VaultLocked />;
  return (
    <>
      <Stack.Screen options={{ title }} />
      <FolderBrowser key={`${workspaceId}-${fid ?? 'root'}`} workspaceId={workspaceId} folderId={fid} />
    </>
  );
}

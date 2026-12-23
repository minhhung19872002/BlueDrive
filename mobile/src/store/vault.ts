import { useState } from 'react';
import { create } from 'zustand';

import type { Vault, WorkspaceType } from '@/api/types';

interface VaultState {
  /** What the server said last; null until asked. */
  vault: Vault | null;
  /** The person did something since the server was last told. */
  touched: boolean;
  setVault: (v: Vault | null) => void;
  touch: () => void;
  untouch: () => void;
}

export const useVault = create<VaultState>((set, get) => ({
  vault: null,
  touched: false,
  setVault: (vault) => set({ vault }),
  touch: () => {
    if (!get().touched && get().vault?.open) set({ touched: true });
  },
  untouch: () => set({ touched: false }),
}));

/** Whether something is in the person's vault: nothing there is shared or kept on the phone. */
export const isInVault = (workspaceId: string | null | undefined) => !!workspaceId && useVault.getState().vault?.workspaceId === workspaceId;

/** For a screen that shows one file: true once the vault it is in has closed, also after its data is gone. */
export function useVaultClosed(workspaceType: WorkspaceType | undefined) {
  const open = useVault((s) => s.vault?.open ?? false);
  const [inVault, setInVault] = useState(false);
  if (workspaceType === 'vault' && !inVault) setInVault(true);
  return inVault && !open;
}

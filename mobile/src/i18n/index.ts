import * as SecureStore from 'expo-secure-store';
import { create } from 'zustand';

import { en } from './en';
import { vi } from './vi';

type Leaves<T, P extends string = ''> = {
  [K in keyof T & string]: T[K] extends string ? `${P}${K}` : Leaves<T[K], `${P}${K}.`>;
}[keyof T & string];

export type TKey = Leaves<typeof vi>;

export type AppLanguage = 'en' | 'vi';
const TABLES = { en, vi } as const;
const STORAGE_KEY = 'bd.language';
let current: AppLanguage = 'en';

/** Interface language: English unless the person picked Vietnamese in Settings (never taken from the device). */
export const useLanguage = create<{ lang: AppLanguage; setLanguage: (lang: AppLanguage) => Promise<void> }>((set) => ({
  lang: current,
  setLanguage: async (lang) => {
    current = lang;
    set({ lang });
    await SecureStore.setItemAsync(STORAGE_KEY, lang);
  },
}));

/** Reads the saved choice once at start-up, before the first screen. */
export async function loadLanguage(): Promise<void> {
  const saved = await SecureStore.getItemAsync(STORAGE_KEY).catch(() => null);
  if (saved === 'en' || saved === 'vi') {
    current = saved;
    useLanguage.setState({ lang: saved });
  }
}

/** BCP 47 tag for number formatting. */
export const numberLocale = () => (current === 'vi' ? 'vi-VN' : 'en-US');

/** Looks a string up by "group.key" in the current language, replacing {name} parameters; {name|file|files} is the word for that number. */
export function t(key: TKey, params?: Record<string, string | number>): string {
  let node: unknown = TABLES[current];
  for (const part of key.split('.')) node = (node as Record<string, unknown>)[part];
  let s = typeof node === 'string' ? node : key;
  if (params) {
    s = s.replace(/\{(\w+)\|([^|}]*)\|([^}]*)\}/g, (_, k: string, one: string, many: string) => (Number(params[k]) === 1 ? one : many));
    for (const [k, v] of Object.entries(params)) s = s.split(`{${k}}`).join(String(v));
  }
  return s;
}

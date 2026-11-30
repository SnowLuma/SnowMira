import type { Profile } from '../model';

export interface SettingEditor {
  kind: 'env' | 'toml' | 'proxy';
  profile: Profile;
  value: string;
}
export interface CreatePrefill {
  endpoint: string;
  apiKey: string;
}
export type Editor = SettingEditor
  | { kind: 'create'; profile?: Profile; prefill?: CreatePrefill }
  | { kind: 'rename' | 'unlink' | 'set-key' | 'import-auth'; profile: Profile };

export interface EditorActions {
  close(): void;
  saved(message: string, id?: string, checkKey?: boolean): Promise<void>;
}

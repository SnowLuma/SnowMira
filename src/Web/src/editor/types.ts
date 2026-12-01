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
  | { kind: 'create'; prefill?: CreatePrefill }
  | { kind: 'edit-tool'; profile: Profile; toolKind: 'skill' | 'rule' | 'agents'; itemId: string; value: string }
  | { kind: 'unlink' | 'import-auth'; profile: Profile };

export interface EditorActions {
  close(): void;
  saved(message: string, id?: string): Promise<void>;
}

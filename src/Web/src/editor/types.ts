import type { Profile } from '../model';

export interface SettingEditor {
  kind: 'env' | 'toml' | 'proxy';
  profile: Profile;
  value: string;
}
export type Editor = SettingEditor
  | { kind: 'create'; profile?: Profile }
  | { kind: 'rename' | 'unlink' | 'set-key'; profile: Profile };

export interface EditorActions {
  close(): void;
  saved(message: string, id?: string, checkKey?: boolean): Promise<void>;
}

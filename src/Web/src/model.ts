export const cx = (...names: Array<string | false | undefined>) => names.filter(Boolean).join(' ');

export interface Group { id: string; name: string }
export interface Profile extends Group {
  root: string; groupId: string | null; customIcon: boolean; shortcutEnabled: boolean; shortcutError: string | null;
  paths: { home: string; desktop: string; workspace: string }; exists: boolean;
  client: { executable: string | null; error: string | null };
  model: string | null; mode: keyof typeof accessModes | null; endpoint: string | null;
  proxy: string | null;
  installationId: string | null;
  oauthInterceptEnabled: boolean;
  browserCommandTemplate: string | null;
  keyState: 'missing' | 'saved' | null;
  error: string | null;
}
export interface Running { pids: Record<string, number>; error: string | null; version: number }
export interface Preferences { windowLabelsEnabled: boolean; transparentBackground: boolean; backgroundTransparency: number; codexExecutable: string | null; environmentDirectory: string | null; autoStartPrompted: boolean; customBackground: string | null; autoManageShortcuts: boolean; autoApplySystemProxy: boolean }
export type Appearance = Pick<Preferences, 'transparentBackground' | 'backgroundTransparency'>;
export interface State {
  app: { version: string; installed: boolean };
  profiles: Profile[]; groups: Group[]; ungroupedIndex: number | null; ungroupedName: string | null; client: { executable: string | null; error: string | null };
  running: Running; preferences: Preferences; autoStartEnabled: boolean; backdropAvailable: boolean; defaultParent: string;
}
export interface UpdateRelease { version: string; size: number }
export const accessModes = { 'api-key': 'API Key 接入', oauth: '官方 OAuth', external: '自定义配置' } as const;
export const ungrouped = { id: 'ungrouped', name: '未分组' };

export function profileStatus(profile: Profile, running: Running) {
  if (running.error) return { label: '状态未知', tone: 'problem' };
  if (running.pids[profile.id]) return { label: '运行中', tone: 'live' };
  if (!profile.exists) return { label: '目录不可用', tone: 'problem' };
  if (profile.error) return { label: '需要检查', tone: 'problem' };
  return { label: '未运行', tone: 'idle' };
}

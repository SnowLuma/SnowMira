import { send } from '../bridge';
import type { Profile } from '../model';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

export function ProfileForm({ profile, close, saved }: EditorActions & { profile: Profile }) {
  return <FormPage id="unlink" title="从列表移除环境" backLabel={profile.name} confirm="移除环境"
    danger close={close} submit={async () => {
      await saved(await send<string>('unlink', { id: profile.id }));
    }}>
    <p className="muted" id="unlink-description">将「{profile.name}」从管理列表移除，并删除对应的桌面快捷方式。环境目录及会话将保留在磁盘上。</p>
  </FormPage>;
}

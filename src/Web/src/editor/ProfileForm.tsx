import { send } from '../bridge';
import { LineInput } from '../components/LineInput';
import type { Profile } from '../model';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

export function ProfileForm({ kind, profile, close, saved }: EditorActions & { kind: 'rename' | 'unlink'; profile: Profile }) {
  const rename = kind === 'rename';
  return <FormPage id={kind} title={rename ? '重命名环境' : '从列表移除环境'} backLabel={profile.name} confirm={rename ? '保存' : '移除环境'}
    danger={!rename} close={close} submit={async form => {
      await saved(await send<string>(kind, { id: profile.id, name: form.get('name') }));
    }}>
    {rename ? <label>环境名称<LineInput name="name" data-focus="" defaultValue={profile.name} autoComplete="off" maxLength={60} required/></label>
      : <p className="muted" id="unlink-description">将「{profile.name}」从管理列表移除，并删除对应的桌面快捷方式。环境目录及会话将保留在磁盘上。</p>}
  </FormPage>;
}

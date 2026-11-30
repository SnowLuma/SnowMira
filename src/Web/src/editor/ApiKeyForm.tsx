import { send } from '../bridge';
import { LineInput } from '../components/LineInput';
import type { Profile } from '../model';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

export function ApiKeyForm({ profile, close, saved }: EditorActions & { profile: Profile }) {
  const replacing = profile.keyState === 'saved';
  return <FormPage id="api-key" title={replacing ? '更换 API 密钥' : '设置 API 密钥'} backLabel={profile.name}
    confirm="保存密钥" close={close} submit={async form => {
      const message = await send<string>('set-key', { id: profile.id, key: form.get('key') });
      await saved(message);
    }}>
    {({ error }) => <><div className="key-target"><strong>{profile.name}</strong>
      {profile.endpoint && <span className="path" title={profile.endpoint}>{profile.endpoint}</span>}
    </div>
    <div><label htmlFor="api-key-value">{replacing ? '新密钥' : 'API 密钥'}</label>
      <LineInput id="api-key-value" name="key" type="text" autoComplete="off"
        spellCheck={false} autoCapitalize="none" data-focus="" maxLength={8192} required aria-invalid={error ? true : undefined} aria-describedby="api-key-error"/>
    </div></>}
  </FormPage>;
}

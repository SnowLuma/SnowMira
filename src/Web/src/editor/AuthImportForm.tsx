import { send } from '../bridge';
import type { Profile } from '../model';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

interface Props extends EditorActions {
  profile: Profile;
}

export function AuthImportForm({ profile, close, saved }: Props) {
  return (
    <FormPage
      id="import-auth"
      title="导入 JSON 凭证"
      backLabel={profile.name}
      confirm="导入并应用"
      close={close}
      submit={async (form) => {
        const message = await send<string>('import-auth-json', { id: profile.id, value: form.get('value') });
        await saved(message);
      }}
    >
      <label className="settings-field">
        <span className="env-path">支持官方 auth.json、CPA 或 Sub2Api 格式</span>
        <textarea
          className="settings-input"
          name="value"
          data-focus=""
          rows={12}
          placeholder="粘贴 JSON 配置内容"
          spellCheck={false}
          required
        />
      </label>
    </FormPage>
  );
}

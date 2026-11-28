import { send } from '../bridge';
import { LineInput } from '../components/LineInput';
import type { Profile } from '../model';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

interface Props extends EditorActions {
  profile: Profile;
  value: string;
}

export function ProxyForm({ profile, value, close, saved }: Props) {
  return (
    <FormPage
      id="proxy"
      title="设置代理"
      backLabel={profile.name}
      confirm="保存"
      close={close}
      submit={async (form) => {
        const message = await send<string>('save-proxy', { id: profile.id, value: form.get('value') });
        await saved(message);
      }}
    >
      <label>
        代理地址
        <LineInput
          name="value"
          data-focus=""
          defaultValue={value}
          placeholder="http://127.0.0.1:7890"
          autoComplete="off"
          spellCheck={false}
          autoCapitalize="none"
        />
      </label>
    </FormPage>
  );
}

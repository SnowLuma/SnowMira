import { send } from '../bridge';
import type { Profile } from '../model';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

interface Props extends EditorActions {
  profile: Profile;
  kind: 'skill' | 'rule' | 'agents';
  itemId: string;
  value: string;
}

export function ToolEditorForm({ profile, kind, itemId, value, close, saved }: Props) {
  const title = kind === 'skill' ? `编辑 Skill · ${itemId}` : `编辑 ${itemId}`;
  return (
    <FormPage
      id="edit-tool"
      title={title}
      backLabel={profile.name}
      confirm="保存"
      close={close}
      submit={async (form) => {
        const message = await send<string>('save-tool', {
          id: profile.id,
          kind,
          itemId,
          value: form.get('value')
        });
        await saved(message);
      }}
    >
      <label className="settings-field">
        <textarea
          className="settings-input"
          name="value"
          data-focus=""
          rows={18}
          defaultValue={value}
          spellCheck={false}
        />
      </label>
    </FormPage>
  );
}

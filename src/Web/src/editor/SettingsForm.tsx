import { send } from '../bridge';
import { LineTextarea } from '../components/LineInput';
import { FormPage } from './FormPage';
import type { EditorActions, SettingEditor } from './types';

export function SettingsForm({ editor, close, saved }: EditorActions & { editor: Exclude<SettingEditor, { kind: 'proxy' }> }) {
  const { kind, value, profile } = editor;
  const isToml = kind === 'toml';
  const filename = isToml ? 'config.toml' : '.env';
  return (
    <FormPage
      id={kind}
      title={'编辑 ' + filename}
      backLabel={profile.name}
      confirm="保存"
      close={close}
      submit={async (form) => {
        const message = await send<string>('save-' + kind, { id: profile.id, value: form.get('value') });
        await saved(message);
      }}
    >
      <label>
        <span className="env-path">{profile.paths.home + '\\' + filename}</span>
        <LineTextarea
          name="value"
          defaultValue={value}
          rows={isToml ? 21 : 10}
          data-focus=""
          autoComplete="off"
          spellCheck={false}
          autoCapitalize="none"
          wrap={isToml ? 'off' : 'soft'}
          onKeyDown={(event) => {
            if (isToml && event.key === 'Tab' && !event.shiftKey && !event.ctrlKey) {
              event.preventDefault();
              const input = event.currentTarget;
              input.setRangeText('\t', input.selectionStart, input.selectionEnd, 'end');
            }
          }}
          placeholder={isToml ? undefined : 'NAME=value'}
        />
      </label>
    </FormPage>
  );
}

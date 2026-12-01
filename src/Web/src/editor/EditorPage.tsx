import type { State } from '../model';
import { AuthImportForm } from './AuthImportForm';
import { ConnectionForm } from './ConnectionForm';
import { ProfileForm } from './ProfileForm';
import { ProxyForm } from './ProxyForm';
import { SettingsForm } from './SettingsForm';
import { ToolEditorForm } from './ToolEditorForm';
import type { EditorActions, Editor } from './types';

export function EditorPage({ editor, state, ...actions }: EditorActions & { editor: Editor; state: State }) {
  switch (editor.kind) {
    case 'proxy':
      return <ProxyForm {...actions} profile={editor.profile} value={editor.value} />;
    case 'env':
    case 'toml':
      return <SettingsForm {...actions} editor={editor} />;
    case 'import-auth':
      return <AuthImportForm {...actions} profile={editor.profile} />;
    case 'edit-tool':
      return <ToolEditorForm {...actions} profile={editor.profile} kind={editor.toolKind} itemId={editor.itemId} value={editor.value} />;
    case 'create':
      return <ConnectionForm {...actions} prefill={editor.prefill} groups={state.groups} defaultParent={state.defaultParent} />;
    case 'unlink':
      return <ProfileForm {...actions} profile={editor.profile} />;
  }
}

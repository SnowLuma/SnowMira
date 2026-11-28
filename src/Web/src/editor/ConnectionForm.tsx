import { useState } from 'react';
import { pickDirectory, send } from '../bridge';
import { ungrouped, type Group, type Profile } from '../model';
import { groupColor } from '../directory/catalog';
import { SelectMenu } from '../components/DropdownMenu';
import { DirectoryInput } from '../components/DirectoryInput';
import { LineInput } from '../components/LineInput';
import { FormPage } from './FormPage';
import type { EditorActions } from './types';

interface Props extends EditorActions {
  profile?: Profile;
  groups: Group[];
  defaultParent: string;
}

function suggestedDirectory(parent: string, name: string) {
  const prefix = parent.replace(/[\\/]+$/, '') + '\\';
  const child = name.trim().replace(/[<>:"/\\|?*\x00-\x1f]/g, '_');
  return child ? prefix + child : prefix;
}

export function ConnectionForm({ profile, groups, defaultParent, close, saved }: Props) {
  const [mode, setMode] = useState(profile ? profile.mode : 'api-key');
  const [name, setName] = useState('');
  const [groupId, setGroupId] = useState('');
  const [keyVisible, setKeyVisible] = useState(false);
  const [manualDirectory, setManualDirectory] = useState<string | null>(null);
  const directory = manualDirectory ?? suggestedDirectory(defaultParent, name);
  return <FormPage id="create" title={profile ? '编辑接入与模型' : '新建环境'} backLabel={profile?.name ?? '项目管理'}
    confirm={profile ? '保存' : '创建'} submitId="connection-submit" close={close} submit={async form => {
      const fields = Object.fromEntries(form);
      if (profile) {
        const message = await send<string>('edit-connection', { ...fields, id: profile.id });
        await saved(message, undefined, true);
      } else {
        const result = await send<{ id: string; shortcutEnabled: boolean }>('create', { ...fields, groupId: fields.groupId || null });
        await saved(result.shortcutEnabled ? '环境和桌面快捷方式已创建。' : '环境已创建。', result.id, true);
      }
    }}>
    {({ perform }) => <>
      {!profile && <section className="editor-section"><h2>环境</h2><div className="environment-location">
        <div className="environment-identity">
          <label id="environment-name">环境名称<LineInput name="name" value={name} onChange={e => setName(e.currentTarget.value)}
            data-focus="" autoComplete="off" maxLength={60} placeholder="例如：个人工作" required/></label>
          {groups.length > 0 && <div className="connection-row" id="create-group-field"><span>分组</span>
            <SelectMenu
              id="create-group"
              name="groupId"
              label="分组"
              value={groupId}
              onChange={setGroupId}
              options={[
                { value: '', label: ungrouped.name, swatch: groupColor(ungrouped.id) },
                ...groups.map((g) => ({ value: g.id, label: g.name, swatch: groupColor(g.id) }))
              ]}
            /></div>}
        </div>
        <div className="environment-directory">
          <label htmlFor="environment-root">环境目录</label>
          <DirectoryInput id="environment-root" name="root" value={directory}
            placeholder={suggestedDirectory(defaultParent, '环境名称')} onChange={setManualDirectory}
            onBrowse={() => perform(async () => {
              const path = await pickDirectory(directory || defaultParent);
              if (path) setManualDirectory(path);
            })}/>
          {manualDirectory !== null && <button type="button" className="text-button" onClick={() => setManualDirectory(null)}>跟随名称</button>}
        </div>
      </div></section>}
      <section className="editor-section">{!profile && <h2>接入与模型</h2>}<div className="connection-fields">
        <div className="connection-row">
          <span id="mode-label">接入方式</span>
          <div className="mode-options" role="radiogroup" aria-labelledby="mode-label">
            <label><input type="radio" name="mode" value="api-key" required checked={mode === 'api-key'}
              onChange={() => setMode('api-key')}/><span>API Key</span></label>
            <label><input type="radio" name="mode" value="oauth" checked={mode === 'oauth'}
              onChange={() => setMode('oauth')}/><span>官方 OAuth</span></label>
          </div>
        </div>
        <label className="connection-row" id="custom-endpoint" hidden={mode !== 'api-key'}>API 地址<LineInput name="endpoint" defaultValue={profile?.endpoint ?? ''}
          disabled={mode !== 'api-key'} placeholder="https://api.openai.com/v1" maxLength={2048} autoComplete="off"/></label>
        {!profile && (
          <label className="connection-row" id="create-api-key" hidden={mode !== 'api-key'}>
            API 密钥
            <div className="key-input">
              <LineInput
                name="apiKey"
                type={keyVisible ? 'text' : 'password'}
                disabled={mode !== 'api-key'}
                required={mode === 'api-key'}
                placeholder="sk-..."
                autoComplete="off"
                spellCheck={false}
                autoCapitalize="none"
                maxLength={8192}
              />
              <button
                type="button"
                className="text-button"
                aria-label={keyVisible ? '隐藏密钥' : '显示密钥'}
                onClick={() => setKeyVisible((v) => !v)}
              >
                {keyVisible ? '隐藏' : '显示'}
              </button>
            </div>
          </label>
        )}
        <label className="connection-row" hidden={mode !== 'api-key'}>模型 ID<LineInput name="model" data-focus={profile ? '' : undefined} defaultValue={profile?.model ?? ''}
          disabled={mode !== 'api-key'} placeholder="可选" autoComplete="off" maxLength={160}/></label>
      </div></section>
    </>}
  </FormPage>;
}

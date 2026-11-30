import { useEffect, useRef, useState } from 'react';
import { pickDirectory, send } from '../bridge';
import { ungrouped, type Group, type Profile } from '../model';
import { groupColor } from '../directory/catalog';
import { SelectMenu } from '../components/DropdownMenu';
import { DirectoryInput } from '../components/DirectoryInput';
import { LineInput } from '../components/LineInput';
import { FormPage } from './FormPage';
import { IconEditorPage } from './IconEditorPage';
import type { CreatePrefill, EditorActions } from './types';

const VALID_ICON_SIZES = new Set([32, 64, 128, 256]);
type IconPickResult = { dataUrl: string; width: number; height: number; isIco: boolean };

interface Props extends EditorActions {
  profile?: Profile;
  prefill?: CreatePrefill;
  groups: Group[];
  defaultParent: string;
}

function suggestedDirectory(parent: string, name: string) {
  const prefix = parent.replace(/[\\/]+$/, '') + '\\';
  const child = name.trim().replace(/[<>:"/\\|?*\x00-\x1f]/g, '_');
  return child ? prefix + child : prefix;
}

export function ConnectionForm({ profile, prefill, groups, defaultParent, close, saved }: Props) {
  const [mode, setMode] = useState(profile ? profile.mode : 'api-key');
  const [name, setName] = useState(profile?.name ?? '');
  const [endpoint, setEndpoint] = useState(profile?.endpoint ?? prefill?.endpoint ?? '');
  const [groupId, setGroupId] = useState(profile?.groupId ?? '');
  const [manualDirectory, setManualDirectory] = useState<string | null>(null);
  const [iconData, setIconData] = useState<string | null>(null);
  const [iconMeta, setIconMeta] = useState<{ width: number; height: number; isIco?: boolean } | null>(null);
  const [iconEditor, setIconEditor] = useState<{ sourceUrl: string; width: number; height: number } | null>(null);
  const [iconError, setIconError] = useState<string | null>(null);
  const [pickingIcon, setPickingIcon] = useState(false);
  const [fetchingIcon, setFetchingIcon] = useState(false);
  const nameEditedRef = useRef(false);
  const directory = manualDirectory ?? suggestedDirectory(defaultParent, name);

  useEffect(() => {
    if (profile || !prefill?.endpoint) return;
    let active = true;
    void send<{ title: string }>('fetch-site-title', { path: prefill.endpoint })
      .then((res) => {
        if (active && !nameEditedRef.current && res.title) setName(res.title);
      })
      .catch(() => {});
    return () => { active = false; };
  }, [profile, prefill?.endpoint]);

  function applyDecodedIcon(res: IconPickResult) {
    setIconError(null);
    if (res.isIco) {
      setIconData(res.dataUrl);
      setIconMeta({ width: 0, height: 0, isIco: true });
      return;
    }
    if (res.width > 0 && res.width === res.height && VALID_ICON_SIZES.has(res.width)) {
      setIconData(res.dataUrl);
      setIconMeta({ width: res.width, height: res.height });
      return;
    }
    if (res.width > 0 && res.height > 0) {
      setIconEditor({ sourceUrl: res.dataUrl, width: res.width, height: res.height });
      return;
    }
    const img = new Image();
    img.onload = () => {
      const w = img.naturalWidth || 256;
      const h = img.naturalHeight || 256;
      setIconEditor({ sourceUrl: res.dataUrl, width: w, height: h });
    };
    img.onerror = () => setIconError('无法读取所选图片，请选择有效的图片文件。');
    img.src = res.dataUrl;
  }

  async function pickLocalIcon() {
    setIconError(null);
    setPickingIcon(true);
    try {
      const res = await send<IconPickResult | null>('pick-icon-image');
      if (res) applyDecodedIcon(res);
    } catch (error) {
      setIconError(error instanceof Error ? error.message : '读取图片文件失败。');
    } finally {
      setPickingIcon(false);
    }
  }

  async function fetchSiteIcon() {
    setIconError(null);
    setFetchingIcon(true);
    try {
      const res = await send<IconPickResult>('fetch-site-icon', { path: endpoint });
      applyDecodedIcon(res);
    } catch (error) {
      setIconError(error instanceof Error ? error.message : '获取网站图标失败。');
    } finally {
      setFetchingIcon(false);
    }
  }

  if (iconEditor) {
    return (
      <IconEditorPage
        sourceUrl={iconEditor.sourceUrl}
        sourceWidth={iconEditor.width}
        sourceHeight={iconEditor.height}
        backLabel="新建环境"
        onCancel={() => setIconEditor(null)}
        onConfirm={async (pngUrl, size) => {
          try {
            const previewUrl = await send<string>('store-icon-preview', { value: pngUrl });
            setIconData(previewUrl);
          } catch {
            setIconData(pngUrl);
          }
          setIconMeta({ width: size, height: size });
          setIconEditor(null);
        }}
      />
    );
  }

  return <FormPage id="create" title={profile ? '编辑环境' : '新建环境'} backLabel={profile?.name ?? '项目管理'}
    confirm={profile ? '保存' : '创建'} submitId="connection-submit" close={close} submit={async form => {
      const fields = Object.fromEntries(form);
      if (profile) {
        const message = await send<string>('edit-environment', { ...fields, id: profile.id, groupId: fields.groupId || null });
        await saved(message, undefined, true);
      } else {
        const result = await send<{ id: string; shortcutEnabled: boolean }>('create', {
          ...fields,
          groupId: fields.groupId || null,
          iconData
        });
        await saved(result.shortcutEnabled ? '环境和桌面快捷方式已创建。' : '环境已创建。', result.id, true);
      }
    }}>
    {({ perform }) => <>
      <section className="editor-section"><h2>环境</h2><div className="environment-location">
        <div className="environment-identity">
          <label id="environment-name">环境名称<LineInput name="name" value={name} onChange={e => { nameEditedRef.current = true; setName(e.currentTarget.value); }}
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
        {!profile && <div className="environment-directory">
          <label htmlFor="environment-root">环境目录</label>
          <DirectoryInput id="environment-root" name="root" value={directory}
            placeholder={suggestedDirectory(defaultParent, '环境名称')} onChange={setManualDirectory}
            onBrowse={() => perform(async () => {
              const path = await pickDirectory(directory || defaultParent);
              if (path) setManualDirectory(path);
            })}/>
          {manualDirectory !== null && <button type="button" className="text-button" onClick={() => setManualDirectory(null)}>跟随名称</button>}
        </div>}
        {!profile && <div className="connection-row icon-picker-row">
          <span>环境图标</span>
          <div className="icon-picker-field">
            {iconData ? (
              <img className="icon-picker-thumb" src={iconData} alt="图标预览" />
            ) : (
              <div className="icon-picker-initial" aria-hidden="true">
                {Array.from(name.trim())[0] || 'S'}
              </div>
            )}
            <div className="icon-picker-actions">
              <button type="button" className="icon-picker-btn" disabled={pickingIcon} onClick={() => void pickLocalIcon()}>
                {pickingIcon ? '读取中…' : '选择图片'}
              </button>
              {mode === 'api-key' && (
                <button
                  type="button"
                  className="icon-picker-btn"
                  disabled={fetchingIcon || !endpoint.trim()}
                  onClick={() => void fetchSiteIcon()}
                >
                  {fetchingIcon ? '获取中…' : '获取网站图标'}
                </button>
              )}
              {iconData && !iconMeta?.isIco && (
                <button
                  type="button"
                  className="icon-picker-btn"
                  onClick={() => setIconEditor({ sourceUrl: iconData, width: iconMeta?.width || 128, height: iconMeta?.height || 128 })}
                >
                  裁剪
                </button>
              )}
              {iconData && (
                <button
                  type="button"
                  className="icon-picker-btn is-muted"
                  onClick={() => { setIconData(null); setIconMeta(null); setIconError(null); }}
                >
                  恢复默认
                </button>
              )}
            </div>
            {iconMeta && !iconMeta.isIco && <span className="icon-size-tag">{iconMeta.width}×{iconMeta.height}</span>}
          </div>
          {iconError && <p className="icon-picker-error">{iconError}</p>}
        </div>}
      </div></section>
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
        <label className="connection-row" id="custom-endpoint" hidden={mode !== 'api-key'}>API 地址<LineInput name="endpoint" value={endpoint} onChange={e => setEndpoint(e.currentTarget.value)}
          disabled={mode !== 'api-key'} placeholder="https://api.openai.com/v1" maxLength={2048} autoComplete="off"/></label>
        <label className="connection-row" id="create-api-key" hidden={mode !== 'api-key'}>
          API 密钥
          <LineInput
            name="apiKey"
            type="text"
            defaultValue={prefill?.apiKey ?? ''}
            disabled={mode !== 'api-key'}
            required={mode === 'api-key' && !profile}
            placeholder={profile?.keyState === 'saved' ? '留空保持不变' : 'sk-...'}
            autoComplete="off"
            spellCheck={false}
            autoCapitalize="none"
            maxLength={8192}
          />
        </label>
        <label className="connection-row" hidden={mode !== 'api-key'}>模型 ID<LineInput name="model" defaultValue={profile?.model ?? ''}
          disabled={mode !== 'api-key'} placeholder="可选" autoComplete="off" maxLength={160}/></label>
      </div></section>
    </>}
  </FormPage>;
}

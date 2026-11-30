import { useState } from 'react';
import { send } from '../../bridge';
import type { Profile } from '../../model';
import { LineInput } from '../LineInput';
import type { ProfileAction } from './types';

interface Props {
  profile: Profile;
  busy: string | null;
  hidden: boolean;
  action(action: ProfileAction): void;
  toggleShortcut(enabled: boolean): void;
  toggleOAuthIntercept(enabled: boolean): void;
  saveBrowserCommand(template: string | null): Promise<unknown>;
  notify(message: string, shouldRefresh?: boolean): void;
  saveInstallationId(value: string | null): Promise<unknown>;
}

export function MiscTab({
  profile: p,
  busy,
  hidden,
  action,
  toggleShortcut,
  toggleOAuthIntercept,
  saveBrowserCommand,
  notify,
  saveInstallationId
}: Props) {
  const [draftTemplate, setDraftTemplate] = useState<string | null>(null);
  const [draftInstallId, setDraftInstallId] = useState<string | null>(null);
  const [focused, setFocused] = useState(false);
  const browserTemplate = draftTemplate ?? p.browserCommandTemplate ?? '';
  const installId = draftInstallId ?? p.installationId ?? '';
  const showPresets = focused && browserTemplate.length === 0;

  async function runExport(actionName: string, body: Record<string, unknown>) {
    try { notify(await send<string>(actionName, { id: p.id, ...body })); }
    catch (e) { notify((e as Error).message); }
  }

  return (
    <section className="misc-panel" role="tabpanel" id="panel-misc" aria-labelledby="tab-misc" hidden={hidden}>
      <dl className="profile-fields network-fields">
        <div className="shortcut-row">
          <dt>桌面快捷方式</dt>
          <dd className="shortcut-controls">
            <input
              id="profile-shortcut"
              className="switch"
              type="checkbox"
              role="switch"
              aria-label="桌面快捷方式"
              disabled={!!busy}
              checked={p.shortcutEnabled}
              onChange={(e) => toggleShortcut(e.currentTarget.checked)}
            />
            {p.shortcutEnabled && (
              <span className="shortcut-actions">
                <button type="button" className="button small" disabled={!!busy} onClick={() => action('repair-shortcut')}>
                  修复
                </button>
                <button type="button" className="button small" disabled={!!busy} onClick={() => action('locate-shortcut')}>
                  定位
                </button>
              </span>
            )}
          </dd>
        </div>
        <div className="shortcut-row">
          <dt>OAuth 拦截</dt>
          <dd className="shortcut-controls">
            <input
              id="oauth-intercept"
              className="switch"
              type="checkbox"
              role="switch"
              aria-label="OAuth 启动拦截"
              disabled={!p.exists || !!busy}
              checked={p.oauthInterceptEnabled}
              onChange={(e) => toggleOAuthIntercept(e.currentTarget.checked)}
            />
          </dd>
        </div>
        <div>
          <dt>浏览器模板</dt>
          <dd>
            <form
              className="template-form"
              onSubmit={(e) => {
                e.preventDefault();
                void saveBrowserCommand(browserTemplate).then(() => setDraftTemplate(null));
              }}
            >
              <div className="template-input-row">
                <div className="template-combo">
                  <LineInput
                    id="browser-command-template"
                    value={browserTemplate}
                    disabled={!p.exists || !!busy}
                    placeholder='msedge.exe --inprivate "{url}"'
                    autoComplete="off"
                    spellCheck={false}
                    autoCapitalize="none"
                    onFocus={() => setFocused(true)}
                    onBlur={() => setFocused(false)}
                    onChange={(e) => setDraftTemplate(e.currentTarget.value)}
                  />
                  {showPresets && (
                    <div className="template-dropdown" role="listbox" aria-label="浏览器模板预设">
                      <button
                        type="button"
                        onMouseDown={(e) => {
                          e.preventDefault();
                          setDraftTemplate('msedge.exe --inprivate "{url}"');
                          setFocused(false);
                        }}
                      >
                        <span>Edge 无痕</span>
                        <small className="mono">msedge.exe --inprivate &quot;{'{url}'}&quot;</small>
                      </button>
                      <button
                        type="button"
                        onMouseDown={(e) => {
                          e.preventDefault();
                          setDraftTemplate('chrome.exe --incognito "{url}"');
                          setFocused(false);
                        }}
                      >
                        <span>Chrome 无痕</span>
                        <small className="mono">chrome.exe --incognito &quot;{'{url}'}&quot;</small>
                      </button>
                    </div>
                  )}
                </div>
                <button type="submit" className="button small primary" disabled={!p.exists || !!busy}>
                  保存
                </button>
                {(browserTemplate.length > 0 || p.browserCommandTemplate) && (
                  <button
                    type="button"
                    className="button small"
                    disabled={!p.exists || !!busy}
                    onClick={() => void saveBrowserCommand(null).then(() => setDraftTemplate(null))}
                  >
                    清空
                  </button>
                )}
              </div>
            </form>
          </dd>
        </div>
        <div>
          <dt>凭证配置</dt>
          <dd className="auth-actions">
            <div className="shortcut-actions">
              <button type="button" className="button small" disabled={!p.exists || !!busy} onClick={() => void runExport('export-auth-json', { format: 'official' })}>
                提取官方 JSON
              </button>
              <button type="button" className="button small" disabled={!p.exists || !!busy} onClick={() => void runExport('export-auth-json', { format: 'cpa' })}>
                提取 CPA JSON
              </button>
              <button type="button" className="button small" disabled={!p.exists || !!busy} onClick={() => void runExport('export-auth-json', { format: 'sub2api' })}>
                提取 Sub2Api JSON
              </button>
              <button type="button" className="button small" disabled={!p.exists || !!busy} onClick={() => void runExport('copy-protocol-uri', {})}>
                复制 snowmra://
              </button>
              <button type="button" className="button small primary" disabled={!p.exists || !!busy} onClick={() => action('import-auth')}>
                导入 JSON
              </button>
            </div>
          </dd>
        </div>
        <div>
          <dt>Install ID</dt>
          <dd>
            <form
              className="template-form"
              onSubmit={(e) => {
                e.preventDefault();
                void saveInstallationId(installId).then(() => setDraftInstallId(null));
              }}
            >
              <div className="template-input-row">
                <div className="template-combo">
                  <LineInput
                    id="installation-id"
                    value={installId}
                    disabled={!p.exists || !!busy}
                    placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
                    autoComplete="off"
                    spellCheck={false}
                    autoCapitalize="none"
                    onChange={(e) => setDraftInstallId(e.currentTarget.value)}
                  />
                </div>
                <button type="submit" className="button small primary" disabled={!p.exists || !!busy}>
                  保存
                </button>
                <button
                  type="button"
                  className="button small"
                  disabled={!p.exists || !!busy}
                  onClick={() => void saveInstallationId(null).then(() => setDraftInstallId(null))}
                >
                  随机生成
                </button>
              </div>
            </form>
          </dd>
        </div>
      </dl>
    </section>
  );
}

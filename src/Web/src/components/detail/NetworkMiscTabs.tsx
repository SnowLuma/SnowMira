import { useState } from 'react';
import type { Profile } from '../../model';
import { LineInput } from '../LineInput';
import type { ProfileAction } from './types';

export function NetworkTab({
  profile: p,
  busy,
  hidden,
  action
}: {
  profile: Profile;
  busy: string | null;
  hidden: boolean;
  action(action: ProfileAction): void;
}) {
  return (
    <section className="network-panel" role="tabpanel" id="panel-network" aria-labelledby="tab-network" hidden={hidden}>
      <dl className="profile-fields network-fields">
        <div>
          <dt>环境代理</dt>
          <dd className="network-row">
            <span className="mono">{p.proxy || '未设置'}</span>
            <span className="shortcut-actions">
              <button type="button" id="edit-proxy" className="button small" disabled={!p.exists || !!busy} onClick={() => action('proxy')}>
                编辑代理
              </button>
            </span>
          </dd>
        </div>
      </dl>
    </section>
  );
}

export function MiscTab({
  profile: p,
  busy,
  hidden,
  action,
  toggleShortcut,
  toggleOAuthIntercept,
  saveBrowserCommand
}: {
  profile: Profile;
  busy: string | null;
  hidden: boolean;
  action(action: ProfileAction): void;
  toggleShortcut(enabled: boolean): void;
  toggleOAuthIntercept(enabled: boolean): void;
  saveBrowserCommand(template: string | null): Promise<unknown>;
}) {
  const [draftTemplate, setDraftTemplate] = useState<string | null>(null);
  const browserTemplate = draftTemplate ?? p.browserCommandTemplate ?? '';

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
                <LineInput
                  id="browser-command-template"
                  value={browserTemplate}
                  disabled={!p.exists || !!busy}
                  placeholder='msedge.exe --inprivate "{url}"'
                  autoComplete="off"
                  spellCheck={false}
                  autoCapitalize="none"
                  onChange={(e) => setDraftTemplate(e.currentTarget.value)}
                />
                <button type="submit" className="button small primary" disabled={!p.exists || !!busy}>
                  保存
                </button>
              </div>
              <div className="template-footer">
                <span className="field-hint">{'{url}'} 为占位符，留空则复制链接</span>
                <div className="template-presets">
                  <button
                    type="button"
                    className="button small"
                    disabled={!p.exists || !!busy}
                    onClick={() => setDraftTemplate('msedge.exe --inprivate "{url}"')}
                  >
                    Edge 无痕
                  </button>
                  <button
                    type="button"
                    className="button small"
                    disabled={!p.exists || !!busy}
                    onClick={() => setDraftTemplate('chrome.exe --incognito "{url}"')}
                  >
                    Chrome 无痕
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
              </div>
            </form>
          </dd>
        </div>
      </dl>
    </section>
  );
}

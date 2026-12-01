import { useEffect, useRef, useState } from 'react';
import { windowAction } from '../bridge';
import type { Appearance, Preferences, State, UpdateRelease } from '../model';
import { DirectoryInput } from './DirectoryInput';

interface Props {
  app: State['app'];
  update: UpdateRelease | null | undefined;
  updatePercent: number;
  checkUpdate(): void;
  downloadUpdate(): void;
  preferences: Preferences;
  autoStartEnabled: boolean;
  client: State['client'];
  defaultParent: string;
  saveDirectory(path: string | null): Promise<string | undefined>;
  browseDirectory(path: string): Promise<string | null | undefined>;
  available: boolean;
  busy: string | null;
  returnTo: string;
  back(): void;
  changeClient(action: 'pick-codex-path' | 'reset-codex-path'): void;
  changeAutoStart(enabled: boolean): void;
  changeAutoManageShortcuts(enabled: boolean): void;
  changeAutoApplySystemProxy(enabled: boolean): void;
  changeLabels(enabled: boolean): void;
  changeAppearance(value: Appearance): Promise<void>;
  changeBackground(action: 'pick-background' | 'reset-background'): void;
}

export function PreferencesPage({
  app, update, updatePercent, checkUpdate, downloadUpdate,
  preferences,
  autoStartEnabled,
  client,
  defaultParent,
  saveDirectory,
  browseDirectory,
  available,
  busy,
  returnTo,
  back,
  changeClient,
  changeAutoStart,
  changeAutoManageShortcuts,
  changeAutoApplySystemProxy,
  changeLabels,
  changeAppearance,
  changeBackground
}: Props) {
  const { transparentBackground, backgroundTransparency, customBackground } = preferences;
  const clientPath = preferences.codexExecutable ?? client.executable;
  const [draftDirectory, setDraftDirectory] = useState<string | null>(null);
  const directory = draftDirectory ?? defaultParent;
  async function commitDirectory(path: string | null) {
    if (await saveDirectory(path) !== undefined) setDraftDirectory(null);
  }
  useEffect(() => () => {
    document.documentElement.style.removeProperty('--preview-transparency');
    windowAction('window-end-preview');
  }, []);
  return (
    <article className="preferences-page">
      <button className="back-link" data-back disabled={!!busy} onClick={back}>
        <i aria-hidden="true" />
        {returnTo}
      </button>
      <h1>设置</h1>
      <section className="preference-section" aria-labelledby="general-title">
        <h2 id="general-title">全局设置</h2>
        <div className="preference-options">
          <form className="preference-row directory-setting" onSubmit={event => {
            event.preventDefault();
            void commitDirectory(directory);
          }}>
            <label htmlFor="default-environment-directory">默认环境目录</label>
            <div className="client-actions">
              {preferences.environmentDirectory && <button type="button" disabled={!!busy} onClick={() => void commitDirectory(null)}>恢复默认</button>}
              {directory !== defaultParent && <button type="submit" disabled={!!busy}>保存</button>}
            </div>
            <DirectoryInput id="default-environment-directory" value={directory} disabled={!!busy} onChange={setDraftDirectory}
              onBrowse={async () => {
                const path = await browseDirectory(directory || defaultParent);
                if (path) {
                  setDraftDirectory(path);
                  await commitDirectory(path);
                }
              }}/>
          </form>
          <div className="preference-row client-location">
            <span>Codex 客户端位置</span>
            <div className="client-actions">
              {preferences.codexExecutable && <button disabled={!!busy} onClick={() => changeClient('reset-codex-path')}>恢复自动检测</button>}
              <button disabled={!!busy} onClick={() => changeClient('pick-codex-path')}>选择文件</button>
            </div>
            {clientPath && <p className="path" title={clientPath}>{clientPath}</p>}
            {(client.error || !clientPath) && <p className="preference-note">{client.error || '未检测到 Codex 桌面客户端。'}</p>}
          </div>
          <label className="preference-row">
            <span>开机自启动</span>
            <input
              id="auto-start"
              className="switch"
              type="checkbox"
              role="switch"
              disabled={!!busy}
              checked={autoStartEnabled}
              onChange={(e) => changeAutoStart(e.currentTarget.checked)}
            />
          </label>
          <label className="preference-row">
            <span>桌面快捷方式</span>
            <input
              id="auto-manage-shortcuts"
              className="switch"
              type="checkbox"
              role="switch"
              disabled={!!busy}
              checked={preferences.autoManageShortcuts}
              onChange={(e) => changeAutoManageShortcuts(e.currentTarget.checked)}
            />
          </label>
          <label className="preference-row">
            <span>新建环境应用系统代理</span>
            <input
              id="auto-apply-system-proxy"
              className="switch"
              type="checkbox"
              role="switch"
              disabled={!!busy}
              checked={preferences.autoApplySystemProxy}
              onChange={(e) => changeAutoApplySystemProxy(e.currentTarget.checked)}
            />
          </label>
          <label className="preference-row">
            <span>顶栏显示环境名称</span>
            <input
              id="window-labels"
              className="switch"
              type="checkbox"
              role="switch"
              disabled={!!busy}
              checked={preferences.windowLabelsEnabled}
              onChange={(e) => changeLabels(e.currentTarget.checked)}
            />
          </label>
        </div>
      </section>
      <section className="preference-section" aria-labelledby="appearance-title">
        <h2 id="appearance-title">外观设置</h2>
        <div className="preference-options">
          <div className="preference-row">
            <span>全局背景</span>
            <div className="client-actions">
              {customBackground && (
                <button type="button" disabled={!!busy} onClick={() => changeBackground('reset-background')}>恢复默认</button>
              )}
              <button type="button" disabled={!!busy} onClick={() => changeBackground('pick-background')}>选择图片</button>
            </div>
          </div>
          <label className="preference-row">
            <span>半透明背景</span>
            <input
              id="transparent-background"
              className="switch"
              type="checkbox"
              role="switch"
              disabled={!!busy || !available}
              checked={transparentBackground}
              onChange={(e) =>
                void changeAppearance({ transparentBackground: e.currentTarget.checked, backgroundTransparency })
              }
            />
          </label>
          {(customBackground || (available && transparentBackground)) && (
            <TransparencySlider saved={backgroundTransparency} disabled={!!busy && busy !== 'appearance'}
              commit={value => changeAppearance({ transparentBackground, backgroundTransparency: value })}/>
          )}
          {!available && <p className="preference-note">当前 Windows 设置或设备不支持透明效果。</p>}
        </div>
      </section>
      <section className="preference-section" aria-labelledby="update-title">
        <h2 id="update-title">软件更新</h2>
        <div className="preference-options">
          <div className="preference-row">
            <span>{app.version} · {app.installed ? '安装版' : '便携版'}</span>
            <div className="client-actions">
              <button disabled={!!busy} onClick={checkUpdate}>{busy === 'check-update' ? '正在检查…' : '检查更新'}</button>
            </div>
          </div>
          {update === null && <p className="preference-note" role="status">已是最新版本</p>}
          {update && <div className="preference-row">
            <span>新版本 {update.version} · {(update.size / 1024 / 1024).toFixed(1)} MB</span>
            <div className="client-actions">
              <button disabled={!!busy} onClick={downloadUpdate}>
                {busy === 'download-update' ? `正在下载 ${updatePercent}%` : '下载并打开'}
              </button>
            </div>
          </div>}
        </div>
      </section>
    </article>
  );
}

function TransparencySlider({ saved, disabled, commit }: {
  saved: number; disabled: boolean; commit(value: number): Promise<void>;
}) {
  const input = useRef<HTMLInputElement>(null);
  const gesture = useRef(0);
  const commitRef = useRef(commit);
  commitRef.current = commit;
  const [draft, setDraft] = useState<number | null>(null);
  const percent = draft ?? saved;
  useEffect(() => {
    const range = input.current!;
    // Native change fires once per committed gesture. Input events only preview the material.
    const finish = async () => {
      const current = ++gesture.current;
      await commitRef.current(range.valueAsNumber);
      if (gesture.current === current) {
        setDraft(null);
        document.documentElement.style.removeProperty('--preview-transparency');
      }
    };
    range.addEventListener('change', finish);
    return () => range.removeEventListener('change', finish);
  }, []);
  return <label className="preference-row transparency-row">
    <span>背景透明度</span>
    <span className="range-control">
      <input ref={input} id="transparency" type="range" min="0" max="100" value={percent}
        aria-label="背景透明度" aria-valuetext={percent + '%'} disabled={disabled} onInput={event => {
          const value = event.currentTarget.valueAsNumber;
          gesture.current++;
          setDraft(value);
          document.documentElement.style.setProperty('--preview-transparency', String(value));
          windowAction('window-preview-transparency', { backgroundTransparency: value });
        }}/>
      <output htmlFor="transparency">{percent}%</output>
    </span>
  </label>;
}

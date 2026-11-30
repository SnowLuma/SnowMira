import { useState, type KeyboardEvent } from 'react';
import { groupColor } from '../directory/catalog';
import { accessModes, ungrouped, type Profile, type State } from '../model';
import { DropdownMenu } from './DropdownMenu';

export type ProfileAction =
  | 'start'
  | 'close'
  | 'connection'
  | 'toml'
  | 'env'
  | 'proxy'
  | 'set-key'
  | 'set-icon'
  | 'reset-icon'
  | 'repair-shortcut'
  | 'locate-shortcut'
  | 'rename'
  | 'unlink';

interface Props {
  state: State;
  profile: Profile;
  busy: string | null;
  action(action: ProfileAction): void;
  toggleShortcut(enabled: boolean): void;
  open(folder: string): void;
  move(group: string): void;
  back(): void;
}

export function Detail({ state, profile: p, busy, action, toggleShortcut, open, move, back }: Props) {
  const pid = state.running.pids[p.id];
  const [tab, setTab] = useState<'overview' | 'files'>('overview');
  const groupDisabled = !state.groups.length || !!busy;
  function switchTab(e: KeyboardEvent<HTMLDivElement>) {
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) return;
    e.preventDefault();
    const next =
      e.key === 'Home' ? 'overview' : e.key === 'End' ? 'files' : tab === 'files' ? 'overview' : 'files';
    setTab(next);
    e.currentTarget.querySelector<HTMLButtonElement>('#tab-' + next)?.focus();
  }
  const group = state.groups.find((g) => g.id === p.groupId) ?? ungrouped;
  const missingKey = p.keyState === 'missing';
  const canLaunch = !!pid || (!!p.client.executable && p.exists && !missingKey && !p.error);
  const folders = [
    ['home', '配置与会话'],
    ['desktop', '客户端数据'],
    ['workspace', '工作目录']
  ] as const;
  const files = [
    { id: 'config', action: 'toml', name: 'config.toml' },
    { id: 'edit-env', action: 'env', name: '.env' },
    { id: 'edit-proxy', action: 'proxy', name: '代理设置' }
  ] as const;

  return (
    <article id="detail" className="detail-page">
      <button className="back-link" data-back disabled={!!busy} onClick={back}>
        <i aria-hidden="true" />
        项目管理
      </button>
      <header className="detail-hero">
        <div className="hero-id">
          <h1 id="profile-name">{p.name}</h1>
          <div className="hero-meta">
            <DropdownMenu
              id="profile-group"
              className="group-choice"
              panelClassName="group-menu"
              panelRole="listbox"
              panelLabel="选择分组"
              title="移动环境分组"
              ariaLabel={'移动环境分组，当前为' + group.name}
              disabled={groupDisabled}
              trigger={
                <>
                  <i className="group-swatch" style={{ background: groupColor(group.id) }} aria-hidden="true" />
                  <span>{group.name}</span>
                  {!groupDisabled && <i className="chevron" aria-hidden="true" />}
                </>
              }
            >
              {(close) =>
                [ungrouped, ...state.groups].map((g) => (
                  <button
                    key={g.id}
                    type="button"
                    role="option"
                    aria-selected={g.id === group.id}
                    className={g.id === group.id ? 'is-current' : undefined}
                    title={g.name}
                    onClick={() => {
                      close(true);
                      if (g.id !== group.id) move(g.id === ungrouped.id ? '' : g.id);
                    }}
                  >
                    <i className="group-swatch" style={{ background: groupColor(g.id) }} aria-hidden="true" />
                    <span>{g.name}</span>
                  </button>
                ))
              }
            </DropdownMenu>
          </div>
        </div>
        <div className="detail-controls">
          <button
            className={'icon-button launch-toggle' + (pid ? ' is-running' : '')}
            id="start"
            aria-busy={busy === 'start' || busy === 'close' || undefined}
            title={pid ? '关闭 Codex' : missingKey ? '请先设置 API 密钥' : '启动 Codex'}
            aria-label={pid ? '关闭 Codex' : '启动 Codex'}
            disabled={!!busy || (!pid && !canLaunch)}
            onClick={() => action(pid ? 'close' : 'start')}
          >
            <i className={pid ? 'stop-icon' : 'start-icon'} aria-hidden="true" />
          </button>
          <DropdownMenu className="more-actions" title="更多操作" ariaLabel="更多操作" trigger="•••">
            {(close) => {
              const run = (value: ProfileAction) => {
                close(true);
                action(value);
              };
              return (
                <>
                  {pid && (
                    <button id="focus-codex" onClick={() => run('start')}>
                      切换到 Codex
                    </button>
                  )}
                  <button id="rename" onClick={() => run('rename')}>
                    重命名
                  </button>
                  <button id="set-icon" onClick={() => run('set-icon')}>
                    设置图标
                  </button>
                  {p.customIcon && (
                    <button id="reset-icon" onClick={() => run('reset-icon')}>
                      恢复首字图标
                    </button>
                  )}
                  <button id="unlink" className="is-danger" onClick={() => run('unlink')}>
                    从列表移除
                  </button>
                </>
              );
            }}
          </DropdownMenu>
        </div>
      </header>
      <div className="detail-tabs" role="tablist" aria-label="环境详情" onKeyDown={switchTab}>
        {(['overview', 'files'] as const).map((key) => (
          <button
            key={key}
            id={'tab-' + key}
            role="tab"
            aria-selected={tab === key}
            aria-controls={'panel-' + key}
            tabIndex={tab === key ? 0 : -1}
            onClick={() => setTab(key)}
          >
            {key === 'overview' ? '概览' : '文件与目录'}
          </button>
        ))}
      </div>
      <section
        className="overview-panel"
        role="tabpanel"
        id="panel-overview"
        aria-labelledby="tab-overview"
        hidden={tab !== 'overview'}
      >
        <div className="model-summary">
          <span>模型</span>
          <strong id="model">{p.model || '未指定'}</strong>
          <button
            className="inline-action"
            id="connection"
            disabled={!p.exists || !p.mode}
            onClick={() => action('connection')}
          >
            编辑接入配置
          </button>
        </div>
        <dl className="profile-fields">
          <div>
            <dt>接入方式</dt>
            <dd>{p.mode ? accessModes[p.mode] : '无法读取'}</dd>
          </div>
          {p.endpoint && p.mode !== 'oauth' && (
            <div>
              <dt>API 地址</dt>
              <dd className="mono">{p.endpoint}</dd>
            </div>
          )}
          {p.keyState && (
            <div>
              <dt>API 密钥</dt>
              <dd>
                <button className="inline-action" id="key" onClick={() => action('set-key')}>
                  {p.keyState === 'saved' ? '更换密钥' : '设置密钥'}
                </button>
              </dd>
            </div>
          )}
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
        </dl>
      </section>
      <section
        className="files-panel"
        role="tabpanel"
        id="panel-files"
        aria-labelledby="tab-files"
        hidden={tab !== 'files'}
      >
        <section>
          <h2>配置</h2>
          <div className="resource-list">
            {files.map((file) => (
              <button
                key={file.id}
                id={file.id}
                disabled={!p.exists}
                title={'编辑 ' + file.name}
                onClick={() => action(file.action)}
              >
                {file.name}
              </button>
            ))}
          </div>
        </section>
        <section>
          <h2>目录</h2>
          <div className="resource-list">
            {folders.map(([id, label]) => (
              <button data-folder={id} key={id} disabled={!p.exists} title={p.paths[id]} onClick={() => open(id)}>
                {label}
              </button>
            ))}
            <button
              className="root-link"
              data-folder="root"
              title={p.root}
              disabled={!p.exists}
              onClick={() => open('root')}
            >
              打开根目录
            </button>
          </div>
        </section>
      </section>
    </article>
  );
}

import { useState, type KeyboardEvent } from 'react';
import { send } from '../bridge';
import { groupColor } from '../directory/catalog';
import { ungrouped, type Profile, type State } from '../model';
import { DropdownMenu } from './DropdownMenu';
import { AccessTab } from './detail/AccessTab';
import { BillingTab } from './detail/BillingTab';
import { MiscTab } from './detail/MiscTab';
import { NetworkTab } from './detail/NetworkTab';
import { OverviewTab } from './detail/OverviewTab';
import { SessionDetailPage } from './detail/SessionDetailPage';
import { SessionsTab } from './detail/SessionsTab';
import { StorageTab } from './detail/StorageTab';
import { ToolsTab } from './detail/ToolsTab';
import { TransferTargetPage } from './detail/TransferTargetPage';
import { detailTabs, type DetailTab, type ProfileAction, type ToolItem } from './detail/types';
import { useDetailData } from './detail/useDetailData';

export type { ProfileAction };

interface Props {
  state: State;
  profile: Profile;
  busy: string | null;
  action(action: ProfileAction): void;
  toggleShortcut(enabled: boolean): void;
  toggleOAuthIntercept(enabled: boolean): void;
  saveBrowserCommand(template: string | null): Promise<unknown>;
  saveEnvironment(fields: Record<string, unknown>): Promise<unknown>;
  notify(message: string, shouldRefresh?: boolean): void;
  saveInstallationId(value: string | null): Promise<unknown>;
  editTool(kind: ToolItem['kind'], itemId: string): void;
  open(folder: string): void;
  move(group: string): void;
  back(): void;
}

export function Detail({
  state,
  profile: p,
  busy,
  action,
  toggleShortcut,
  toggleOAuthIntercept,
  saveBrowserCommand,
  saveEnvironment,
  notify,
  saveInstallationId,
  editTool,
  open,
  move,
  back
}: Props) {
  const pid = state.running.pids[p.id];
  const [tab, setTab] = useState<DetailTab>('overview');
  const detail = useDetailData(p.id, p.exists, tab);

  const groupDisabled = !state.groups.length || !!busy;
  const group = state.groups.find((g) => g.id === p.groupId) ?? ungrouped;
  const missingKey = p.keyState === 'missing';
  const canLaunch = !!pid || (!!p.client.executable && p.exists && !missingKey && !p.error);

  function switchTab(e: KeyboardEvent<HTMLDivElement>) {
    const keys = detailTabs.map((t) => t.key);
    const current = keys.indexOf(tab);
    let nextIndex = -1;
    if (e.key === 'Home') nextIndex = 0;
    else if (e.key === 'End') nextIndex = keys.length - 1;
    else if (e.key === 'ArrowRight') nextIndex = (current + 1) % keys.length;
    else if (e.key === 'ArrowLeft') nextIndex = (current - 1 + keys.length) % keys.length;
    if (nextIndex < 0) return;
    e.preventDefault();
    const next = keys[nextIndex];
    setTab(next);
    e.currentTarget.querySelector<HTMLButtonElement>('#tab-' + next)?.focus();
  }

  const targets = state.profiles.filter((item) => item.id !== p.id && item.exists);
  const [pendingTransfer, setPendingTransfer] = useState<
    | { kind: 'sessions'; move: boolean; label: string; ids: string[] }
    | { kind: 'tool'; move: boolean; item: ToolItem }
    | null
  >(null);

  async function executeTransfer(targetId: string) {
    if (!pendingTransfer) return;
    try {
      if (pendingTransfer.kind === 'sessions') {
        const msg = await send<string>('transfer-sessions', {
          id: p.id,
          targetId,
          sessionIds: pendingTransfer.ids,
          move: pendingTransfer.move
        });
        detail.invalidate(targetId, 'storage', 'billing', 'sessions');
        if (pendingTransfer.move) {
          detail.closeSession();
          detail.refresh('sessions');
        }
        setPendingTransfer(null);
        notify(msg);
      } else {
        const msg = await send<string>('transfer-tool', {
          id: p.id,
          targetId,
          kind: pendingTransfer.item.kind,
          itemId: pendingTransfer.item.id,
          move: pendingTransfer.move
        });
        detail.invalidate(targetId, 'storage', 'tools');
        if (pendingTransfer.move) detail.refresh('tools');
        setPendingTransfer(null);
        notify(msg);
      }
    } catch (e) {
      notify((e as Error).message);
    }
  }

  if (pendingTransfer) {
    const title =
      pendingTransfer.kind === 'sessions'
        ? (pendingTransfer.move ? '转移会话到' : '复制会话到')
        : (pendingTransfer.move ? '转移工具到' : '复制工具到');
    const label = pendingTransfer.kind === 'sessions' ? pendingTransfer.label : pendingTransfer.item.name;
    return (
      <TransferTargetPage
        title={title}
        label={label}
        backLabel={p.name}
        move={pendingTransfer.move}
        targets={targets}
        onBack={() => setPendingTransfer(null)}
        onConfirm={executeTransfer}
      />
    );
  }

  if (detail.sessionDetail) {
    return (
      <SessionDetailPage
        detail={detail.sessionDetail}
        onBack={detail.closeSession}
        onRequestTransfer={(move, label, ids) => setPendingTransfer({ kind: 'sessions', move, label, ids })}
      />
    );
  }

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
        {detailTabs.map(({ key, label }) => (
          <button
            key={key}
            id={'tab-' + key}
            role="tab"
            aria-selected={tab === key}
            aria-controls={'panel-' + key}
            tabIndex={tab === key ? 0 : -1}
            onClick={() => setTab(key)}
          >
            {label}
          </button>
        ))}
      </div>

      <OverviewTab
        profile={p}
        pid={pid}
        storage={detail.storage}
        sessions={detail.sessions}
        billing={detail.billing}
        hidden={tab !== 'overview'}
        onSelectTab={setTab}
        onOpenSession={detail.openSession}
      />
      <AccessTab
        profile={p}
        groups={state.groups}
        busy={busy}
        hidden={tab !== 'access'}
        saveEnvironment={saveEnvironment}
      />
      <StorageTab
        profile={p}
        storage={detail.storage}
        loading={detail.loadingTab === 'storage'}
        error={tab === 'storage' ? detail.error : null}
        hidden={tab !== 'storage'}
        onRefresh={() => detail.refresh('storage')}
        action={action}
        open={open}
      />
      <SessionsTab
        profile={p}
        sessions={detail.sessions}
        loading={detail.loadingTab === 'sessions'}
        loadingDetail={detail.loadingSession}
        error={tab === 'sessions' ? detail.error : null}
        hidden={tab !== 'sessions'}
        onRefresh={() => detail.refresh('sessions')}
        onOpenSession={detail.openSession}
        onRequestTransfer={(move, label, ids) => setPendingTransfer({ kind: 'sessions', move, label, ids })}
        open={open}
      />
      <BillingTab
        profile={p}
        billing={detail.billing}
        loading={detail.loadingTab === 'billing'}
        error={tab === 'billing' ? detail.error : null}
        hidden={tab !== 'billing'}
        onRefresh={() => detail.refresh('billing')}
      />
      <ToolsTab
        profile={p}
        tools={detail.tools}
        loading={detail.loadingTab === 'tools'}
        error={tab === 'tools' ? detail.error : null}
        hidden={tab !== 'tools'}
        onRefresh={() => detail.refresh('tools')}
        onEdit={(item) => editTool(item.kind, item.id)}
        onRequestTransfer={(move, item) => setPendingTransfer({ kind: 'tool', move, item })}
      />
      <NetworkTab profile={p} busy={busy} hidden={tab !== 'network'} action={action} />
      <MiscTab
        profile={p}
        busy={busy}
        hidden={tab !== 'misc'}
        action={action}
        toggleShortcut={toggleShortcut}
        toggleOAuthIntercept={toggleOAuthIntercept}
        saveBrowserCommand={saveBrowserCommand}
        notify={notify}
        saveInstallationId={saveInstallationId}
      />
    </article>
  );
}

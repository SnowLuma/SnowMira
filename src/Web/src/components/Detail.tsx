import { useEffect, useState, type KeyboardEvent } from 'react';
import { send } from '../bridge';
import { groupColor } from '../directory/catalog';
import { ungrouped, type Profile, type State } from '../model';
import { DropdownMenu } from './DropdownMenu';
import { AccessTab } from './detail/AccessTab';
import { BillingTab } from './detail/BillingTab';
import { MiscTab, NetworkTab } from './detail/NetworkMiscTabs';
import { OverviewTab } from './detail/OverviewTab';
import { SessionsTab } from './detail/SessionsTab';
import { StorageTab } from './detail/StorageTab';
import {
  detailTabs,
  type BillingData,
  type DetailTab,
  type ProfileAction,
  type SessionDetailData,
  type SessionItem,
  type SessionsData,
  type StorageData
} from './detail/types';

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
  open,
  move,
  back
}: Props) {
  const pid = state.running.pids[p.id];
  const [tab, setTab] = useState<DetailTab>('overview');
  const [storage, setStorage] = useState<StorageData | null>(null);
  const [sessions, setSessions] = useState<SessionsData | null>(null);
  const [sessionDetail, setSessionDetail] = useState<SessionDetailData | null>(null);
  const [billing, setBilling] = useState<BillingData | null>(null);
  const [loadingTab, setLoadingTab] = useState<DetailTab | null>(null);
  const [loadingSession, setLoadingSession] = useState(false);
  const [tabError, setTabError] = useState<string | null>(null);

  const groupDisabled = !state.groups.length || !!busy;
  const group = state.groups.find((g) => g.id === p.groupId) ?? ungrouped;
  const missingKey = p.keyState === 'missing';
  const canLaunch = !!pid || (!!p.client.executable && p.exists && !missingKey && !p.error);

  async function loadTabData(target: DetailTab, force = false) {
    if (!p.exists) return;
    const loaders = {
      storage: [!storage, 'read-storage', setStorage],
      sessions: [!sessions, 'read-sessions', setSessions],
      billing: [!billing, 'read-billing', setBilling]
    } as const;
    if (target === 'overview') {
      await Promise.all(
        Object.values(loaders)
          .filter(([missing]) => missing)
          .map(([, actionName, setter]) =>
            send(actionName, { id: p.id }).then((data) => (setter as (v: never) => void)(data as never)).catch(() => {})
          )
      );
      return;
    }
    const entry = target in loaders ? loaders[target as keyof typeof loaders] : null;
    if (!entry || (!entry[0] && !force)) return;
    setLoadingTab(target);
    setTabError(null);
    try { (entry[2] as (v: never) => void)(await send(entry[1], { id: p.id })); }
    catch (e) { setTabError((e as Error).message); }
    finally { setLoadingTab(null); }
  }

  async function openSession(item: SessionItem) {
    setLoadingSession(true);
    setTabError(null);
    try {
      setSessionDetail(await send<SessionDetailData>('read-session-detail', { id: p.id, sessionId: item.id, archived: item.archived }));
    } catch (e) {
      setTabError((e as Error).message);
    } finally {
      setLoadingSession(false);
    }
  }

  useEffect(() => {
    void loadTabData(tab);
  }, [tab, p.id]);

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
        storage={storage}
        sessions={sessions}
        billing={billing}
        hidden={tab !== 'overview'}
        onSelectTab={setTab}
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
        storage={storage}
        loading={loadingTab === 'storage'}
        error={tab === 'storage' ? tabError : null}
        hidden={tab !== 'storage'}
        onRefresh={() => void loadTabData('storage', true)}
        action={action}
        open={open}
      />
      <SessionsTab
        profile={p}
        sessions={sessions}
        sessionDetail={sessionDetail}
        loading={loadingTab === 'sessions'}
        loadingDetail={loadingSession}
        error={tab === 'sessions' ? tabError : null}
        hidden={tab !== 'sessions'}
        onRefresh={() => void loadTabData('sessions', true)}
        onOpenSession={(item) => void openSession(item)}
        onCloseDetail={() => setSessionDetail(null)}
        open={open}
      />
      <BillingTab
        profile={p}
        billing={billing}
        loading={loadingTab === 'billing'}
        error={tab === 'billing' ? tabError : null}
        hidden={tab !== 'billing'}
        onRefresh={() => void loadTabData('billing', true)}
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
      />
    </article>
  );
}

import { accessModes, type Profile } from '../../model';
import { SessionRow } from './SessionRow';
import { formatBytes, formatUsd, type BillingData, type DetailTab, type SessionItem, type SessionsData, type StorageData } from './types';

interface Props {
  profile: Profile;
  pid: number | undefined;
  storage: StorageData | null;
  sessions: SessionsData | null;
  billing: BillingData | null;
  hidden: boolean;
  onSelectTab(tab: DetailTab): void;
  onOpenSession(item: SessionItem): void;
}

export function OverviewTab({ profile: p, pid, storage, sessions, billing, hidden, onSelectTab, onOpenSession }: Props) {
  const recent = sessions?.sessions.slice(0, 5) ?? [];
  const costById = new Map(billing?.sessions.map((s) => [s.id, s.costUsd]) ?? []);
  return (
    <section className="overview-tab" role="tabpanel" id="panel-overview" aria-labelledby="tab-overview" hidden={hidden}>
      <div className="overview-panel">
        <div className="model-summary">
          <span>模型</span>
          <strong id="model">{p.model || '未指定'}</strong>
          <button
            className="inline-action"
            id="connection"
            disabled={!p.exists || !p.mode}
            onClick={() => onSelectTab('access')}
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
          <div>
            <dt>运行状态</dt>
            <dd className={pid ? 'status-live' : undefined}>{pid ? `运行中 (PID ${pid})` : '未运行'}</dd>
          </div>
          <div>
            <dt>环境代理</dt>
            <dd className="mono">{p.proxy || '未设置'}</dd>
          </div>
        </dl>
      </div>

      <div className="overview-visuals">
        <button type="button" className="visual-block" onClick={() => onSelectTab('storage')}>
          <div className="visual-head">
            <span>储存占用</span>
            <strong className="mono">{storage ? formatBytes(storage.totalBytes) : '—'}</strong>
          </div>
          <div className="seg-bar" aria-hidden="true">
            {storage && storage.totalBytes > 0 ? (
              <>
                <i className="seg-a" style={{ width: `${(storage.homeBytes / storage.totalBytes) * 100}%` }} />
                <i className="seg-b" style={{ width: `${(storage.desktopBytes / storage.totalBytes) * 100}%` }} />
                <i className="seg-c" style={{ width: `${(storage.workspaceBytes / storage.totalBytes) * 100}%` }} />
              </>
            ) : (
              <i className="seg-empty" style={{ width: '100%' }} />
            )}
          </div>
          <div className="visual-legend">
            <span><em className="seg-a" />配置与会话 {storage ? formatBytes(storage.homeBytes) : '—'}</span>
            <span><em className="seg-b" />客户端 {storage ? formatBytes(storage.desktopBytes) : '—'}</span>
            <span><em className="seg-c" />工作区 {storage ? formatBytes(storage.workspaceBytes) : '—'}</span>
          </div>
        </button>

        <button type="button" className="visual-block" onClick={() => onSelectTab('billing')}>
          <div className="visual-head">
            <span>等效费用</span>
            <strong className="mono">{billing ? formatUsd(billing.summary.totalCostUsd) : '—'}</strong>
          </div>
          <div className="seg-bar" aria-hidden="true">
            {billing && billing.summary.totalCostUsd > 0 ? (
              <>
                <i className="seg-a" style={{ width: `${(billing.summary.inputCostUsd / billing.summary.totalCostUsd) * 100}%` }} />
                <i className="seg-b" style={{ width: `${(billing.summary.cachedCostUsd / billing.summary.totalCostUsd) * 100}%` }} />
                <i className="seg-c" style={{ width: `${(billing.summary.outputCostUsd / billing.summary.totalCostUsd) * 100}%` }} />
              </>
            ) : (
              <i className="seg-empty" style={{ width: '100%' }} />
            )}
          </div>
          <div className="visual-legend">
            <span><em className="seg-a" />输入 {billing ? formatUsd(billing.summary.inputCostUsd) : '—'}</span>
            <span><em className="seg-b" />缓存 {billing ? formatUsd(billing.summary.cachedCostUsd) : '—'}</span>
            <span><em className="seg-c" />输出 {billing ? formatUsd(billing.summary.outputCostUsd) : '—'}</span>
            {billing?.rateLimit?.usedPercent !== null && billing?.rateLimit?.usedPercent !== undefined && (
              <span className="quota-tag">额度已用 {billing.rateLimit.usedPercent.toFixed(0)}%</span>
            )}
          </div>
        </button>

        <button type="button" className="visual-block" onClick={() => onSelectTab('sessions')}>
          <div className="visual-head">
            <span>本地会话</span>
            <strong className="mono">{sessions ? sessions.totalCount : '—'}</strong>
          </div>
          <div className="seg-bar" aria-hidden="true">
            {sessions && sessions.totalCount > 0 ? (
              <>
                <i className="seg-a" style={{ width: `${(sessions.activeCount / sessions.totalCount) * 100}%` }} />
                <i className="seg-b" style={{ width: `${(sessions.archivedCount / sessions.totalCount) * 100}%` }} />
              </>
            ) : (
              <i className="seg-empty" style={{ width: '100%' }} />
            )}
          </div>
          <div className="visual-legend">
            <span><em className="seg-a" />活跃 {sessions ? sessions.activeCount : '—'}</span>
            <span><em className="seg-b" />归档 {sessions ? sessions.archivedCount : '—'}</span>
          </div>
        </button>
      </div>

      {recent.length > 0 && (
        <div className="overview-recent">
          <div className="recent-head">
            <span>最近会话</span>
            <button type="button" className="inline-action" onClick={() => onSelectTab('sessions')}>
              全部 {sessions?.totalCount ?? recent.length} 个会话
            </button>
          </div>
          <div className="data-list">
            {recent.map((item) => (
              <SessionRow
                key={item.id + (item.archived ? '-a' : '')}
                item={item}
                costUsd={costById.get(item.id)}
                onClick={() => {
                  onSelectTab('sessions');
                  onOpenSession(item);
                }}
              />
            ))}
          </div>
        </div>
      )}
    </section>
  );
}

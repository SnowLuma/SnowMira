import type { Profile } from '../../model';
import { formatTime, formatTokens, formatUsd, type BillingData } from './types';

interface Props {
  profile: Profile;
  billing: BillingData | null;
  loading: boolean;
  error: string | null;
  hidden: boolean;
  onRefresh(): void;
}

function formatPlanType(plan: string | null) {
  if (!plan) return '—';
  const key = plan.trim().toLowerCase();
  const known: Record<string, string> = {
    free: 'Free',
    plus: 'Plus',
    pro: 'Pro',
    team: 'Team',
    business: 'Business',
    enterprise: 'Enterprise',
    edu: 'Edu',
    self_serve_business: 'Business',
    self_serve_business_prolite: 'Business Pro Lite'
  };
  if (key in known) return known[key];
  return key
    .replace(/^self_serve_/, '')
    .split('_')
    .filter(Boolean)
    .map((part) => part[0].toUpperCase() + part.slice(1))
    .join(' ');
}

export function BillingTab({ profile: p, billing, loading, error, hidden, onRefresh }: Props) {
  return (
    <section className="billing-panel" role="tabpanel" id="panel-billing" aria-labelledby="tab-billing" hidden={hidden}>
      <div className="tab-header">
        <div className="tab-stats">
          <div className="stat-card">
            <span>累计等效费用</span>
            <strong>{billing ? formatUsd(billing.summary.totalCostUsd) : loading ? '统计中…' : '—'}</strong>
          </div>
          <div className="stat-card">
            <span>常规输入</span>
            <strong>{billing ? formatUsd(billing.summary.inputCostUsd) : '—'}</strong>
          </div>
          <div className="stat-card">
            <span>缓存命中</span>
            <strong>{billing ? formatUsd(billing.summary.cachedCostUsd) : '—'}</strong>
          </div>
          <div className="stat-card">
            <span>输出</span>
            <strong>{billing ? formatUsd(billing.summary.outputCostUsd) : '—'}</strong>
          </div>
          {billing?.rateLimit && (
            <div className="stat-card">
              <span>套餐 / 额度</span>
              <strong>
                {formatPlanType(billing.rateLimit.planType)}
                {billing.rateLimit.usedPercent !== null ? ` · 已用 ${billing.rateLimit.usedPercent.toFixed(0)}%` : ''}
              </strong>
            </div>
          )}
        </div>
        <button type="button" className="button small" disabled={loading || !p.exists} onClick={onRefresh}>
          刷新
        </button>
      </div>
      {error && <p className="tab-note">{error}</p>}
      {billing && billing.sessions.length === 0 && <p className="tab-empty">暂无用量记录</p>}
      {billing && billing.sessions.length > 0 && (
        <div className="data-list">
          {billing.sessions.map((item) => (
            <div className="data-row" key={item.id + (item.archived ? '-a' : '')}>
              <div className="data-main">
                <div className="data-title">
                  <span>{item.title}</span>
                  {item.model && <span className="pill-tag mono">{item.model}</span>}
                  {item.archived && <span className="pill-tag">已归档</span>}
                </div>
                <p className="data-sub">
                  输入 {formatTokens(item.inputTokens)}（缓存 {formatTokens(item.cachedInputTokens)}）· 输出 {formatTokens(item.outputTokens)}
                </p>
              </div>
              <div className="data-meta">
                <strong className="mono">{formatUsd(item.costUsd)}</strong>
                <span>{formatTime(item.updatedAt)}</span>
              </div>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}

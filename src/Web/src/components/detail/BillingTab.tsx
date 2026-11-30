import { useMemo, useState } from 'react';
import type { Profile } from '../../model';
import { TabHeader, type StatItem } from './TabHeader';
import { formatTime, formatTokens, formatUsd, type BillingData } from './types';

type Period = 'all' | 'month' | 'week' | 'today';

interface Props {
  profile: Profile;
  billing: BillingData | null;
  loading: boolean;
  error: string | null;
  hidden: boolean;
  onRefresh(): void;
}

const planNames: Record<string, string> = {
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

function formatPlanType(plan: string | null) {
  if (!plan) return '—';
  return planNames[plan.trim().toLowerCase()] ?? plan.replaceAll('_', ' ');
}

function periodStartMs(period: Period): number {
  if (period === 'all') return 0;
  const now = new Date();
  if (period === 'today') return new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
  if (period === 'month') return new Date(now.getFullYear(), now.getMonth(), 1).getTime();
  const day = now.getDay() || 7; // Monday = 1 .. Sunday = 7
  return new Date(now.getFullYear(), now.getMonth(), now.getDate() - (day - 1)).getTime();
}

export function BillingTab({ profile: p, billing, loading, error, hidden, onRefresh }: Props) {
  const [period, setPeriod] = useState<Period>('all');

  const { filtered, totals } = useMemo(() => {
    if (!billing) return { filtered: [], totals: null };
    const start = periodStartMs(period);
    const items = start === 0
      ? billing.sessions
      : billing.sessions.filter((s) => new Date(s.updatedAt).getTime() >= start);

    if (period === 'all') {
      return {
        filtered: items,
        totals: {
          totalCostUsd: billing.summary.totalCostUsd,
          inputCostUsd: billing.summary.inputCostUsd,
          cachedCostUsd: billing.summary.cachedCostUsd,
          outputCostUsd: billing.summary.outputCostUsd
        }
      };
    }

    return {
      filtered: items,
      totals: items.reduce(
        (acc, s) => ({
          totalCostUsd: acc.totalCostUsd + s.costUsd,
          inputCostUsd: acc.inputCostUsd + s.inputCostUsd,
          cachedCostUsd: acc.cachedCostUsd + s.cachedCostUsd,
          outputCostUsd: acc.outputCostUsd + s.outputCostUsd
        }),
        { totalCostUsd: 0, inputCostUsd: 0, cachedCostUsd: 0, outputCostUsd: 0 }
      )
    };
  }, [billing, period]);

  const stats: StatItem[] = [
    { label: '累计等效费用', value: totals ? formatUsd(totals.totalCostUsd) : loading ? '统计中…' : '—' },
    { label: '常规输入', value: totals ? formatUsd(totals.inputCostUsd) : '—' },
    { label: '缓存命中', value: totals ? formatUsd(totals.cachedCostUsd) : '—' },
    { label: '输出', value: totals ? formatUsd(totals.outputCostUsd) : '—' }
  ];
  if (billing?.rateLimit) {
    stats.push({
      label: '套餐 / 额度',
      value:
        formatPlanType(billing.rateLimit.planType) +
        (billing.rateLimit.usedPercent !== null ? ` · 已用 ${billing.rateLimit.usedPercent.toFixed(0)}%` : '')
    });
  }

  return (
    <section className="billing-panel" role="tabpanel" id="panel-billing" aria-labelledby="tab-billing" hidden={hidden}>
      <TabHeader
        stats={stats}
        loading={loading}
        disabled={!p.exists}
        onRefresh={onRefresh}
        actions={
          <div className="filter-pills" role="group" aria-label="计费周期">
            {(
              [
                ['all', '全部'],
                ['month', '本月'],
                ['week', '本周'],
                ['today', '今天']
              ] as const
            ).map(([key, label]) => (
              <button
                key={key}
                type="button"
                className={'button small' + (period === key ? ' is-active' : '')}
                onClick={() => setPeriod(key)}
              >
                {label}
              </button>
            ))}
          </div>
        }
      />
      {totals && totals.totalCostUsd > 0 && (
        <div className="tab-bar-wrap">
          <div className="seg-bar" aria-hidden="true">
            <i className="seg-a" style={{ width: `${(totals.inputCostUsd / totals.totalCostUsd) * 100}%` }} />
            <i className="seg-b" style={{ width: `${(totals.cachedCostUsd / totals.totalCostUsd) * 100}%` }} />
            <i className="seg-c" style={{ width: `${(totals.outputCostUsd / totals.totalCostUsd) * 100}%` }} />
          </div>
          <div className="visual-legend">
            <span><em className="seg-a" />常规输入</span>
            <span><em className="seg-b" />缓存命中</span>
            <span><em className="seg-c" />输出</span>
          </div>
        </div>
      )}
      {error && <p className="tab-note">{error}</p>}
      {billing && filtered.length === 0 && <p className="tab-empty">该周期暂无用量记录</p>}
      {billing && filtered.length > 0 && (
        <div className="data-list">
          {filtered.map((item) => (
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

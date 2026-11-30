import type { ReactNode } from 'react';

export interface StatItem {
  label: string;
  value: string | number;
}

interface Props {
  stats: StatItem[];
  loading: boolean;
  disabled: boolean;
  onRefresh(): void;
  actions?: ReactNode;
}

export function TabHeader({ stats, loading, disabled, onRefresh, actions }: Props) {
  return (
    <div className="tab-header">
      <div className="tab-stats">
        {stats.map((item) => (
          <div className="stat-card" key={item.label}>
            <span>{item.label}</span>
            <strong>{item.value}</strong>
          </div>
        ))}
      </div>
      <div className="tab-actions">
        {actions}
        <button type="button" className="button small" disabled={loading || disabled} onClick={onRefresh}>
          {loading ? '刷新中…' : '刷新'}
        </button>
      </div>
    </div>
  );
}

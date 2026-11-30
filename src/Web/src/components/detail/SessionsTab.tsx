import { useMemo, useState } from 'react';
import type { Profile } from '../../model';
import { LineInput } from '../LineInput';
import { SessionRow } from './SessionRow';
import { TabHeader } from './TabHeader';
import { TransferMenu, type TransferMenuState } from './TransferMenu';
import type { SessionItem, SessionsData } from './types';

interface Props {
  profile: Profile;
  sessions: SessionsData | null;
  loading: boolean;
  loadingDetail: boolean;
  error: string | null;
  hidden: boolean;
  onRefresh(): void;
  onOpenSession(item: SessionItem): void;
  onRequestTransfer(move: boolean, label: string, sessionIds: string[]): void;
  open(folder: string): void;
}

const expandedByProfile = new Map<string, Set<string>>();

export function SessionsTab({
  profile: p,
  sessions,
  loading,
  loadingDetail,
  error,
  hidden,
  onRefresh,
  onOpenSession,
  onRequestTransfer,
  open
}: Props) {
  const [query, setQuery] = useState('');
  const [filter, setFilter] = useState<'all' | 'active' | 'archived'>('all');
  const [expanded, setExpanded] = useState<Set<string>>(() => new Set(expandedByProfile.get(p.id)));
  const [menu, setMenu] = useState<TransferMenuState<string[]> | null>(null);

  const filtered = useMemo(() => {
    if (!sessions) return [];
    const q = query.trim().toLowerCase();
    return sessions.sessions.filter((item) => {
      if (filter === 'active' && item.archived) return false;
      if (filter === 'archived' && !item.archived) return false;
      if (!q) return true;
      return item.title.toLowerCase().includes(q) || (item.cwd?.toLowerCase().includes(q) ?? false);
    });
  }, [sessions, query, filter]);

  const grouped = useMemo(() => {
    const groups = new Map<string, { key: string; label: string; cwd: string | null; items: SessionItem[] }>();
    for (const item of filtered) {
      const key = (item.cwd || '').replace(/[\\/]+$/, '').toLowerCase() || '__other__';
      const existing = groups.get(key);
      if (existing) {
        existing.items.push(item);
      } else {
        const cleanCwd = item.cwd?.replace(/[\\/]+$/, '') || null;
        const parts = cleanCwd ? cleanCwd.split(/[\\/]/).filter(Boolean) : [];
        const label = parts.length > 0 ? parts[parts.length - 1] : '其他';
        groups.set(key, { key, label, cwd: cleanCwd, items: [item] });
      }
    }
    return Array.from(groups.values());
  }, [filtered]);

  function toggleGroup(key: string) {
    setExpanded((prev) => {
      const next = new Set(prev);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      expandedByProfile.set(p.id, next);
      return next;
    });
  }

  return (
    <section className="sessions-panel" role="tabpanel" id="panel-sessions" aria-labelledby="tab-sessions" hidden={hidden}>
      <TabHeader
        stats={[
          { label: '全部会话', value: sessions ? sessions.totalCount : loading ? '读取中…' : '—' },
          { label: '活跃会话', value: sessions ? sessions.activeCount : '—' },
          { label: '已归档', value: sessions ? sessions.archivedCount : '—' }
        ]}
        loading={loading}
        disabled={!p.exists}
        onRefresh={onRefresh}
        actions={
          <button type="button" className="button small" disabled={!p.exists} onClick={() => open('home')}>
            打开会话目录
          </button>
        }
      />
      {sessions && sessions.sessions.length > 0 && (
        <div className="tab-toolbar">
          <LineInput
            value={query}
            placeholder="搜索会话标题或目录"
            aria-label="搜索会话"
            onChange={(e) => setQuery(e.currentTarget.value)}
          />
          <div className="filter-pills" role="group" aria-label="会话状态筛选">
            {(
              [
                ['all', '全部'],
                ['active', '活跃'],
                ['archived', '归档']
              ] as const
            ).map(([key, label]) => (
              <button
                key={key}
                type="button"
                className={'button small' + (filter === key ? ' is-active' : '')}
                onClick={() => setFilter(key)}
              >
                {label}
              </button>
            ))}
          </div>
        </div>
      )}
      {error && <p className="tab-note">{error}</p>}
      {loadingDetail && <p className="tab-note">正在读取会话内容…</p>}
      {sessions && filtered.length === 0 && <p className="tab-empty">暂无匹配会话</p>}
      {sessions && filtered.length > 0 && (
        <div className="session-groups">
          {grouped.map((group) => {
            const isCollapsed = !query.trim() && !expanded.has(group.key);
            return (
              <div className="session-group" key={group.key}>
                <button
                  type="button"
                  className="session-group-head"
                  aria-expanded={!isCollapsed}
                  title={group.cwd || undefined}
                  onClick={() => toggleGroup(group.key)}
                  onContextMenu={(e) => {
                    e.preventDefault();
                    setMenu({
                      x: e.clientX,
                      y: e.clientY,
                      label: `${group.label} (${group.items.length})`,
                      payload: group.items.map((item) => item.id)
                    });
                  }}
                >
                  <i className={'group-chevron' + (isCollapsed ? ' is-collapsed' : '')} aria-hidden="true" />
                  <strong>{group.label}</strong>
                  {group.cwd && <span className="mono">{group.cwd}</span>}
                  <small>{group.items.length}</small>
                </button>
                {!isCollapsed && (
                  <div className="data-list">
                    {group.items.map((item) => (
                      <SessionRow
                        key={item.id + (item.archived ? '-a' : '')}
                        item={item}
                        disabled={loadingDetail}
                        onClick={() => onOpenSession(item)}
                        onContextMenu={(e) => {
                          e.preventDefault();
                          setMenu({ x: e.clientX, y: e.clientY, label: item.title, payload: [item.id] });
                        }}
                      />
                    ))}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
      <TransferMenu
        menu={menu}
        onClose={() => setMenu(null)}
        onChoose={(move, ids) => onRequestTransfer(move, menu?.label ?? '', ids)}
      />
    </section>
  );
}

import type { Profile } from '../../model';
import { MarkdownBody } from './MarkdownBody';
import { formatBytes, formatTime, formatUsd, type SessionDetailData, type SessionItem, type SessionsData } from './types';

type Message = SessionDetailData['messages'][number];
type MessageEntry =
  | { kind: 'message'; msg: Message }
  | { kind: 'tools'; items: Message[] };

function groupMessages(messages: Message[]): MessageEntry[] {
  const entries: MessageEntry[] = [];
  for (const msg of messages) {
    if (msg.role === 'tool') {
      const last = entries[entries.length - 1];
      if (last?.kind === 'tools') last.items.push(msg);
      else entries.push({ kind: 'tools', items: [msg] });
    } else {
      entries.push({ kind: 'message', msg });
    }
  }
  return entries;
}

function summarizeTools(items: Message[]) {
  const counts = new Map<string, number>();
  for (const item of items) {
    const name = item.toolName || 'tool';
    counts.set(name, (counts.get(name) ?? 0) + 1);
  }
  return Array.from(counts.entries())
    .map(([name, count]) => (count > 1 ? `${name} ×${count}` : name))
    .join(' · ');
}

interface Props {
  profile: Profile;
  sessions: SessionsData | null;
  sessionDetail: SessionDetailData | null;
  loading: boolean;
  loadingDetail: boolean;
  error: string | null;
  hidden: boolean;
  onRefresh(): void;
  onOpenSession(item: SessionItem): void;
  onCloseDetail(): void;
  open(folder: string): void;
}

export function SessionsTab({
  profile: p,
  sessions,
  sessionDetail,
  loading,
  loadingDetail,
  error,
  hidden,
  onRefresh,
  onOpenSession,
  onCloseDetail,
  open
}: Props) {
  return (
    <section className="sessions-panel" role="tabpanel" id="panel-sessions" aria-labelledby="tab-sessions" hidden={hidden}>
      {sessionDetail ? (
        <div className="session-detail">
          <div className="session-detail-head">
            <button type="button" className="back-link" onClick={onCloseDetail}>
              <i aria-hidden="true" />
              返回会话列表
            </button>
            <div className="session-detail-title">
              <h2>{sessionDetail.title}</h2>
              <div className="session-detail-meta">
                {sessionDetail.model && <span className="pill-tag mono">{sessionDetail.model}</span>}
                {sessionDetail.archived && <span className="pill-tag">已归档</span>}
                <span className="mono">{formatUsd(sessionDetail.costUsd)}</span>
                <span>{formatTime(sessionDetail.updatedAt)}</span>
              </div>
              {sessionDetail.cwd && <p className="data-sub mono">{sessionDetail.cwd}</p>}
            </div>
          </div>
          {sessionDetail.messages.length === 0 ? (
            <p className="tab-empty">该会话暂无可渲染的对话内容。</p>
          ) : (
            <div className="session-messages">
              {groupMessages(sessionDetail.messages).map((entry, idx) =>
                entry.kind === 'tools' ? (
                  <details className="tool-group" key={idx}>
                    <summary>
                      <span>调用 {entry.items.length} 次工具</span>
                      <span className="mono">{summarizeTools(entry.items)}</span>
                    </summary>
                    <div className="tool-group-list">
                      {entry.items.map((item, j) => (
                        <div className="msg-tool" key={j}>
                          <span className="pill-tag mono">{item.toolName}</span>
                          {item.text && <span className="mono">{item.text}</span>}
                        </div>
                      ))}
                    </div>
                  </details>
                ) : (
                  <div className={'msg-item is-' + entry.msg.role} key={idx}>
                    <span className="msg-role">{entry.msg.role === 'user' ? '用户' : 'Codex'}</span>
                    <MarkdownBody text={entry.msg.text} />
                  </div>
                )
              )}
            </div>
          )}
        </div>
      ) : (
        <>
          <div className="tab-header">
            <div className="tab-stats">
              <div className="stat-card">
                <span>全部会话</span>
                <strong>{sessions ? sessions.totalCount : loading ? '读取中…' : '—'}</strong>
              </div>
              <div className="stat-card">
                <span>活跃会话</span>
                <strong>{sessions ? sessions.activeCount : '—'}</strong>
              </div>
              <div className="stat-card">
                <span>已归档</span>
                <strong>{sessions ? sessions.archivedCount : '—'}</strong>
              </div>
            </div>
            <div className="tab-actions">
              <button type="button" className="button small" disabled={!p.exists} onClick={() => open('home')}>
                打开会话目录
              </button>
              <button type="button" className="button small" disabled={loading || !p.exists} onClick={onRefresh}>
                刷新
              </button>
            </div>
          </div>
          {error && <p className="tab-note">{error}</p>}
          {loadingDetail && <p className="tab-note">正在读取会话内容…</p>}
          {sessions && sessions.sessions.length === 0 && <p className="tab-empty">暂无会话</p>}
          {sessions && sessions.sessions.length > 0 && (
            <div className="data-list">
              {sessions.sessions.map((item) => (
                <button
                  type="button"
                  className="data-row data-row-btn"
                  key={item.id + (item.archived ? '-a' : '')}
                  disabled={loadingDetail}
                  onClick={() => onOpenSession(item)}
                >
                  <div className="data-main">
                    <div className="data-title">
                      <span>{item.title}</span>
                      {item.archived && <span className="pill-tag">已归档</span>}
                    </div>
                    <p className="data-sub mono">{item.cwd || item.id}</p>
                  </div>
                  <div className="data-meta">
                    <span>{formatTime(item.updatedAt)}</span>
                    <span className="mono">{formatBytes(item.bytes)}</span>
                  </div>
                </button>
              ))}
            </div>
          )}
        </>
      )}
    </section>
  );
}

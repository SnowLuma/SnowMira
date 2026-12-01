import { useState } from 'react';
import { MarkdownBody } from './MarkdownBody';
import { TransferMenu, type TransferMenuState } from './TransferMenu';
import { formatTime, formatUsd, type SessionDetailData } from './types';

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
  detail: SessionDetailData;
  onBack(): void;
  onRequestTransfer(move: boolean, label: string, sessionIds: string[]): void;
}

export function SessionDetailPage({ detail, onBack, onRequestTransfer }: Props) {
  const [menu, setMenu] = useState<TransferMenuState<string[]> | null>(null);

  return (
    <article className="detail-page session-page">
      <div className="session-top-bar">
        <button type="button" className="back-link" data-back onClick={onBack}>
          <i aria-hidden="true" />
          返回会话列表
        </button>
        <button
          type="button"
          className="button small"
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            setMenu({ x: rect.left, y: rect.bottom + 4, label: detail.title, payload: [detail.id] });
          }}
        >
          操作
        </button>
      </div>
      <header className="session-detail-head">
        <div className="session-detail-title">
          <h1>{detail.title}</h1>
          <div className="session-detail-meta">
            {detail.model && <span className="pill-tag mono">{detail.model}</span>}
            {detail.archived && <span className="pill-tag">已归档</span>}
            <span className="mono">{formatUsd(detail.costUsd)}</span>
            <span>{formatTime(detail.updatedAt)}</span>
            {detail.cwd && <span className="mono">{detail.cwd}</span>}
            <span className="mono" title="Session ID">{detail.id}</span>
          </div>
        </div>
      </header>
      {detail.messages.length === 0 ? (
        <p className="tab-empty">该会话暂无可渲染的对话内容。</p>
      ) : (
        <div className="session-messages">
          {groupMessages(detail.messages).map((entry, idx) =>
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
      <TransferMenu
        menu={menu}
        onClose={() => setMenu(null)}
        onChoose={(move, ids) => onRequestTransfer(move, detail.title, ids)}
      />
    </article>
  );
}

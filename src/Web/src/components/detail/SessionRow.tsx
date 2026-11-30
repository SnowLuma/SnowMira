import type { MouseEvent } from 'react';
import { formatBytes, formatTime, formatUsd, type SessionItem } from './types';

interface Props {
  item: SessionItem;
  costUsd?: number;
  disabled?: boolean;
  onClick(): void;
  onContextMenu?(e: MouseEvent<HTMLButtonElement>): void;
}

export function SessionRow({ item, costUsd, disabled, onClick, onContextMenu }: Props) {
  return (
    <button
      type="button"
      className="data-row data-row-btn"
      disabled={disabled}
      onClick={onClick}
      onContextMenu={onContextMenu}
    >
      <div className="data-main">
        <div className="data-title">
          <span>{item.title}</span>
          {item.archived && <span className="pill-tag">已归档</span>}
        </div>
        <p className="data-sub mono">{item.cwd || item.id}</p>
      </div>
      <div className="data-meta">
        {costUsd !== undefined ? (
          <strong className="mono">{formatUsd(costUsd)}</strong>
        ) : (
          <span className="mono">{formatBytes(item.bytes)}</span>
        )}
        <span>{formatTime(item.updatedAt)}</span>
      </div>
    </button>
  );
}

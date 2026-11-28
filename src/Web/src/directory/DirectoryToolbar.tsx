import type { RefObject } from 'react';
import type { Panel } from './OrganizePage';

interface Props {
  searchRef: RefObject<HTMLInputElement | null>;
  query: string;
  onlyLive: boolean;
  selected: string[];
  onQuery(value: string): void;
  onToggleLive(): void;
  onPanel(kind: Panel['kind'], ids?: string[]): void;
  onClear(): void;
  onUndo?(): void;
}

export function DirectoryToolbar({
  searchRef,
  query,
  onlyLive,
  selected,
  onQuery,
  onToggleLive,
  onPanel,
  onClear,
  onUndo
}: Props) {
  return (
    <div className="tools">
      <label className="search line-field">
        <i />
        <input
          ref={searchRef}
          value={query}
          onChange={(e) => onQuery(e.target.value)}
          placeholder="搜索目录"
          title="按环境、URL 或分组搜索（Ctrl K）"
          aria-label="搜索环境"
        />
      </label>
      <button className="filter-live" aria-pressed={onlyLive} onClick={onToggleLive}>
        运行中
      </button>
      <div className="bulk">
        {selected.length > 0 && (
          <>
            <b>已选 {selected.length}</b>
            <button data-move onClick={() => onPanel('move', selected)}>
              移动到…
            </button>
            <button onClick={() => onPanel('new', selected)}>编为新组</button>
            <button onClick={onClear}>取消</button>
          </>
        )}
        {onUndo && (
          <button data-undo onClick={onUndo}>
            撤销
          </button>
        )}
      </div>
    </div>
  );
}

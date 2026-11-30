import { useState } from 'react';
import type { Profile } from '../../model';
import { TabHeader } from './TabHeader';
import { TransferMenu, type TransferMenuState } from './TransferMenu';
import type { ToolItem, ToolsData } from './types';

interface Props {
  profile: Profile;
  tools: ToolsData | null;
  loading: boolean;
  error: string | null;
  hidden: boolean;
  onRefresh(): void;
  onEdit(item: ToolItem): void;
  onRequestTransfer(move: boolean, item: ToolItem): void;
}

const kindLabels: Record<ToolItem['kind'], string> = {
  skill: 'Skills',
  mcp: 'MCP 服务',
  rule: '规则',
  agents: '全局指令'
};

export function ToolsTab({ profile: p, tools, loading, error, hidden, onRefresh, onEdit, onRequestTransfer }: Props) {
  const [menu, setMenu] = useState<TransferMenuState<ToolItem> | null>(null);
  const items = tools?.items ?? [];

  const counts = {
    skill: items.filter((i) => i.kind === 'skill').length,
    mcp: items.filter((i) => i.kind === 'mcp').length,
    rule: items.filter((i) => i.kind === 'rule' || i.kind === 'agents').length
  };

  return (
    <section className="tools-panel" role="tabpanel" id="panel-tools" aria-labelledby="tab-tools" hidden={hidden}>
      <TabHeader
        stats={[
          { label: 'Skills', value: tools ? counts.skill : loading ? '读取中…' : '—' },
          { label: 'MCP 服务', value: tools ? counts.mcp : '—' },
          { label: '规则与指令', value: tools ? counts.rule : '—' }
        ]}
        loading={loading}
        disabled={!p.exists}
        onRefresh={onRefresh}
      />
      {error && <p className="tab-note">{error}</p>}
      {tools && items.length === 0 && <p className="tab-empty">暂无 Skills、MCP 或规则配置</p>}
      {tools && items.length > 0 && (
        <div className="data-list">
          {items.map((item) => (
            <div
              className="data-row data-row-btn"
              key={`${item.kind}:${item.id}`}
              onClick={() => onEdit(item)}
              onContextMenu={(e) => {
                e.preventDefault();
                setMenu({ x: e.clientX, y: e.clientY, label: item.name, payload: item });
              }}
            >
              <div className="data-main">
                <div className="data-title">
                  <span>{item.name}</span>
                  <span className="pill-tag">{kindLabels[item.kind]}</span>
                </div>
                <p className="data-sub mono">{item.detail}</p>
              </div>
              <div className="data-meta">
                <button
                  type="button"
                  className="button small"
                  onClick={(e) => {
                    e.stopPropagation();
                    const rect = e.currentTarget.getBoundingClientRect();
                    setMenu({ x: rect.left, y: rect.bottom + 4, label: item.name, payload: item });
                  }}
                >
                  操作
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
      <TransferMenu
        menu={menu}
        onClose={() => setMenu(null)}
        onChoose={(move, item) => onRequestTransfer(move, item)}
      />
    </section>
  );
}

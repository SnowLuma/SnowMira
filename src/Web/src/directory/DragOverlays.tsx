import type { CSSProperties } from 'react';
import type { Group, Profile } from '../model';
import type { Destination, Payload } from './useDrag';

interface Props {
  drag: { payload: Payload; x: number; y: number; target: Destination | null } | null;
  groups: Group[];
  peek: { gid: string; x: number; y: number } | null;
  members(groupId: string): Profile[];
  accent(groupId: string): CSSProperties;
  dest(groupId: string): Record<string, string | undefined>;
}

export function DragOverlays({ drag, groups, peek, members, accent, dest }: Props) {
  if (!drag) return null;
  const target = drag.target;
  const edge = target?.after ? 'after' : 'before';
  const peekGroup = peek && groups.find((group) => group.id === peek.gid);

  return (
    <>
      {drag.payload.kind === 'rows' && (
        <div className="dock" data-scroll>
          <span>移入</span>
          {groups.map((g) => (
            <div key={g.id} data-dock={g.id} {...dest(g.id)} style={accent(g.id)}>
              <i className="swatch" />
              {g.name}
            </div>
          ))}
          <div data-new-drop data-over={target?.newGroup ? 'inside' : undefined}>
            ＋ 新分组
          </div>
          <div
            className="dock-trash"
            data-trash-drop
            data-over={target?.trash ? 'inside' : undefined}
            title="拖入直接删除环境及数据"
          >
            <svg width="15" height="15" viewBox="0 0 16 16" fill="none" aria-hidden="true">
              <path d="M2.5 4.2h11M6 4.2V2.7c0-.4.3-.7.7-.7h2.6c.4 0 .7.3.7.7v1.5M4.2 4.2l.6 8.8c0 .6.5 1 1.1 1h4.2c.6 0 1-.4 1.1-1l.6-8.8M6.6 6.8v4.6M9.4 6.8v4.6" stroke="currentColor" strokeWidth="1.3" strokeLinecap="round" strokeLinejoin="round"/>
            </svg>
            <span>删除</span>
          </div>
        </div>
      )}
      {peek && peekGroup && (
        <div className="peek-drop" style={{ left: peek.x, top: peek.y, ...accent(peek.gid) }} {...dest(peek.gid)}>
          <strong>{peekGroup.name}</strong>
          <div data-scroll>
            {members(peek.gid).map((p) => (
              <div
                className="anchor"
                key={p.id}
                data-anchor-row={p.id}
                data-gid={peek.gid}
                data-edge={target?.row === p.id ? edge : undefined}
              >
                {p.name}
              </div>
            ))}
            {!members(peek.gid).length && <span>拖入环境</span>}
          </div>
        </div>
      )}
      <div
        className="ghost"
        style={{
          left: Math.max(5, Math.min(drag.x + 15, innerWidth - 185)),
          top: Math.max(5, Math.min(drag.y + 16, innerHeight - 42))
        }}
      >
        <span>{drag.payload.label}</span>
        {drag.payload.ids.length > 1 && <b>＋{drag.payload.ids.length - 1}</b>}
      </div>
    </>
  );
}

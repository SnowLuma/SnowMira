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

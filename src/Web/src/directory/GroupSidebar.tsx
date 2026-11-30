import { useEffect, useRef, useState, type CSSProperties, type PointerEvent as ReactPointerEvent } from 'react';
import { ungrouped, type Group } from '../model';
import type { Panel } from './OrganizePage';
import type { Payload } from './useDrag';

interface Props {
  groups: Group[];
  totalCount: number;
  activeGroup: string;
  memberCount(groupId: string): number;
  accent(groupId: string): CSSProperties;
  dest(groupId: string, sort?: boolean): Record<string, string | undefined>;
  onFilter(groupId: string): void;
  onPanel(kind: Panel['kind'], ids?: string[]): void;
  onCreate(): void;
  onDeleteGroup(group: Group): void;
  onBeginDrag(event: ReactPointerEvent, payload: Payload): void;
}

export function GroupSidebar({
  groups,
  totalCount,
  activeGroup,
  memberCount,
  accent,
  dest,
  onFilter,
  onPanel,
  onCreate,
  onDeleteGroup,
  onBeginDrag
}: Props) {
  const [menu, setMenu] = useState<{ group: Group | null; x: number; y: number } | null>(null);
  const menuRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!menu) return;
    const close = () => setMenu(null);
    const onDown = (e: PointerEvent) => {
      if (!menuRef.current?.contains(e.target as Node)) close();
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') close();
    };
    document.addEventListener('pointerdown', onDown);
    document.addEventListener('keydown', onKey);
    window.addEventListener('resize', close);
    return () => {
      document.removeEventListener('pointerdown', onDown);
      document.removeEventListener('keydown', onKey);
      window.removeEventListener('resize', close);
    };
  }, [menu]);

  return (
    <aside className="side" data-scroll onScroll={() => menu && setMenu(null)}>
      <button
        className={'all-link ' + (activeGroup === 'all' ? 'current' : '')}
        onClick={() => onFilter('all')}
        onContextMenu={(e) => {
          e.preventDefault();
          setMenu({ group: null, x: e.clientX, y: e.clientY });
        }}
      >
        全部环境<small>{totalCount}</small>
      </button>
      {groups.map((g) => (
        <div
          key={g.id}
          className={'nav-group ' + (activeGroup === g.id ? 'current' : '')}
          {...dest(g.id, true)}
          style={accent(g.id)}
          onContextMenu={(e) => {
            e.preventDefault();
            setMenu({ group: g, x: e.clientX, y: e.clientY });
          }}
        >
          <span
            className="grip"
            title={'拖动调整「' + g.name + '」的顺序'}
            aria-hidden="true"
            onPointerDown={(e) => onBeginDrag(e, { kind: 'group', ids: [g.id], label: g.name })}
          />
          <button onClick={() => onFilter(g.id)}>
            <i className="swatch" />
            {g.name}
            <small>{memberCount(g.id)}</small>
          </button>
        </div>
      ))}
      {menu && (
        <div
          ref={menuRef}
          className="dropdown-panel"
          role="menu"
          style={{ position: 'fixed', left: menu.x, top: menu.y, right: 'auto', zIndex: 20 }}
        >
          {menu.group ? (
            <>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  const target = menu.group!;
                  setMenu(null);
                  onPanel('rename', [target.id]);
                }}
              >
                重命名
              </button>
              {menu.group.id !== ungrouped.id && (
                <button
                  type="button"
                  className="is-danger"
                  role="menuitem"
                  onClick={() => {
                    const target = menu.group!;
                    setMenu(null);
                    onDeleteGroup(target);
                  }}
                >
                  删除分组
                </button>
              )}
            </>
          ) : (
            <>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  setMenu(null);
                  onCreate();
                }}
              >
                新建环境
              </button>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  setMenu(null);
                  onPanel('new');
                }}
              >
                新建分组
              </button>
            </>
          )}
        </div>
      )}
    </aside>
  );
}

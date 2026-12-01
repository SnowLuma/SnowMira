import { useEffect, useRef, useState, type CSSProperties, type MouseEvent } from 'react';
import { accessModes, profileStatus, type Group, type Profile, type State } from '../model';
import { DirectoryToolbar } from './DirectoryToolbar';
import { DragOverlays } from './DragOverlays';
import { GroupSidebar } from './GroupSidebar';
import type { Panel } from './OrganizePage';
import { groupColor, groupMembers, groupOf, layoutOf, moveMembers, reorderGroup, type SaveLayout } from './catalog';
import { useDrag } from './useDrag';

const accent = (id: string) => ({ '--tone': groupColor(id) }) as CSSProperties;

interface Props {
  s: State;
  open: (p: Profile) => void;
  create: () => void;
  organize(panel: Panel, done: () => void): void;
  importProfile: () => void;
  active: boolean;
  save: SaveLayout;
  deleteProfiles: (ids: string[]) => Promise<void>;
  undo?: () => Promise<void>;
  report: (message: string) => void;
}

export function Directory({ s, open, create, organize, importProfile, active, save, deleteProfiles, undo, report }: Props) {
  const layout = layoutOf(s);
  const groups = layout.groups;
  const buckets = groupMembers(groups, s.profiles);
  const members = (id: string) => buckets.get(id)!;

  const [filter, setFilter] = useState('all');
  const [query, setQuery] = useState('');
  const [onlyLive, setLive] = useState(false);
  const [folded, fold] = useState<string[]>([]);
  const [selection, select] = useState<string[]>([]);
  const anchor = useRef('');
  const search = useRef<HTMLInputElement>(null);
  const root = useRef<HTMLDivElement>(null);

  const term = query.trim().toLocaleLowerCase();
  const activeGroup = buckets.has(filter) ? filter : 'all';
  const matches = (p: Profile, group: Group) =>
    (!onlyLive || profileStatus(p, s.running).tone === 'live') &&
    (!term || [p.name, p.endpoint, p.mode && accessModes[p.mode], group.name].some((t) => t?.toLocaleLowerCase().includes(term)));

  const sections = groups
    .filter((group) => activeGroup === 'all' || activeGroup === group.id)
    .map((group) => ({ group, rows: members(group.id).filter((p) => matches(p, group)) }))
    .filter(({ rows }) => rows.length || !(term || onlyLive));
  const visible = sections.filter(({ group }) => !folded.includes(group.id)).flatMap(({ rows }) => rows);
  const selected = selection.filter((id) => s.profiles.some((p) => p.id === id));

  function clear() {
    select([]);
    anchor.current = '';
  }

  function selectRow(id: string, e: Pick<MouseEvent, 'shiftKey' | 'ctrlKey' | 'metaKey'>) {
    const ids = visible.map((p) => p.id);
    const a = ids.indexOf(anchor.current);
    const b = ids.indexOf(id);
    if (e.shiftKey && a !== -1 && b !== -1) {
      const range = ids.slice(Math.min(a, b), Math.max(a, b) + 1);
      select(e.ctrlKey || e.metaKey ? [...new Set([...selected, ...range])] : range);
    } else {
      select((current) => (current.includes(id) ? current.filter((x) => x !== id) : [...current, id]));
      anchor.current = id;
    }
  }

  const { drag, begin } = useDrag((payload, target) => {
    if (payload.kind === 'group') {
      void save(reorderGroup(layout, payload.ids[0], target.group, !!target.after)).catch((e) => report(e.message));
      return;
    }
    if (target.trash) {
      void deleteProfiles(payload.ids).then(clear).catch((e) => report(e.message));
      return;
    }
    if (target.newGroup) {
      organize({ kind: 'new', ids: payload.ids }, clear);
      return;
    }
    void save(moveMembers(layout, payload.ids, { group: target.group, row: target.row, after: target.after }))
      .then(() => {
        if (selected.includes(payload.ids[0])) clear();
      })
      .catch((e) => report(e.message));
  });

  const displayedSections = sections.filter(
    ({ group, rows }) => rows.length || activeGroup === group.id || drag?.payload.kind === 'rows'
  );

  const dropTarget = drag?.target;
  const [peek, setPeek] = useState<{ gid: string; x: number; y: number } | null>(null);
  const peekId = dropTarget?.peek ? dropTarget.group : null;

  useEffect(() => {
    if (!drag) {
      setPeek(null);
      return;
    }
    setPeek((current) => (current && dropTarget?.group !== current.gid ? null : current));
    if (!peekId) return;
    const timer = setTimeout(() => {
      const host = root.current?.querySelector<HTMLElement>('[data-dock="' + CSS.escape(peekId) + '"]');
      if (!host) return;
      const bounds = host.getBoundingClientRect();
      setPeek({
        gid: peekId,
        x: Math.max(6, Math.min(bounds.left, innerWidth - 226)),
        y: host.parentElement!.getBoundingClientRect().top
      });
    }, 470);
    return () => clearTimeout(timer);
  }, [peekId, dropTarget?.group, !!drag]);

  const keyHandlerRef = useRef<(e: KeyboardEvent) => void>(() => {});
  keyHandlerRef.current = (e: KeyboardEvent) => {
    if (!active || drag) return;
    const input = (e.target as HTMLElement).closest('input,select,textarea,[contenteditable=true]');
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      search.current?.focus();
      return;
    }
    if (input) return;
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'a') {
      e.preventDefault();
      select(visible.map((p) => p.id));
    } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z' && undo) {
      e.preventDefault();
      void undo().then(clear).catch((err) => report(err.message));
    } else if (e.key === 'Escape') {
      clear();
    }
  };

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => keyHandlerRef.current(e);
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  const edge = dropTarget?.after ? 'after' : 'before';
  const groupDrop = drag?.payload.kind === 'group' ? edge : 'inside';
  const dest = (gid: string, sort = false) => ({
    'data-dest': gid,
    'data-gsort': sort ? gid : undefined,
    'data-over': dropTarget?.group === gid && !dropTarget.row ? groupDrop : undefined
  });

  const openPanel = (kind: Panel['kind'], ids: string[] = []) => organize({ kind, ids }, clear);

  function renderRow(p: Profile) {
    const checked = selected.includes(p.id);
    const dragging = drag?.payload.kind === 'rows' && drag.payload.ids.includes(p.id);
    const { label, tone } = profileStatus(p, s.running);
    return (
      <div
        className={'entry' + (checked ? ' checked' : '') + (dragging ? ' is-dragging' : '')}
        key={p.id}
        data-row={p.id}
        data-gid={groupOf(p)}
        data-edge={dropTarget?.row === p.id ? edge : undefined}
        style={accent(groupOf(p))}
        onPointerDown={(e) => {
          if (!(e.target as HTMLElement).closest('[data-check]')) {
            begin(e, { kind: 'rows', ids: selected.includes(p.id) ? selected : [p.id], label: p.name });
          }
        }}
        onClick={(e) => {
          if (e.ctrlKey || e.shiftKey || e.metaKey) {
            e.preventDefault();
            selectRow(p.id, e);
          }
        }}
      >
        <span className="grip row-grip" aria-hidden="true" title="拖动环境" />
        <button
          className="checkbox"
          type="button"
          role="checkbox"
          aria-checked={checked}
          aria-label={'选择' + p.name}
          data-check
          onClick={(e) => {
            e.stopPropagation();
            selectRow(p.id, e);
          }}
        />
        <button
          className="ename"
          data-open={p.id}
          onClick={(e) => {
            if (!e.ctrlKey && !e.metaKey && !e.shiftKey) open(p);
          }}
        >
          {p.name}
        </button>
        <code title={p.endpoint || undefined}>{p.endpoint || '—'}</code>
        <span className={'run ' + tone} aria-label={label} title={label}>
          <span>{tone === 'idle' ? '—' : label}</span>
        </span>
      </div>
    );
  }

  return (
    <div className="organizer" ref={root}>
      <header className="mast">
        <div className="mast-title">
          <h1>项目管理</h1>
          <button className="add-group" title="新建分组" aria-label="新建分组" onClick={() => openPanel('new')}>
            ＋
          </button>
        </div>
        <div className="actions">
          <button id="import" onClick={importProfile}>
            导入
          </button>
          <a
            id="new"
            href="#new-environment"
            onClick={(event) => {
              event.preventDefault();
              create();
            }}
          >
            新建
          </a>
        </div>
      </header>
      <div className="directory">
        <GroupSidebar
          groups={groups}
          totalCount={s.profiles.length}
          activeGroup={activeGroup}
          memberCount={(id) => members(id).length}
          accent={accent}
          dest={dest}
          onFilter={(id) => {
            setFilter(id);
            fold((old) => old.filter((g) => g !== id));
            clear();
          }}
          onPanel={openPanel}
          onCreate={create}
          onDeleteGroup={(group) => {
            void save({
              groups: layout.groups.filter((item) => item.id !== group.id),
              profiles: layout.profiles.map((p) => (p.groupId === group.id ? { ...p, groupId: null } : p))
            })
              .then(() => {
                if (activeGroup === group.id) setFilter('all');
              })
              .catch((e) => report(e.message));
          }}
          onBeginDrag={begin}
        />
        <div className="directory-main">
          <DirectoryToolbar
            searchRef={search}
            query={query}
            onlyLive={onlyLive}
            selected={selected}
            onQuery={(value) => {
              setQuery(value);
              clear();
            }}
            onToggleLive={() => {
              setLive(!onlyLive);
              clear();
            }}
            onPanel={openPanel}
            onClear={clear}
            onUndo={undo ? () => void undo().then(clear).catch((e) => report(e.message)) : undefined}
          />
          <div className="col-head">
            <label className="select-column">
              <input
                type="checkbox"
                aria-label="全选当前环境"
                title="全选当前环境"
                disabled={!visible.length}
                checked={visible.length > 0 && visible.every((p) => selected.includes(p.id))}
                ref={(input) => {
                  if (input) input.indeterminate = selected.length > 0 && visible.some((p) => !selected.includes(p.id));
                }}
                onChange={(e) => (e.currentTarget.checked ? select(visible.map((p) => p.id)) : clear())}
              />
              环境名称
            </label>
            <span>URL</span>
            <span>状态</span>
          </div>
          <div className="ledger" data-scroll>
            {s.profiles.length === 0 && !term && !onlyLive && <p className="directory-empty">还没有环境</p>}
            {displayedSections.map(({ group: g, rows }) => (
              <section key={g.id} className="section" style={accent(g.id)} {...dest(g.id)}>
                {activeGroup === 'all' && (
                  <div className="group-head" style={accent(g.id)} {...dest(g.id, true)}>
                    <span
                      className="grip"
                      title={'拖动调整「' + g.name + '」的顺序'}
                      aria-hidden="true"
                      onPointerDown={(e) => begin(e, { kind: 'group', ids: [g.id], label: g.name })}
                    />
                    <button
                      onClick={() => {
                        fold((old) => (old.includes(g.id) ? old.filter((x) => x !== g.id) : [...old, g.id]));
                        clear();
                      }}
                      aria-expanded={!folded.includes(g.id)}
                    >
                      <i className="swatch" />
                      <strong>{g.name}</strong>
                    </button>
                  </div>
                )}
                {!folded.includes(g.id) && (rows.length ? rows.map(renderRow) : <div className="empty-drop">拖入环境</div>)}
              </section>
            ))}
            {!sections.length && <p className="directory-empty">没有匹配的环境</p>}
          </div>
        </div>
      </div>
      <DragOverlays drag={drag} groups={groups} peek={peek} members={members} accent={accent} dest={dest} />
    </div>
  );
}

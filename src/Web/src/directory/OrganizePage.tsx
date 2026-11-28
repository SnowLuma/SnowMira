import { useState } from 'react';
import { SelectMenu } from '../components/DropdownMenu';
import { LineInput } from '../components/LineInput';
import { FormPage } from '../editor/FormPage';
import { ungrouped, type State } from '../model';
import { groupColor, groupOf, layoutOf, moveMembers, type SaveLayout } from './catalog';

export type Panel = { kind: 'move' | 'new' | 'rename'; ids: string[] };

interface Props {
  state: State;
  panel: Panel;
  save: SaveLayout;
  close(): void;
  done(): void;
}

export function OrganizePage({ state, panel, save, close, done }: Props) {
  if (panel.kind === 'new') return <NewGroupForm state={state} ids={panel.ids} save={save} close={close} done={done} />;
  if (panel.kind === 'rename') return <RenameGroupForm state={state} groupId={panel.ids[0]} save={save} close={close} done={done} />;
  return <MoveProfilesForm state={state} ids={panel.ids} save={save} close={close} done={done} />;
}

function NewGroupForm({ state, ids, save, close, done }: Omit<Props, 'panel'> & { ids: string[] }) {
  const [name, setName] = useState('');
  const layout = layoutOf(state);

  async function submit() {
    const group = { id: crypto.randomUUID(), name: name.trim() };
    const groups = [...layout.groups];
    const insertAt = groups.at(-1)?.id === ungrouped.id ? groups.length - 1 : groups.length;
    groups.splice(insertAt, 0, group);
    await save(moveMembers({ ...layout, groups }, ids, { group: group.id }));
    done();
  }

  return (
    <FormPage id="organize" title="新建分组" backLabel="项目管理" confirm="创建" close={close} submit={submit}>
      <label>
        分组名称
        <LineInput required maxLength={40} data-focus value={name} onChange={(e) => setName(e.target.value)} />
      </label>
    </FormPage>
  );
}

function RenameGroupForm({ state, groupId, save, close, done }: Omit<Props, 'panel'> & { groupId: string }) {
  const layout = layoutOf(state);
  const current = layout.groups.find((g) => g.id === groupId);
  const [name, setName] = useState(current?.name ?? '');

  async function submit() {
    await save({
      ...layout,
      groups: layout.groups.map((g) => (g.id === groupId ? { ...g, name: name.trim() } : g))
    });
    done();
  }

  return (
    <FormPage id="organize" title="重命名分组" backLabel="项目管理" confirm="保存" close={close} submit={submit}>
      <label>
        分组名称
        <LineInput required maxLength={40} data-focus value={name} onChange={(e) => setName(e.target.value)} />
      </label>
    </FormPage>
  );
}

function MoveProfilesForm({ state, ids, save, close, done }: Omit<Props, 'panel'> & { ids: string[] }) {
  const layout = layoutOf(state);
  const groups = layout.groups;
  const [target, setTarget] = useState(groups[0].id);
  const [position, setPosition] = useState('last');
  const available = state.profiles.filter((p) => groupOf(p) === target && !ids.includes(p.id));

  async function submit() {
    const row = position === 'first' ? available[0]?.id : position === 'last' ? undefined : position;
    await save(moveMembers(layout, ids, { group: target, row }));
    done();
  }

  return (
    <FormPage id="organize" title="移动环境" backLabel="项目管理" confirm="移动" close={close} submit={submit}>
      <div>
        <span>目标分组</span>
        <SelectMenu
          label="目标分组"
          value={target}
          onChange={(value) => {
            setTarget(value);
            setPosition('last');
          }}
          options={groups.map((g) => ({ value: g.id, label: g.name, swatch: groupColor(g.id) }))}
        />
      </div>
      <div>
        <span>放置位置</span>
        <SelectMenu
          label="放置位置"
          value={position}
          onChange={setPosition}
          options={[
            { value: 'last', label: '组末尾' },
            ...(available.length > 0 ? [{ value: 'first', label: '组开头' }] : []),
            ...available.map((p) => ({ value: p.id, label: `在「${p.name}」之前` }))
          ]}
        />
      </div>
    </FormPage>
  );
}

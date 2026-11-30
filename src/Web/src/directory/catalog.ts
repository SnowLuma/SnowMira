import { ungrouped, type Group, type State } from '../model';

interface Member {
  id: string;
  groupId: string | null;
}
export interface Layout {
  groups: Group[];
  profiles: Member[];
}
export interface Position {
  group: string;
  row?: string;
  after?: boolean;
}
export type SaveLayout = (next: Layout) => Promise<void>;

export const groupOf = (profile: Member) => profile.groupId ?? ungrouped.id;
export function groupMembers<T extends Member>(groups: Group[], profiles: T[]) {
  const buckets = new Map(groups.map(group => [group.id, [] as T[]]));
  for (const profile of profiles) buckets.get(groupOf(profile))!.push(profile);
  return buckets;
}
export function layoutOf(state: State): Layout {
  const groups = [...state.groups];
  groups.splice(state.ungroupedIndex ?? groups.length, 0, { id: ungrouped.id, name: state.ungroupedName || ungrouped.name });
  return { groups, profiles: state.profiles.map(({ id, groupId }) => ({ id, groupId })) };
}
export function storedLayout({ groups, profiles }: Layout) {
  const index = groups.findIndex(group => group.id === ungrouped.id);
  const ug = groups.find(group => group.id === ungrouped.id);
  return { groups: groups.filter(group => group.id !== ungrouped.id), profiles,
    ungroupedIndex: index === groups.length - 1 ? null : index,
    ungroupedName: ug && ug.name !== ungrouped.name ? ug.name : null };
}
export function sameLayout(a: Layout | null, b: Layout): boolean {
  return a !== null && a.groups.length === b.groups.length && a.profiles.length === b.profiles.length
    && a.groups.every((group, i) => group.id === b.groups[i].id && group.name === b.groups[i].name)
    && a.profiles.every((profile, i) => profile.id === b.profiles[i].id && profile.groupId === b.profiles[i].groupId);
}
export function moveMembers(layout: Layout, ids: string[], to: Position): Layout {
  const chosen = new Set(ids);
  if (!chosen.size || (to.row && chosen.has(to.row))) return layout;
  const groups = layout.groups;
  if (!groups.some((group) => group.id === to.group)) return layout;
  const inOrder = [...groupMembers(groups, layout.profiles).values()].flat();
  const block = inOrder
    .filter((p) => chosen.has(p.id))
    .map((p) => ({ ...p, groupId: to.group === ungrouped.id ? null : to.group }));
  const remaining = groupMembers(groups, inOrder.filter(p => !chosen.has(p.id)));
  const members = remaining.get(to.group)!;
  const index = to.row ? members.findIndex((p) => p.id === to.row) : members.length;
  if (index < 0) return layout;
  members.splice(index + Number(!!to.row && !!to.after), 0, ...block);
  const profiles = [...remaining.values()].flat();
  if (profiles.every((p, i) => p.id === inOrder[i].id && p.groupId === inOrder[i].groupId)) return layout;
  return { ...layout, profiles };
}
export function reorderGroup(layout: Layout, id: string, target: string, after: boolean): Layout {
  const source = layout.groups.find((g) => g.id === id);
  if (!source || id === target) return layout;
  const groups = layout.groups.filter((g) => g.id !== id);
  const index = groups.findIndex((g) => g.id === target);
  if (index < 0) return layout;
  groups.splice(index + Number(after), 0, source);
  return { ...layout, groups };
}
const tones = ['#176d66', '#6159a2', '#a85837', '#396f94', '#9a526d', '#707343'];
export function groupColor(id: string) {
  if (id === ungrouped.id) return '#63717b';
  return tones[Array.from(id).reduce((n, c) => n + c.charCodeAt(0), 0) % tones.length];
}

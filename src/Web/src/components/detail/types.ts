export type ProfileAction =
  | 'start'
  | 'close'
  | 'connection'
  | 'toml'
  | 'env'
  | 'proxy'
  | 'set-key'
  | 'import-auth'
  | 'set-icon'
  | 'reset-icon'
  | 'repair-shortcut'
  | 'locate-shortcut'
  | 'rename'
  | 'unlink';

export type DetailTab = 'overview' | 'access' | 'storage' | 'sessions' | 'billing' | 'tools' | 'network' | 'misc';

export const detailTabs: readonly { key: DetailTab; label: string }[] = [
  { key: 'overview', label: '概览' },
  { key: 'access', label: '接入' },
  { key: 'storage', label: '储存' },
  { key: 'sessions', label: '会话' },
  { key: 'billing', label: '计费' },
  { key: 'tools', label: '工具' },
  { key: 'network', label: '网络' },
  { key: 'misc', label: '杂项' }
];

export interface ToolItem {
  id: string;
  kind: 'skill' | 'rule' | 'agents' | 'mcp';
  name: string;
  detail: string;
}

export interface ToolsData {
  items: ToolItem[];
}

export interface StorageData {
  totalBytes: number;
  homeBytes: number;
  desktopBytes: number;
  workspaceBytes: number;
  breakdown: { id: string; label: string; bytes: number }[];
}

export interface SessionItem {
  id: string;
  title: string;
  updatedAt: string;
  cwd: string | null;
  provider: string | null;
  source: string | null;
  archived: boolean;
  bytes: number;
}

export interface SessionsData {
  totalCount: number;
  activeCount: number;
  archivedCount: number;
  sessions: SessionItem[];
}

export interface SessionDetailData {
  id: string;
  title: string;
  updatedAt: string;
  cwd: string | null;
  model: string | null;
  archived: boolean;
  costUsd: number;
  totalTokens: number;
  messages: {
    role: 'user' | 'assistant' | 'tool';
    text: string;
    toolName: string | null;
    timestamp: string | null;
  }[];
}

export interface BillingData {
  summary: {
    inputTokens: number;
    cachedInputTokens: number;
    outputTokens: number;
    reasoningOutputTokens: number;
    totalTokens: number;
    totalCostUsd: number;
    inputCostUsd: number;
    cachedCostUsd: number;
    outputCostUsd: number;
    sessionCount: number;
  };
  rateLimit: {
    planType: string | null;
    usedPercent: number | null;
    resetsAt: number | null;
    creditsBalance: string | null;
  } | null;
  sessions: {
    id: string;
    title: string;
    updatedAt: string;
    model: string | null;
    inputTokens: number;
    cachedInputTokens: number;
    outputTokens: number;
    reasoningOutputTokens: number;
    totalTokens: number;
    costUsd: number;
    inputCostUsd: number;
    cachedCostUsd: number;
    outputCostUsd: number;
    archived: boolean;
  }[];
}

export function formatBytes(bytes: number) {
  if (bytes < 1024) return `${bytes} B`;
  const units = ['KB', 'MB', 'GB', 'TB'];
  let value = bytes / 1024;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index++;
  }
  return `${value >= 100 ? value.toFixed(0) : value.toFixed(1)} ${units[index]}`;
}

export function formatTokens(count: number) {
  if (count >= 1_000_000) return `${(count / 1_000_000).toFixed(2)}M`;
  if (count >= 10_000) return `${(count / 1_000).toFixed(1)}K`;
  return count.toLocaleString();
}

export function formatUsd(usd: number) {
  if (usd <= 0) return '$0.00';
  if (usd < 0.01) return `$${usd.toFixed(4)}`;
  return `$${usd.toFixed(2)}`;
}

export function formatTime(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString('zh-CN', { hour12: false });
}

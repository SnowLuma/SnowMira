import { useEffect, useReducer, useRef } from 'react';
import { send } from '../../bridge';
import type { BillingData, DetailTab, SessionDetailData, SessionItem, SessionsData, StorageData, ToolsData } from './types';

type ResourceKey = 'storage' | 'sessions' | 'billing' | 'tools';

interface ProfileCache {
  storage?: StorageData;
  sessions?: SessionsData;
  billing?: BillingData;
  tools?: ToolsData;
  fetchedAt: Partial<Record<ResourceKey, number>>;
}

const CacheTtlMs = 30_000;
const profileCache = new Map<string, ProfileCache>();
const sessionDetailCache = new Map<string, SessionDetailData>();
const inflightRequests = new Map<string, Promise<unknown>>();

interface State {
  storage: StorageData | null;
  sessions: SessionsData | null;
  billing: BillingData | null;
  tools: ToolsData | null;
  sessionDetail: SessionDetailData | null;
  loadingTab: ResourceKey | null;
  loadingSession: boolean;
  error: string | null;
}

type Action =
  | { type: 'reset'; cached?: ProfileCache }
  | { type: 'load_start'; key: ResourceKey }
  | { type: 'load_success'; key: ResourceKey; data: unknown }
  | { type: 'load_error'; error: string }
  | { type: 'session_start'; cached?: SessionDetailData }
  | { type: 'session_success'; data: SessionDetailData }
  | { type: 'session_close' };

function reducer(state: State, action: Action): State {
  switch (action.type) {
    case 'reset':
      return {
        storage: action.cached?.storage ?? null,
        sessions: action.cached?.sessions ?? null,
        billing: action.cached?.billing ?? null,
        tools: action.cached?.tools ?? null,
        sessionDetail: null,
        loadingTab: null,
        loadingSession: false,
        error: null
      };
    case 'load_start':
      return { ...state, loadingTab: action.key, error: null };
    case 'load_success':
      return { ...state, [action.key]: action.data, loadingTab: state.loadingTab === action.key ? null : state.loadingTab };
    case 'load_error':
      return { ...state, loadingTab: null, loadingSession: false, error: action.error };
    case 'session_start':
      return {
        ...state,
        sessionDetail: action.cached ?? state.sessionDetail,
        loadingSession: !action.cached,
        error: null
      };
    case 'session_success':
      return { ...state, sessionDetail: action.data, loadingSession: false };
    case 'session_close':
      return { ...state, sessionDetail: null, error: null };
  }
}

const actionNames: Record<ResourceKey, string> = {
  storage: 'read-storage',
  sessions: 'read-sessions',
  billing: 'read-billing',
  tools: 'read-tools'
};

function getCache(profileId: string): ProfileCache {
  let entry = profileCache.get(profileId);
  if (!entry) {
    entry = { fetchedAt: {} };
    profileCache.set(profileId, entry);
  }
  return entry;
}

export function useDetailData(profileId: string, exists: boolean, tab: DetailTab) {
  const [state, dispatch] = useReducer(reducer, profileId, (id) => {
    const cached = profileCache.get(id);
    return {
      storage: cached?.storage ?? null,
      sessions: cached?.sessions ?? null,
      billing: cached?.billing ?? null,
      tools: cached?.tools ?? null,
      sessionDetail: null,
      loadingTab: null,
      loadingSession: false,
      error: null
    };
  });

  const activeProfileRef = useRef(profileId);
  activeProfileRef.current = profileId;
  const sessionEpochRef = useRef(0);

  useEffect(() => {
    sessionEpochRef.current++;
    dispatch({ type: 'reset', cached: profileCache.get(profileId) });
  }, [profileId]);

  async function fetchResource(key: ResourceKey, force = false, silent = false) {
    if (!exists) return;
    const cache = getCache(profileId);
    const age = Date.now() - (cache.fetchedAt[key] ?? 0);
    if (!force && cache[key] && age < CacheTtlMs) return;

    if (!silent && !cache[key]) dispatch({ type: 'load_start', key });
    const reqKey = `${profileId}:${key}`;
    let request = !force ? inflightRequests.get(reqKey) : undefined;
    if (!request) {
      request = send(actionNames[key], { id: profileId }).finally(() => {
        if (inflightRequests.get(reqKey) === request) inflightRequests.delete(reqKey);
      });
      inflightRequests.set(reqKey, request);
    }
    try {
      const data = await request;
      cache[key] = data as never;
      cache.fetchedAt[key] = Date.now();
      if (activeProfileRef.current === profileId)
        dispatch({ type: 'load_success', key, data });
    } catch (e) {
      if (!silent && activeProfileRef.current === profileId)
        dispatch({ type: 'load_error', error: (e as Error).message });
    }
  }

  useEffect(() => {
    if (!exists) return;
    if (tab === 'overview') {
      void Promise.all([
        fetchResource('storage', false, true),
        fetchResource('sessions', false, true),
        fetchResource('billing', false, true)
      ]);
    } else if (tab === 'storage' || tab === 'sessions' || tab === 'billing' || tab === 'tools') {
      void fetchResource(tab);
    }
  }, [profileId, exists, tab]);

  async function openSession(item: SessionItem) {
    const epoch = ++sessionEpochRef.current;
    const isCurrent = () => activeProfileRef.current === profileId && sessionEpochRef.current === epoch;
    const cacheKey = `${profileId}:${item.id}`;
    const cached = sessionDetailCache.get(cacheKey);
    dispatch({ type: 'session_start', cached });
    try {
      const data = await send<SessionDetailData>('read-session-detail', {
        id: profileId,
        sessionId: item.id,
        archived: item.archived
      });
      sessionDetailCache.set(cacheKey, data);
      if (!isCurrent()) return;
      dispatch({ type: 'session_success', data });
    } catch (e) {
      if (cached || !isCurrent()) return;
      dispatch({ type: 'load_error', error: (e as Error).message });
    }
  }

  function invalidate(targetId?: string, ...keys: ResourceKey[]) {
    for (const id of targetId ? [profileId, targetId] : [profileId]) {
      const entry = profileCache.get(id);
      if (!entry) continue;
      for (const k of keys) {
        delete entry[k];
        delete entry.fetchedAt[k];
      }
    }
  }

  return {
    ...state,
    refresh: (key: ResourceKey) => void fetchResource(key, true, false),
    invalidate,
    openSession: (item: SessionItem) => void openSession(item),
    closeSession: () => {
      sessionEpochRef.current++;
      dispatch({ type: 'session_close' });
    }
  };
}

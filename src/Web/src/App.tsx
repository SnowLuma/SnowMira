import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type DragEvent } from 'react';
import { pickDirectory, send, subscribe, windowAction } from './bridge';
import { Detail, type ProfileAction } from './components/Detail';
import { PreferencesPage } from './components/PreferencesPage';
import { TitleBar } from './components/TitleBar';
import { Directory } from './directory/Directory';
import { OrganizePage, type Panel } from './directory/OrganizePage';
import { layoutOf, moveMembers, sameLayout, storedLayout, type Layout } from './directory/catalog';
import { EditorPage } from './editor/EditorPage';
import type { Editor } from './editor/types';
import { ungrouped, type Appearance, type Preferences, type Running, type State, type UpdateRelease } from './model';
import { useOperations } from './operations';

type OpenEditor = Editor | { kind: 'organize'; panel: Panel; done(): void };

export function App() {
  const [state, setState] = useState<State | null>(null);
  const [detailId, navigate] = useState<string | null>(null);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [editor, setEditor] = useState<OpenEditor | null>(null);
  const [loadError, setLoadError] = useState('');
  const [toast, setToast] = useState<{ message: string; error?: boolean } | null>(null);
  const [update, setUpdate] = useState<UpdateRelease | null | undefined>(undefined);
  const [updatePercent, setUpdatePercent] = useState(0);
  const maximizedRef = useRef(false);

  const { busy, execute } = useOperations();
  const trigger = useRef<HTMLElement | null>(null);
  const editorTrigger = useRef<HTMLElement | null>(null);
  const routeRef = useRef<HTMLElement>(null);
  const previousPage = useRef<string | null>(null);
  const history = useRef<Layout[]>([]);
  const lastLayout = useRef<Layout | null>(null);
  const latestRunning = useRef<Running | null>(null);

  const [clipboardConn, setClipboardConn] = useState<{ raw: string; key: string; url: string; host: string } | null>(null);
  const lastClipboard = useRef<string>('');
  const profile = state?.profiles.find((item) => item.id === detailId);
  const activeRoute = settingsOpen ? 'settings' : editor ? 'editor' : profile ? 'detail' : 'home';
  const pageId = activeRoute === 'settings' ? 'settings' : activeRoute === 'editor' ? 'edit-' + editor!.kind : profile?.id ?? null;
  const client = profile?.client ?? state?.client;
  const notice =
    loadError ||
    profile?.error ||
    profile?.shortcutError ||
    client?.error ||
    (profile && !client?.executable ? '未检测到 Codex 桌面版。' : state?.running.error);

  const report = (message: string) => setToast({ message, error: true });

  async function refresh(id?: string) {
    const data = await send<State>('state');
    if (latestRunning.current && latestRunning.current.version > data.running.version) data.running = latestRunning.current;
    latestRunning.current = data.running;
    setState(data);
    setLoadError('');
    const layout = layoutOf(data);
    if (!sameLayout(lastLayout.current, layout)) history.current = [];
    lastLayout.current = layout;
    navigate((current) => id ?? (data.profiles.some((item) => item.id === current) ? current : null));
    return data;
  }

  async function run<T>(name: string, operation: () => Promise<T>): Promise<T | undefined> {
    try {
      return await execute(name, operation);
    } catch (err) {
      const message = (err as Error).message;
      if (state) setToast({ message, error: true });
      else setLoadError(message);
    }
  }

  function dragOver(e: DragEvent) {
    if (!e.dataTransfer.types.includes('Files')) return;
    e.preventDefault();
    e.dataTransfer.dropEffect = busy || editor ? 'none' : 'link';
  }

  function dropShortcut(e: DragEvent) {
    if (!e.dataTransfer.types.includes('Files')) return;
    e.preventDefault();
    if (busy || editor) return;
    const files = Array.from(e.dataTransfer.files);
    void run('open-shortcut', async () => {
      const id = await send<string>('open-shortcut', {}, files);
      await refresh(id);
      setSettingsOpen(false);
    });
  }

  useEffect(() => {
    const off = subscribe((data) => {
      if (data.type === 'window-state') {
        maximizedRef.current = data.maximized;
        setState((current) => current && { ...current, backdropAvailable: data.backdropAvailable });
      }
      if (data.type === 'update-progress') setUpdatePercent(data.percent);
      if (data.type === 'protocol') {
        if (data.error) report(data.error);
        else {
          void run('protocol', async () => {
            await refresh(data.id);
            setSettingsOpen(false);
            if (data.message) setToast({ message: data.message });
          });
        }
      }
      if (data.type === 'running' && (!latestRunning.current || data.running.version >= latestRunning.current.version)) {
        latestRunning.current = data.running;
        setState((previous) => previous && { ...previous, running: data.running });
      }
    });
    void run('state', () =>
      refresh().then(() => {
        void send<UpdateRelease | null>('check-update')
          .then((release) => {
            setUpdate(release);
            if (release) setToast({ message: `发现新版本 v${release.version}，可在设置中下载更新。` });
          })
          .catch(() => {});
      })
    );
    return off;
  }, []);

  useEffect(() => {
    if (!state || activeRoute !== 'home' || !state.preferences.autoStartPrompted) return;
    const checkClipboard = () => {
      void send<{ raw: string; key: string; url: string; host: string } | null>('check-clipboard-conn')
        .then((res) => {
          if (res && res.raw !== lastClipboard.current) {
            lastClipboard.current = res.raw;
            setClipboardConn(res);
          }
        })
        .catch(() => {});
    };
    checkClipboard();
    window.addEventListener('focus', checkClipboard);
    return () => window.removeEventListener('focus', checkClipboard);
  }, [!!state, activeRoute, state?.preferences.autoStartPrompted]);

  useEffect(() => {
    const border = 5;
    const corner = 14;
    const hitAt = (x: number, y: number): { hit: number; cursor: string } | null => {
      if (maximizedRef.current) return null;
      const w = window.innerWidth;
      const h = window.innerHeight;
      const left = x < border;
      const right = x >= w - border;
      const top = y < border;
      const bottom = y >= h - border;
      if (!left && !right && !top && !bottom) return null;
      if (top) {
        if (x < corner) return { hit: 13, cursor: 'nwse-resize' };
        if (x >= w - corner) return { hit: 14, cursor: 'nesw-resize' };
        return { hit: 12, cursor: 'ns-resize' };
      }
      if (bottom) {
        if (x < corner) return { hit: 16, cursor: 'nesw-resize' };
        if (x >= w - corner) return { hit: 17, cursor: 'nwse-resize' };
        return { hit: 15, cursor: 'ns-resize' };
      }
      if (y < corner) return { hit: left ? 13 : 14, cursor: left ? 'nwse-resize' : 'nesw-resize' };
      if (y >= h - corner) return { hit: left ? 16 : 17, cursor: left ? 'nesw-resize' : 'nwse-resize' };
      return { hit: left ? 10 : 11, cursor: 'ew-resize' };
    };
    const onMove = (e: PointerEvent) => {
      document.documentElement.style.cursor = hitAt(e.clientX, e.clientY)?.cursor ?? '';
    };
    const onDown = (e: PointerEvent) => {
      if (e.button !== 0) return;
      const match = hitAt(e.clientX, e.clientY);
      if (!match) return;
      e.preventDefault();
      e.stopPropagation();
      windowAction('window-resize', { hit: match.hit });
    };
    window.addEventListener('pointermove', onMove, { passive: true });
    window.addEventListener('pointerdown', onDown, { capture: true });
  return () => {
      document.documentElement.style.cursor = '';
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerdown', onDown, { capture: true });
    };
  }, []);

  useEffect(() => {
    if (!toast) return;
    const timer = setTimeout(() => setToast(null), 4800);
  return () => clearTimeout(timer);
  }, [toast]);

  function goBack() {
    if (busy) return;
    if (settingsOpen) setSettingsOpen(false);
    else if (editor) setEditor(null);
    else navigate(null);
  }

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.isComposing || event.defaultPrevented) return;
      if (activeRoute !== 'home' && (event.key === 'Escape' || (event.altKey && event.key === 'ArrowLeft'))) {
        event.preventDefault();
        goBack();
        return;
      }
      if (event.key !== 'F5') return;
      event.preventDefault();
      if (!editor) void run('refresh', () => refresh());
    }
    window.addEventListener('keydown', onKeyDown);
  return () => window.removeEventListener('keydown', onKeyDown);
  });

  useLayoutEffect(() => {
    if (previousPage.current === pageId) return;
    const from = previousPage.current;
    previousPage.current = pageId;
    const page = routeRef.current?.querySelector<HTMLElement>('[data-page]:not([hidden])');
    if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
      page?.animate(
        [{ opacity: 0.25, transform: `translateX(${pageId ? 10 : -8}px)` }, { opacity: 1, transform: 'none' }],
        { duration: 180, easing: 'ease-out' }
      );
    }
    const opener = from?.startsWith('edit-') ? editorTrigger.current : trigger.current;
    const focus =
      (from === 'settings' ? document.getElementById('app-settings') : null) ??
      (opener?.offsetParent && page?.contains(opener) ? opener : null) ??
      page?.querySelector<HTMLElement>('[data-focus]') ??
      page?.querySelector<HTMLElement>('[data-back], .search input');
    focus?.focus({ preventScroll: true });
  }, [pageId]);

  function openDetail(id: string) {
    if (busy) return;
    trigger.current = document.activeElement as HTMLElement;
    navigate(id);
  }

  function showEditor(next: OpenEditor) {
    if (busy) return;
    editorTrigger.current = document.activeElement as HTMLElement;
    setEditor(next);
  }

  function profileAction(action: ProfileAction) {
    if (!profile) return;
    switch (action) {
      case 'connection':
        return showEditor({ kind: 'create', profile });
      case 'rename':
      case 'unlink':
      case 'set-key':
      case 'import-auth':
        return showEditor({ kind: action, profile });
      case 'env':
      case 'toml':
      case 'proxy':
        return void run(action, async () => {
          editorTrigger.current = document.activeElement as HTMLElement;
          const setting = await send<{ value: string }>('read-' + action, { id: profile.id });
          setEditor({ kind: action, profile, ...setting });
        });
      default:
        void run(action, async () => {
          const message = await send<string | null>(action, { id: profile.id });
          if (!message) return;
          setToast({ message });
          if (action === 'set-icon' || action === 'reset-icon' || action === 'repair-shortcut') await refresh();
        });
    }
  }

  async function saveLayout(next: Layout, undo = false) {
    const expected = layoutOf(state!);
    if (sameLayout(expected, next)) return;
    const stored = storedLayout(next);
    await send('organize', { layout: stored });
    history.current = undo ? history.current.slice(0, -1) : [...history.current.slice(-19), expected];
    lastLayout.current = next;
    setState((current) => {
      if (!current) return current;
      const byId = new Map(current.profiles.map((item) => [item.id, item]));
      return {
        ...current,
        groups: stored.groups,
        ungroupedIndex: stored.ungroupedIndex,
        ungroupedName: stored.ungroupedName,
        profiles: next.profiles.map(({ id, groupId }) => ({ ...byId.get(id)!, groupId }))
      };
    });
    setToast({ message: undo ? '已撤销目录更改。' : '已更新环境目录。' });
  }

  async function changeAppearance(appearance: Appearance) {
    try {
      await execute('appearance', async () => {
        const preferences = await send<Preferences>('set-appearance', appearance);
        setState((current) => current && { ...current, preferences });
      }, true);
    } catch (err) {
      windowAction('window-end-preview');
      report((err as Error).message);
    }
  }

  function changeAutoStart(enabled: boolean, prompted = false) {
    return run('auto-start', async () => {
      const next = await send<Pick<State, 'autoStartEnabled' | 'preferences'>>('set-auto-start', { enabled, prompted });
      setState((prev) => prev && { ...prev, ...next });
    });
  }

  function changeBackground(action: 'pick-background' | 'reset-background') {
    return run('background', async () => {
      const preferences = await send<Preferences | null>(action);
      if (preferences) setState((current) => current && { ...current, preferences });
    });
  }

  async function editorSaved(message: string, id?: string, checkKey?: boolean) {
    try {
      const data = await refresh(id);
      const current = data.profiles.find((item) => item.id === (id ?? profile?.id));
      setEditor(checkKey && current?.keyState === 'missing' ? { kind: 'set-key', profile: current } : null);
      setToast({ message });
    } catch (err) {
      // The mutation has committed. Retry the read rather than submitting the form again.
      setEditor(null);
      if (id) navigate(id);
      setLoadError('更改已保存，重新读取环境失败。' + (err as Error).message);
    }
  }

  const patchProfile = (id: string, patch: Partial<State['profiles'][number]>) =>
    setState((prev) => prev && { ...prev, profiles: prev.profiles.map((item) => (item.id === id ? { ...item, ...patch } : item)) });

  return (
    <>
      {state?.preferences.customBackground && (
        <div
          className="custom-background"
          aria-hidden="true"
          style={{ '--saved-transparency': state.preferences.backgroundTransparency } as CSSProperties}
        >
          <img
            className="custom-background-image"
            src={`/backgrounds/${encodeURIComponent(state.preferences.customBackground)}`}
            alt=""
          />
        </div>
      )}
      <TitleBar settingsOpen={settingsOpen} disabled={!state || !!busy} settings={() => setSettingsOpen((open) => !open)} />
      {!settingsOpen && !editor && notice && (
        <div id="notice" className="notice" role="alert">
          {notice}
          <button className="button small" onClick={() => run('refresh', () => refresh())}>
            重新读取
          </button>
        </div>
      )}
      <main className="page-route" ref={routeRef} onDragOver={dragOver} onDrop={dropShortcut}>
        {!state && !loadError && (
          <section className="loading" role="status">
            <span className="spinner" />
            正在读取环境…
          </section>
        )}
        {state && (
          <div className="home-route" data-page hidden={activeRoute !== 'home'}>
            <Directory
              s={state}
              active={activeRoute === 'home'}
              create={() => showEditor({ kind: 'create' })}
              importProfile={() =>
                run('import', async () => {
                  const result = await send<{ id: string } | null>('import');
                  if (result) {
                    await refresh(result.id);
                    setToast({ message: '已打开导入的环境。' });
                  }
                })
              }
              organize={(panel, done) => showEditor({ kind: 'organize', panel, done })}
              open={(item) => openDetail(item.id)}
              save={(next) => execute('organize', () => saveLayout(next))}
              deleteProfiles={(ids) =>
                run('delete-profiles', async () => {
                  const message = await send<string>('delete-profiles', { ids });
                  await refresh();
                  setToast({ message });
                })
              }
              report={report}
              undo={history.current.length ? () => execute('organize', () => saveLayout(history.current.at(-1)!, true)) : undefined}
            />
          </div>
        )}
        {state && profile && (
          <div className="detail-scroll" data-page key={profile.id} hidden={activeRoute !== 'detail'}>
            <Detail
              state={state}
              profile={profile}
              busy={busy}
              back={goBack}
              action={profileAction}
              toggleShortcut={(enabled) =>
                void run('shortcut', async () => {
                  const value = await send<boolean>('set-shortcut', { id: profile.id, enabled });
                  patchProfile(profile.id, { shortcutEnabled: value, shortcutError: null });
                  setToast({ message: value ? '已开启桌面快捷方式。' : '已关闭桌面快捷方式。' });
                })
              }
              toggleOAuthIntercept={(enabled) =>
                void run('oauth-intercept', async () => {
                  const value = await send<boolean>('set-oauth-intercept', { id: profile.id, enabled });
                  patchProfile(profile.id, { oauthInterceptEnabled: value });
                  setToast({ message: value ? '已开启 OAuth 拦截。' : '已关闭 OAuth 拦截。' });
                })
              }
              saveBrowserCommand={(template) =>
                run('browser-command', async () => {
                  const value = await send<string | null>('set-browser-command', { id: profile.id, value: template });
                  patchProfile(profile.id, { browserCommandTemplate: value });
                  setToast({ message: value ? '已保存浏览器模板。' : '已清空浏览器模板。' });
                })
              }
              saveEnvironment={(fields) =>
                run('edit-environment', async () => {
                  const message = await send<string>('edit-environment', { ...fields, id: profile.id });
                  await refresh();
                  setToast({ message });
                })
              }
              notify={(message, shouldRefresh) =>
                void run('notify', async () => {
                  if (shouldRefresh) await refresh();
                  setToast({ message });
                })
              }
              saveInstallationId={(value) =>
                run('installation-id', async () => {
                  const next = await send<string>('set-installation-id', { id: profile.id, value });
                  patchProfile(profile.id, { installationId: next });
                  setToast({ message: '已保存 Install ID。' });
                })
              }
              editTool={(toolKind, itemId) =>
                toolKind === 'mcp'
                  ? profileAction('toml')
                  : void run('read-tool', async () => {
                      editorTrigger.current = document.activeElement as HTMLElement;
                      const { value } = await send<{ value: string }>('read-tool', { id: profile.id, kind: toolKind, itemId });
                      setEditor({ kind: 'edit-tool', profile, toolKind, itemId, value });
                    })
              }
              move={(group) =>
                void execute('organize', () =>
                  saveLayout(moveMembers(layoutOf(state), [profile.id], { group: group || ungrouped.id }))
                ).catch((e) => report((e as Error).message))
              }
              open={(folder) => run('open', () => send('open', { id: profile.id, folder }))}
            />
          </div>
        )}
        {state && settingsOpen && (
          <div className="preferences-scroll" data-page>
            <PreferencesPage
              app={state.app}
              update={update}
              updatePercent={updatePercent}
              checkUpdate={() => void run('check-update', async () => {
                setUpdate(undefined);
                setUpdate(await send<UpdateRelease | null>('check-update'));
              })}
              downloadUpdate={() => void run('download-update', async () => {
                setUpdatePercent(0);
                await send('download-update');
                setToast({ message: '已打开更新包。' });
              })}
              preferences={state.preferences}
              autoStartEnabled={state.autoStartEnabled}
              client={state.client}
              defaultParent={state.defaultParent}
              available={state.backdropAvailable}
              busy={busy}
              returnTo={editor ? '返回编辑' : profile ? profile.name : '项目管理'}
              back={goBack}
              saveDirectory={(path) =>
                run('environment-directory', async () => {
                  const next = await send<Pick<State, 'preferences' | 'defaultParent'>>('set-environment-directory', { path });
                  setState((current) => current && { ...current, ...next });
                  return next.defaultParent;
                })
              }
              browseDirectory={(path) => run('pick-directory', () => pickDirectory(path))}
              changeClient={(action) =>
                run('client-path', async () => {
                  if (await send<boolean>(action)) await refresh();
                })
              }
              changeAutoStart={(enabled) => void changeAutoStart(enabled)}
              changeAutoManageShortcuts={(enabled) =>
                run('auto-manage-shortcuts', async () => {
                  try { await send<boolean>('set-auto-manage-shortcuts', { enabled }); }
                  finally { await refresh(); }
                })
              }
              changeAutoApplySystemProxy={(enabled) =>
                run('auto-apply-system-proxy', async () => {
                  const value = await send<boolean>('set-auto-apply-system-proxy', { enabled });
                  setState((prev) => prev && { ...prev, preferences: { ...prev.preferences, autoApplySystemProxy: value } });
                })
              }
              changeLabels={(enabled) =>
                run('labels', async () => {
                  const value = await send<boolean>('set-window-labels', { enabled });
                  setState((prev) => prev && { ...prev, preferences: { ...prev.preferences, windowLabelsEnabled: value } });
                })
              }
              changeAppearance={changeAppearance}
              changeBackground={(action) => void changeBackground(action)}
            />
          </div>
        )}
        {editor && state && (
          <div className="editor-route" data-page hidden={activeRoute !== 'editor'}>
            {editor.kind === 'organize' ? (
              <OrganizePage
                key={editor.panel.kind}
                panel={editor.panel}
                state={state}
                save={saveLayout}
                close={goBack}
                done={() => {
                  editor.done();
                  setEditor(null);
                }}
              />
            ) : (
              <EditorPage key={editor.kind} editor={editor} state={state} close={goBack} saved={editorSaved} />
            )}
          </div>
        )}
        {state && !state.preferences.autoStartPrompted && (
          <div className="modal-backdrop" role="presentation">
            <div className="modal-dialog" role="dialog" aria-modal="true" aria-labelledby="auto-start-prompt-title">
              <h2 id="auto-start-prompt-title">开机自启动</h2>
              <p>是否在登录 Windows 时自动启动 SnowMira？</p>
              <div className="modal-actions">
                <button className="button" disabled={!!busy} onClick={() => void changeAutoStart(false, true)}>
                  暂不
                </button>
                <button className="button primary" disabled={!!busy} onClick={() => void changeAutoStart(true, true)}>
                  开启
                </button>
              </div>
            </div>
          </div>
        )}
        {clipboardConn && activeRoute === 'home' && (
          <div className="modal-backdrop" role="presentation">
            <div className="modal-dialog" role="dialog" aria-modal="true" aria-labelledby="clipboard-conn-title">
              <h2 id="clipboard-conn-title">检测到接入配置</h2>
              <p>剪贴板中包含 {clipboardConn.host} 的 NewAPI 接入信息，是否新建隔离环境？</p>
              <div className="modal-actions">
                <button className="button" onClick={() => setClipboardConn(null)}>
                  忽略
                </button>
                <button
                  className="button primary"
                  onClick={() => {
                    const prefill = { endpoint: clipboardConn.url, apiKey: clipboardConn.key };
                    setClipboardConn(null);
                    setEditor({ kind: 'create', prefill });
                  }}
                >
                  新建环境
                </button>
              </div>
            </div>
          </div>
        )}
      </main>
      <div id="toast" className={'toast' + (toast?.error ? ' is-error' : '')} role="status" hidden={!toast}>
        {toast?.message}
      </div>
    </>
  );
}

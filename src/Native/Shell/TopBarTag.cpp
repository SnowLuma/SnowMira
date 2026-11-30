#include "TopBarTag.h"
#include <cstddef>
#include <mutex>
#include <string>

namespace {
struct RuntimeApi {
    using Current = void* (*)();
    using GetContext = void* (*)(void*, void**);
    using NewString = void* (*)(void**, void*, const char*, int, int);
    using Compile = void* (*)(void**, void*, void*, void*);
    using Run = void* (*)(void*, void**, void*);
    using Construct = void (*)(void*, void*);
    using Destruct = void (*)(void*);
    using DefaultLoop = void* (*)();
    using HandleSize = std::size_t (*)(int);
    using AsyncInit = int (*)(void*, void*, void (*)(void*));
    using AsyncSend = int (*)(void*);
    using Close = void (*)(void*, void (*)(void*));

    Current current{};
    GetContext context{};
    NewString new_string{};
    Compile compile{};
    Run run{};
    Construct scope_ctor{};
    Destruct scope_dtor{};
    Construct catch_ctor{};
    Destruct catch_dtor{};
    DefaultLoop loop{};
    HandleSize handle_size{};
    AsyncInit async_init{};
    AsyncSend async_send{};
    Close close{};

    bool Load(HMODULE mod) {
        if (!mod) return false;
        auto get = [mod](auto& fn, const char* name) {
            fn = reinterpret_cast<std::decay_t<decltype(fn)>>(GetProcAddress(mod, name));
            return fn != nullptr;
        };
        return get(current, "?GetCurrent@Isolate@v8@@SAPEAV12@XZ")
            && get(context, "?GetCurrentContext@Isolate@v8@@QEAA?AV?$Local@VContext@v8@@@2@XZ")
            && get(new_string, "?NewFromUtf8@String@v8@@SA?AV?$MaybeLocal@VString@v8@@@2@PEAVIsolate@2@PEBDW4NewStringType@2@H@Z")
            && get(compile, "?Compile@Script@v8@@SA?AV?$MaybeLocal@VScript@v8@@@2@V?$Local@VContext@v8@@@2@V?$Local@VString@v8@@@2@PEAVScriptOrigin@2@@Z")
            && get(run, "?Run@Script@v8@@QEAA?AV?$MaybeLocal@VValue@v8@@@2@V?$Local@VContext@v8@@@2@@Z")
            && get(scope_ctor, "??0HandleScope@v8@@QEAA@PEAVIsolate@1@@Z")
            && get(scope_dtor, "??1HandleScope@v8@@QEAA@XZ")
            && get(catch_ctor, "??0TryCatch@v8@@QEAA@PEAVIsolate@1@@Z")
            && get(catch_dtor, "??1TryCatch@v8@@QEAA@XZ")
            && get(loop, "uv_default_loop")
            && get(handle_size, "uv_handle_size")
            && get(async_init, "uv_async_init")
            && get(async_send, "uv_async_send")
            && get(close, "uv_close");
    }
};

constexpr UINT_PTR TimerId = 0x534D5447;
std::mutex g_mutex;
RuntimeApi g_api;
bool g_apiLoaded = false;
std::string g_pendingScript;
std::wstring g_lastApplied;
HWND g_targetWindow = nullptr;
volatile LONG g_timerPending = 0;

std::string WideToUtf8(const std::wstring& w) {
    if (w.empty()) return {};
    int len = WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
    if (len <= 0) return {};
    std::string out(static_cast<std::size_t>(len), '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), out.data(), len, nullptr, nullptr);
    return out;
}

std::string JsonEscape(const std::string& s) {
    std::string out = "\"";
    for (unsigned char c : s) {
        switch (c) {
        case '"': out += "\\\""; break;
        case '\\': out += "\\\\"; break;
        case '\b': out += "\\b"; break;
        case '\f': out += "\\f"; break;
        case '\n': out += "\\n"; break;
        case '\r': out += "\\r"; break;
        case '\t': out += "\\t"; break;
        default:
            if (c < 0x20) {
                char buf[8];
                snprintf(buf, sizeof(buf), "\\u%04x", c);
                out += buf;
            } else {
                out.push_back(static_cast<char>(c));
            }
        }
    }
    out.push_back('"');
    return out;
}

std::string BuildScript(const std::wstring& profileName, bool enabled) {
    std::string nameJson = JsonEscape(enabled ? WideToUtf8(profileName) : std::string{});
    return std::string(R"JS((() => {
  try {
    const nodeRequire = process.getBuiltinModule('module').createRequire(process.execPath);
    const { app, BrowserWindow, shell, clipboard, dialog } = nodeRequire('electron');
    const fs = process.getBuiltinModule('fs');
    const path = process.getBuiltinModule('path');
    const { spawn } = process.getBuiltinModule('child_process');
    if (!globalThis.__snowmiraOAuthHooked && shell?.openExternal) {
      globalThis.__snowmiraOAuthHooked = true;
      const origOpenExternal = shell.openExternal.bind(shell);
      const isOAuthUrl = (u) =>
        typeof u === 'string' && (u.startsWith('https://chatgpt.com/codex/desktop-auth') || u.startsWith('https://auth.openai.com/'));
      const readOAuthConfig = () => {
        try {
          const raw = fs.readFileSync(path.join(process.env.CODEX_HOME, '..', 'snowmira.json'), 'utf8').replace(/^\uFEFF/, '');
          const cfg = JSON.parse(raw);
          return {
            enabled: cfg.oauthInterceptEnabled !== false,
            template: typeof cfg.browserCommandTemplate === 'string' ? cfg.browserCommandTemplate.trim() : ''
          };
        } catch {
          return { enabled: true, template: '' };
        }
      };
      shell.openExternal = async (url, options) => {
        if (isOAuthUrl(url)) {
          const cfg = readOAuthConfig();
          if (cfg.enabled) {
            if (cfg.template) {
              const cmd = cfg.template.includes('{url}')
                ? cfg.template.replaceAll('{url}', url)
                : `${cfg.template} "${url}"`;
              spawn(cmd, { shell: true, detached: true, stdio: 'ignore' }).unref();
              return;
            }
            clipboard.writeText(url);
            const res = await dialog.showMessageBox({
              type: 'info',
              title: 'OAuth 拦截',
              message: '已复制登录链接到剪贴板',
              detail: url,
              buttons: ['确定', '在默认浏览器打开'],
              defaultId: 0,
              cancelId: 0
            });
            if (res.response === 1) return origOpenExternal(url, options);
            return;
          }
        }
        return origOpenExternal(url, options);
      };
    }
    const label = )JS") + nameJson + R"JS(;
    globalThis.__snowmiraLabel = label;
    const applyToWindow = (win) => {
      if (!win || win.isDestroyed()) return;
      const pageJs = `(() => {
        const id = 'snowmira-env-tag';
        const text = ${JSON.stringify(globalThis.__snowmiraLabel || '')};
        const mount = () => {
          const parent = document.body || document.documentElement;
          if (!parent) return;
          let el = document.getElementById(id);
          if (!text) { if (el) el.remove(); return; }
          if (!el) {
            el = document.createElement('div');
            el.id = id;
            Object.assign(el.style, {
              position: 'fixed',
              top: '8px',
              right: '152px',
              zIndex: '99999',
              pointerEvents: 'none',
              fontSize: '12px',
              fontWeight: '500',
              lineHeight: '20px',
              opacity: '0.68',
              letterSpacing: '0.02em',
              userSelect: 'none',
              whiteSpace: 'nowrap',
              maxWidth: '220px',
              overflow: 'hidden',
              textOverflow: 'ellipsis'
            });
            parent.appendChild(el);
          }
          if (el.textContent !== text) el.textContent = text;
        };
        window.__snowmiraMount = mount;
        mount();
        if (!window.__snowmiraObserver) {
          window.__snowmiraObserver = new MutationObserver(() => window.__snowmiraMount && window.__snowmiraMount());
          window.__snowmiraObserver.observe(document.documentElement, { childList: true, subtree: true });
        }
      })()`;
      win.webContents.executeJavaScript(pageJs, true).catch(() => {});
    };
    const hookWindow = (win) => {
      if (!win || win.isDestroyed() || win.__snowmiraHooked) return;
      win.__snowmiraHooked = true;
      win.webContents.on('did-finish-load', () => applyToWindow(win));
      win.webContents.on('dom-ready', () => applyToWindow(win));
    };
    BrowserWindow.getAllWindows().forEach((win) => {
      hookWindow(win);
      applyToWindow(win);
    });
    if (!globalThis.__snowmiraAppHooked) {
      globalThis.__snowmiraAppHooked = true;
      app.on('browser-window-created', (_, win) => hookWindow(win));
    }
  } catch (error) {
    try { process.getBuiltinModule('fs').appendFileSync(process.env.LOCALAPPDATA + '\\SnowMira\\topbar.log', String(error && error.stack || error) + '\n'); } catch (_) {}
  }
})();)JS";
}

void OnClosed(void* handle) {
    HeapFree(GetProcessHeap(), 0, handle);
}

void OnUvAsync(void* handle) {
    std::string scriptSource;
    {
        std::lock_guard lock(g_mutex);
        scriptSource = g_pendingScript;
    }
    void* isolate = g_api.current();
    if (isolate && !scriptSource.empty()) {
        alignas(16) unsigned char scope[256]{};
        alignas(16) unsigned char catcher[256]{};
        g_api.scope_ctor(scope, isolate);
        g_api.catch_ctor(catcher, isolate);
        void* ctx = nullptr;
        void* str = nullptr;
        void* compiled = nullptr;
        void* result = nullptr;
        g_api.context(isolate, &ctx);
        if (ctx) {
            g_api.new_string(&str, isolate, scriptSource.c_str(), 0, static_cast<int>(scriptSource.size()));
            if (str) g_api.compile(&compiled, ctx, str, nullptr);
            if (compiled) g_api.run(compiled, &result, ctx);
        }
        g_api.catch_dtor(catcher);
        g_api.scope_dtor(scope);
    }
    g_api.close(handle, OnClosed);
}

void CALLBACK OnUiThread(HWND window, UINT, UINT_PTR timer, DWORD) {
    if (InterlockedCompareExchange(&g_timerPending, 0, 1) != 1) return;
    KillTimer(window, timer);

    if (!g_apiLoaded) {
        g_apiLoaded = g_api.Load(GetModuleHandleW(L"chrome.dll"));
    }
    if (!g_apiLoaded) return;

    void* uvLoop = g_api.loop();
    if (!uvLoop) return;
    void* handle = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, g_api.handle_size(1));
    if (!handle) return;
    if (g_api.async_init(uvLoop, handle, OnUvAsync) != 0) {
        HeapFree(GetProcessHeap(), 0, handle);
        return;
    }
    if (g_api.async_send(handle) != 0) {
        g_api.close(handle, OnClosed);
    }
}
} // namespace

void TopBarTag::Apply(HWND mainWindow, const std::wstring& profileName, bool enabled) {
    if (!mainWindow || !IsWindow(mainWindow)) return;
    const std::wstring key = (enabled ? L"1:" : L"0:") + profileName;
    {
        std::lock_guard lock(g_mutex);
        if (g_targetWindow == mainWindow && g_lastApplied == key) return;
        g_targetWindow = mainWindow;
        g_lastApplied = key;
        g_pendingScript = BuildScript(profileName, enabled);
    }
    InterlockedExchange(&g_timerPending, 1);
    SetTimer(mainWindow, TimerId, 50, OnUiThread);
}

void TopBarTag::Reset() {
    std::lock_guard lock(g_mutex);
    if (g_targetWindow && IsWindow(g_targetWindow)) {
        KillTimer(g_targetWindow, TimerId);
    }
    InterlockedExchange(&g_timerPending, 0);
    g_targetWindow = nullptr;
    g_lastApplied.clear();
}

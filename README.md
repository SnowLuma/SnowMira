<div align="center">

# SnowMira

**让多个 Chatgpt 工作环境在单机上并行无扰运行**

</div>

## Design

```text
+-----------------------------------+
|      Manager Program              |   .NET 9 (WinForms + WebView2) + React
|      SnowMira.exe                 |   控制界面 & 状态管理
+-----------------+-----------------+
                  |  --environment <root> (Launch & Exit)
+-----------------v-----------------+
|      Launcher Program             |   C++20 (Win32)
|      SnowMiraLauncher.exe         |   挂起拉起并注入 DLL 后立即退出
+-----------------+-----------------+
                  |  QueueUserAPC (LoadLibraryW)
+-----------------v-----------------+
|      Runtime Library              |   C++20 (Win32 / GDI+ / DWM / Shell API)
|      SnowMiraShell.dll            |   运行在 ChatGPT.exe 进程内
+-----------------------------------+
```
# Code
由 Gpt / Gemini
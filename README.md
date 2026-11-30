<div align="center">

# SnowMira

**让多个 ChatGPT 工作环境在单机上运行**
<img width="1182" height="795" alt="1000019301" src="https://github.com/user-attachments/assets/5a80b7e2-7e4a-49c5-aeb7-2a4a97a8ee41" />

</div>

## Description

可创建多个隔离的 ChatGPT 客户端，桌面拥有不同的入口，避免了传统 Switch 类切换中转和官方账号的过程，同时保留多个环境并互相隔离，具备独立托盘与标识。

## Architecture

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

## Implementation
由 GPT / Gemini 辅助完成

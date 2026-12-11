# Claude-Block

一键切换 Windows 的区域身份（时区 / 地区 / 语言 / 浏览器语言），并在「中国」身份下**彻底封锁 Claude**——
Claude Desktop 打不开，`cmd` / `pwsh` / `WSL` 里的 `claude` 命令也起不来。

单文件 exe，约 40 KB，Windows 10 / 11 开箱即用，不需要 .NET SDK、不需要装运行时。

```
┌──────────────────────────────────────────────────────────┐
│  Claude-Block                                            │
│                                                          │
│  当前状态                                                 │
│  Claude-Block v1.0.0                                     │
│  身份      中国                                           │
│  时区      中国标准时间 (UTC+8)   [China Standard Time]   │
│  地区      中国  (45)                                     │
│  语言      zh-CN   顺序 zh-Hans-CN > en-US                │
│  每周首日  1                                              │
│  Claude    Windows 已拦截  |  WSL 已拦截                  │
│                                                          │
│  [ 切到中国 ] [ 切到美国 ] [ 只封锁 Claude ] [ 只解除封锁 ] [ 刷新 ] │
│                                                          │
│  日志                                                     │
│  ──────── cn ────────                                    │
│  [OK]   时区  ->  China Standard Time                    │
│  ...                                                     │
└──────────────────────────────────────────────────────────┘
```

## 为什么会有这个东西

Claude 按 IP 判断访问地区。人在这边、订阅在那边，就需要两套身份：一套是中国（日常），一套是美国（用 Claude）。
光靠代理不够——只要有一条路径绕开代理（Clash 没开、节点挂了、某个 CLI 不认系统代理），出口就回到真实地址，
撞上地区策略。

这个工具做两件事：

1. **身份**：把时区 / 地区 / 语言 / 浏览器语言一次性切到目标地区，让系统和浏览器对外呈现的口径一致。
2. **封锁**：在中国身份下，从**进程启动这一层**拦死 Claude，而不是只断网——断网只是打不开页面，程序照样在跑。

两者绑在同一个开关上：切到中国 = 上锁，切到美国 = 解锁。

## 怎么做封锁的

### Windows：一条 IFEO 登记

```
HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\claude.exe
    Debugger = "<程序目录>\claude-guard.exe" --ifego
```

IFEO 按**文件名**匹配、不看路径，所以一条登记同时盖住：

| 入口 | 路径 |
|---|---|
| 桌面 / 开始菜单图标 | `%LOCALAPPDATA%\AnthropicClaude\claude.exe`（Squirrel 壳） |
| Claude Desktop 真身 | `%LOCALAPPDATA%\AnthropicClaude\app-*\<version>\claude.exe` |
| CLI（cmd / pwsh） | `%USERPROFILE%\.local\bin\claude.exe` |
| IDE 扩展调起的进程 | 同上 |

被劫持后启动的其实是本程序的一个稳定副本，它只做一件事：给一句话，然后 `exit 1`。

- 从终端调 → 两行中文直接打在终端里
- 双击图标 → 隐藏刚建出来的控制台、弹一个说明框

### WSL：两个 wrapper

Linux 没有 IFEO，改成在 `PATH` 更靠前的位置放同名脚本：

| wrapper | 覆盖 |
|---|---|
| `~/.local/bin/claude` | 交互式 shell（PATH 第一位） |
| `/usr/local/sbin/claude` | root shell、`wsl <命令>` 直调 |

真正的 `/usr/local/bin/claude`（npm 符号链接）**一个字节都不动**，wrapper 放行时直接 `exec` 它。
状态只有一个真源：`/var/lib/claude-cn-gate/on`。这样 `npm i -g @anthropic-ai/claude-code` 升级时只会重写符号链接，
不会悄悄把拦截解除掉。

### 为什么不用别的

| 方案 | 为什么不行 |
|---|---|
| AppLocker | 只有企业版 / 教育版有 |
| 软件限制策略（SRP） | 要 Pro 的策略路径，且按完整路径写规则，Squirrel 每换一次版本目录就得重写 |
| 给 exe 加 ACL 拒绝执行 | Squirrel 更新会替换二进制，ACL 跟着丢；报错是「拒绝访问」，看不出原因 |
| 防火墙阻断出站 | 窗口照样开，只是没网——要的是「打不开」 |
| 改 `claude.cmd` / `claude.ps1` | cmd 的 PATHEXT 里 `.EXE` 排在 `.CMD` 前，`claude` 根本不经过 `.cmd` |
| WSL 用 alias / 改 `.bashrc` | 只在交互式 shell 生效，`wsl claude`、脚本调用全绕开 |
| WSL 把真身改名 | `npm i -g` 会把 bin 链接重建回去，静默恢复可用 |

## 用法

### 图形界面

下载 `Claude-Block.exe`，双击。点按钮即可。

需要管理员的操作会自己弹 UAC（程序本身不是 requireAdministrator，所以「看状态」不需要提权）。

### 命令行

```powershell
Claude-Block.exe              # 打开图形界面
Claude-Block.exe cn           # 切到中国身份 + 封锁 Claude
Claude-Block.exe us           # 切到美国身份 + 解除封锁
Claude-Block.exe block        # 只封锁（不动时区/地区）
Claude-Block.exe unblock      # 只解除
Claude-Block.exe status       # 查看状态（不需要管理员）
Claude-Block.exe version
```

`status` 的退出码恒为 0；动作类命令有失败项时返回 1。

### 切换时会关闭并重开浏览器

Chrome / Edge 开着的时候改 `Preferences`，浏览器在退出时会用内存里的状态把它覆盖回去，所以顺序是：

1. **优雅关闭**（`CloseMainWindow`，不是强杀——浏览器自己会把会话写盘）
2. 改 `Local State` 的 `app_locale`，`Preferences` 的 `accept_languages` / `selected_languages`
3. 写 HKLM 策略 `AcceptLanguages` / `ApplicationLocaleValue`（这一层能活过浏览器自我重写）
4. 带 `--lang=<主语言> --accept-lang=<列表> --restore-last-session` 重新打开

**会被关掉再重开**，标签页靠 `--restore-last-session` 恢复。不想被打断：

```powershell
Claude-Block.exe us --keep-browser     # 浏览器保持不动，那一步报 [WARN]
```

GUI 里对应「切换时自动重启浏览器」复选框，默认勾选。

### 卸载

```powershell
Claude-Block.exe unblock
```

它会删掉 IFEO 登记、卸掉 WSL 的两个 wrapper 和状态 flag。之后可以删掉：

- `%LOCALAPPDATA%\Claude-Block\`（守卫副本、WSL 脚本、运行日志）

## 范围：刻意不做的事

| 不做 | 原因 |
|---|---|
| 改字体表 | 字体是中文渲染的命脉，为了一点指纹分不值得动系统字体 |
| 改代码页（ACP） | 改完要重启才生效，且副作用大；需要时手工改 |
| 改 Claude Desktop 安装目录 | IFEO 按文件名匹配，不需要动它的文件，更新也不会失效 |

## 已知边界

- **Claude Code 的两个档位共用同一个 `claude.exe`**：如果你的电脑上还有走中转站的那一档，它会一起被拦。
- **绝对路径调用可以绕过 WSL 的 wrapper**：`/usr/local/bin/claude` 直接点名。不改符号链接是刻意的——改了会被 npm 还原。
- **切到中国时已经开着的 Claude 不会自己退出**：规则只管下一次启动。
- **文件被改名也能绕过**：比如把 `claude.exe.keep-*` 复制成 `claude.exe`。那是故意绕过，不是常规路径。

## 构建

需要 Windows 10/11 + .NET Framework 4.8（系统自带，不用装 SDK）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

产物在 `dist\Claude-Block.exe`，脚本会打印大小和 SHA256。

源码是 UTF-8 无 BOM 且含中文，所以 `csc` 必须带 `/codepage:65001`，这点写在 `build.ps1` 里。

## 目录结构

```
src/
  Program.cs          入口：GUI / CLI / IFEO 守卫三种角色
  Gui.cs              WinForms 主窗口
  Engine.cs           动作编排、提权、状态
  Identity.cs         时区 / 地区 / 语言 / 浏览器语言
  ClaudeGate.cs       IFEO + WSL 组装
  State.cs            只读探测与地区名
  Win32.cs            控制台与窗口消息
  app.manifest        asInvoker + per-monitor DPI
  claude.wsl.sh       WSL wrapper（会被装到 PATH）
  install-wsl.sh      WSL 安装器（enable-root / enable-user / disable-* / status）
build.ps1             用系统自带 csc 编译
```

## 许可

MIT，见 [LICENSE](LICENSE)。

作者：豆沙包（[doushabao2026](https://github.com/doushabao2026)）

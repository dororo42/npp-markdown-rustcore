# NppMarkdownPanel · rustcore

[![build](https://github.com/dororo42/npp-markdown-rustcore/actions/workflows/build.yml/badge.svg)](./.github/workflows/build.yml)
[![license](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![rust](https://img.shields.io/badge/rust-1.85%2B-orange.svg)](https://www.rust-lang.org)
[![comrak](https://img.shields.io/badge/comrak-0.54-green.svg)](https://github.com/kivikakk/comrak)

**Notepad++ Markdown 实时预览插件的 Rust 重构**——共享渲染核心 + 双出口架构（Native DLL / WASM），基于 [NppMarkdownPanel 0.9.3](https://github.com/mohzy83/NppMarkdownPanel) fork。

> 目标：把渲染管线从 C#（Markdig + HtmlSanitizer）下沉到纯 Rust 核心，
> 获得 3~10× 渲染性能、内存安全、跨出口复用（同一核心同时驱动原生面板与 WebView2 内嵌 WASM）。

---

## ✨ 特性

- **完整 GFM**：表格、任务列表、删除线、自动链接、脚注、描述列表、上标
- **HTML 源码预览**（v1.1）：打开 `.html`/`.htm` 文件时按网页直接渲染（跳过 Markdown 管线），相对资源按源文件目录解析；Settings 的 `HtmlSourcePreview` 可关闭
- **GitHub Alerts / Obsidian Callout**：`> [!NOTE]` 原生渲染（comrak `alerts`）
- **Obsidian 双链**：`[[Page|别名]]`（`data-wikilink` 属性供宿主拦截跳转）
- **代码高亮**：syntect（onig）内联样式 + **进程级代码块缓存**（LRU 逐出，大文档不清空热缓存），配色随预览主题联动
- **Mermaid 图表**：` ```mermaid ` 围栏在预览中直接渲染为图表（CDN mermaid@11，首载与增量更新均自动转换；离线降级为高亮代码块）
- **7 套预览主题**：Default（GitHub）/ Obsidian / Nord / Gruvbox / Everforest / Dracula / Catppuccin × 明暗双板，插件菜单即时切换 + ini 持久化
- **本地图片/链接**：comrak `URLRewriter` 阶段解析为绝对 `file:///` URL（无正则后处理）
- **HTML / PDF 导出（四种模式）**：纯 HTML（图片引用原样保留）/ 单文件（本地图片 base64 内嵌，离线可看）/ 本地图片文件夹（图片复制 + 远程图片下载到同目录，Calibre · EPUB 友好）/ PDF——插件菜单与预览工具栏入口完全一致，详见「📤 导出网页（四种模式对比）」；Settings 可配置每次渲染自动落盘（纯 HTML 模式）
- **安全净化**：ammonia 白名单（默认禁 `data:`/`javascript:`，保留 syntect 受控内联样式）
- **滚动同步锚点**：全块级 `data-line` + 标题 `data-src-line`（与上游 Webview2 控件契约兼容）；光标位于多行块内部时回退最近前驱块，不再静默失联
- **双向同步滚动**：开启「Synchronize preview scroll to editor」后，在预览面板滚动时编辑器跟随定位到对应源码块（块级粒度，反向只动 first-visible-line 不动光标；自带回声抑制，可与前向同步同时开启；ini `Options → SyncPreviewToEditor`）；mermaid 图块保留 `data-line` 锚点
- **外链防劫持（v1.2.7 收紧为白名单）**：仅 http(s)/mailto 外链转交系统浏览器，本地 `file:` 链接转交 Notepad++ 打开，其余一律取消——面板内绝不导航外部页面、绝不经点击启动本地程序；渲染链失败时显示错误卡片而非静默停更
- **崩溃隔离**：FFI 边界 `catch_unwind` + 512MB 大栈渲染线程，恶意文档最多返回错误码
- **双出口**：同一核心编译为 Windows 原生 DLL（路线 A'）或 WASM（路线 C 实验）

## 🏗 架构

```
                    ┌───────────────────────────────┐
                    │      rustrender-core (纯 Rust) │
                    │  comrak 0.54 · ammonia 4.1     │
                    │  syntect 5(+缓存) · url        │
                    └───────────┬───────────────────┘
             ┌──────────────────┴──────────────────┐
   ┌─────────▼──────────┐               ┌──────────▼─────────┐
   │  rustrender-native │               │  rustrender-wasm   │
   │  cdylib → rustrender.dll           │  wasm-bindgen → .wasm
   │  (路线 A' · FFI)    │               │  (路线 C · 实验)    │
   └─────────┬──────────┘               └──────────┬─────────┘
   ┌─────────▼──────────┐               ┌──────────▼─────────┐
   │ RustRenderWrapper  │               │ web/ worker.js      │
   │ (C# P/Invoke)      │               │ preview.html        │
   │ NppMarkdownPanel   │               │ mermaid · KaTeX     │
   └────────────────────┘               └─────────────────────┘
```

渲染管线：`comrak 解析 → AST heading 提取 → syntect 高亮(缓存) → data-line 锚点注入 → ammonia 净化`

## 📤 导出网页（四种模式对比）

插件菜单（`插件 → MarkdownPanel` 底部四项）与预览窗口工具栏提供**完全一致**的导出能力：

| # | 模式 | 插件菜单 | 预览工具栏 | 一句话说明 |
|:-:|------|----------|------------|------------|
| ① | 纯 HTML | `Export HT&ML...` | `Save As...` | 图片引用**原样保留** |
| ② | 单文件内嵌 | `Export HTML with &Images (single file)...` | `Save As (Single File)...` | 本地图片 base64 **内嵌**，单文件离线可看 |
| ③ | 本地图片文件夹 | `Export HTML (images saved locally)...` | `Save As (Images Saved)...` | 图片**复制/下载**到 HTML 同目录，`src` 改写为文件名 |
| ④ | PDF | `Export to &PDF` | `Export to PDF` | 导出当前预览为 PDF |

> 工具栏另有 `Copy To Clipboard`：按 ① 纯 HTML 的内容复制（同时写入 HTML 与纯文本两种剪贴板格式）。

### 差异对照表

| 差异点 | ① 纯 HTML | ② 单文件内嵌 | ③ 本地图片文件夹 |
|--------|-----------|--------------|------------------|
| **本地图片** | 保持原引用（Markdown 里怎么写就怎么写：相对路径仍是相对路径，`C:\…` 仍是绝对路径） | 可解析的本地图 → `data:` base64 **内嵌进 HTML** | **复制**到 HTML 同目录，`src` 改写为文件名 |
| **远程图片 `http(s)`** | 保持外链 | 保持外链（**不下载**） | **自动下载**到同目录并改写为文件名 |
| **已是 `data:` 的引用** | 保持 | 保持 | 保持 |
| **单文件能否独立发送** | ❌ 否（依赖原路径） | ✅ 是 | ❌ 否（需连同同目录图片） |
| **移动 HTML 后图片是否还在** | 本地图失效 | 本地图仍在 | 同目录一起移动即可 |
| **体积** | 最小 | 最大（base64 约为原图 1.33 倍） | 中（原图另存，不膨胀） |
| **同名冲突** | — | — | 同名不同内容自动加 `-1`/`-2`；同一源图复用同一文件名 |
| **上限与失败降级** | — | 单图 >16MB 或读盘/解析失败 → 保留原引用（不中断导出） | 远程超时 30s / 非 2xx / >16MB → 保留原外链；本地失败同 ② |
| **典型用途** | 与源文件同目录分发、二次加工 | 单文件分享、邮件附件、归档 | Calibre → EPUB、断网浏览、目录式交付 |

### 三种 HTML 模式的共性

- **样式全量内联**：`<style id="md-preview-style">` 直接写进 HTML，无外部样式表引入，单个文件即可正确排版；代码高亮为 syntect 内联样式。
- **`<title>` 取 Markdown 文件名**；正文为 ammonia 净化后的渲染结果（`data:`/`javascript:` 等危险 URL 仍按白名单约束）。
- **主题板跟随导出时刻的预览设置**：明/暗板与代码高亮配色联动（与预览所见一致）。
- **mermaid 依赖 CDN**：模板内置 `mermaid@11`（jsdelivr）脚本，离线打开时自动退化为高亮代码块——与预览行为一致。
- **开启「Show outline」时**，导出的 HTML 同样内置大纲侧栏，行为与预览一致。

### 自动落盘（Settings → HTML Auto-Export）

在 Settings 的 **HTML Auto-Export** 分组填入输出路径（ini `HtmlFileName`）后，**每次渲染都会把当前预览的 ① 纯 HTML 重写到该文件**——等价于连续自动导出「纯 HTML」模式。②③ 含图片处理、④ PDF 仍须手动触发。

### PDF 导出的引擎差异

| 引擎 | 行为 |
|------|------|
| **WebView2**（默认） | `CoreWebView2.PrintToPdfAsync` 直接生成 PDF 文件，无对话框 |
| **IE11**（回退） | 调用系统打印对话框（`ExecWB(PRINT, PROMPTUSER)`），需自行选择「Microsoft Print to PDF」等虚拟打印机 |

导出内容为当前预览 DOM 的完整排版，样式表**未定义 `@media print` 规则**：若预览开启了「Show outline」，左侧大纲栏与左上角浮动切换按钮会一并进入 PDF / 打印输出。需要纯净文档时，建议先取消勾选 `插件 → MarkdownPanel → Show outline` 再导出。

### 版本注记

- **v1.0**：新增 `Export HTML...`（纯 HTML）与 `Export HTML with Images (single file)...`（base64 单文件）
- **v1.2.3**：新增「本地图片文件夹」模式（Calibre/EPUB 友好）
- **v1.2.4**：四个入口在菜单与工具栏全对齐（移除仅工具栏可达的亮色变体）；③ 升级为完整「另存为网页」语义（远程图片自动下载）

---

## 🆕 v1.1 更新

**修复**

- **代码块 style 泄漏**：`write_pre_tag` 在开标签闭合后又追加 ` style="background-color:...;"`，导致每个代码块首行前出现 `style="background-color:#ffffff;">` 字样文本（v1.0 起每个代码块必现）。现改为合并进属性后一次性输出。
- **语法高亮配色失效**：sanitize 白名单从未放行 `style` 属性，ammonia 把 syntect 全部内联着色剥除（代码可显示但无色）；且 `filter_style_properties` CSS 白名单因属性未放行而整体无效。现已给 `pre`/`code`/`span` 放行 `style`（CSS 值仍受 `color/background-color/font-weight/font-style/text-decoration` 白名单约束）。

**新增：HTML 源码预览**

- 打开 `.html`/`.htm` 源码文件时预览面板直接按网页渲染（含完整文档骨架的文件原样呈现，HTML 片段套轻量模板），`<img>`/`<script>`/`<link>` 的本地相对引用自动按源文件目录解析。
- 开关：ini `Options → HtmlSourcePreview`（默认 `true`）；关闭后 `.html/.htm` 回到"非 Markdown 扩展名"提示。
- ⚠️ **安全提示**：HTML 源码预览不做净化（否则 `<style>`/`<script>` 会被剥除、失去"预览网页"意义）——文档内的脚本会执行，与用浏览器打开该文件等价。请勿预览不可信来源的 HTML 文件。
- 🛡️ **v1.2.7 隔离加固**：此类页面渲染期间宿主桥（复选框/单选/滚动回报）与注入脚本全部断开，其脚本无法再经 postMessage 驱动编辑器；虚拟主机映射同时收紧为 `DenyCors`（`<img>`/CSS 等非 CORS 资源照常加载，页面脚本不能再 fetch 目录内任意文件）。
- 已知边界：滚动同步/大纲/任务列表回调为 Markdown 专属，HTML 文档不适用；IE11 引擎按 IE 文档模式降级渲染。

## 📁 项目结构

```
npp-markdown-rustcore/
├── Cargo.toml                  # workspace（含 release/LTO profile）
├── rustrender-core/            # 共享渲染核心（feature: syntect-onig）
│   └── src/{lib,sanitize,resolve,highlight}.rs
├── rustrender-native/          # FFI 出口 → rustrender.dll
│   ├── src/lib.rs              # render_markdown / free_html / rustrender_version
│   ├── tests/ffi.rs            # FFI 回环 + 恶意输入测试
│   └── examples/bench.rs       # 性能 harness
├── rustrender-wasm/            # WASM 出口（无 syntect，前端高亮）
├── NppMarkdownPanel/           # fork 自上游 0.9.3（C#）
│   ├── RustRenderWrapper/      # ★ 新增：NativeRenderer / RustMarkdownGenerator
│   │                           #   （RustRenderService.CreateGenerator 工厂入口）
│   └── …（上游原结构：MarkdigWrapper 作为回落保留）
├── web/                        # 路线 C 前端（worker/main/preview + bindings）
├── bench/                      # 样例生成器 + run.ps1 + bench harness
├── .github/workflows/build.yml # CI（Windows 双架构 + 发布）
└── LICENSE / README.md
```

## 🚀 快速开始

> 📘 **完整 Windows 构建与安装手册**（含插件目录组装、安装步骤、故障排查表）：
> [docs/windows-build-guide.md](docs/windows-build-guide.md)

### 📦 直接安装（二进制包，推荐）

从 [Releases](https://github.com/dororo42/npp-markdown-rustcore/releases)（或 Actions
工件 `npp-markdown-rustcore-packages`）下载对应架构的 zip：

- `NppMarkdownPanel-rustcore-x64.zip` → 64 位 Notepad++
- `NppMarkdownPanel-rustcore-x86.zip` → 32 位 Notepad++

zip 根目录即 `NppMarkdownPanel\` 文件夹，**直接解压到 Notepad++ 的 `plugins\` 目录**，
重启 Notepad++ 即可。

插件支持两种布局：依赖 DLL 平铺在插件根目录，或集中在 `lib\` 子目录
（AssemblyResolve 双路径探测）。**rustrender.dll 缺失或加载失败时自动回落 Markdig
管线，功能不丢失**；正常加载时走 Rust 渲染核心（大文档显著提速）。

**升级/替换插件时提示"文件夹被占用"**：先完全退出 Notepad++，并在任务管理器确认
`notepad++.exe` 进程已消失（窗口关闭 ≠ 进程退出，渲染收尾被拖住时进程会短暂存活，
插件已为收尾路径设置 3 秒超时上限）；若仍有 `msedgewebview2.exe` 残留（命令行包含
`MarkdownPanel` 的用户数据目录 `--user-data-dir=...\MarkdownPanel\webview2`），可安全
结束该进程后替换 `plugins\NppMarkdownPanel\`。插件退出时按确定性顺序关闭 WebView2
（解绑事件 → 有界等初始化 → Close → 有限泵消息），正常情况下不会残留进程。

预览样式基于 GitHub 风格现代化排版：Segoe UI 正文 + Cascadia Mono 代码字体（均为
Windows 自带，零额外分发）、无边框浮层式行内代码与代码块、柔和表格边框、淡灰引用块、
GFM alerts 彩色提示框；暗色主题对齐 GitHub Dark（`#0d1117`）色板。

**预览主题**（v0.9.3+）：菜单「插件 → MarkdownPanel → Preview theme: …」提供 7 套主题
——Default（GitHub）/ Obsidian / Nord / Gruvbox / Everforest / Dracula / Catppuccin，每套
含明/暗双板共 14 组色板；预览样式与代码块高亮由同一组语义化 CSS 变量（30 个 token）驱动，
切换主题时高亮配色同步联动。点击菜单即刷新预览并持久化到 ini（重启保持）；明暗板由
「Preview dark mode」三态单选控制——Auto（随 Notepad++ 暗色模式自动切换）/ Force light /
Force dark，亮色编辑器下也可手动预览暗色板；`style-themes.css` 缺失时自动回退旧版明暗
双样式，与历史版本行为一致。

### Rust 侧

```bash
# 测试（Linux/Windows/macOS 均可）
cargo test -p rustrender-core -p rustrender-native

# 构建 Windows 原生 DLL
#   方式一（Windows）：MSVC 工具链
cargo build --release -p rustrender-native --target x86_64-pc-windows-msvc
#   方式二（跨平台交叉编译）：cargo-zigbuild
pip install ziglang && cargo install cargo-zigbuild
cargo zigbuild -p rustrender-native --target x86_64-pc-windows-gnu --release
# 产物: target/<triple>/release/rustrender.dll

# WASM 出口（路线 C）
cargo build -p rustrender-wasm --target wasm32-unknown-unknown --release
wasm-bindgen --target web --out-dir web/bindings \
  target/wasm32-unknown-unknown/release/rustrender_wasm.wasm
```

### C# 插件（Windows）

```powershell
# 推荐：一键双平台构建（脚本内置 nuget restore；运行机无 .NET 4.7.2
#       Targeting Pack 时自动改用 NuGet 参考程序集，用法见脚本头注释）
powershell -ExecutionPolicy Bypass -File NppMarkdownPanel\build.ps1

# 本地组装发布 zip（含 lib\ 布局与可选 rustrender.dll）
powershell -ExecutionPolicy Bypass -File NppMarkdownPanel\makerelease.ps1
```

安装：执行上述 `makerelease.ps1` 得到 `Release\NppMarkdownPanel-*-x86/x64.zip`，
解压到 Notepad++ 的 `plugins\` 目录即可。手动组装时将 `NppMarkdownPanel.dll`、
各类库 `bin\Release\*.dll` 与对应架构的 `rustrender.dll` 放入
`plugins\NppMarkdownPanel\`。**rustrender.dll 缺失时插件自动回落 Markdig 管线，
功能不丢失。**

### 性能基准

```powershell
powershell -ExecutionPolicy Bypass -File bench\run.ps1        # Windows
# 或直接（跨平台）:
cargo run --release -p rustrender-native --example bench -- bench/100KB.md 10
```

实测参考（release，含全部特性）：1KB ≈ 0.8ms · 100KB ≈ 45ms · 1MB ≈ 520ms
> 注：以上为 **core 层基准**（bench 直连 `rustrender_core::render`），不含 FFI
> worker 队列调度、C# UTF-8 编解码与 WebView2 导航等端到端开销。

## 🔌 FFI 契约

```c
int  render_markdown(const char* md, size_t md_len,
                     const char* cwd, size_t cwd_len,
                     uint32_t options,
                     char** out_html, size_t* out_len);   // 0=成功
void free_html(char* html);                               // 必须调用
const char* rustrender_version(void);
```

`options` 位定义与错误码：

| bit | 含义 | | rc | 含义 |
|-----|------|---|----|------|
| 0 | dark_mode（syntect 暗色主题） | | 0 | 成功 |
| 1 | enable_callout（GitHub Alerts） | | 1 | 输入非法（非 UTF-8 / 含 NUL） |
| 2 | enable_wikilink | | 2 | panic 已拦截（恶意文档） |
| 3 | enable_mermaid（前端渲染占位） | | 3 | 渲染失败 |
| 4 | enable_katex（前端渲染占位） | | 4 | 空指针 |
| 5 | source_line_anchors | | | |
| 6 | highlight（syntect） | | | |

## 📋 与设计文档 v4.0 的差异

实现以 comrak **0.54** 真实 API 为准（文档基于 0.21 编写）：

| 文档假设 | 实际实现 |
|----------|----------|
| `extension.callout` | `extension.alerts`（原生 GitHub Alerts） |
| `WikilinksMode::TitleFirst` | `wikilinks_title_after_pipe = true` |
| 手写 syntect `highlight()` | comrak 插件接口 + 自研缓存适配器 |
| HTML 正则注入锚点 | 原生 `data-sourcepos` + 标签级扫描注入 `data-line` |
| 二次替换 `javascript:` | ammonia scheme 白名单（不破坏代码块文本） |

### v1.2 更新

**新增**

- **双向同步滚动**：插件菜单「Synchronize preview scroll to editor」（默认关闭）。开启后，在预览面板滚动（scrollend 停止时）→ 编辑器自动滚动到视口顶部对应的源码块。块级粒度；只动 first visible line、不移动光标；内置 ±2 行回声抑制，与「caret / first visible line」前向同步可同时开启不打架。持久化到 ini `Options → SyncPreviewToEditor`。IE11 渲染引擎无此能力（仅 WebView2）。

**修复**

- mermaid 图块转换（`pre > code.language-mermaid → div.mermaid`）现在保留 `data-line` 锚点，图表块不再从滚动同步锚点集合中消失。

### v1.2.1 更新

**优化（反向同步滚动 · 预览 → 编辑器）**

- **行号语义统一**：word-wrap 下前向驱动与回声抑制统一按 doc line 换算，消除折行 >2 行时的回声漏判与往返漂移
- **页顶边界**：滚回顶部可正确回带首个块；顶部块判定阈值改为按文档实测偏移，不再依赖固定 140px
- **锚点拓扑缓存**：渲染后一次采集 `offsetTop → line` 升序表，视口顶块二分定位（O(n) → O(log n)），增量渲染 / mermaid 转换后自动置脏重建
- **滚动过程跟随**：`scroll` 事件 + rAF 节流，顶部块变化即上报；`scrollend` 保留精确兜底（原先须等完全停止才跟随）
- **回声抑制双保险**：反向写回后 300ms 前向静默窗（兼方向锁）+ 既有 ±2 行目标值比对

### v1.2.2 更新

**修复（双向同步滚动抖动 / 滚不到底，菜单 3+4 同开场景）**

- **方向锁（前向）**：预览驱动（编辑器→预览）注入 JS 先打"程序性滚动"标记（目标块 + 时间戳），滚动监听器 600ms 内对目标块的回落上报直接丢弃——反馈环从源头切断；用户随即滚动预览（顶部块变化）仍实时上报
- **移除 300ms 前向静默窗**：方向锁就位后静默窗只剩"死 300ms→突跳"的抖动副作用，删除；±2 行双向回声比对保留作第二层
- **双向底部锁定**：编辑器已滚到文档尾时，预览直接对齐页面底部（不再块对齐）；预览滚到底时上报带 `;b` 标记，编辑器直达文档尾——两栏都能"顺利到底"
- **行号基准统一（前向 +1）**：前向查询统一换算为 1 基源码行，与 `data-line`、反向回写同语义，消除 0 基/1 基差一

**说明（`---` 分隔线的 CommonMark 语义）**

渲染引擎按 CommonMark 规范解析：**紧跟在段落文字下一行（无空行）的 `---` 会被解析为该段的 setext 二级标题**（整段放大加粗），GitHub 亦然。若想把 `---` 当水平分隔线使用，请在其前后各留一个空行。v1.2.2 渲染核心无改动。

---
### v1.2.3 更新

**新增**

- **本地图片导出模式**（Calibre/EPUB 友好）：预览工具栏新增「Save As (Local Images)...」按钮，插件菜单新增「Export HTML (local images)...」。导出时把本地图片复制到 HTML 同一文件夹，`<img src>` 重写为相对文件名；同名不同内容自动加 -1/-2 序号；远程与 `data:` 引用保留原样；解析/读盘失败静默保留原引用。与既有「Save As...」（纯 HTML）、「Export HTML with Images」（base64 内嵌单文件）三模式并存。

---

### v1.2.4 更新

**变更**

- **导出入口全对齐**：预览工具栏与插件菜单现在提供完全一致的四个导出能力——纯 HTML（链接原样保留）、单文件（base64 内嵌）、本地图片保存、导出 PDF；删除了仅工具栏可达的「Save As (with Light Theme)」（亮色变体与暗色板主题功能重叠）。
- **「本地图片保存」模式升级为完整「另存为网页」**：除本地图片复制外，现在同时下载远程 http(s) 图片到 HTML 同一文件夹并重写为相对路径——断网可看、Calibre 转 EPUB 不丢图。下载失败（超时/防盗链 403/超 16MB）静默保留原外链，不中断导出。
- 菜单与按钮文案更新：「Export HTML (images saved locally)...」/「Save As (Images Saved)...」/「Save As (Single File)...」。
- 四种模式的完整差异对照见「📤 导出网页（四种模式对比）」章节。

---

### v1.2.5 更新

**修复**

- **「Synchronize preview scroll to editor」开关重启后丢失**：`SaveSettings` 写入的是 `True`/`False`，而启动读取用的 `GetPrivateProfileInt` 只认整数，静默回落为 0——每次重启 N++ 开关都被重置。现统一改用 `ReadIniBool`（兼容 `1`/`0` 与 `True`/`False`）读取全部三个同步开关，写入统一为 `1`/`0`。首次升级后需重新勾选一次，之后持久生效。

**改进**

- 远程图片下载加固：HttpClient 带真实 User-Agent（部分图床拒绝空 UA）；单图超时 30s → 15s；新增 45s 总下载预算，超预算后剩余远程图保留外链，不再可能长时间阻塞导出。
- 导出失败提示（复核遗留 F-1）：导出写盘/渲染异常现在弹窗告知原因，不再沿菜单命令路径抛出。

### v1.2.6 更新

**修复**

- **预览工具栏按钮显示不完整**：表单硬编码 7.8pt 小字在不同 DPI/系统字体下与 Designer 固定尺寸失配，按钮文本被裁切。现改用系统 UI 字体（`SystemFonts.MessageBoxFont`，先于 `InitializeComponent` 赋值），图标按原生 16px 绘制（不再放大发虚），工具栏显式 `AutoSize`、隐藏 Grip、按钮显式 `ImageAndText`——叠加在 5 按钮直出布局上，任何字体/缩放组合下完整显示。

**改进**

- IE11 引擎外链策略补齐：http(s) 外链取消面板内导航并转交系统浏览器（此前仅 WebView2 引擎实现，IE11 下外链会劫持预览视图）。
- 导出入口空渲染守卫：预览尚未完成首次渲染时点导出直接忽略，不再沿渲染链抛异常。

### v1.2.7 更新（安全加固）

**安全修复**

- **外链执行链关闭（WebView2 + IE11 双引擎）**：WebView2 的导航兜底分支原先对一切未匹配 URI `ShellExecute`——普通 Markdown 链接 `[x](file:///C:/.../calc.exe)` 点击即启动本地程序（`ms-msdt:`/`search-ms:` 等协议处理器同理）。现反转为白名单：仅 http(s)/mailto 转交系统浏览器，本地 `file:` 链接与 WebView2 虚拟主机一致转交 Notepad++ 打开，其余一律取消。IE11 引擎对 `file:` 链接不再在面板内导航（同样转交 Notepad++），未知 scheme 默认拒绝。
- **HTML 源码预览隔离**（功能默认值不变，行为加固）：宿主桥门控 `WebBridgeEnabled`——第三方 HTML 页面渲染期间不再注入复选框/滚动脚本，其 postMessage 全部被忽略，页面脚本无法伪造 `checkboxToggle` 改写编辑器文本或驱动滚动；虚拟主机映射 `Allow` → `DenyCors`（`<img>`/CSS 照常，fetch/XHR 读目录文件被拒）；WebView2 DevTools 关闭。

**改进**

- **导出不再冻结 UI（R-4）**：`LocalImages` 模式的远程图下载由 UI 线程 sync-over-async（最长阻塞 45s）改为全异步链（`await Task.Run`），下载按源 URL 去重（同一远程图多次引用只下载一次）；自动落盘同样 fire-and-forget 异步化。
- **渲染缓存字节上限（R-6）**：C# 侧 LRU 在容量 4 之外增加 64MB 总量兜底（UTF-16 计量），超大文档不再放大出数百 MB 缓存。
- **核心契约收敛（R-5/R-7/R-8）**：WASM 出口收敛为单一 `From` 映射并补齐 `highlight_theme` 字段；路径解析剥离无意义 query（`img.png?v=1` 不再在虚拟主机侧 404）；FFI worker 线程创建失败改为返回错误码（不再可能 abort 宿主）；高亮缓存插入去 clone；HttpClient UA 版本改取程序集版本（消除 1.2.5 硬编码漂移）。

**工程**

- CI 新增 `security-audit` 工作流（`cargo audit`，每次 push/PR + 每日定时）；`build.yml` 新增 WASM 出口构建任务（wasm32 编译 + wasm-bindgen 绑定生成，CLI 锁定 Cargo.lock 版本）。

---

### v1.2.8 更新（渲染稳定性）

**修复**

- **错误卡片恢复**：渲染失败卡片改为复用常规页面模板，保留 mermaid 脚本；下一次成功渲染走增量路径时图表不再静默失效。continuation 内部异常也改为显示错误卡片（原先静默吞掉），同时把导出内容替换为错误卡 HTML，避免 Save/Copy 拿到旧文档。
- **未命名文档不再卡预览**：WebView2 `SetContent`、虚拟宿主映射、本地链接打开与滚动字典在文档路径为 null 时均先判空，不再抛 NRE。
- **资源释放**：`Cleanup()` 取消未完成渲染并释放令牌；IE11 控件实现 `Dispose()`；外部处理器进程改用 `using` 释放；截图替换时释放旧 Bitmap。
- **共享净化器配置**：`HtmlSanitizer` 的 allowlist 改为静态初始化一次，消除重复添加与并发竞态。

**改进**

- **连续输入不再叠加渲染**：新渲染取消上一任务，并在转换边界检查取消信号；挂起的外部处理器继续由 30s 超时兜底（取消不深入外部进程内部）。
- **异步脚本异常可观察**：WebView2 的注入脚本统一走异常观察包装，失败写入状态栏而非逃逸到宿主进程。

---

## 🗺 路线图

- [x] Phase 0-1：共享核心 + 54 项测试全绿（core 44 + FFI 10）
- [x] Phase 2：Native DLL（x64/x86）+ C# 集成
- [x] Phase 4-E1：WASM 出口构建 + JS 粘合层
- [x] Phase 3-Mermaid：预览面板 mermaid@11 图表渲染（首载与增量更新路径均已接通）
- [ ] Phase 2.5：滚动同步三阶段打磨（方向锁已就绪，接 Webview2 控件）
- [ ] Phase 4-E2：syntect-fancy 纯 Rust 后端实验（WASM 高亮）
- [ ] Phase 3-KaTeX：公式渲染（core 占位位已预留）

## 🤝 参与贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。提交 PR 前请确保 `cargo test` 全绿并遵循
`.editorconfig`/`.gitattributes` 的格式约定。

## 📄 许可

[MIT](LICENSE)。`NppMarkdownPanel/` 目录为上游 [mohzy83/NppMarkdownPanel](https://github.com/mohzy83/NppMarkdownPanel) 0.9.3 的 fork，同样以 MIT 发布。

致谢：[comrak](https://github.com/kivikakk/comrak) · [syntect](https://github.com/trishume/syntect) · [ammonia](https://github.com/rust-ammonia/ammonia) · [cargo-zigbuild](https://github.com/rust-cross/cargo-zigbuild)

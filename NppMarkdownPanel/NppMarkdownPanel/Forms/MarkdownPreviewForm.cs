using NppMarkdownPanel.Entities;
using NppMarkdownPanel.Generator;
using NppMarkdownPanel.Webbrowser;
using PanelCommon;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TheArtOfDev.HtmlRenderer.WinForms.Utilities;
using Webview2Viewer;

namespace NppMarkdownPanel.Forms
{
    public partial class MarkdownPreviewForm : DockingFormBase, IViewerInterface
    {
        const string DEFAULT_HTML_BASE =
         @"<!DOCTYPE html>
            <html>
                <head>                    
                    <meta http-equiv=""X-UA-Compatible"" content=""IE=edge""></meta>
                    <meta http-equiv=""content-type"" content=""text/html; charset=utf-8""></meta>
                    <title>{0}</title>
                    <style type=""text/css"" id=""md-preview-style"">
                    {1}
                    </style>
                    <script src=""https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.min.js"" onerror=""this.remove();""></script>
                    <script>
                    if(typeof mermaid!=='undefined'){{mermaid.initialize({{ startOnLoad: false }});}}
                    </script>
                </head>
                <body class=""markdown-body"" style=""{2}"">
                {3}
                <script>
                (function(){{if(typeof mermaid==='undefined'){{return;}}var t=document.querySelectorAll('pre > code.language-mermaid');for(var i=0;i<t.length;i++){{var h=document.createElement('div');h.className='mermaid';var p=t[i].closest('pre');var ln=p?p.getAttribute('data-line'):null;if(ln)h.setAttribute('data-line',ln);h.textContent=t[i].textContent;if(p){{p.replaceWith(h);}}else{{t[i].replaceWith(h);}}}}mermaid.run();}})();
                </script>
                </body>
            </html>
            ";

        const string OUTLINE_HTML_BASE =
         @"<!DOCTYPE html>
            <html>
                <head>                    
                    <meta http-equiv=""X-UA-Compatible"" content=""IE=edge""></meta>
                    <meta http-equiv=""content-type"" content=""text/html; charset=utf-8""></meta>
                    <title>{0}</title>
                    <style type=""text/css"" id=""md-preview-style"">
                    {1}
                    </style>
                    <script src=""https://cdn.jsdelivr.net/npm/mermaid@11/dist/mermaid.min.js"" onerror=""this.remove();""></script>
                    <script>
                    if(typeof mermaid!=='undefined'){{mermaid.initialize({{ startOnLoad: false }});}}
                    </script>
                </head>
                <body class=""outline-enabled"" style=""{2}"">
                    <nav id=""outline-sidebar"" class=""outline-sidebar"">
                        <div class=""outline-header"">Outline</div>
                        <div id=""outline-content"" class=""outline-content""></div>
                    </nav>
                    <div id=""outline-main"" class=""outline-main markdown-body"">{3}</div>
                    <button id=""outline-toggle"" class=""outline-toggle"" title=""Toggle Outline"" onclick=""document.getElementById('outline-sidebar').classList.toggle('collapsed');this.classList.toggle('collapsed');"">&#9776;</button>
OUTLINE_SCRIPT_PLACEHOLDER
                    <script>
                    (function(){{if(typeof mermaid==='undefined'){{return;}}var t=document.querySelectorAll('pre > code.language-mermaid');for(var i=0;i<t.length;i++){{var h=document.createElement('div');h.className='mermaid';var p=t[i].closest('pre');var ln=p?p.getAttribute('data-line'):null;if(ln)h.setAttribute('data-line',ln);h.textContent=t[i].textContent;if(p){{p.replaceWith(h);}}else{{t[i].replaceWith(h);}}}}mermaid.run();}})();
                    </script>
                </body>
            </html>
            ";

        const string OUTLINE_SCRIPT = @"<script>
(function(){
    var content = document.getElementById('outline-content');
    var main = document.getElementById('outline-main');
    var sidebar = document.getElementById('outline-sidebar');
    var toggle = document.getElementById('outline-toggle');

    window.buildOutline = function() {
        content.innerHTML = '';
        var hs = main.querySelectorAll('h1, h2, h3, h4, h5, h6');
        if (hs.length === 0) {
            sidebar.style.display = 'none';
            toggle.style.display = 'none';
            return;
        }
        sidebar.style.display = '';
        toggle.style.display = '';
        var min = 7;
        for (var i = 0; i < hs.length; i++) {
            var lvl = parseInt(hs[i].tagName.substring(1));
            if (lvl < min) min = lvl;
        }
        for (var i = 0; i < hs.length; i++) {
            var h = hs[i];
            var lvl = parseInt(h.tagName.substring(1)) - min + 1;
            var txt = h.textContent || h.innerText || '';
            var ln = h.getAttribute('data-line') || '';
            var a = document.createElement('a');
            a.className = 'outline-item outline-l' + lvl;
            a.setAttribute('data-line', ln);
            a.textContent = txt;
            a.addEventListener('click', function(e) {
                e.preventDefault();
                var t = main.querySelector('[data-line=""' + this.getAttribute('data-line') + '""]');
                if (t) t.scrollIntoView({behavior:'smooth',block:'start'});
            });
            content.appendChild(a);
        }
    };

    window.addEventListener('scroll', function() {
        var items = content.querySelectorAll('.outline-item');
        if (items.length === 0) return;
        var hs = main.querySelectorAll('h1, h2, h3, h4, h5, h6');
        var sp = window.scrollY + 140;
        var fl = null;
        for (var i = 0; i < hs.length; i++) {
            if (hs[i].getBoundingClientRect().top + window.scrollY <= sp) fl = hs[i].getAttribute('data-line');
        }
        for (var i = 0; i < items.length; i++) items[i].classList.remove('active');
        if (fl) {
            var m = content.querySelector('[data-line=""' + fl + '""]');
            if (m) m.classList.add('active');
        }
    });

    buildOutline();
})();
</script>";

        const string MSG_NO_SUPPORTED_FILE_EXT = "<h3>The current file <u>{0}</u> has no valid Markdown file extension.</h3><div>Valid file extensions:{1}</div>";

        private Task<RenderResult> renderTask;
        private CancellationTokenSource renderCts;
        private int renderGeneration;

        private string htmlContentForExport;

        // 渲染缓存 (LRU, 容量 4): 切换回未修改的文档时直接命中, 不再全量重渲染。
        private const int RenderCacheCapacity = 4;
        // v1.2.7 (R-6): 字节上限兜底。RenderResult 同时持有 browser/export/
        // body/style 四份大字符串，纯条数上限在超大文档下内存放大不受控
        // （UTF-16 ≈ 2B/字符）；单个超限结果仍保留（与 Rust 侧高亮缓存的
        // 逐空放行语义一致）。
        private const long RenderCacheMaxBytes = 64 * 1024 * 1024;
        private long renderCacheBytes;
        private readonly LinkedList<RenderCacheEntry> renderCacheLru = new LinkedList<RenderCacheEntry>();
        private readonly Dictionary<RenderCacheKey, LinkedListNode<RenderCacheEntry>> renderCacheMap = new Dictionary<RenderCacheKey, LinkedListNode<RenderCacheEntry>>();
        private string currentMarkdownText;
        private Settings settings;
        private string currentFilePath;
        private IWebbrowserControl webbrowserControl;
        private IWebbrowserControl webview1Instance;
        private IWebbrowserControl webview2Instance;
        private volatile bool cleanupStarted;
        private Action<int> checkboxToggleHandler;
        private Action<int> radioToggleHandler;
        private Action<int, bool> previewScrollHandler;

        public void SetCheckboxToggleHandler(Action<int> handler)
        {
            checkboxToggleHandler = handler;
            if (webbrowserControl != null)
            {
                webbrowserControl.CheckboxToggleAction = handler;
            }
        }

        public void SetRadioToggleHandler(Action<int> handler)
        {
            radioToggleHandler = handler;
            if (webbrowserControl != null)
            {
                webbrowserControl.RadioToggleAction = handler;
            }
        }

        public void SetPreviewScrollHandler(Action<int, bool> handler)
        {
            previewScrollHandler = handler;
            if (webbrowserControl != null)
            {
                webbrowserControl.PreviewScrollAction = handler;
            }
        }

        public void UpdateSettings(Settings newSettings, Action<string> openLocalFileInNppAction)
        {
            this.settings = newSettings;

            var isDarkModeEnabled = newSettings.IsDarkModeEnabled;
            if (isDarkModeEnabled)
            {
                tbPreview.BackColor = Color.Black;

                foreach (ToolStripItem tsItem in tbPreview.Items)
                {
                    tsItem.ForeColor = Color.White;
                }


                // Footer
                toolStripStatusLabel1.ForeColor = Color.White;
                footerStatusStrip.BackColor = Color.Black;
            }
            else
            {
                tbPreview.BackColor = SystemColors.Control;

                foreach (ToolStripItem tsItem in tbPreview.Items)
                {
                    tsItem.ForeColor = SystemColors.ControlText;
                }


                // Footer
                footerStatusStrip.BackColor = SystemColors.Control;
                toolStripStatusLabel1.ForeColor = SystemColors.ControlText;
            }

            tbPreview.Visible = newSettings.ShowToolbar;
            footerStatusStrip.Visible = newSettings.ShowStatusbar;

            if (webbrowserControl != null && webbrowserControl.GetRenderingEngineName() != settings.RenderingEngine)
            {
                InitRenderingEngine(settings, openLocalFileInNppAction);
            }

        }

        private MarkdownService markdownService;
        private ActionRef<Message> wndProcCallback;

        public static IViewerInterface InitViewer(Settings settings, ActionRef<Message> wndProcCallback)
        {
            return new MarkdownPreviewForm(settings, wndProcCallback);
        }

        private MarkdownPreviewForm(Settings settings, ActionRef<Message> wndProcCallback)
        {
            // 系统字体先于 InitializeComponent: 工具栏/状态栏控件创建时即继承,
            // 替代 Designer 硬编码的 7.8pt 小字 —— 按钮文本按系统字体完整排版,
            // 不再因字体/DPI 差异被裁切 (与 SettingsForm 同一处方式的修复)。
            Font = SystemFonts.MessageBoxFont;

            InitializeComponent();

            this.wndProcCallback = wndProcCallback;
            // v4.0 fork: Rust 共享核心优先，rustrender.dll 缺失时自动回落 Markdig。
            markdownService = new MarkdownService(RustRenderWrapper.RustRenderService.CreateGenerator());
            markdownService.PreProcessorCommandFilename = settings.PreProcessorCommandFilename;
            markdownService.PreProcessorArguments = settings.PreProcessorArguments;
            markdownService.PostProcessorCommandFilename = settings.PostProcessorCommandFilename;
            markdownService.PostProcessorArguments = settings.PostProcessorArguments;
            this.settings = settings;
            panel1.Visible = true;

            //InitRenderingEngine(settings);
        }

        public void InitRenderingEngine(Settings newSettings, Action<string> openLocalFileInNppAction)
        {
            panel1.Controls.Clear();

            if (newSettings.IsRenderingEngineIE11())
            {
                if (webview1Instance == null)
                {
                    webbrowserControl = new IE11WebbrowserControl();
                    webbrowserControl.Initialize(newSettings.ZoomLevel, openLocalFileInNppAction);
                    webview1Instance = webbrowserControl;
                }
                else
                {
                    webbrowserControl = webview1Instance;
                }
            }
            else if (newSettings.IsRenderingEngineEdge())
            {
                if (webview2Instance == null)
                {
                    webbrowserControl = new Webview2WebbrowserControl();
                    webbrowserControl.Initialize(newSettings.ZoomLevel, openLocalFileInNppAction);
                    webview2Instance = webbrowserControl;
                }
                else
                {
                    webbrowserControl = webview2Instance;
                }
            }

            webbrowserControl.AddToHost(panel1);
            webbrowserControl.RenderingDoneAction = () => { HideScreenshotAndShowBrowser(); };
            webbrowserControl.StatusTextChangedAction = (status) => { toolStripStatusLabel1.Text = status; };
            webbrowserControl.CheckboxToggleAction = checkboxToggleHandler;
            webbrowserControl.RadioToggleAction = radioToggleHandler;
            webbrowserControl.PreviewScrollAction = previewScrollHandler;
        }

        private RenderResult RenderHtmlInternal(string currentText, string filepath, CancellationToken cancellationToken)
        {
            // v4.0 fork: 将暗色模式 + 预览主题同步给 Rust 渲染核心（syntect
            // 高亮主题随渲染切换）。主题 class 走 FFI bits 7-9（0 = 旧行为）。
            // flags + class 经 SetOptions 单锁原子写入（消除两次赋值间的撕裂
            // 窗口）；预览快照字同时作为渲染缓存 key 的一部分。
            var theme = ThemeCatalog.Find(settings.PreviewTheme);
            var darkTheme = settings.IsDarkBoard();
            var flags = (RustRenderWrapper.RustRenderService.CurrentFlags & ~RustRenderWrapper.RenderFlags.DarkMode)
                | (darkTheme ? RustRenderWrapper.RenderFlags.DarkMode : 0);
            var themeClass = ThemeCatalog.HighlightClass(theme, darkTheme);
            RustRenderWrapper.RustRenderService.SetOptions(flags, themeClass);
            var previewOptions = RustRenderWrapper.RustRenderService.BuildOptionsWord(flags, themeClass);

            var defaultBodyStyle = "";
            var markdownStyleContent = GetCssContent();
            var htmlTemplate = settings.ShowOutline ? OUTLINE_HTML_BASE : DEFAULT_HTML_BASE;
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsValidFileExtension(filepath))
            {
                var invalidExtensionMessageBody = string.Format(MSG_NO_SUPPORTED_FILE_EXT, Path.GetFileName(filepath), settings.SupportedFileExt);
                var invalidExtensionMessage = string.Format(htmlTemplate, Path.GetFileName(filepath), markdownStyleContent, defaultBodyStyle, invalidExtensionMessageBody);
                if (settings.ShowOutline)
                    invalidExtensionMessage = InjectOutlineScript(invalidExtensionMessage);

                return new RenderResult(invalidExtensionMessage, invalidExtensionMessage, invalidExtensionMessageBody, markdownStyleContent);
            }

            // 渲染缓存: 同一 (文档, 文本, 样式, 大纲, 导出策略, options) 组合直接
            // 复用上次结果。options 入 key 防止撕裂/错配渲染被钉在缓存里。
            var exportNeeded = !string.IsNullOrWhiteSpace(settings.HtmlFileName);
            var cacheKey = new RenderCacheKey(filepath, currentText, markdownStyleContent, settings.ShowOutline, exportNeeded, previewOptions);
            var cached = TryGetCachedRender(cacheKey);
            if (cached != null)
                return cached;

            // v1.1: HTML 源码文件 — 跳过 Markdown 管线，按网页直通预览。
            if (IsForeignHtmlPreview(filepath))
            {
                var htmlResult = RenderHtmlSourcePreview(currentText, filepath);
                StoreCachedRender(cacheKey, htmlResult);
                return htmlResult;
            }

            var resultForBrowser = markdownService.ConvertToHtml(currentText, filepath, true);
            cancellationToken.ThrowIfCancellationRequested();
            // 导出版惰性渲染: 仅在配置了 HtmlFileName 自动落盘时才随预览一起计算,
            // 保存/复制路径按需生成 —— 每次渲染成本减半。
            var resultForExport = exportNeeded ? markdownService.ConvertToHtml(currentText, null, false) : null;
            cancellationToken.ThrowIfCancellationRequested();

            var markdownHtmlBrowser = string.Format(htmlTemplate, Path.GetFileName(filepath), markdownStyleContent, defaultBodyStyle, resultForBrowser);
            var markdownHtmlFileExport = exportNeeded ? string.Format(htmlTemplate, Path.GetFileName(filepath), markdownStyleContent, defaultBodyStyle, resultForExport) : null;

            if (settings.ShowOutline)
            {
                markdownHtmlBrowser = InjectOutlineScript(markdownHtmlBrowser);
                if (exportNeeded)
                    markdownHtmlFileExport = InjectOutlineScript(markdownHtmlFileExport);
            }

            var renderResult = new RenderResult(markdownHtmlBrowser, markdownHtmlFileExport, resultForBrowser, markdownStyleContent);
            StoreCachedRender(cacheKey, renderResult);
            return renderResult;
        }

        // ------------------------------------------------------------------
        // v1.1: HTML 源码预览（.html/.htm，HtmlSourcePreview 开关，默认开）

        // 完整文档判定：有文档骨架（<!DOCTYPE html 或 <html…>）→ 原样直通；
        // 否则视为 HTML 片段，套轻量模板（仅 charset + 基础 body 样式，
        // 不注入 markdown-body / mermaid / outline 等 Markdown 预览设施）。
        private static readonly Regex FullHtmlDocRegex = new Regex(
            @"\A\s*(?:<!doctype\s+html|<html[\s>])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // 直通交付的 base 是临时虚拟主机目录，本地相对资源需改写为基于
        // 源文件目录的 file:/// 绝对 URL，否则 <img src="pic.png"> 之类
        // 会 404。远程/data:/file:/站点根/锚点/脚本协议跳过；解析或命中
        // 失败静默保留原引用。双引号与单引号属性分别匹配（互不越界）。
        private static readonly Regex HtmlLocalRefDqRegex = new Regex(
            "(?<prefix>(?<![\\w-])(?:src|href|poster)\\s*=\\s*\")(?<url>[^\"]+)(?<sfx>\")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex HtmlLocalRefSqRegex = new Regex(
            "(?<prefix>(?<![\\w-])(?:src|href|poster)\\s*=\\s*')(?<url>[^']+)(?<sfx>')",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private const string HTML_SNIPPET_TEMPLATE =
         @"<!DOCTYPE html>
            <html>
                <head>
                    <meta http-equiv=""X-UA-Compatible"" content=""IE=edge""></meta>
                    <meta http-equiv=""content-type"" content=""text/html; charset=utf-8""></meta>
                    <title>{0}</title>
                    <style type=""text/css"" id=""md-preview-style"">
                    body {{ margin: 16px; font-family: sans-serif; }}
                    </style>
                </head>
                <body>
                {1}
                </body>
            </html>
            ";

        private static bool IsHtmlSourceFile(string filepath)
        {
            var ext = (Path.GetExtension(filepath) ?? "").ToLowerInvariant();
            return ext == ".html" || ext == ".htm";
        }

        /// <summary>
        /// v1.2.7 (R-3): 以 HTML 源码直通模式渲染的文档 = 面板内运行第三方
        /// 脚本。此类页面渲染时宿主桥（WebBridgeEnabled）必须断开。
        /// </summary>
        private bool IsForeignHtmlPreview(string filepath)
        {
            return settings.HtmlSourcePreview && IsHtmlSourceFile(filepath);
        }

        /// <summary>
        /// HTML 源码直通预览：完整文档原样呈现（文档内的脚本会执行，等同
        /// 浏览器打开），片段套轻量模板；导出即改写后的原文。
        /// </summary>
        private RenderResult RenderHtmlSourcePreview(string currentText, string filepath)
        {
            var text = currentText ?? "";
            var rewritten = RewriteLocalRefs(text, Path.GetDirectoryName(filepath));

            string browserHtml;
            if (FullHtmlDocRegex.IsMatch(rewritten))
            {
                browserHtml = rewritten;
            }
            else
            {
                browserHtml = string.Format(HTML_SNIPPET_TEMPLATE,
                    Path.GetFileName(filepath), rewritten);
            }
            return new RenderResult(browserHtml, browserHtml, text, "");
        }

        private string RewriteLocalRefs(string html, string baseDir)
        {
            if (string.IsNullOrEmpty(html) || string.IsNullOrEmpty(baseDir))
                return html;
            return HtmlLocalRefSqRegex.Replace(
                HtmlLocalRefDqRegex.Replace(html, match => RewriteOneRef(match, baseDir)),
                match => RewriteOneRef(match, baseDir));
        }

        private string RewriteOneRef(Match match, string baseDir)
        {
            var url = match.Groups["url"].Value;
            if (string.IsNullOrEmpty(url))
                return match.Value;
            var head = url.Trim().ToLowerInvariant();
            if (head.StartsWith("http:") || head.StartsWith("https:") ||
                head.StartsWith("data:") || head.StartsWith("file:") ||
                head.StartsWith("javascript:") || url.StartsWith("#") ||
                url.StartsWith("/"))
                return match.Value;
            try
            {
                // 去掉查询串并解码（空格等在 HTML 里常写成 %20）。
                var local = Uri.UnescapeDataString(url.Split('?')[0]);
                var full = Path.GetFullPath(Path.Combine(baseDir, local));
                if (!File.Exists(full))
                    return match.Value;
                return match.Groups["prefix"].Value
                     + new Uri(full).AbsoluteUri
                     + match.Groups["sfx"].Value;
            }
            catch (Exception)
            {
                return match.Value;
            }
        }

        private string GetCssContent(bool forceLightTheme = false)
        {
            // Path of plugin directory
            var cssContent = "";

            var assemblyPath = Path.GetDirectoryName(Assembly.GetAssembly(GetType()).Location);

            // v0.9.3+: 显式选择的预览主题（非 Default）走语义 token 样式表，
            // ThemeCatalog 注入 :root 变量块；主题部署缺失时回退旧样式。
            var useDarkTheme = settings.IsDarkBoard() && !forceLightTheme;
            var theme = ThemeCatalog.Find(settings.PreviewTheme);
            if (!theme.IsDefault)
            {
                var themedCss = ThemeCatalog.GenerateCss(theme, useDarkTheme);
                if (themedCss != null)
                {
                    return themedCss;
                }
                // fall through to the legacy sheet below
            }

            var defaultCss = useDarkTheme ? Settings.DefaultDarkModeCssFile : Settings.DefaultCssFile;
            var customCssFile = useDarkTheme ? settings.CssDarkModeFileName : settings.CssFileName;
            if (File.Exists(customCssFile))
            {
                cssContent = File.ReadAllText(customCssFile);
            }
            else
            {
                cssContent = File.ReadAllText(assemblyPath + "\\" + defaultCss);
            }

            return cssContent;
        }

        public void RenderMarkdown(string currentText, string filepath, bool preserveVerticalScrollPosition = true)
        {
            if (webbrowserControl == null) return;

            Action renderAction = () =>
            {
                int myGeneration = ++renderGeneration;
                MakeAndDisplayScreenShot();
                webbrowserControl.PrepareContentUpdate(preserveVerticalScrollPosition);

                var context = TaskScheduler.FromCurrentSynchronizationContext();
                // 取消上一次渲染: 快速输入时不再并行跑多次转换。
                renderCts?.Cancel();
                renderCts = new CancellationTokenSource();
                var token = renderCts.Token;
                renderTask = new Task<RenderResult>(() => RenderHtmlInternal(currentText, filepath, token), token);
                renderTask.ContinueWith((renderedText) =>
                {
                    if (cleanupStarted || myGeneration != renderGeneration)
                        return;
                    if (renderedText.IsCanceled)
                        return;
                    try
                    {
                        if (renderedText.IsFaulted)
                        {
                            // 渲染任务自身失败 (CSS 读盘、外部处理器抛出等):
                            // 显示错误卡片, 而不是让 continuation 静默 fault、
                            // 预览永远停在上一次的旧内容上。
                            var reason = renderedText.Exception != null && renderedText.Exception.InnerException != null
                                ? renderedText.Exception.InnerException.Message
                                : (renderedText.Exception != null ? renderedText.Exception.Message : "unknown error");
                            ShowRenderErrorCard(reason);
                            return;
                        }

                        // v1.2.7 (R-3): gate the host↔page bridge for the
                        // page about to be displayed. Foreign HTML documents
                        // (source preview) run their own scripts — they must
                        // neither install the bridge handlers nor drive the
                        // host via postMessage. The gate follows the *task's*
                        // filepath (the content being displayed), not the
                        // possibly-already-switched currentFilePath.
                        webbrowserControl.WebBridgeEnabled = !IsForeignHtmlPreview(filepath);
                        webbrowserControl.SetContent(renderedText.Result.ResultForBrowser, renderedText.Result.ResultBody, renderedText.Result.ResultStyle, currentFilePath);
                        htmlContentForExport = renderedText.Result.ResultForExport;
                        currentMarkdownText = currentText;
                        if (!String.IsNullOrWhiteSpace(settings.HtmlFileName))
                        {
                            bool valid = Utils.ValidateFileSelection(settings.HtmlFileName, out string fullPath, out string error, "HTML Output");
                            if (valid)
                            {
                                settings.HtmlFileName = fullPath;
                                // v1.2.7 (R-4): 异步自动落盘 —— 大文件的渲染 +
                                // 写盘不再占住 render continuation 所在的 UI
                                // 线程；异常按旧行为静默（不阻断预览链）。
                                AutoExportToFileAsync(settings.HtmlFileName);
                            }
                        }
                        webbrowserControl.SetZoomLevel(settings.ZoomLevel);
                    }
                    catch (Exception ex)
                    {
                        // continuation 自身绝不允许再抛出: 否则异常会静默吞掉
                        // 本次及后续所有预览更新。显示错误卡片告知用户。
                        try
                        {
                            ShowRenderErrorCard(ex.Message);
                        }
                        catch (Exception)
                        {
                            // 渲染引擎本身不可用时无法再恢复
                        }
                    }
                }, context);
                renderTask.Start();
            };
            webbrowserControl.AfterInitCompletedAction = renderAction;
            if (webbrowserControl.IsInitialized())
            {
                webbrowserControl.AfterInitCompletedAction = null;
                renderAction();
            }
        }

        /// <summary>
        /// 渲染链失败的错误卡片: 以完整文档替换预览, 用户能看到失败原因,
        /// 而不是停留在上一次渲染的旧内容 (静默停更)。body 保留 markdown-body
        /// class, 下一次成功渲染可无缝走增量更新路径恢复。
        /// </summary>
        private void ShowRenderErrorCard(string reason)
        {
            const string cardStyle = "body{margin:0;padding:16px;background:#fff;}";
            var encoded = System.Net.WebUtility.HtmlEncode(reason ?? "");
            var body = "<div style=\"max-width:680px;margin:2em auto;padding:12px 18px;border:1px solid #d9534f;" +
                       "border-radius:6px;background:#fdf2f2;color:#333;font-family:'Segoe UI',Arial,sans-serif;\">" +
                       "<h3 style=\"margin:0 0 8px 0;color:#a94442;font-size:15px;\">Markdown render error</h3>" +
                       "<pre style=\"white-space:pre-wrap;margin:0;font-family:Consolas,'Courier New',monospace;" +
                       "font-size:12px;color:#666;\">" + encoded + "</pre></div>";
            // 复用常规页面模板, 保留 mermaid 脚本: 下一次成功渲染走增量路径
            // 时图表仍能恢复, 不会因错误卡片缺少脚本而静默失效。
            var doc = string.Format(DEFAULT_HTML_BASE, "Markdown render error", cardStyle, "", body);
            htmlContentForExport = doc;
            // 错误卡片是插件自身内容, 桥恢复开启 (外部 HTML 页可能仍在加载中,
            // 门控使它们的 postMessage 全部被忽略)。
            webbrowserControl.WebBridgeEnabled = true;
            webbrowserControl.SetContent(doc, body, cardStyle, currentFilePath);
        }

        /// <summary>
        /// Makes and displays a screenshot of the current browser content to prevent it from flickering 
        /// while loading updated content
        /// </summary>
        private void MakeAndDisplayScreenShot()
        {
            if (webbrowserControl == null) return;

            Bitmap bm = webbrowserControl.MakeScreenshot();
            if (bm != null)
            {
                var previous = pictureBoxScreenshot.Image;
                pictureBoxScreenshot.Image = bm;
                pictureBoxScreenshot.Visible = true;
                previous?.Dispose();
            }

        }

        private void HideScreenshotAndShowBrowser()
        {
            if (webbrowserControl == null) return;

            if (pictureBoxScreenshot.Image != null)
            {
                pictureBoxScreenshot.Visible = false;
                pictureBoxScreenshot.Image = null;
            }
        }

        public void ScrollToElementWithLineNo(int lineNo, bool scrollToEnd)
        {
            if (webbrowserControl == null) return;

            webbrowserControl.ScrollToElementWithLineNo(lineNo, scrollToEnd);
        }

        protected override void WndProc(ref Message m)
        {
            wndProcCallback(ref m);

            //Continue the processing, as we only toggle
            base.WndProc(ref m);
        }

        private void btnSaveHtml_Click(object sender, EventArgs e)
        {
            ShowSaveAs(false);
        }


        private void btnSaveBase64_Click(object sender, EventArgs e)
        {
            ShowSaveAs(false, HtmlExportMode.EmbedBase64);
        }

        private void btnSaveHtmlLocalImages_Click(object sender, EventArgs e)
        {
            ShowSaveAs(false, HtmlExportMode.LocalImages);
        }

        private async void ShowSaveAs(bool overrideLightTheme, HtmlExportMode mode = HtmlExportMode.Plain)
        {
            using (SaveFileDialog saveFileDialog = new SaveFileDialog())
            {
                saveFileDialog.Filter = "html files (*.html, *.htm)|*.html;*.htm|All files (*.*)|*.*";
                saveFileDialog.RestoreDirectory = true;
                saveFileDialog.InitialDirectory = Path.GetDirectoryName(currentFilePath);
                saveFileDialog.FileName = Path.GetFileNameWithoutExtension(currentFilePath);
                if (saveFileDialog.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        // v1.2.7 (R-4): 导出整链异步执行 —— 远程图下载（原
                        // sync-over-async 在 UI 线程最长阻塞 45s）不再冻结
                        // Notepad++；失败仍以对话框告知。
                        await WriteHtmlContentToFileAsync(saveFileDialog.FileName, overrideLightTheme, mode);
                    }
                    catch (Exception ex)
                    {
                        // v1.2.5 (F-1): keep the panel alive and tell the user what failed
                        MessageBox.Show("Export failed: " + ex.Message, "Markdown Panel", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        public void ExportToHtml(HtmlExportMode mode)
        {
            if (webbrowserControl == null) return;
            // 预览尚未完成首次渲染时没有可导出的内容（currentMarkdownText 为空
            // 会使导出渲染链抛异常），直接忽略本次导出。
            if (currentMarkdownText == null) return;
            ShowSaveAs(false, mode);
        }

        /// <summary>
        /// v1.2.7 (R-4) 异步导出：惰性渲染 + 图片内嵌/下载 + 落盘全部在
        /// 线程池执行（await Task.Run），UI 线程全程不被阻塞。
        /// </summary>
        private async Task WriteHtmlContentToFileAsync(string filename, bool overrideLightTheme = false, HtmlExportMode mode = HtmlExportMode.Plain)
        {
            if (string.IsNullOrEmpty(filename))
                return;
            await Task.Run(async () =>
            {
                // 导出版一律按需生成：暗色版通常已随预览算好（配置了自动落盘时），
                // 亮色版必须以亮色 options 单独渲染（不能复用暗色 body）。
                var html = overrideLightTheme
                    ? RenderExportHtml(true)
                    : (htmlContentForExport ?? RenderExportHtml(false));
                switch (mode)
                {
                    case HtmlExportMode.EmbedBase64:
                        html = EmbedLocalImages(html);
                        break;
                    case HtmlExportMode.LocalImages:
                        html = await CopyImagesToLocalFolderAsync(html, filename);
                        break;
                }
                File.WriteAllText(filename, html);
            });
        }

        /// <summary>
        /// v1.2.7 (R-4): 配置了 HtmlFileName 时的自动落盘。fire-and-forget
        /// 异步执行；异常静默 —— 与旧行为一致（原同步调用就包在
        /// continuation 的整层 try/catch 里，失败不阻断预览链）。
        /// </summary>
        private async void AutoExportToFileAsync(string filename)
        {
            try
            {
                await WriteHtmlContentToFileAsync(filename);
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------
        // 单文件导出（浏览器「另存为网页」式）: 本地图片内嵌为 base64 data URI。

        // 单张图片内嵌上限: 防异常大图把导出 HTML 撑爆。
        private const long MaxEmbedImageBytes = 16 * 1024 * 1024;

        // v1.2.4: shared HttpClient for remote-image download (LocalImages mode).
        private static readonly System.Net.Http.HttpClient Http = new System.Net.Http.HttpClient()
        {
            Timeout = TimeSpan.FromSeconds(30),
            // honest UA: several image CDNs reject UA-less requests.
            // v1.2.7 (R-8): version tracks the plugin assembly — the hardcoded
            // "1.2.5" had already drifted from the workspace version.
            DefaultRequestHeaders = { UserAgent = { new System.Net.Http.Headers.ProductInfoHeaderValue(
                "npp-markdown-rustcore",
                typeof(MarkdownPreviewForm).Assembly.GetName().Version.ToString(3)) } },
        };

        // comrak 输出的 <img> 恒为双引号属性; 仅匹配本地可内嵌的 src。
        private static readonly Regex ImgSrcRegex = new Regex(
            "(?<prefix><img\\b[^>]*?\\bsrc=\")(?<src>[^\"]+)(?<sfx>\")",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// 把 HTML 中指向本地文件的图片改写为 base64 data URI, 使导出的单个
        /// .html 离线自带全部本地图片。远程图片（http/https）与已是 data: URI
        /// 的引用保持原样; 解析或读盘失败静默跳过（保留原引用）。
        /// </summary>
        private string EmbedLocalImages(string html)
        {
            if (string.IsNullOrEmpty(html) || string.IsNullOrEmpty(currentFilePath))
                return html;
            var baseDir = Path.GetDirectoryName(currentFilePath);
            if (string.IsNullOrEmpty(baseDir))
                return html;

            return ImgSrcRegex.Replace(html, match =>
            {
                var localPath = ResolveLocalImagePath(match.Groups["src"].Value, baseDir);
                if (localPath == null)
                    return match.Value;
                try
                {
                    var mime = ImageMimeFromExtension(Path.GetExtension(localPath));
                    if (mime == null)
                        return match.Value;
                    var bytes = File.ReadAllBytes(localPath);
                    if (bytes.Length == 0 || bytes.Length > MaxEmbedImageBytes)
                        return match.Value;
                    return match.Groups["prefix"].Value
                         + "data:" + mime + ";base64," + Convert.ToBase64String(bytes)
                         + match.Groups["sfx"].Value;
                }
                catch (Exception)
                {
                    return match.Value;
                }
            });
        }

        /// <summary>把 img src 解析为存在的本地绝对路径; 远程/data:/未知引用返回 null。</summary>
        private static string ResolveLocalImagePath(string src, string baseDir)
        {
            if (string.IsNullOrWhiteSpace(src) || src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return null;
            try
            {
                // 文件定位不含查询串/锚点，先剥离。
                var raw = src.Split('?')[0].Split('#')[0];
                if (raw.Length == 0)
                    return null;

                string path;
                if (Uri.TryCreate(raw, UriKind.Absolute, out var uri))
                {
                    if (uri.Scheme != Uri.UriSchemeFile)
                        return null; // http(s)/mailto 等远程引用保持原样
                    path = uri.LocalPath;
                }
                else
                {
                    path = Path.IsPathRooted(raw)
                        ? raw
                        : Path.GetFullPath(Path.Combine(baseDir, raw.TrimStart('/')));
                }
                return File.Exists(path) ? path : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Local-images export (v1.2.3): copies each locally-resolvable image next to the
        /// exported HTML (same folder) and rewrites src to the bare file name - Calibre/EPUB
        /// friendly. Same-name same-content reuses the file; same-name different-content
        /// appends -1/-2 (first-occurrence order). Remote/data: refs and read failures
        /// keep the original src (consistent with the base64 mode).
        /// v1.2.7 (R-4): restructured into an async download pass (unique remote
        /// srcs downloaded once, awaited — was sync-over-async on the UI thread)
        /// followed by the synchronous rewrite pass with the original conflict rules.
        /// </summary>
        private async Task<string> CopyImagesToLocalFolderAsync(string html, string exportHtmlPath)
        {
            if (string.IsNullOrEmpty(html) || string.IsNullOrEmpty(currentFilePath))
                return html;
            var baseDir = Path.GetDirectoryName(currentFilePath);
            var exportDir = Path.GetDirectoryName(Path.GetFullPath(exportHtmlPath));
            if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(exportDir))
                return html;

            // v1.2.5: bound the worst-case stall - stop fetching remote
            // images after 45s total; remaining remote refs keep their links.
            var remoteSw = System.Diagnostics.Stopwatch.StartNew();
            var remoteBudget = TimeSpan.FromSeconds(45);

            // Pass 1 (awaited): download each unique remote http(s) src once.
            // Failure keeps the original reference (silent degradation, same
            // semantics as the local-file paths).
            var downloaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in ImgSrcRegex.Matches(html))
            {
                var src = m.Groups["src"].Value;
                if (!IsRemoteHttpSrc(src) || downloaded.ContainsKey(src))
                    continue;
                if (remoteSw.Elapsed > remoteBudget)
                    break;
                var localPath = await TryDownloadRemoteImageAsync(src, exportDir);
                if (localPath != null)
                    downloaded[src] = localPath;
            }

            // Pass 2 (sync): rewrite srcs to file names. Downloaded files are
            // named by the same dash-sequence conflict rules as local files.
            // source absolute path -> final file name in the export folder
            var assigned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            return ImgSrcRegex.Replace(html, match =>
            {
                var src = match.Groups["src"].Value;
                var localPath = ResolveLocalImagePath(src, baseDir);
                if (localPath == null && !downloaded.TryGetValue(src, out localPath))
                {
                    return match.Value;
                }
                try
                {
                    if (assigned.TryGetValue(localPath, out var mappedName))
                    {
                        // same source file seen again -> reuse the assigned name
                        return match.Groups["prefix"].Value + mappedName + match.Groups["sfx"].Value;
                    }

                    var sourceBytes = File.ReadAllBytes(localPath);
                    var fileName = Path.GetFileName(localPath);
                    var targetPath = Path.Combine(exportDir, fileName);

                    if (File.Exists(targetPath) && !FilesEqual(sourceBytes, targetPath))
                    {
                        var stem = Path.GetFileNameWithoutExtension(fileName);
                        var ext = Path.GetExtension(fileName);
                        var seq = 1;
                        do
                        {
                            fileName = stem + "-" + seq + ext;
                            targetPath = Path.Combine(exportDir, fileName);
                            seq++;
                        } while (File.Exists(targetPath) && !FilesEqual(sourceBytes, targetPath));
                    }

                    if (!File.Exists(targetPath))
                        File.WriteAllBytes(targetPath, sourceBytes);

                    assigned[localPath] = fileName;
                    return match.Groups["prefix"].Value + fileName + match.Groups["sfx"].Value;
                }
                catch (Exception)
                {
                    return match.Value;
                }
            });
        }

        private static bool IsRemoteHttpSrc(string src)
        {
            if (string.IsNullOrWhiteSpace(src)) return false;
            return src.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Download a remote http(s) image directly into the export folder.
        /// Returns the target path on success, null on timeout/HTTP error/oversize
        /// (16MB cap) - the caller then keeps the original reference. The file name
        /// is derived from the URL path and de-conflicted by dash-sequence rules.
        /// v1.2.7 (R-4): fully async (was GetAwaiter().GetResult() on the UI thread).
        /// </summary>
        private async Task<string> TryDownloadRemoteImageAsync(string src, string exportDir)
        {
            if (!IsRemoteHttpSrc(src)) return null;
            try
            {
                var qm = "?";
                var hs = "#";
                var sl = "/";
                var raw = src.Split(qm[0])[0];
                raw = raw.Split(hs[0])[0];
                var fileName = System.IO.Path.GetFileName(raw.TrimEnd(sl[0]));
                if (fileName.Length == 0) fileName = "image";
                var ext = System.IO.Path.GetExtension(fileName);
                if (ext.Length > 10) ext = ".img";
                var stem = System.IO.Path.GetFileNameWithoutExtension(fileName);
                var targetPath = System.IO.Path.Combine(exportDir, fileName);
                var seq = 1;
                while (File.Exists(targetPath))
                {
                    fileName = stem + "-" + seq + ext;
                    targetPath = System.IO.Path.Combine(exportDir, fileName);
                    seq++;
                }
                using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (var resp = await Http.GetAsync(src, cts.Token))
                {
                    if (!resp.IsSuccessStatusCode) return null;
                    var bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (bytes.Length == 0 || bytes.Length > MaxEmbedImageBytes) return null;
                    File.WriteAllBytes(targetPath, bytes);
                    return targetPath;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool FilesEqual(byte[] sourceBytes, string targetPath)
        {
            try
            {
                using (var fs = File.OpenRead(targetPath))
                {
                    if (fs.Length != sourceBytes.Length) return false;
                    var buf = new byte[sourceBytes.Length];
                    return fs.Read(buf, 0, buf.Length) == buf.Length
                        && buf.SequenceEqual(sourceBytes);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string ImageMimeFromExtension(string extension)
        {
            switch ((extension ?? "").ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".bmp": return "image/bmp";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                case ".avif": return "image/avif";
                default: return null;
            }
        }

        public bool IsValidFileExtension(string filename)
        {
            if (settings.AllowAllExtensions) return true;
            var currentExtension = Path.GetExtension(filename).ToLower();
            // v1.1: HTML 源码预览 — .html/.htm 不占 Markdown 扩展列表，
            // 由独立开关 HtmlSourcePreview 控制（默认开启）。
            if (settings.HtmlSourcePreview &&
                (currentExtension == ".html" || currentExtension == ".htm"))
                return true;
            var matchExtensionList = false;
            try
            {
                matchExtensionList = settings.SupportedFileExt.Split(',').Any(ext => ext != null && currentExtension.Equals("." + ext.Trim().ToLower()));
                if (currentExtension == "" && settings.SupportFilesWithNoExt) matchExtensionList = true;
            }
            catch (Exception)
            {
            }

            return matchExtensionList;
        }

        public void SetMarkdownFilePath(string filepath, bool isRename = false)
        {
            if (webbrowserControl == null) return;

            if (isRename)
            {
                webbrowserControl.CurrentDocumentRenamed(filepath);
            }
            else
            {
                if (currentFilePath != filepath)
                {
                    // We're about to switch to a new file. Stop tracking the current scolly value, as we can get unexpected results now...
                    webbrowserControl.StopScrollPositionTracking();
                }
            }

            currentFilePath = filepath;

        }

        public void Cleanup()
        {
            cleanupStarted = true;
            renderCts?.Cancel();
            renderCts?.Dispose();
            renderCts = null;
            if (renderTask != null)
            {
                try
                {
                    // 有界等待: NPPN_SHUTDOWN 期间大文件渲染不允许无限阻塞宿主退出
                    // (宿主被拖死 = plugins\ 目录无法替换的直接原因)
                    renderTask.Wait(TimeSpan.FromSeconds(3));
                }
                catch (AggregateException)
                {
                    // 渲染任务失败/取消, 直接继续清理
                }
                renderTask = null;
            }
            ClearRenderCache();
            if (webview2Instance != null)
            {
                webview2Instance.Dispose();
                webview2Instance = null;
            }
            if (webview1Instance != null)
            {
                webview1Instance.Dispose();
                webview1Instance = null;
            }
            webbrowserControl = null;
        }

        private static string InjectOutlineScript(string html)
        {
            return html.Replace("OUTLINE_SCRIPT_PLACEHOLDER", OUTLINE_SCRIPT);
        }

        /// <summary>
        /// 惰性导出渲染: 保存/复制时才生成导出版 HTML。
        /// 日常预览渲染不再为导出版支付每键一份的完整渲染成本。
        /// </summary>
        private string RenderExportHtml(bool forceLightTheme)
        {
            var htmlTemplate = settings.ShowOutline ? OUTLINE_HTML_BASE : DEFAULT_HTML_BASE;
            // 亮色导出必须以亮色板 class + 清零 DarkMode 位的 options 重新渲染
            // body —— 复用预览（暗色）快照会把暗色代码块烘进亮色 HTML。
            // options 经参数显式传入，不切换共享快照，导出期间不影响预览渲染。
            var theme = ThemeCatalog.Find(settings.PreviewTheme);
            var darkBoard = forceLightTheme ? false : settings.IsDarkBoard();
            var flags = (RustRenderWrapper.RustRenderService.CurrentFlags & ~RustRenderWrapper.RenderFlags.DarkMode)
                | (darkBoard ? RustRenderWrapper.RenderFlags.DarkMode : 0);
            var exportOptions = RustRenderWrapper.RustRenderService.BuildOptionsWord(
                flags, ThemeCatalog.HighlightClass(theme, darkBoard));
            var resultForExport = markdownService.ConvertToHtml(currentMarkdownText, null, false, exportOptions);
            var html = string.Format(htmlTemplate, Path.GetFileName(currentFilePath), GetCssContent(forceLightTheme), "", resultForExport);
            if (settings.ShowOutline)
                html = InjectOutlineScript(html);
            return html;
        }

        #region 渲染缓存

        private struct RenderCacheKey : IEquatable<RenderCacheKey>
        {
            private readonly string filepath;
            private readonly string text;
            private readonly string style;
            private readonly bool outline;
            private readonly bool exportNeeded;
            private readonly uint options;

            public RenderCacheKey(string filepath, string text, string style, bool outline, bool exportNeeded, uint options)
            {
                this.filepath = filepath ?? "";
                this.text = text ?? "";
                this.style = style ?? "";
                this.outline = outline;
                this.exportNeeded = exportNeeded;
                this.options = options;
            }

            public bool Equals(RenderCacheKey other)
            {
                return outline == other.outline
                    && exportNeeded == other.exportNeeded
                    && options == other.options
                    && string.Equals(filepath, other.filepath, StringComparison.Ordinal)
                    && string.Equals(text, other.text, StringComparison.Ordinal)
                    && string.Equals(style, other.style, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is RenderCacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var h = 17;
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(filepath);
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(text);
                    h = h * 31 + StringComparer.Ordinal.GetHashCode(style);
                    h = h * 31 + (outline ? 1 : 0);
                    h = h * 31 + (exportNeeded ? 1 : 0);
                    h = h * 31 + options.GetHashCode();
                    return h;
                }
            }
        }

        private sealed class RenderCacheEntry
        {
            public RenderCacheKey Key;
            public RenderResult Result;
            /// <summary>Approximate UTF-16 memory of the held strings (2B/char).</summary>
            public long SizeBytes;
        }

        private static long EstimateResultBytes(RenderResult r)
        {
            return ((r.ResultForBrowser != null ? r.ResultForBrowser.Length : 0)
                  + (r.ResultForExport != null ? r.ResultForExport.Length : 0)
                  + (r.ResultBody != null ? r.ResultBody.Length : 0)
                  + (r.ResultStyle != null ? r.ResultStyle.Length : 0)) * 2L;
        }

        private RenderResult TryGetCachedRender(RenderCacheKey key)
        {
            lock (renderCacheMap)
            {
                if (!renderCacheMap.TryGetValue(key, out var node))
                    return null;
                // 命中即提升到 LRU 头部。
                renderCacheLru.Remove(node);
                renderCacheLru.AddFirst(node);
                return node.Value.Result;
            }
        }

        private void StoreCachedRender(RenderCacheKey key, RenderResult result)
        {
            lock (renderCacheMap)
            {
                if (renderCacheMap.TryGetValue(key, out var existing))
                {
                    renderCacheLru.Remove(existing);
                    renderCacheMap.Remove(key);
                    renderCacheBytes -= existing.Value.SizeBytes;
                }
                var node = new LinkedListNode<RenderCacheEntry>(new RenderCacheEntry
                {
                    Key = key,
                    Result = result,
                    SizeBytes = EstimateResultBytes(result),
                });
                renderCacheLru.AddFirst(node);
                renderCacheMap[key] = node;
                renderCacheBytes += node.Value.SizeBytes;
                // 条数与字节双上限，逐出最久未用项；Count > 1 保证刚插入的
                // 超大结果自身不被逐出。
                while (renderCacheLru.Count > RenderCacheCapacity
                    || (renderCacheLru.Count > 1 && renderCacheBytes > RenderCacheMaxBytes))
                {
                    var last = renderCacheLru.Last;
                    renderCacheLru.RemoveLast();
                    renderCacheMap.Remove(last.Value.Key);
                    renderCacheBytes -= last.Value.SizeBytes;
                }
            }
        }

        private void ClearRenderCache()
        {
            lock (renderCacheMap)
            {
                renderCacheMap.Clear();
                renderCacheLru.Clear();
                renderCacheBytes = 0;
            }
        }

        #endregion

        private void btnCopyToClipboard_Click(object sender, EventArgs e)
        {
            var export = htmlContentForExport ?? RenderExportHtml(false);
            ClipboardHelper.CopyToClipboard(export, export);
        }

        public void ExportToPdf()
        {
            if (webbrowserControl == null) return;

            using (SaveFileDialog saveFileDialog = new SaveFileDialog())
            {
                saveFileDialog.Filter = "pdf files (*.pdf)|*.pdf";
                saveFileDialog.RestoreDirectory = true;
                saveFileDialog.InitialDirectory = Path.GetDirectoryName(currentFilePath);
                saveFileDialog.FileName = Path.GetFileNameWithoutExtension(currentFilePath);
                if (saveFileDialog.ShowDialog() == DialogResult.OK)
                {
                    webbrowserControl.ExportToPdf(saveFileDialog.FileName);
                }
            }
        }

        private void btnExportToPdf_Click(object sender, EventArgs e)
        {
            ExportToPdf();
        }
    }
}
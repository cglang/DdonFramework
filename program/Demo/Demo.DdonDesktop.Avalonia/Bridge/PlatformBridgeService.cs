using Ddon.Desktop.Core.Annotations;
using Ddon.Desktop.Core.Platform;

namespace Demo.DdonDesktop.Avalonia.Bridge;

/// <summary>
/// 平台能力桥接服务：把 Ddon.Desktop 的平台抽象（剪贴板 / 文件对话框 / 通知 /
/// Shell / 进程）统一暴露给前端，前端通过 <c>ui.invoke('platform.xxx')</c> 调用。
/// 窗口能力由框架内置的 <c>window</c> 服务提供（ui.invoke('window.minimize')）。
/// </summary>
[BridgeService(Name = "platform")]
public sealed class PlatformBridgeService
{
    private const string DefaultFileFilter = "文本文件|*.txt;*.json;*.log|所有文件|*.*";
    private const string DefaultSaveFilter = "文本文件|*.txt|JSON 文件|*.json|所有文件|*.*";

    private readonly IClipboard _clipboard;
    private readonly IFileDialog _fileDialog;
    private readonly INotification _notification;
    private readonly IShell _shell;
    private readonly IOpenFolder _openFolder;
    private readonly IProcess _process;
    private readonly IWindow _window;

    public PlatformBridgeService(
        IClipboard clipboard,
        IFileDialog fileDialog,
        INotification notification,
        IShell shell,
        IOpenFolder openFolder,
        IProcess process,
        IWindow window)
    {
        _clipboard = clipboard;
        _fileDialog = fileDialog;
        _notification = notification;
        _shell = shell;
        _openFolder = openFolder;
        _process = process;
        _window = window;
    }

    // ---------------- 剪贴板 ----------------

    [BridgeMethod]
    public Task<string> ReadClipboard() => _clipboard.GetTextAsync();

    [BridgeMethod]
    public async Task<string> WriteClipboard(string text)
    {
        await _clipboard.SetTextAsync(text);
        return text;
    }

    // ---------------- 文件对话框 ----------------

    [BridgeMethod]
    public Task<string?> OpenFile(string filter) => _fileDialog.OpenFileAsync(Resolve(filter, DefaultFileFilter));

    [BridgeMethod]
    public Task<string?> SaveFile(string filter, string defaultName)
        => _fileDialog.SaveFileAsync(Resolve(filter, DefaultSaveFilter), string.IsNullOrWhiteSpace(defaultName) ? "demo.txt" : defaultName);

    [BridgeMethod]
    public Task<string?> OpenFolder() => _openFolder.OpenFolderAsync();

    // ---------------- 通知 / Shell ----------------

    [BridgeMethod]
    public Task Notify(string title, string message)
        => _notification.ShowAsync(Resolve(title, "Ddon Desktop"), Resolve(message, "来自原生端的消息"));

    [BridgeMethod]
    public Task OpenUrl(string url) => _shell.OpenUrlAsync(url);

    [BridgeMethod]
    public Task OpenPath(string path) => _shell.OpenFileAsync(path);

    // ---------------- 进程 ----------------

    [BridgeMethod]
    public Task<int> StartProcess(string fileName, string? arguments)
        => _process.StartAsync(fileName, arguments);

    // ---------------- 窗口（框架 window 服务的镜像说明 + 直接调用演示） ----------------

    [BridgeMethod]
    public void Minimize() => _window.Minimize();

    [BridgeMethod]
    public void Maximize() => _window.Maximize();

    [BridgeMethod]
    public void Restore() => _window.Restore();

    [BridgeMethod]
    public void SetTitle(string title) => _window.SetTitle(title);

    // ---------------- 能力矩阵 ----------------

    [BridgeMethod]
    public PlatformCapabilities GetCapabilities() => new()
    {
        Host = "Avalonia",
        Items =
        [
            New("window", "窗口控制", "最小化 / 最大化 / 还原 / 拖动 / 关闭 / 改标题", "webview", "window.*"),
            New("clipboard", "剪贴板", "读写系统剪贴板文本", "webview", "platform.readClipboard / writeClipboard"),
            New("fileDialog", "文件对话框", "打开 / 保存文件选择器", "webview", "platform.openFile / saveFile"),
            New("openFolder", "文件夹选择", "选择文件夹并返回绝对路径", "webview", "platform.openFolder"),
            New("notification", "系统通知", "原生消息框提示", "webview", "platform.notify"),
            New("shell", "Shell 集成", "用系统默认程序打开 URL / 文件 / 目录", "webview", "platform.openUrl / openPath"),
            New("process", "进程启动", "启动外部程序并返回进程 Id", "webview", "platform.startProcess"),
            New("http", "浏览器直连", "浏览器模式下通过 /api/bridge/invoke 调用同样方法", "both", "POST /api/bridge/invoke"),
            New("devtools", "开发者工具", "Avalonia WebView 开发者工具", "webview", "Window:DevTools"),
            New("tray", "托盘图标", "当前 Avalonia 宿主未实现 ITray", "webview", "-", supported: false),
            New("startup", "开机自启", "当前 Avalonia 宿主未实现 IStartup", "webview", "-", supported: false)
        ]
    };

    private static string Resolve(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static PlatformCapability New(
        string key, string name, string description, string scope, string endpoint, bool supported = true) => new()
        {
            Key = key,
            Name = name,
            Description = description,
            Scope = scope,
            Endpoint = endpoint,
            Supported = supported
        };
}

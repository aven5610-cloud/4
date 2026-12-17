using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Fx3uMonitor.Controls;

/// <summary>
/// 3D 數位孿生分頁控制項：內嵌 WebView2 顯示 http://localhost:18765/ 並提供狀態列與外部瀏覽器開啟按鈕。
/// </summary>
public sealed class DigitalTwin3DControl : UserControl
{
    private const string DefaultTwinUrl = "http://localhost:18765/";

    private readonly string _twinUrl;
    private readonly Button _btnOpenExternal;
    private readonly Button _btnReload;
    private readonly Label _lblServerStatus;
    private readonly Label _lblClientCount;
    private readonly WebView2 _webView;
    private bool _initialized;

    public DigitalTwin3DControl(string twinUrl = DefaultTwinUrl)
    {
        _twinUrl = twinUrl;
        Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(6, 6, 6, 4),
            BackColor = Color.FromArgb(245, 246, 248)
        };

        _btnOpenExternal = new Button
        {
            Text = "在外部瀏覽器開啟",
            Width = 145,
            Height = 28,
            Margin = new Padding(0, 0, 8, 0)
        };
        _btnOpenExternal.Click += (_, _) => OpenInExternalBrowser();

        _btnReload = new Button
        {
            Text = "重新整理畫面",
            Width = 105,
            Height = 28,
            Margin = new Padding(0, 0, 14, 0)
        };
        _btnReload.Click += (_, _) => ReloadWebView();

        _lblServerStatus = new Label
        {
            Text = "WebSocket 伺服器：啟動中",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 6, 16, 0)
        };

        _lblClientCount = new Label
        {
            Text = "連線客戶端：0",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 6, 0, 0)
        };

        toolbar.Controls.AddRange(new Control[]
        {
            _btnOpenExternal,
            _btnReload,
            _lblServerStatus,
            _lblClientCount
        });

        _webView = new WebView2
        {
            Dock = DockStyle.Fill
        };

        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(_webView, 0, 1);
        Controls.Add(layout);

        HandleCreated += async (_, _) => await EnsureWebViewInitializedAsync();
    }

    public void UpdateServerStatus(bool isRunning, int clientCount, string? errorMessage = null)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateServerStatus(isRunning, clientCount, errorMessage));
            return;
        }

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            _lblServerStatus.Text = $"WebSocket 伺服器：錯誤 ({errorMessage})";
            _lblServerStatus.ForeColor = Color.Firebrick;
        }
        else if (isRunning)
        {
            _lblServerStatus.Text = $"WebSocket 伺服器：運行中 ({_twinUrl})";
            _lblServerStatus.ForeColor = Color.ForestGreen;
        }
        else
        {
            _lblServerStatus.Text = "WebSocket 伺服器：已停止";
            _lblServerStatus.ForeColor = Color.DimGray;
        }

        _lblClientCount.Text = $"連線客戶端：{clientCount}";
    }

    private async Task EnsureWebViewInitializedAsync()
    {
        if (_initialized || IsDisposed)
        {
            return;
        }

        _initialized = true;
        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Fx3uMonitor",
                "WebView2");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await _webView.EnsureCoreWebView2Async(env);
            _webView.Source = new Uri(_twinUrl);
        }
        catch (Exception ex)
        {
            UpdateServerStatus(false, 0, $"WebView2 初始化失敗: {ex.Message}");
        }
    }

    private void ReloadWebView()
    {
        if (_webView.CoreWebView2 is not null)
        {
            _webView.Reload();
        }
        else
        {
            _initialized = false;
            _ = EnsureWebViewInitializedAsync();
        }
    }

    private void OpenInExternalBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _twinUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"無法開啟外部瀏覽器：{ex.Message}", "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}

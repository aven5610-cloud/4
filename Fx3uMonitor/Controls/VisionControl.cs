using System.Diagnostics;
using Fx3uMonitor.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Fx3uMonitor.Controls;

/// <summary>
/// 視覺辨識分頁控制項：內嵌 WebView2 載入 Google Teachable Machine 視覺頁面，
/// 並提供 PLC 燈號連動與自動入料槽同步開關。
/// </summary>
public sealed class VisionControl : UserControl
{
    private readonly string _visionUrl;
    private readonly Button _btnOpenExternal;
    private readonly Button _btnReload;
    private readonly CheckBox _chkSyncPlcLamps;
    private readonly CheckBox _chkAutoAddChute;
    private readonly Label _lblVisionStatus;
    private readonly WebView2 _webView;
    private bool _initialized;

    public bool SyncPlcLampsEnabled => _chkSyncPlcLamps.Checked;
    public bool AutoAddToChuteEnabled => _chkAutoAddChute.Checked;

    public VisionControl(string serverPrefix = "http://localhost:18765/")
    {
        string normalized = serverPrefix.EndsWith('/') ? serverPrefix : serverPrefix + "/";
        _visionUrl = $"{normalized}vision.html";
        Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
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
            Text = "重新整理",
            Width = 85,
            Height = 28,
            Margin = new Padding(0, 0, 12, 0)
        };
        _btnReload.Click += (_, _) => ReloadWebView();

        _chkSyncPlcLamps = new CheckBox
        {
            Text = "連動 PLC 燈號 (Yellow→黃燈 / Silver→紅燈)",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 6, 14, 0)
        };

        _chkAutoAddChute = new CheckBox
        {
            Text = "辨識自動加入入料槽",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 6, 14, 0)
        };

        _lblVisionStatus = new Label
        {
            Text = "視覺狀態：NULL｜入料槽：0 件",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 6, 0, 0)
        };

        toolbar.Controls.AddRange(new Control[]
        {
            _btnOpenExternal,
            _btnReload,
            _chkSyncPlcLamps,
            _chkAutoAddChute,
            _lblVisionStatus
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

    public void UpdateVisionStatus(VisionClass visionClass, double confidence, int chuteCount)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateVisionStatus(visionClass, confidence, chuteCount));
            return;
        }

        string clsText = VisionStateManager.FormatClassName(visionClass);
        string lampText = visionClass switch
        {
            VisionClass.Yellow => "黃燈 Y16",
            VisionClass.Silver => "紅燈 Y15",
            _ => "不亮燈"
        };

        _lblVisionStatus.Text = $"視覺：{clsText} ({confidence * 100:0}%) → {lampText}｜入料槽：{chuteCount} 件";
        _lblVisionStatus.ForeColor = visionClass switch
        {
            VisionClass.Yellow => Color.DarkGoldenrod,
            VisionClass.Silver => Color.Firebrick,
            _ => Color.DimGray
        };
    }

    private async Task EnsureWebViewInitializedAsync()
    {
        if (_initialized || IsDisposed)
        {
            return;
        }

        try
        {
            await _webView.EnsureCoreWebView2Async();
            if (_webView.CoreWebView2 is not null)
            {
                _webView.CoreWebView2.PermissionRequested += (_, args) =>
                {
                    if (args.PermissionKind == CoreWebView2PermissionKind.Camera)
                    {
                        args.State = CoreWebView2PermissionState.Allow;
                    }
                };
            }
            _initialized = true;
            _webView.Source = new Uri(_visionUrl);
        }
        catch (Exception ex)
        {
            _lblVisionStatus.Text = $"WebView2 初始化失敗：{ex.Message}";
            _lblVisionStatus.ForeColor = Color.Firebrick;
        }
    }

    private void ReloadWebView()
    {
        if (_initialized && _webView.CoreWebView2 is not null)
        {
            _webView.Reload();
        }
        else
        {
            _ = EnsureWebViewInitializedAsync();
        }
    }

    private void OpenInExternalBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _visionUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _lblVisionStatus.Text = $"無法開啟瀏覽器：{ex.Message}";
            _lblVisionStatus.ForeColor = Color.Firebrick;
        }
    }
}

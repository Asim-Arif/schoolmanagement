using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using SchoolManagement.Core.Services;
using Forms = System.Windows.Forms;

namespace SchoolManagement.Desktop;

public partial class MainWindow : Window
{
    private Forms.NotifyIcon? _trayIcon;
    private bool _isReallyExiting;

    public MainWindow()
    {
        InitializeComponent();
        blazorWebView.Services = App.Services;
        InitializeSystemTray();
    }

    private void InitializeSystemTray()
    {
        Icon appIcon = SystemIcons.Application;
        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icoPath))
        {
            try { appIcon = new Icon(icoPath); } catch { }
        }

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = appIcon,
            Text = "Allied Schools — School Management System",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open School Management", null, (_, _) => RestoreWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit Completely", null, (_, _) => ExitApplication());
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => RestoreWindow();
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
                RestoreWindow();
        };
    }

    private void RestoreWindow()
    {
        Dispatcher.Invoke(() =>
        {
            if (!IsVisible)
                Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Maximized;
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        });
    }

    private void ExitApplication()
    {
        _isReallyExiting = true;
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isReallyExiting)
        {
            // IMPORTANT: Cancel synchronously BEFORE any async DB call,
            // otherwise WPF closes the window and shuts down the app while awaiting!
            e.Cancel = true;
            _ = HandleCloseRequestAsync();
            return;
        }

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        base.OnClosing(e);
    }

    private async Task HandleCloseRequestAsync()
    {
        bool minimizeToTray = true;
        try
        {
            var settingsService = App.Services.GetRequiredService<ISettingsService>();
            var settings = await settingsService.GetSettingsAsync();
            minimizeToTray = settings.MinimizeToTray;
        }
        catch
        {
            minimizeToTray = false;
        }

        if (minimizeToTray)
        {
            Dispatcher.Invoke(() =>
            {
                Hide();
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = true;
                    _trayIcon.ShowBalloonTip(
                        2500,
                        "School Management System",
                        "Minimized to system tray. Click the tray icon to reopen.",
                        Forms.ToolTipIcon.Info);
                }
            });
        }
        else
        {
            ExitApplication();
        }
    }
}

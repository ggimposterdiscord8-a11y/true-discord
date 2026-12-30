using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using TrueDiscord.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using WF = System.Windows.Forms;
namespace TrueDiscord {
  public class MainWindow : Window {
    const string Home = "https://discord.com/app", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    delegate void WinEvent(IntPtr h, uint e, IntPtr w, int o, int c, uint t, uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, WinEvent cb, uint p, uint t, uint f);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    readonly Settings s = Settings.Load();
    readonly WebView2 web = new WebView2();
    readonly DockPanel root = new DockPanel();
    readonly StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    readonly WF.NotifyIcon tray = new WF.NotifyIcon();
    readonly DispatcherTimer timer = new DispatcherTimer();
    readonly Stopwatch focused = new Stopwatch();
    readonly DiagnosticsService diagnostics = new DiagnosticsService();
    WinEvent hook; bool initStarted, mediaUsed, paused;
    public bool Exiting;

    public MainWindow() {
      Title = "True Discord (unofficial)"; Width = 1100; Height = 720;
      Background = new SolidColorBrush(Color.FromRgb(10, 18, 40));
      var icon = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
      tray.Icon = new System.Drawing.Icon(icon.Stream);
      Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
      var menu = new Menu();
      menu.Items.Add(Item("Reload", () => Reload()));
      menu.Items.Add(Item("Discord home", () => web.CoreWebView2?.Navigate(Home)));
      menu.Items.Add(Item("Settings", ShowSettings));
      menu.Items.Add(Item("Diagnostics", Diagnostics));
      DockPanel.SetDock(menu, Dock.Top); DockPanel.SetDock(bar, Dock.Top);
      root.Children.Add(menu); root.Children.Add(bar); root.Children.Add(web); Content = root;
      timer.Tick += (a, b) => { StopClock(); Ask("Refresh is due. Unsent text or a call could be lost.", "Reload now", Reload); };
      Loaded += async (a, b) => await Init();
      Closing += (a, e) => { if (!Exiting && s.CloseToTray) { e.Cancel = true; ToTray(); } else Quit(); };
      StateChanged += (a, b) => { if (WindowState == WindowState.Minimized && s.MinimizeToTray && IsVisible) ToTray(); else Focus_(IsActive); };
    }
    static MenuItem Item(string text, Action act) { var m = new MenuItem { Header = text }; m.Click += (a, b) => act(); return m; }

    public void Start() {
      tray.Text = "True Discord"; tray.Visible = true;
      tray.MouseClick += (a, e) => { if (e.Button == WF.MouseButtons.Left) Restore(); };
      var m = new WF.ContextMenuStrip();
      m.Items.Add("Open True Discord", null, (a, b) => Restore());
      m.Items.Add("Performance Mode (diagnostics)", null, (a, b) => Diagnostics());
      m.Items.Add("Connected Tray Mode", null, (a, b) => SetEco(false));
      m.Items.Add("Eco Suspend Mode", null, (a, b) => SetEco(true));
      m.Items.Add("Pause Automatic Refresh", null, (a, b) => { paused = !paused; ((WF.ToolStripMenuItem)a).Checked = paused; StopClock(); });
      m.Items.Add("Settings", null, (a, b) => { Restore(); ShowSettings(); });
      m.Items.Add("Exit True Discord", null, (a, b) => Quit());
      tray.ContextMenuStrip = m;
      hook = (h, e, w, o, c, t, time) => { GetWindowThreadProcessId(w, out _); GetWindowThreadProcessId(w, out uint pid); Focus_(w == IntPtr.Zero ? false : pid == Process.GetCurrentProcess().Id); };
      // EVENT_SYSTEM_FOREGROUND: event-driven, no polling
      SetWinEventHook(3, 3, IntPtr.Zero, hook, 0, 0, 0);
      if (!s.StartInTray) Show();
      else if (s.Preload) { WindowState = WindowState.Minimized; ShowActivated = false; Show(); }
    }

    async System.Threading.Tasks.Task Init() {
      if (initStarted) return; initStarted = true;
      diagnostics.InitializationStarted();
      try {
        var env = await CoreWebView2Environment.CreateAsync(null, System.IO.Path.Combine(Settings.Dir, "Profile"));
        await web.EnsureCoreWebView2Async(env);
        diagnostics.InitializationCompleted();
      } catch (WebView2RuntimeNotFoundException) {
        diagnostics.InitializationFailed();
        initStarted = false;
        Ask("Microsoft WebView2 Runtime is missing. Install it, then restart.", "Open Microsoft download page", () => Open("https://developer.microsoft.com/microsoft-edge/webview2/"));
        return;
      } catch (Exception ex) { diagnostics.InitializationFailed(); initStarted = false; Ask("WebView2 failed: " + ex.Message, "Retry", async () => await Init()); return; }
      var c = web.CoreWebView2;
      c.PermissionRequested += (a, e) => {
        if (e.PermissionKind != CoreWebView2PermissionKind.Microphone && e.PermissionKind != CoreWebView2PermissionKind.Camera) return;
        bool ok = MessageBox.Show($"Allow {e.PermissionKind} for {e.Uri}?", "True Discord", MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        e.State = ok ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        e.SavesInProfile = false; mediaUsed |= ok;
      };
      c.NavigationStarting += (a, e) => { mediaUsed = false; diagnostics.NavigationStarted(); };
      c.NavigationCompleted += (a, e) => { diagnostics.NavigationCompleted(e.IsSuccess); if (!e.IsSuccess) Ask("Page did not load: " + e.WebErrorStatus, "Retry", Reload); };
      c.ProcessFailed += (a, e) => Ask("A browser process failed.", "Reload", Reload);
      c.NewWindowRequested += (a, e) => {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host != "discord.com") { e.Handled = true; Open(u.AbsoluteUri); }
      };
      c.Navigate(Home);
      if (s.StartInTray && WindowState == WindowState.Minimized) ToTray();
    }
    static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    void Ask(string text, string action, Action act) {
      bar.Children.Clear();
      bar.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, Margin = new Thickness(8) });
      var yes = new Button { Content = action, Margin = new Thickness(4) };
      var no = new Button { Content = "Cancel", Margin = new Thickness(4) };
      yes.Click += (a, b) => { bar.Visibility = Visibility.Collapsed; act(); };
      no.Click += (a, b) => { bar.Visibility = Visibility.Collapsed; focused.Reset(); Focus_(IsActive); };
      bar.Children.Add(yes); bar.Children.Add(no); bar.Visibility = Visibility.Visible;
    }
    void Reload() { bar.Visibility = Visibility.Collapsed; web.CoreWebView2?.Reload(); focused.Reset(); Focus_(IsActive); }
    void StopClock() { timer.Stop(); focused.Stop(); }
    void Focus_(bool active) {
      StopClock();
      if (!active || !IsVisible || WindowState == WindowState.Minimized || paused || !s.AutoRefresh || bar.Visibility == Visibility.Visible) return;
      var left = TimeSpan.FromMinutes(Math.Max(1, s.RefreshMinutes)) - focused.Elapsed;
      timer.Interval = left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(1);
      focused.Start(); timer.Start();
    }

    async void ToTray() {
      StopClock(); Hide();
      var c = web.CoreWebView2;
      if (!s.EcoSuspend || c == null) return;
      if (mediaUsed || c.IsDocumentPlayingAudio) { Notify("Staying connected: a call or audio may be active."); return; }
      web.Visibility = Visibility.Hidden;
      bool ok = await c.TrySuspendAsync();
      if (IsVisible) { c.Resume(); web.Visibility = Visibility.Visible; }
      else Notify(ok ? "Eco Suspend: notifications and calls are paused until you reopen." : "Suspend was refused; still connected.");
    }
    void Notify(string text) => tray.ShowBalloonTip(3000, "True Discord", text, WF.ToolTipIcon.Info);
    public void Restore() {
      bool restoring = !IsVisible || WindowState == WindowState.Minimized || web.CoreWebView2?.IsSuspended == true;
      if (restoring) diagnostics.RestoreStarted();
      Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
      if (web.CoreWebView2?.IsSuspended == true) web.CoreWebView2.Resume();
      web.Visibility = Visibility.Visible; Activate();
      if (restoring) diagnostics.RestoreCompleted();
    }
    void SetEco(bool eco) { s.EcoSuspend = eco; s.Save(); if (!IsVisible) { Restore(); ToTray(); } }
    void Quit() { Exiting = true; tray.Dispose(); web.Dispose(); Application.Current.Shutdown(); }

    void ShowSettings() {
      var p = new StackPanel { Margin = new Thickness(16) };
      void Box(string t, bool v, Action<bool> set) { var b = new CheckBox { Content = t, IsChecked = v, Margin = new Thickness(3) }; b.Click += (a, e) => { set(b.IsChecked == true); s.Save(); }; p.Children.Add(b); }
      void Btn(string t, Action act) { var b = new Button { Content = t, Margin = new Thickness(3) }; b.Click += (a, e) => act(); p.Children.Add(b); }
      using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
        Box("Start with Windows", k?.GetValue("TrueDiscord") != null, on => { using var w = Registry.CurrentUser.CreateSubKey(RunKey); if (on) w.SetValue("TrueDiscord", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\""); else w.DeleteValue("TrueDiscord", false); });
      Box("Start minimized to tray", s.StartInTray, v => s.StartInTray = v);
      Box("Preload Discord when starting in tray", s.Preload, v => s.Preload = v);
      Box("Close to tray", s.CloseToTray, v => s.CloseToTray = v);
      Box("Minimize to tray", s.MinimizeToTray, v => s.MinimizeToTray = v);
      Box("Eco Suspend in tray (off = Connected)", s.EcoSuspend, v => s.EcoSuspend = v);
      Box("Remind me to refresh every 10 focused minutes", s.AutoRefresh, v => s.AutoRefresh = v);
      Btn("Clear browser data…", async () => { if (web.CoreWebView2 != null && MessageBox.Show("Sign out and erase all browser data?", "True Discord", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { await web.CoreWebView2.Profile.ClearBrowsingDataAsync(); Reload(); } });
      p.Children.Add(new TextBlock { Text = "WebView2 " + (web.CoreWebView2?.Environment.BrowserVersionString ?? "not loaded") });
      new Window { Title = "Settings", Content = p, Owner = IsVisible ? this : null, SizeToContent = SizeToContent.WidthAndHeight }.ShowDialog();
      Focus_(IsActive);
    }

    async void Diagnostics() {
      var c = web.CoreWebView2;
      string mode = !IsVisible ? "Tray" : IsActive ? "Active" : "Background";
      var ids = new List<int> { Process.GetCurrentProcess().Id };
      if (c != null) {
        try { ids.AddRange(c.Environment.GetProcessInfos().Select(info => info.ProcessId)); }
        catch (Exception) { /* WebView2 may be shutting down while diagnostics are requested. */ }
      }

      try {
        var snapshot = await diagnostics.CaptureAsync(ids, mode, c?.IsSuspended == true);
        string report = snapshot.ToReport();
        var answer = MessageBox.Show(report + "\nSave this local performance report?", "True Discord Diagnostics", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes) {
          var dialog = new SaveFileDialog {
            Title = "Save True Discord diagnostics",
            Filter = "Text report (*.txt)|*.txt",
            FileName = "TrueDiscord-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
            AddExtension = true,
            DefaultExt = ".txt"
          };
          if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, report, Encoding.UTF8);
        }
      } catch (Exception ex) {
        MessageBox.Show("Diagnostics could not be collected: " + ex.Message, "True Discord Diagnostics", MessageBoxButton.OK, MessageBoxImage.Warning);
      }
    }
  }
}

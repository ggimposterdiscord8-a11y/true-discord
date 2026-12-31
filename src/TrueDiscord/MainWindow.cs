using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using WF = System.Windows.Forms;
namespace TrueDiscord {
  public class MainWindow : Window {
    const string Home = "https://discord.com/app", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    delegate void WinEvent(IntPtr h, uint e, IntPtr w, int o, int c, uint t, uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, WinEvent cb, uint p, uint t, uint f);
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    readonly Settings s = Settings.Load();
    WebView2 web = NewView();
    readonly Monitor monitor;
    Task<CoreWebView2Environment> envTask;
    Window diagnostics;
    HwndSource source;
    readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;
    readonly DockPanel root = new DockPanel();
    readonly StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    readonly WF.NotifyIcon tray = new WF.NotifyIcon();
    readonly DispatcherTimer timer = new DispatcherTimer();
    readonly Stopwatch focused = new Stopwatch();
    WinEvent hook; bool initStarted, mediaUsed, paused;
    public bool Exiting;
    long initMs = -1, navMs = -1, restoreMs = -1;

    public MainWindow() {
      Title = "TRUE DISCORD"; Width = 1100; Height = 720;
      Background = new SolidColorBrush(Color.FromRgb(10, 18, 40));
      var icon = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
      using (icon.Stream) tray.Icon = new System.Drawing.Icon(icon.Stream, WF.SystemInformation.SmallIconSize); // exact tray size, not a rescaled 32 px frame
      Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
      Log.Enabled = s.DiagnosticLogging;
      monitor = new Monitor(Dispatcher, () => web.CoreWebView2, Mode);
      var menu = new Menu();
      menu.Items.Add(Item("Reload", () => Reload()));
      menu.Items.Add(Item("Discord home", () => web.CoreWebView2?.Navigate(Home)));
      menu.Items.Add(Item("Settings", ShowSettings));
      menu.Items.Add(Item("Diagnostics", Diagnostics));
      DockPanel.SetDock(menu, Dock.Top); DockPanel.SetDock(bar, Dock.Top);
      root.Children.Add(menu); root.Children.Add(bar); root.Children.Add(web); Content = root;
      timer.Tick += (a, b) => { StopClock(); Ask("Refresh is due. Unsent text or a call could be lost.", "Reload now", Reload); };
      Loaded += async (a, b) => await Init();
      SourceInitialized += (a, b) => { source = (HwndSource)PresentationSource.FromVisual(this); source.AddHook(Messages); ApplyLogging(); };
      Closing += (a, e) => { if (!Exiting && s.CloseToTray) { e.Cancel = true; ToTray(); } else Quit(); };
      StateChanged += (a, b) => { if (WindowState == WindowState.Minimized && s.MinimizeToTray && IsVisible) ToTray(); else Focus_(IsActive); };
    }
    static WebView2 NewView() => new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(10, 18, 40) }; // no white flash while loading
    string Mode() => (!IsVisible ? "Tray" : WindowState == WindowState.Minimized ? "Minimized" : IsActive || web.IsKeyboardFocusWithin ? "Active" : "Background") +
      (s.EcoSuspend ? ", Eco Suspend" : ", Connected Tray") + (web.CoreWebView2?.IsSuspended == true ? " (suspended)" : "");
    static MenuItem Item(string text, Action act) { var m = new MenuItem { Header = text }; m.Click += (a, b) => act(); return m; }

    public void Start() {
      tray.Text = "TRUE DISCORD"; tray.Visible = true;
      if (!s.StartInTray || s.Preload) Environment_(); // start locating the runtime while the window is being built
      tray.MouseClick += (a, e) => { if (e.Button == WF.MouseButtons.Left) Restore(); };
      var m = new WF.ContextMenuStrip();
      m.Items.Add("Open TRUE DISCORD", null, (a, b) => Restore());
      m.Items.Add("Performance Mode (diagnostics)", null, (a, b) => Diagnostics());
      m.Items.Add("Connected Tray Mode", null, (a, b) => SetEco(false));
      m.Items.Add("Eco Suspend Mode", null, (a, b) => SetEco(true));
      m.Items.Add("Pause Automatic Refresh", null, (a, b) => { paused = !paused; ((WF.ToolStripMenuItem)a).Checked = paused; StopClock(); });
      m.Items.Add("Mark stutter now (diagnostic log)", null, (a, b) => Mark());
      m.Items.Add("Settings", null, (a, b) => { Restore(); ShowSettings(); });
      m.Items.Add("Exit TRUE DISCORD", null, (a, b) => Quit());
      tray.ContextMenuStrip = m;
      hook = (h, e, w, o, c, t, time) => { uint pid = 0; if (w != IntPtr.Zero) GetWindowThreadProcessId(w, out pid); Focus_(pid == ownPid); };
      // EVENT_SYSTEM_FOREGROUND: event-driven, no polling
      SetWinEventHook(3, 3, IntPtr.Zero, hook, 0, 0, 0);
      if (!s.StartInTray) Show();
      else if (s.Preload) { WindowState = WindowState.Minimized; ShowActivated = false; Show(); }
    }

    Task<CoreWebView2Environment> Environment_() {
      if (envTask == null || envTask.IsFaulted) envTask = CoreWebView2Environment.CreateAsync(null, System.IO.Path.Combine(Settings.Dir, "Profile"));
      return envTask;
    }

    async Task Init() {
      if (initStarted) return; initStarted = true;
      var sw = Stopwatch.StartNew();
      var view = web;
      try { await view.EnsureCoreWebView2Async(await Environment_()); }
      catch (WebView2RuntimeNotFoundException) {
        initStarted = false; envTask = null;
        Ask("Microsoft WebView2 Runtime is missing. Install it, then restart.", "Open Microsoft download page", () => Open("https://developer.microsoft.com/microsoft-edge/webview2/"));
        return;
      } catch (Exception ex) { initStarted = false; envTask = null; Log.Write("ERROR", "WebView2 init: " + ex.Message); Ask("WebView2 failed: " + ex.Message, "Retry", async () => await Init()); return; }
      var c = view.CoreWebView2;
      initMs = sw.ElapsedMilliseconds;
      Log.Write("TIMING", $"WebView2 initialization {initMs} ms, runtime {c.Environment.BrowserVersionString}");
      c.PermissionRequested += (a, e) => {
        if (e.PermissionKind != CoreWebView2PermissionKind.Microphone && e.PermissionKind != CoreWebView2PermissionKind.Camera) return;
        // Ask outside the WebView2 event handler: a modal box inside it can freeze or deadlock the view.
        var deferral = e.GetDeferral();
        Dispatcher.BeginInvoke(new Action(() => {
          try {
            bool ok = MessageBox.Show($"Allow {e.PermissionKind} for {e.Uri}?", "TRUE DISCORD", MessageBoxButton.YesNo) == MessageBoxResult.Yes;
            e.State = ok ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false; mediaUsed |= ok;
          } finally { deferral.Complete(); }
        }));
      };
      ulong navId = 0; var nav = new Stopwatch(); int redirects = 0;
      c.NavigationStarting += (a, e) => {
        mediaUsed = false;
        if (e.IsRedirected && e.NavigationId == navId) redirects++; else { navId = e.NavigationId; redirects = 0; nav.Restart(); }
      };
      c.NavigationCompleted += (a, e) => {
        if (e.NavigationId == navId) { navMs = nav.ElapsedMilliseconds; Log.Write("TIMING", $"navigation {navMs} ms, redirects {redirects}, result {(e.IsSuccess ? "ok" : e.WebErrorStatus.ToString())}"); }
        // A navigation replaced by another one reports OperationCanceled; that is not a failure.
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Ask("Page did not load: " + e.WebErrorStatus, "Retry", Reload);
      };
      c.ProcessFailed += (a, e) => {
        Log.Write("PROCESS", $"{e.ProcessFailedKind}, reason {e.Reason}, exit code {e.ExitCode}");
        // WebView2 restarts GPU and utility processes itself, and an unresponsive page often recovers: log, don't interrupt.
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
          Dispatcher.BeginInvoke(new Action(() => Ask("The browser process stopped.", "Restart browser", Recreate)));
        else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
          Ask("The page process stopped.", "Reload", Reload);
      };
      c.NewWindowRequested += (a, e) => {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host != "discord.com") { e.Handled = true; Open(u.AbsoluteUri); }
      };
      c.Navigate(Home);
      if (s.StartInTray && WindowState == WindowState.Minimized) ToTray();
    }

    // Only after the whole browser process has died: the old control cannot be reused.
    async void Recreate() {
      root.Children.Remove(web); web.Dispose();
      web = NewView(); envTask = null; initStarted = false;
      root.Children.Add(web);
      await Init();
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
      try {
        if (mediaUsed || c.IsDocumentPlayingAudio) { Notify("Staying connected: a call or audio may be active."); return; }
        web.Visibility = Visibility.Hidden;
        bool ok = await c.TrySuspendAsync();
        if (IsVisible) { c.Resume(); web.Visibility = Visibility.Visible; }
        else Notify(ok ? "Eco Suspend: notifications and calls are paused until you reopen." : "Suspend was refused; still connected.");
      } catch (Exception ex) { Log.Write("ERROR", "suspend: " + ex.Message); } // an unhandled error here would close the app
    }
    void Notify(string text) => tray.ShowBalloonTip(3000, "TRUE DISCORD", text, WF.ToolTipIcon.Info);
    public void Restore() {
      var sw = Stopwatch.StartNew(); bool was = !IsVisible || WindowState == WindowState.Minimized;
      Show();
      if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this); // keeps a maximized window maximized
      web.Visibility = Visibility.Visible;
      if (web.CoreWebView2?.IsSuspended == true) web.CoreWebView2.Resume();
      Activate();
      if (was) Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => { restoreMs = sw.ElapsedMilliseconds; Log.Write("TIMING", $"window restore {restoreMs} ms"); }));
    }
    void SetEco(bool eco) { s.EcoSuspend = eco; s.Save(); if (!IsVisible) { Restore(); ToTray(); } }
    void Quit() { Exiting = true; monitor.Dispose(); if (source != null) UnregisterHotKey(source.Handle, 1); tray.Dispose(); web.Dispose(); Application.Current.Shutdown(); }

    void ApplyLogging() {
      Log.Enabled = s.DiagnosticLogging;
      if (source != null) {
        UnregisterHotKey(source.Handle, 1);
        // Ctrl+Alt+F12 marks a stutter. Registered only while logging is on.
        if (Log.Enabled && !RegisterHotKey(source.Handle, 1, 0x4003, 0x7B)) Log.Write("ERROR", "Ctrl+Alt+F12 is already taken; use the tray menu");
      }
      if (Log.Enabled) Log.Write("START", SystemInfo());
      monitor.Configure(diagnostics != null);
    }
    IntPtr Messages(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) {
      if (msg == 0x312 && w.ToInt32() == 1) { Mark(); handled = true; }
      return IntPtr.Zero;
    }

    void Mark() {
      if (!Log.Enabled) { Notify("Turn on Diagnostic logging in Settings first."); return; }
      monitor.MarkStutter();
    }

    static string SystemInfo() {
      string gpu = "";
      try {
        using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var n in cls.GetSubKeyNames()) {
          if (n.Length != 4) continue;
          using var k = cls.OpenSubKey(n);
          if (k?.GetValue("DriverDesc") is string d) gpu += $"{d}, driver {k.GetValue("DriverVersion")} ({k.GetValue("DriverDate")}); ";
        }
      } catch (Exception) { gpu = "unknown"; }
      return $"{Environment.OSVersion.VersionString}, {Environment.ProcessorCount} logical CPUs, WPF render tier {RenderCapability.Tier >> 16}, " +
        $"power {WF.SystemInformation.PowerStatus.PowerLineStatus}, GPU: {gpu}";
    }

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
      Box("Diagnostic logging (Ctrl+Alt+F12 marks a stutter)", s.DiagnosticLogging, v => { s.DiagnosticLogging = v; ApplyLogging(); });
      Btn("Export diagnostic log…", ExportLog);
      Btn("Clear browser data…", async () => { if (web.CoreWebView2 != null && MessageBox.Show("Sign out and erase all browser data?", "TRUE DISCORD", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { await web.CoreWebView2.Profile.ClearBrowsingDataAsync(); Reload(); } });
      p.Children.Add(new TextBlock { Text = "WebView2 " + (web.CoreWebView2?.Environment.BrowserVersionString ?? "not loaded") });
      new Window { Title = "Settings", Content = p, Owner = IsVisible ? this : null, SizeToContent = SizeToContent.WidthAndHeight }.ShowDialog();
      Focus_(IsActive);
    }

    void ExportLog() {
      var d = new SaveFileDialog { FileName = $"TrueDiscord-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.log", Filter = "Log files|*.log" };
      if (d.ShowDialog() != true) return;
      try { Log.Export(d.FileName); } catch (Exception ex) { MessageBox.Show("Export failed: " + ex.Message, "TRUE DISCORD"); }
    }

    // Not modal, so Discord can be scrolled and typed in while the numbers update.
    void Diagnostics() {
      if (diagnostics != null) { diagnostics.Activate(); return; }
      var timings = new TextBlock();
      var live = new TextBlock { Text = "Measuring…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
      var p = new StackPanel { Margin = new Thickness(12) };
      p.Children.Add(timings); p.Children.Add(live);
      void Btn(string t, Action act) { var b = new Button { Content = t, Margin = new Thickness(0, 2, 0, 2) }; b.Click += (a, e) => act(); p.Children.Add(b); }
      Btn("Mark stutter now", Mark);
      Btn("Export diagnostic log…", ExportLog);
      Btn("GPU report (edge://gpu)…", GpuReport);
      void Show_(string text) {
        string Ms(long v) => v < 0 ? "not measured yet" : v + " ms";
        timings.Text = $"WebView2 initialization: {Ms(initMs)}\nPage navigation: {Ms(navMs)}\nWindow restore: {Ms(restoreMs)}\nLogging: {(Log.Enabled ? "on" : "off (enable in Settings)")}";
        live.Text = text;
      }
      Show_("Measuring…");
      monitor.Sampled += Show_;
      diagnostics = new Window { Title = "TRUE DISCORD diagnostics", Content = p, Icon = Icon, Width = 430, SizeToContent = SizeToContent.Height, Topmost = true };
      diagnostics.Closed += (a, b) => { monitor.Sampled -= Show_; diagnostics = null; if (!Exiting) monitor.Configure(false); };
      diagnostics.Show();
      monitor.Configure(true);
    }

    // A temporary second view on the same browser and GPU process, so Discord is not navigated away.
    async void GpuReport() {
      var view = new WebView2();
      var w = new Window { Title = "GPU report", Content = view, Icon = Icon, Width = 900, Height = 650 };
      w.Closed += (a, b) => view.Dispose();
      w.Show();
      try { await view.EnsureCoreWebView2Async(await Environment_()); view.CoreWebView2.Navigate("edge://gpu"); }
      catch (Exception ex) { Log.Write("ERROR", "GPU report: " + ex.Message); w.Close(); }
    }
  }
}

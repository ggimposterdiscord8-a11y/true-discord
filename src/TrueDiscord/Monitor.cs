using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
namespace TrueDiscord {
  // Samples only while the diagnostics panel is open or logging is on. All numbers, no page content.
  public class Monitor : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct MemStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, Extended; }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);

    readonly Func<CoreWebView2> core;
    readonly Func<string> state;
    readonly Dispatcher ui;
    readonly DispatcherTimer timer;
    Dictionary<int, double> lastCpu = new Dictionary<int, double>();
    Dictionary<string, CounterSample> lastGpu = new Dictionary<string, CounterSample>();
    readonly Stopwatch since = Stopwatch.StartNew(), clock = Stopwatch.StartNew();
    PerformanceCounter paging, speed;
    bool countersTried, busy, panel;
    CoreWebView2 devtools;
    double lastTask = -1, lastScript = -1, lastLayout = -1, lastRender;
    Timer probe;
    long pingAt, lastTick, lastSnapshot = -60000;
    public event Action<string> Sampled;

    public Monitor(Dispatcher ui, Func<CoreWebView2> core, Func<string> state) {
      this.ui = ui; this.core = core; this.state = state;
      timer = new DispatcherTimer(DispatcherPriority.Background, ui);
      timer.Tick += async (a, b) => await Sample();
      timer.Stop();
    }

    public void Configure(bool panelOpen) {
      panel = panelOpen;
      timer.Interval = TimeSpan.FromSeconds(panel ? 2 : 5);
      if (panel || Log.Enabled) timer.Start(); else { timer.Stop(); StopCounters(); }
      if (Log.Enabled && probe == null) { lastTick = 0; Interlocked.Exchange(ref pingAt, 0); probe = new Timer(Probe, null, 500, 500); }
      else if (!Log.Enabled && probe != null) { probe.Dispose(); probe = null; }
    }

    async void StopCounters() {
      var c = devtools; devtools = null;
      try { if (c != null) await c.CallDevToolsProtocolMethodAsync("Performance.disable", "{}"); }
      catch (Exception) { } // the view may already be gone or suspended
    }

    // Separates native stalls from web stalls: how late does the WPF thread answer, and how late does Windows run us?
    void Probe(object _) {
      long now = clock.ElapsedMilliseconds, gap = lastTick == 0 ? 0 : now - lastTick; lastTick = now;
      if (gap > 1500) Log.Write("STALL", $"process timer late by {gap - 500} ms (CPU contention, paging or sleep)");
      if (Interlocked.CompareExchange(ref pingAt, now + 1, 0) != 0) return;
      ui.BeginInvoke(DispatcherPriority.Input, new Action(() => {
        long wait = clock.ElapsedMilliseconds - (Interlocked.Exchange(ref pingAt, 0) - 1);
        if (wait > 200) { Log.Write("STALL", $"WPF UI thread answered after {wait} ms"); Snapshot(); }
      }));
    }

    public void MarkStutter() {
      Log.Write("STUTTER", "marked by user");
      lastSnapshot = -60000;
      Snapshot();
      var ignored = Sample();
    }

    // Which processes are using the CPU right now? Names only, at most once per 30 s.
    void Snapshot() {
      if (!Log.Enabled || clock.ElapsedMilliseconds - lastSnapshot < 30000) return;
      lastSnapshot = clock.ElapsedMilliseconds;
      Task.Run(async () => {
        Dictionary<int, string> names = new Dictionary<int, string>();
        Dictionary<int, double> Read() {
          var d = new Dictionary<int, double>();
          foreach (var p in Process.GetProcesses()) using (p)
            try { if (p.Id == 0) continue; d[p.Id] = p.TotalProcessorTime.TotalMilliseconds; names[p.Id] = p.ProcessName; }
            catch (Exception) { } // protected and exited processes are skipped
          return d;
        }
        var a = Read(); var sw = Stopwatch.StartNew(); await Task.Delay(1000); var b = Read();
        var top = b.Where(p => a.ContainsKey(p.Key))
          .Select(p => new { Name = names[p.Key], Cpu = Metrics.CpuPercent(p.Value - a[p.Key], sw.Elapsed.TotalMilliseconds, Environment.ProcessorCount) })
          .OrderByDescending(p => p.Cpu).Take(5);
        Log.Write("TOPCPU", string.Join(", ", top.Select(p => $"{p.Name} {p.Cpu:F0}%")));
      });
    }

    async Task Sample() {
      if (busy) return; busy = true;
      try {
        var c = core();
        var pids = new List<int>();
        if (c != null) foreach (var i in c.Environment.GetProcessInfos()) pids.Add(i.ProcessId);
        string mode = state();
        string renderer = await Renderer(c);
        string system = await Task.Run(() => System_(pids));
        var text = $"Mode: {mode}\n{system}\n{renderer}";
        Log.Write("SAMPLE", text.Replace("\n", " | "));
        Sampled?.Invoke(text);
      }
      catch (Exception ex) { Log.Write("ERROR", "sampling: " + ex.Message); }
      finally { busy = false; }
    }

    // DevTools "Performance" counters: timings and heap size only. No script runs in the page.
    async Task<string> Renderer(CoreWebView2 c) {
      if (c == null) return "Renderer: not loaded";
      if (c.IsSuspended) return "Renderer: suspended";
      try {
        async Task<string> Read() {
          if (devtools != c) { await c.CallDevToolsProtocolMethodAsync("Performance.enable", "{}"); devtools = c; lastTask = -1; }
          return await c.CallDevToolsProtocolMethodAsync("Performance.getMetrics", "{}");
        }
        var call = Read();
        if (await Task.WhenAny(call, Task.Delay(2000)) != call) { Snapshot(); return "Renderer: no answer within 2 s (page main thread blocked)"; }
        string json = await call;
        double Get(string n) {
          var m = Regex.Match(json, "\"name\":\"" + n + "\",\"value\":([0-9.eE+-]+)");
          return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        }
        double task = Get("TaskDuration"), script = Get("ScriptDuration"), layout = Get("LayoutDuration"), now = clock.Elapsed.TotalSeconds, span = now - lastRender;
        string result = lastTask < 0 || task < lastTask || span <= 0 ? "Renderer main thread: measuring…" :
          $"Renderer main thread busy: {(task - lastTask) / span * 100:F0}% (script {(script - lastScript) / span * 100:F0}%, layout {(layout - lastLayout) / span * 100:F0}%)";
        lastTask = task; lastScript = script; lastLayout = layout; lastRender = now;
        return result + $"\nPage JS heap: {Get("JSHeapUsedSize") / 1048576:F0} MB";
      } catch (Exception ex) { return "Renderer counters unavailable: " + ex.GetType().Name; }
    }

    string System_(List<int> webPids) {
      var cpu = new Dictionary<int, double>();
      long nativeMem = 0, webMem = 0; int self;
      using (var me = Process.GetCurrentProcess()) { self = me.Id; nativeMem = me.PrivateMemorySize64; cpu[self] = me.TotalProcessorTime.TotalMilliseconds; }
      foreach (var id in webPids)
        try { using var p = Process.GetProcessById(id); webMem += p.PrivateMemorySize64; cpu[id] = p.TotalProcessorTime.TotalMilliseconds; }
        catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
      double elapsed = since.Elapsed.TotalMilliseconds; since.Restart();
      var mine = new Dictionary<int, double>(); if (cpu.ContainsKey(self)) mine[self] = cpu[self];
      var web = cpu.Where(p => p.Key != self).ToDictionary(p => p.Key, p => p.Value);
      int cores = Environment.ProcessorCount;
      bool first = lastCpu.Count == 0;
      string cpuLine = first ? "CPU: measuring…" :
        $"CPU app: {Metrics.CpuPercent(Metrics.CpuDeltaMs(lastCpu, mine), elapsed, cores):F1}%, WebView2: {Metrics.CpuPercent(Metrics.CpuDeltaMs(lastCpu, web), elapsed, cores):F1}%";
      lastCpu = cpu;
      var m = new MemStatus(); m.Length = (uint)Marshal.SizeOf(typeof(MemStatus)); GlobalMemoryStatusEx(ref m);
      if (!countersTried) {
        countersTried = true;
        paging = Counter("Memory", "Pages Input/sec", "");
        speed = Counter("Processor Information", "% Processor Performance", "_Total");
      }
      return $"{cpuLine}\nPrivate memory app: {nativeMem >> 20} MB, WebView2 ({webPids.Count} processes): {webMem >> 20} MB\n" +
        $"Windows memory in use: {m.Load}%, free: {m.AvailPhys >> 20} MB, pages read from disk/s: {Next(paging)}\n" +
        $"CPU clock vs. nominal: {Next(speed)}%\n{GpuLine(new HashSet<int>(webPids) { self })}";
    }

    static PerformanceCounter Counter(string category, string name, string instance) {
      try { var c = new PerformanceCounter(category, name, instance, true); c.NextValue(); return c; }
      catch (Exception) { return null; }
    }
    static string Next(PerformanceCounter c) {
      try { return c == null ? "n/a" : c.NextValue().ToString("F0"); } catch (Exception) { return "n/a"; }
    }

    string GpuLine(HashSet<int> ours) {
      try {
        var data = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Utilization Percentage"];
        var next = new Dictionary<string, CounterSample>();
        var app = new Dictionary<string, float>(); var all = new Dictionary<string, float>();
        foreach (InstanceData d in data.Values) {
          if (!Metrics.ParseGpuInstance(d.InstanceName, out int pid, out string engine)) continue;
          next[d.InstanceName] = d.Sample;
          if (!lastGpu.TryGetValue(d.InstanceName, out var old)) continue;
          float v = CounterSample.Calculate(old, d.Sample);
          all.TryGetValue(engine, out float t); all[engine] = t + v;
          if (ours.Contains(pid)) { app.TryGetValue(engine, out float a); app[engine] = a + v; }
        }
        bool first = lastGpu.Count == 0; lastGpu = next;
        if (first) return "GPU: measuring…";
        string F(Dictionary<string, float> x, string k) { x.TryGetValue(k, out float v); return Math.Min(100, v).ToString("F0") + "%"; }
        return $"GPU 3D app: {F(app, "3d")}, all: {F(all, "3d")}; video decode app: {F(app, "videodecode")}";
      } catch (Exception) { return "GPU: counters unavailable"; }
    }

    public void Dispose() { timer.Stop(); probe?.Dispose(); probe = null; paging?.Dispose(); speed?.Dispose(); }
  }
}

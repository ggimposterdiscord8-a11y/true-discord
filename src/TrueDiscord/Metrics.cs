using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace TrueDiscord {
  // Pure calculations, kept free of WPF and WebView2 so they can be tested.
  public static class Metrics {
    public static double CpuPercent(double cpuMs, double elapsedMs, int cores) =>
      elapsedMs <= 0 || cores <= 0 ? 0 : Math.Max(0, Math.Min(100, cpuMs / elapsedMs / cores * 100));

    // Per-PID deltas: a process that starts or exits between samples cannot skew the total.
    public static double CpuDeltaMs(IDictionary<int, double> before, IDictionary<int, double> after) {
      double t = 0;
      foreach (var p in after) if (before.TryGetValue(p.Key, out var b)) t += Math.Max(0, p.Value - b);
      return t;
    }

    static readonly Regex Gpu = new Regex(@"^pid_(\d+)_.*_engtype_(.*)$", RegexOptions.Compiled);
    public static bool ParseGpuInstance(string name, out int pid, out string engine) {
      var m = Gpu.Match(name ?? ""); pid = 0; engine = "";
      if (!m.Success || !int.TryParse(m.Groups[1].Value, out pid)) return false;
      engine = m.Groups[2].Value.ToLowerInvariant(); return true;
    }

    // Keeps user names, URLs (channel IDs) and e-mail addresses out of the log.
    public static string Redact(string text, string userProfile) {
      if (string.IsNullOrEmpty(text)) return "";
      if (!string.IsNullOrEmpty(userProfile)) text = Regex.Replace(text, Regex.Escape(userProfile), "%USERPROFILE%", RegexOptions.IgnoreCase);
      text = Regex.Replace(text, @"\b(https?|wss?)://\S+", "<url>", RegexOptions.IgnoreCase);
      text = Regex.Replace(text, @"[^\s@]+@[^\s@]+\.[^\s@]+", "<email>");
      return text.Replace("\r", " ").Replace("\n", " ");
    }
  }
}

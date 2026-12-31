using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TrueDiscord;

// Dependency-free test runner: exit code 1 if anything fails.
static class Tests {
  static int failed, count;
  static void Check(string name, bool ok) { count++; if (!ok) failed++; Console.WriteLine((ok ? "PASS " : "FAIL ") + name); }

  static int Main() {
    var tmp = Path.Combine(Path.GetTempPath(), "td-tests-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    try {
      Check("CPU percent over 4 logical CPUs", Math.Abs(Metrics.CpuPercent(1000, 1000, 4) - 25) < 0.001);
      Check("CPU percent with no elapsed time", Metrics.CpuPercent(5, 0, 4) == 0);
      var a = new Dictionary<int, double> { { 1, 100 }, { 2, 500 } };
      var b = new Dictionary<int, double> { { 1, 150 }, { 3, 900 } };
      Check("exited and new processes are ignored", Metrics.CpuDeltaMs(a, b) == 50);
      Check("GPU instance parsed", Metrics.ParseGpuInstance("pid_42_luid_0x0_0x1_phys_0_eng_0_engtype_3D", out int pid, out string eng) && pid == 42 && eng == "3d");
      Check("other counter instance rejected", !Metrics.ParseGpuInstance("_Total", out _, out _));
      var r = Metrics.Redact("C:\\Users\\Ann\\x https://discord.com/channels/1/2 a@b.com\nnext", "C:\\Users\\Ann");
      Check("log redaction", r == "%USERPROFILE%\\x <url> <email> next");

      Log.Folder = tmp; Log.Enabled = false; Log.Write("X", "off");
      Check("nothing written while logging is off", !File.Exists(Log.Current));
      Log.Enabled = true; Log.MaxBytes = 100;
      for (int i = 0; i < 5; i++) Log.Write("X", "line" + i + new string('.', 80));
      Check("log rotates", File.Exists(Log.Current + ".old") && new FileInfo(Log.Current).Length < 300);
      var export = Path.Combine(tmp, "export.log"); Log.Export(export);
      Check("export holds old then current", File.ReadAllText(export).IndexOf("line3") < File.ReadAllText(export).IndexOf("line4"));

      var path = Path.Combine(tmp, "settings.xml");
      File.WriteAllText(path, "<?xml version=\"1.0\"?><Settings><EcoSuspend>true</EcoSuspend><RefreshMinutes>7</RefreshMinutes></Settings>");
      var s = Settings.Load(path);
      Check("old settings file still loads", s.EcoSuspend && s.RefreshMinutes == 7 && s.CloseToTray && !s.DiagnosticLogging);
      s.DiagnosticLogging = true; s.Save(path);
      Check("settings round trip", Settings.Load(path).DiagnosticLogging);

      var ico = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico"));
      int n = BitConverter.ToUInt16(ico, 4);
      var sizes = Enumerable.Range(0, n).Select(i => ico[6 + 16 * i] == 0 ? 256 : ico[6 + 16 * i]).OrderBy(x => x);
      Check("icon has all seven sizes", sizes.SequenceEqual(new[] { 16, 24, 32, 48, 64, 128, 256 }));
    } finally { Directory.Delete(tmp, true); }
    Console.WriteLine($"{count - failed}/{count} passed");
    return failed == 0 ? 0 : 1;
  }
}

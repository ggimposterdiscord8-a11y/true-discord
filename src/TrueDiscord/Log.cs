using System;
using System.IO;
namespace TrueDiscord {
  // Optional local diagnostic log. Nothing is written unless Enabled; nothing is ever uploaded.
  public static class Log {
    public static bool Enabled;
    public static string Folder = Settings.Dir;
    public static long MaxBytes = 2 * 1024 * 1024;
    static readonly object gate = new object();
    public static string Current => Path.Combine(Folder, "diagnostics.log");
    static string Old => Current + ".old";

    public static void Write(string kind, string message) {
      if (!Enabled) return;
      var line = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz") + " " + kind + " " +
        Metrics.Redact(message, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) + Environment.NewLine;
      try {
        lock (gate) {
          Directory.CreateDirectory(Folder);
          var f = new FileInfo(Current);
          if (f.Exists && f.Length > MaxBytes) { File.Delete(Old); File.Move(Current, Old); }
          File.AppendAllText(Current, line);
        }
      } catch (IOException) { } catch (UnauthorizedAccessException) { } // logging must never break the app
    }

    public static void Export(string target) {
      lock (gate) {
        using var w = File.Create(target);
        foreach (var src in new[] { Old, Current })
          if (File.Exists(src)) { using var r = File.OpenRead(src); r.CopyTo(w); }
      }
    }
  }
}

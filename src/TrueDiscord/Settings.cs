using System;
using System.IO;
using System.Xml.Serialization;
namespace TrueDiscord {
  public class Settings {
    public bool CloseToTray = true, MinimizeToTray, StartInTray, Preload, EcoSuspend, AutoRefresh = true, DiagnosticLogging;
    public int RefreshMinutes = 10;
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrueDiscord");
    static string File_ => Path.Combine(Dir, "settings.xml");
    public static Settings Load(string path = null) {
      try { using var r = File.OpenRead(path ?? File_); return (Settings)new XmlSerializer(typeof(Settings)).Deserialize(r); }
      catch (Exception) { return new Settings(); }
    }
    public void Save(string path = null) { path ??= File_; Directory.CreateDirectory(Path.GetDirectoryName(path)); using var w = File.Create(path); new XmlSerializer(typeof(Settings)).Serialize(w, this); }
  }
}

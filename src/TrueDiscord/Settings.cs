using System;
using System.IO;
using System.Xml.Serialization;
namespace TrueDiscord {
  public class Settings {
    public bool CloseToTray = true, MinimizeToTray, StartInTray, Preload, EcoSuspend, AutoRefresh = true;
    public int RefreshMinutes = 10;
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrueDiscord");
    static string File_ => Path.Combine(Dir, "settings.xml");
    public static Settings Load() {
      try { using var r = File.OpenRead(File_); return (Settings)new XmlSerializer(typeof(Settings)).Deserialize(r); }
      catch (Exception) { return new Settings(); }
    }
    public void Save() { Directory.CreateDirectory(Dir); using var w = File.Create(File_); new XmlSerializer(typeof(Settings)).Serialize(w, this); }
  }
}

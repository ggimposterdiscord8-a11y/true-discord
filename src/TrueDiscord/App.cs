using System;
using System.Threading;
using System.Windows;
namespace TrueDiscord {
  public static class Program {
    [STAThread] public static void Main() {
      using var mutex = new Mutex(true, "Local\\TrueDiscord", out bool first);
      using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\TrueDiscord.Show");
      if (!first) { show.Set(); return; }
      var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
      var win = new MainWindow();
      ThreadPool.RegisterWaitForSingleObject(show, (s, t) => app.Dispatcher.BeginInvoke(new Action(win.Restore)), null, -1, false);
      // Record crashes in the diagnostic log (when enabled); Windows still handles them as before.
      AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("CRASH", e.ExceptionObject.ToString());
      app.DispatcherUnhandledException += (s, e) => Log.Write("CRASH", e.Exception.ToString());
      app.SessionEnding += (s, e) => win.Exiting = true;
      app.Startup += (s, e) => win.Start();
      app.Run();
    }
  }
}

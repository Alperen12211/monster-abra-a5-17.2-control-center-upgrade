using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace MonsterFan
{
    public partial class App : Application
    {
        private Mutex _single;
        private EventWaitHandle _showSignal;

        protected override void OnStartup(StartupEventArgs e)
        {
            _single = new Mutex(true, "MonsterFan.Single", out bool first);
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "MonsterFan.Show");
            if (!first)
            {
                // Zaten açık: mevcut pencereyi öne getir.
                _showSignal.Set();
                Shutdown();
                return;
            }

            base.OnStartup(e);
            bool tray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
            var win = new MainWindow();
            if (!tray) win.ShowFromTray();

            var listener = new Thread(() =>
            {
                while (_showSignal.WaitOne())
                    Dispatcher.Invoke(win.ShowFromTray);
            }) { IsBackground = true };
            listener.Start();
        }
    }
}

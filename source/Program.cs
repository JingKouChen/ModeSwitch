using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("模式切换")]
[assembly: System.Reflection.AssemblyProduct("ModeSwitch")]
[assembly: System.Reflection.AssemblyVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.0.0")]

namespace ModeSwitch
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool background = args.Contains("--startup");
            bool first;
            using (var gate = new Mutex(true, @"Local\ModeSwitch.Application.5368D9B5", out first))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ModeSwitch.Open.5368D9B5"))
            {
                if (!first)
                {
                    if (!background) activate.Set();
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var window = new MainWindow(background);
                var handle = window.Handle;
                var listener = ThreadPool.RegisterWaitForSingleObject(activate, delegate {
                    try { window.BeginInvoke(new Action(window.OpenWindow)); }
                    catch (InvalidOperationException) { }
                }, null, Timeout.Infinite, false);
                try { Application.Run(window); }
                finally
                {
                    listener.Unregister(null);
                    window.Dispose();
                    gate.ReleaseMutex();
                }
            }
        }
    }
}

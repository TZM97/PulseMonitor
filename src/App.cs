using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;

namespace PulseMonitor
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            Run();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run()
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var main = new MainWindow();
            app.Run(main.Window);
        }

        private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            try
            {
                var name = new AssemblyName(args.Name).Name;
                if (name == "Microsoft.Diagnostics.Tracing.TraceEvent")
                {
                    var assembly = Assembly.GetExecutingAssembly();
                    using (var stream = assembly.GetManifestResourceStream("PulseMonitor.TraceEvent.dll"))
                    {
                        if (stream == null) return null;
                        using (var ms = new MemoryStream())
                        {
                            stream.CopyTo(ms);
                            return Assembly.Load(ms.ToArray());
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                string text = e.ExceptionObject == null ? "未知错误" : e.ExceptionObject.ToString();
                string path = Path.Combine(Path.GetTempPath(), "PulseMonitor-error.log");
                File.WriteAllText(path, DateTime.Now.ToString() + Environment.NewLine + text);
                MessageBox.Show("Pulse 遇到错误，详细信息已写入：" + Environment.NewLine + path,
                    "Pulse 性能监视器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }
    }
}

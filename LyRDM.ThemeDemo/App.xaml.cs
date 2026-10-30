using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace LyRDM.ThemeDemo
{
    public partial class App : Application
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        protected override void OnStartup(StartupEventArgs e)
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
            base.OnStartup(e);
        }
    }
}

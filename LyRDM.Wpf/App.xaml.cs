using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace LyRDM.Wpf
{
    public partial class App : Application
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        protected override void OnStartup(StartupEventArgs e)
        {
            // 部分环境（.NET Framework 4.7.2 + 多屏）仅靠 manifest 声明 PerMonitorV2 不生效，
            // 这里在任何窗口创建之前再强制设置一次；若已由 manifest 生效则该调用返回失败，无副作用。
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
            base.OnStartup(e);
        }
    }
}

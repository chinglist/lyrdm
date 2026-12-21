using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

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

            CheckCredSspPolicy();
        }

        /// <summary>
        /// 启动时检查 CredSSP 加密 Oracle 修正策略。只读检查，值不为 2 时询问用户是否设置。
        /// 用户同意后按需提权（runas）写入，不修改 manifest、不需要程序以管理员身份运行。
        /// </summary>
        private static void CheckCredSspPolicy()
        {
            const string subKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\CredSSP\Parameters";
            const string valueName = "AllowEncryptionOracle";
            const int expected = 2;

            object value;
            try
            {
                var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var key = baseKey.OpenSubKey(subKey))
                {
                    value = key?.GetValue(valueName);
                }
            }
            catch
            {
                // 读取失败（如权限不足）时跳过检查，不打扰用户
                return;
            }

            if (value is int intValue && intValue == expected)
                return;

            var current = value == null ? "未设置" : value.ToString();
            var message =
                $"检测到本机的 CredSSP 加密 Oracle 修正策略当前为：{current}（推荐值为 2）。\n\n" +
                "连接某些远程桌面时可能报错「发生身份验证错误。要求的函数不受支持」，并可能导致程序异常退出。\n\n" +
                "是否现在自动设置为 2？\n" +
                "设置时会弹出 Windows 权限确认窗口（需要管理员权限）。\n\n" +
                "注意：此设置会降低系统安全性，请确认后自行决定是否开启。\n" +
                "设置完成后建议重启程序。";

            var result = MessageBox.Show(message, "远程桌面兼容性检查",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (result != MessageBoxResult.Yes)
                return;

            try
            {
                var psi = new ProcessStartInfo("reg")
                {
                    Arguments = $"add \"HKLM\\{subKey}\" /v {valueName} /t REG_DWORD /d {expected} /f",
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                var proc = Process.Start(psi);
                proc?.WaitForExit();

                if (proc != null && proc.ExitCode == 0)
                {
                    MessageBox.Show("设置成功，请重启程序后生效。", "远程桌面兼容性检查",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("设置失败或未获得管理员权限，请手动修改注册表。", "远程桌面兼容性检查",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch
            {
                // 用户取消 UAC 等，直接跳过，不影响程序启动
            }
        }
    }
}

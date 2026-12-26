using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace LyRDM.Wpf
{
    /// <summary>
    /// CredSSP 加密 Oracle 修正策略（AllowEncryptionOracle）的读取与提权写入。
    /// 2 = 兼容旧远端（降低安全性）；未设置或 0 = 系统默认安全策略。
    /// </summary>
    public static class CredSspHelper
    {
        private const string SubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\CredSSP\Parameters";
        private const string ValueName = "AllowEncryptionOracle";
        private const int CompatValue = 2;

        public static int? ReadValue()
        {
            try
            {
                var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var key = baseKey.OpenSubKey(SubKey))
                    return key?.GetValue(ValueName) as int?;
            }
            catch
            {
                return null;
            }
        }

        public static bool IsCompatEnabled() => ReadValue() == CompatValue;

        /// <summary>
        /// 开启/关闭兼容模式。返回是否成功应用（取消 UAC 或失败返回 false）。
        /// </summary>
        public static bool Apply(bool enable)
        {
            var current = ReadValue();
            if (enable && current == CompatValue) return true;
            if (!enable && current != CompatValue) return true;

            var arguments = enable
                ? $"add \"HKLM\\{SubKey}\" /v {ValueName} /t REG_DWORD /d {CompatValue} /f"
                : $"delete \"HKLM\\{SubKey}\" /v {ValueName} /f";

            try
            {
                var psi = new ProcessStartInfo("reg")
                {
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                var proc = Process.Start(psi);
                proc?.WaitForExit();
                return proc != null && proc.ExitCode == 0;
            }
            catch
            {
                // 用户取消 UAC 等
                return false;
            }
        }
    }
}

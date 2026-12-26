using System;
using System.Security.Cryptography;
using System.Text;

namespace LyRDM.Wpf
{
    /// <summary>
    /// Windows DPAPI 加解密辅助（CurrentUser 作用域）：密文以 Base64 字符串保存，换 Windows 账户/电脑无法解密。
    /// </summary>
    internal static class SecretProtector
    {
        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        public static string Unprotect(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText)) return "";
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(cipherText), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch
            {
                // 非本机/本账户密文或数据损坏时返回空，由调用方提示重新输入
                return "";
            }
        }
    }
}

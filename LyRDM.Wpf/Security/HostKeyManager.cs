using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Renci.SshNet.Common;
using Application = System.Windows.Application;
using Window = System.Windows.Window;

namespace LyRDM.Wpf
{
    public class HostKeyEntry
    {
        public string Fingerprint { get; set; }
        public string Algorithm { get; set; }
        public DateTime FirstSeen { get; set; }
    }

    public static class HostKeyManager
    {
        private static readonly object Sync = new object();
        private static string _storeFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LyRDM", "known_hosts.json");

        public static string StoreFilePath
        {
            get { lock (Sync) return _storeFilePath; }
            set { lock (Sync) _storeFilePath = value; }
        }

        public static string ComputeFingerprint(byte[] hostKey)
        {
            if (hostKey == null || hostKey.Length == 0) return "";
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(hostKey);
                return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
            }
        }

        private static string MakeKey(string host, int port) => (host ?? "").Trim().ToLowerInvariant() + ":" + port;

        private static Dictionary<string, HostKeyEntry> ReadAllLocked()
        {
            try
            {
                if (!File.Exists(_storeFilePath)) return new Dictionary<string, HostKeyEntry>(StringComparer.OrdinalIgnoreCase);
                string json = File.ReadAllText(_storeFilePath, Encoding.UTF8);
                var dict = JsonConvert.DeserializeObject<Dictionary<string, HostKeyEntry>>(json);
                return dict != null
                    ? new Dictionary<string, HostKeyEntry>(dict, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, HostKeyEntry>(StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                // 库文件损坏时按“无记录”处理，绝不默认放行
                return new Dictionary<string, HostKeyEntry>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static HostKeyEntry FindEntry(string key)
        {
            lock (Sync)
            {
                var dict = ReadAllLocked();
                HostKeyEntry entry;
                return dict.TryGetValue(key, out entry) ? entry : null;
            }
        }

        private static void SaveEntry(string key, HostKeyEntry entry)
        {
            lock (Sync)
            {
                var dict = ReadAllLocked();
                // 首次信任时若已有他人抢先写入的相同/不同记录，只在原本不存在或覆盖确认时更新
                dict[key] = entry;
                string dir = Path.GetDirectoryName(_storeFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = _storeFilePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(dict, Formatting.Indented), new UTF8Encoding(false));
                if (File.Exists(_storeFilePath)) File.Copy(tmp, _storeFilePath, true);
                else File.Move(tmp, _storeFilePath);
                try { File.Delete(tmp); } catch { }
            }
        }

        public static void Handle(string host, int port, HostKeyEventArgs ev)
        {
            try
            {
                string fp = ComputeFingerprint(ev.HostKey);
                if (string.IsNullOrEmpty(fp)) fp = ev.FingerPrintSHA256 ?? "";
                string key = MakeKey(host, port);
                var existing = FindEntry(key);

                // 已有记录且一致 -> 静默放行
                if (existing != null && string.Equals(existing.Fingerprint, fp, StringComparison.OrdinalIgnoreCase))
                {
                    ev.CanTrust = true;
                    return;
                }

                bool isMismatch = existing != null;
                bool accepted = PromptTrustDialog(host, port, ev.HostKeyName,
                    isMismatch ? existing.Fingerprint : null, fp, isMismatch);

                if (!accepted)
                {
                    ev.CanTrust = false;
                    return;
                }

                SaveEntry(key, new HostKeyEntry { Fingerprint = fp, Algorithm = ev.HostKeyName ?? "", FirstSeen = DateTime.Now });
                ev.CanTrust = true;
            }
            catch
            {
                // 校验过程自身出错一律拒绝（fail-closed）
                try { ev.CanTrust = false; } catch { }
            }
        }

        // 后台握手线程同步切回 UI 线程弹窗，等用户作出决定后再让握手继续；无 UI 上下文时视为拒绝
        private static bool PromptTrustDialog(string host, int port, string keyName,
            string oldFingerprint, string newFingerprint, bool isMismatch)
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher == null) return false;

            return app.Dispatcher.Invoke(new Func<bool>(() =>
            {
                var dlg = new HostKeyWindow(host, port, keyName, isMismatch ? oldFingerprint : null, newFingerprint);
                try
                {
                    var owner = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && !ReferenceEquals(w, dlg));
                    if (owner != null)
                    {
                        dlg.Owner = owner;
                        dlg.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner;
                    }
                }
                catch
                {
                    // 设置 Owner 失败不阻断弹窗，按默认窗口位置显示
                }

                dlg.ShowDialog();   // 只调用一次；异常直接交给外层 fail-closed 拒绝
                return dlg.Accepted;
            }));
        }
    }
}

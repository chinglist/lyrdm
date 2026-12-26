using System;
using System.IO;
using Renci.SshNet;

namespace LyRDM.Wpf
{
    /// <summary>
    /// SSH / SFTP 客户端与私钥对象的公共构造入口：
    /// 统一地址解析、认证方式判断、私钥口令解密、主机指纹校验和 KeepAlive 配置，避免各模块重复拼装。
    /// </summary>
    public static class SshClientFactory
    {
        public static void ParseAddress(string address, out string host, out int port)
        {
            host = (address ?? "").Trim();
            port = 22;
            var firstColon = host.IndexOf(':');
            var lastColon = host.LastIndexOf(':');
            if (firstColon > 0 && firstColon == lastColon)
            {
                int parsed;
                if (int.TryParse(host.Substring(lastColon + 1), out parsed) && parsed > 0 && parsed <= 65535)
                {
                    port = parsed;
                    host = host.Substring(0, lastColon);
                }
            }
        }

        public static bool IsKeyAuth(ConfigModel.Items item)
        {
            return item != null && string.Equals(item.sshAuthType, "key", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 直接用明文口令构造私钥（口令已在外层解密或由用户输入时调用）。
        /// </summary>
        public static PrivateKeyFile CreatePrivateKeyFileFromPlain(string keyPath, string plainPassphrase)
        {
            return string.IsNullOrEmpty(plainPassphrase)
                ? new PrivateKeyFile(keyPath)
                : new PrivateKeyFile(keyPath, plainPassphrase);
        }

        /// <summary>
        /// 从配置项的 DPAPI 密文解密并构造私钥；密文非空但解密失败时抛出明确异常。
        /// </summary>
        public static PrivateKeyFile CreatePrivateKeyFile(string keyPath, string keyPassCipher)
        {
            string pass = SecretProtector.Unprotect(keyPassCipher ?? "");
            if (!string.IsNullOrEmpty(keyPassCipher) && string.IsNullOrEmpty(pass))
                throw new InvalidOperationException(Strings.SshMsgKeyPassDecryptFail);
            return CreatePrivateKeyFileFromPlain((keyPath ?? "").Trim(), pass);
        }

        private static PrivateKeyFile CreateKeyFileForItem(ConfigModel.Items item)
        {
            return CreatePrivateKeyFile(item.sshKeyPath, item.sshKeyPass);
        }

        private static void AttachHostKeyValidation(BaseClient client, string host, int port, Action onRejected = null)
        {
            client.HostKeyReceived += (s, ev) =>
            {
                HostKeyManager.Handle(host, port, ev);
                if (!ev.CanTrust && onRejected != null) onRejected();
            };
            client.KeepAliveInterval = TimeSpan.FromSeconds(30);
        }

        /// <summary>
        /// 创建已配置好认证、指纹校验与 KeepAlive 的 SSH 客户端（尚未 Connect）。
        /// </summary>
        public static SshClient CreateSshClient(string host, int port, string user, string password,
            PrivateKeyFile keyFile, Action onHostKeyRejected = null)
        {
            var client = keyFile != null
                ? new SshClient(host, port, user, keyFile)
                : new SshClient(host, port, user, password ?? "");
            AttachHostKeyValidation(client, host, port, onHostKeyRejected);
            return client;
        }

        /// <summary>
        /// 创建已配置好认证、指纹校验与 KeepAlive 的 SFTP 客户端（尚未 Connect）。
        /// </summary>
        public static SftpClient CreateSftpClient(ConfigModel.Items item)
        {
            string host; int port;
            ParseAddress(item.address, out host, out port);
            string user = (item.username ?? "").Trim();
            var client = IsKeyAuth(item)
                ? new SftpClient(host, port, user, CreateKeyFileForItem(item))
                : new SftpClient(host, port, user, item.password ?? "");
            AttachHostKeyValidation(client, host, port);
            return client;
        }

        /// <summary>
        /// 按配置卡片创建已配置好认证、指纹校验与 KeepAlive 的 SSH 客户端（尚未 Connect），用于服务器本地执行命令。
        /// </summary>
        public static SshClient CreateSshClient(ConfigModel.Items item)
        {
            string host; int port;
            ParseAddress(item.address, out host, out port);
            string user = (item.username ?? "").Trim();
            var client = IsKeyAuth(item)
                ? new SshClient(host, port, user, CreateKeyFileForItem(item))
                : new SshClient(host, port, user, item.password ?? "");
            AttachHostKeyValidation(client, host, port);
            return client;
        }

        public static void SafeCloseClient(BaseClient client)
        {
            if (client == null) return;
            try { if (client.IsConnected) client.Disconnect(); } catch { }
            try { client.Dispose(); } catch { }
        }
    }
}

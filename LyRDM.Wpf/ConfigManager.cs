using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace LyRDM.Wpf
{
    public static class ConfigManager
    {
        private static readonly object SyncRoot = new object();

        private static string ConfigPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");

        public static ConfigModel LoadConfig()
        {
            lock (SyncRoot)
                return LoadNoLock();
        }

        public static void SaveConfig(ConfigModel model)
        {
            lock (SyncRoot)
                SaveNoLock(model);
        }

        /// <summary>
        /// 统一的读-改-写入口，避免多个线程/多个入口互相覆盖配置。
        /// </summary>
        public static void UpdateConfig(Action<ConfigModel> update)
        {
            if (update == null) return;

            lock (SyncRoot)
            {
                var model = LoadNoLock();
                update(model);
                SaveNoLock(model);
            }
        }

        private static ConfigModel LoadNoLock()
        {
            if (!File.Exists(ConfigPath))
                return EmptyModel();

            try
            {
                var model = JsonConvert.DeserializeObject<ConfigModel>(File.ReadAllText(ConfigPath));
                if (model == null)
                    return EmptyModel();
                if (model.items == null)
                    model.items = new List<ConfigModel.Items>();
                return model;
            }
            catch (Exception ex)
            {
                BackupCorruptConfig(ex);
                return EmptyModel();
            }
        }

        private static void SaveNoLock(ConfigModel model)
        {
            var json = JsonConvert.SerializeObject(model ?? EmptyModel(), Formatting.Indented);
            var temp = ConfigPath + ".tmp";

            try
            {
                File.WriteAllText(temp, json, Encoding.UTF8);

                if (File.Exists(ConfigPath))
                    File.Replace(temp, ConfigPath, null);
                else
                    File.Move(temp, ConfigPath);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        private static ConfigModel EmptyModel()
        {
            return new ConfigModel { items = new List<ConfigModel.Items>() };
        }

        private static void BackupCorruptConfig(Exception ex)
        {
            try
            {
                var backup = ConfigPath + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmssfff");
                File.Copy(ConfigPath, backup, true);

                var log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config-error.log");
                File.AppendAllText(log,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} 配置解析失败，已备份到 {backup}{Environment.NewLine}{ex}{Environment.NewLine}");

                System.Diagnostics.Debug.WriteLine("[Config] 配置解析失败，已备份: " + backup);
            }
            catch
            {
                // 备份失败不影响程序继续启动
            }
        }
    }
}

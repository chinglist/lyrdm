using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace LyRDM.Wpf
{
    public static class ConfigManager
    {
        private static string ConfigPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");

        public static ConfigModel LoadConfig()
        {
            if (!File.Exists(ConfigPath))
                return new ConfigModel { items = new List<ConfigModel.Items>() };

            try
            {
                var model = JsonConvert.DeserializeObject<ConfigModel>(File.ReadAllText(ConfigPath));
                if (model?.items == null)
                    model.items = new List<ConfigModel.Items>();
                return model;
            }
            catch
            {
                // 配置文件损坏时退回空列表，避免整个程序崩溃
                return new ConfigModel { items = new List<ConfigModel.Items>() };
            }
        }

        public static void SaveConfig(ConfigModel model)
        {
            var json = JsonConvert.SerializeObject(model, Formatting.Indented);
            File.WriteAllText(ConfigPath, json, Encoding.UTF8);
        }
    }
}

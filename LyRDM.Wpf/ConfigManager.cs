using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LyRDM.Wpf
{
    public static class ConfigManager
    {
        private static ConfigModel configModel = null;

        public static ConfigModel LoadConfig()
        {
            var config = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            if (!File.Exists(config))
            {
                return new ConfigModel { items = new List<ConfigModel.Items>() };
            }
            if (configModel == null)
            {
                var config_json = File.ReadAllText(config);
                configModel = NewtonsoftJsonExtension.DeserializeObjectFromJson_NJ<ConfigModel>(config_json)
                              ?? new ConfigModel { items = new List<ConfigModel.Items>() };
            }
            if (configModel.items == null)
            {
                configModel.items = new List<ConfigModel.Items>();
            }
            return configModel;
        }

        public static void SaveConfig(ConfigModel model)
        {
            configModel = null;
            var json = NewtonsoftJsonExtension.SerializeObjectToJson_NJ<ConfigModel>(model);
            var config = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            using (var swt = new StreamWriter(config, false, Encoding.UTF8))
            {
                swt.WriteLine(json);
            }
            LoadConfig();
        }
    }
}

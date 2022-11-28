using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;

namespace LyRDM
{
    public static class ConfigManager
    {
        private static ConfigModel configModel = null;
        public static ConfigModel LoadConfig()
        {
            var config = Path.Combine(Environment.CurrentDirectory, "config.json");
            if (!File.Exists(config))
            {
                return null;
            }
            if (configModel == null)
            {
                var config_json = File.ReadAllText(config);
                configModel = NewtonsoftJsonExtension.DeserializeObjectFromJson_NJ<ConfigModel>(config_json);
            }
            return configModel;

        }

        public static void SaveConfig(ConfigModel model)
        {
            configModel = null;
            var json = NewtonsoftJsonExtension.SerializeObjectToJson_NJ<ConfigModel>(model);
            var config = Path.Combine(Environment.CurrentDirectory, "config.json");
            if (!File.Exists(config))
            {
                StreamWriter sw = File.CreateText(config);
                sw?.Close();
                sw?.Dispose();

            }
            StreamWriter swt = new StreamWriter(config, false, Encoding.UTF8);
            swt.WriteLine(json);

            swt?.Close();
            swt?.Dispose();

            LoadConfig();

        }
    }
}

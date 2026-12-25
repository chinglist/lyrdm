using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace LyRDM.Wpf
{
    public class ConfigModel
    {
        // 界面语言：空/缺失 = 跟随系统，否则如 zh-CN、en-US
        public string language { get; set; }

        public List<Items> items { get; set; }

        public class Items
        {
            public Guid id { get; set; }

            // 保留与旧 config.json 的字段名兼容
            [JsonProperty("un")]
            public string username { get; set; }

            public string name { get; set; }
            public string address { get; set; }

            // 协议类型：rdp（默认，兼容旧配置）或 ssh
            public string protocol { get; set; } = "rdp";

            [JsonProperty("pwd")]
            public string password { get; set; }

            public string remark { get; set; }

            // 连接项桌面缩略图路径（相对路径相对程序目录）
            public string thumbnail { get; set; }

            [JsonProperty("conectCheck")]
            public bool confirmConnect { get; set; }
        }
    }
}

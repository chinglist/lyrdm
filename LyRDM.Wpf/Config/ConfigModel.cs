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

            // SSH 认证方式：password（密码）或 key（私钥）；RDP 忽略此字段
            public string sshAuthType { get; set; } = "password";

            // SSH 私钥文件在本地的路径（仅 sshAuthType == key 时使用）
            public string sshKeyPath { get; set; }

            // SSH 私钥口令（Passphrase）的 DPAPI 密文 Base64（CurrentUser），未设置为空串，禁止明文保存
            public string sshKeyPass { get; set; } = "";

            // 跳板机（单跳 A->B）：仅 SSH 使用；未启用时保留参数但不参与连接
            public bool jumpHostEnabled { get; set; } = false;
            public string jumpHostHost { get; set; } = "";
            public string jumpHostPort { get; set; } = "22";
            public string jumpHostUser { get; set; } = "";
            // password / key
            public string jumpHostAuthType { get; set; } = "password";
            public string jumpHostPassword { get; set; } = "";
            public string jumpHostKeyPath { get; set; } = "";
            // 跳板机私钥口令的 DPAPI 密文 Base64
            public string jumpHostKeyPass { get; set; } = "";

            public string remark { get; set; }

            // 连接项桌面缩略图路径（相对路径相对程序目录）
            public string thumbnail { get; set; }

            [JsonProperty("conectCheck")]
            public bool confirmConnect { get; set; }
        }
    }
}

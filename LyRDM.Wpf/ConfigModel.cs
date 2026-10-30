using System;
using System.Collections.Generic;

namespace LyRDM.Wpf
{
    public class ConfigModel
    {
        public List<Items> items { get; set; }

        public class Items
        {
            public Guid id { get; set; }
            public string un { get; set; }
            public string name { get; set; }
            public string address { get; set; }
            public string pwd { get; set; }
            public string remark { get; set; }
            public bool conectCheck { get; set; }
        }
    }
}

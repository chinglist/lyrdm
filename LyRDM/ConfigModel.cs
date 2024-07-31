using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace LyRDM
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

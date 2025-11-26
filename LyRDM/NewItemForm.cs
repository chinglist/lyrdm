using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LyRDM
{
    public partial class NewItemForm : Form
    {

        private ConfigModel.Items item = null;
        public NewItemForm(ConfigModel.Items item) : this()
        {
            this.item = item;
            var addr_port = this.item.address.Split(':');
            this.name.Text = this.item.name;
            this.cmp.Text = addr_port[0];
            this.port.Text = addr_port[1];
            this.un.Text = this.item.un;
            this.pwd.Text = this.item.pwd;
            this.remark.Text = this.item.remark;
            this.checkBox1.Checked = this.item.conectCheck;
        }

        public NewItemForm()
        {
            this.StartPosition = FormStartPosition.CenterScreen;
            InitializeComponent();
        }

        private void button1_Click(object sender, EventArgs e)
        {
            if (this.item == null)
            {
                AddNew();
                this.Close();
                return;
            }
            ModifyExist();
            this.Close();
        }
        private void ModifyExist()
        {
            string name = this.name.Text.Trim();
            string cmp = this.cmp.Text.Trim(); 
            string un = this.un.Text.Trim();
            string pwd = this.pwd.Text.Trim();
            string remark = this.remark.Text.Trim();
            string port = this.port.Text.Trim();
            var config = ConfigManager.LoadConfig();
            var edit_item = config.items.Find(a => a.address == this.item.address);
            edit_item.id = Guid.NewGuid();
            edit_item.address = $"{cmp}:{port}";
            edit_item.name = name;
            edit_item.pwd = pwd;
            edit_item.remark = remark;
            edit_item.un = un;
            edit_item.conectCheck = this.checkBox1.Checked;

            ConfigManager.SaveConfig(config);


        }


        private void AddNew()
        {
            string name = this.name.Text.Trim();
            string cmp = this.cmp.Text.Trim();
            string un = this.un.Text.Trim();
            string pwd = this.pwd.Text.Trim();
            string remark = this.remark.Text.Trim();
            string port = this.port.Text.Trim();


            var config = ConfigManager.LoadConfig() ?? new ConfigModel();
            config.items = config.items ?? new List<ConfigModel.Items>();
            config.items.Add(new ConfigModel.Items()
            {
                id = Guid.NewGuid(),
                address = $"{cmp}:{port}",
                name = name,
                pwd = pwd,
                remark = remark,
                un = un,
                conectCheck = this.checkBox1.Checked,
            });
            ConfigManager.SaveConfig(config);
        }
    }
}

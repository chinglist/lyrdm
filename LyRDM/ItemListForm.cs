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
    public partial class ItemListForm : Form
    {
        public ItemListForm()
        {
            InitializeComponent();
            initView();
        }
        ConfigModel configModel = null;
        private void initView()
        {
            this.configModel = ConfigManager.LoadConfig();
            this.fillGrid();
        }

        private void fillGrid()
        {
            this.dataGridView1.Rows.Clear();
            foreach (var item in configModel?.items ?? new List<ConfigModel.Items>())
            {
                var i = this.dataGridView1.Rows.Add();
                this.dataGridView1.Rows[i].Cells["name"].Value = item.name;
                this.dataGridView1.Rows[i].Cells["cmp"].Value = item.address;
                this.dataGridView1.Rows[i].Cells["un"].Value = item.un;
                this.dataGridView1.Rows[i].Cells["remark"].Value = item.remark;
            }
        }


      

        private void dataGridView1_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                contextMenuStrip1.Show(MousePosition.X, MousePosition.Y);
            }
        }

        private void newItem_Click(object sender, EventArgs e)
        {
            NewItemForm newItem = new NewItemForm();
            newItem.ShowDialog();
            initView();
        }

        private void editItem_Click(object sender, EventArgs e)
        {
            var index = this.dataGridView1.CurrentRow.Index;
            var items = this.configModel.items[index];
            NewItemForm newItem = new NewItemForm(items);
            newItem.ShowDialog();
            initView();
        }

        private void deleteItem_Click(object sender, EventArgs e)
        {
            var index = this.dataGridView1.CurrentRow.Index;
            var items = this.configModel.items[index];
            var cfg = ConfigManager.LoadConfig();
            cfg.items.RemoveAll(a => a.address == items.address);
            ConfigManager.SaveConfig(cfg);
            initView();
        }


        private void dataGridView1_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            var index = this.dataGridView1.CurrentRow.Index;
            var items = this.configModel.items[index];

            var instance = Singleton<RDPDesktop>.Instance;
            if (instance.ShowState)
            {
                instance.Show();
            }
            instance.AddItem(items);
        }

        private void dataGridView1_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (this.dataGridView1.Rows[e.RowIndex].Cells[e.ColumnIndex].GetType() == typeof(DataGridViewCheckBoxCell))
            {
                for (int i = 0; i < this.dataGridView1.RowCount; i++)
                {
                    this.dataGridView1.Rows[i].Cells[e.ColumnIndex].Value = false;
                }
                this.dataGridView1.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = true;
            }
        }
    }
}

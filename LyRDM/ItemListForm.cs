using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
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
            this.StartPosition = FormStartPosition.CenterScreen;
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
            setImageButton(this.dataGridView1.Columns[0] as DataGridViewImageColumn);
            this.dataGridView1.ClearSelection();
        }


        private DataGridViewImageColumn setImageButton(DataGridViewImageColumn iconColumn)
        {
            string path = Path.Combine(Environment.CurrentDirectory, "img", "run.png");
            Bitmap image = new Bitmap(path);
            iconColumn.Width = 30;
            iconColumn.Image = image;
            iconColumn.Name = "run";
            iconColumn.HeaderText = "";
            return iconColumn;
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




        private void dataGridView1_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.ColumnIndex == 0)
            {
                var items = this.configModel.items[e.RowIndex];

                if (items.conectCheck)
                {
                    DialogResult result = MessageBox.Show("您确认要连接吗？", "警告", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                    if (result != DialogResult.OK)
                    {
                        return;
                    }
                }

                var instance = Singleton<RDPDesktop>.Instance;
                if (instance.ShowState)
                {
                    instance.Show();
                }
                instance.WindowState = FormWindowState.Maximized;
                instance.Activate();
                instance.AddItem(items);

            }
        }

        private void dataGridView1_RowStateChanged(object sender, DataGridViewRowStateChangedEventArgs e)
        {
            //e.Row.Selected = false;
        }

        private void dataGridView1_MouseMove(object sender, MouseEventArgs e)
        {
            int columnIndex = dataGridView1.HitTest(e.X, e.Y).ColumnIndex;
            dataGridView1.Cursor = (columnIndex == 0) ? Cursors.Hand : Cursors.Default;
        }
    }
}

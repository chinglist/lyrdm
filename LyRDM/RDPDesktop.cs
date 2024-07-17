using AxMSTSCLib;
using MSTSCLib;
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
    public partial class RDPDesktop : Form
    {
        public bool ShowState = false;
        private Dictionary<Guid, AxMsRdpClient8NotSafeForScripting> items = new Dictionary<Guid, AxMsRdpClient8NotSafeForScripting>();
        public RDPDesktop()
        {
            InitializeComponent();
            this.tabControl1.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
            this.ShowState = true;
            this.WindowState = FormWindowState.Maximized;
        }



        public void AddItem(ConfigModel.Items item)
        {
            if (items.ContainsKey(item.id))
            {
                return;
            }

            TabPage tabPage = new TabPage(item.name);
            tabControl1.Dock = DockStyle.Fill;
            var rdpClient = new AxMsRdpClient8NotSafeForScripting();

            string version = typeof(IMsRdpClient).Assembly.GetName().Version.ToString();

            rdpClient.Dock = DockStyle.Fill;
            rdpClient.Width = Screen.PrimaryScreen.WorkingArea.Width;
            rdpClient.Height = Screen.PrimaryScreen.WorkingArea.Height;
            tabPage.Controls.Add(rdpClient);
            tabControl1.TabPages.Add(tabPage);
            tabControl1.SelectedTab = tabPage;
            showRdp(rdpClient, item);
            items.Add(item.id, rdpClient);
        }

        private void closeRDP(AxMsRdpClient8NotSafeForScripting rdpClient)
        {
            try
            {
                if (rdpClient.Connected == 2)
                {
                    rdpClient.Disconnect();
                }
                var rdp = this.items.FirstOrDefault(a => a.Value == rdpClient);
                this.items.Remove(rdp.Key);
            }
            catch (Exception e)
            {

                throw;
            }
        }

        private void showRdp(AxMsRdpClient8NotSafeForScripting rdpClient, ConfigModel.Items item)
        {
            var host_port = item.address.Split(':');
            rdpClient.Server = host_port[0];
            rdpClient.AdvancedSettings2.RDPPort = string.IsNullOrWhiteSpace(host_port[1]) ? 3389 : int.Parse(host_port[1]);
            rdpClient.UserName = item.un;
            rdpClient.AdvancedSettings2.ClearTextPassword = item.pwd;
            rdpClient.AdvancedSettings9.SmartSizing = true;
            //var clientNonScriptable = (IMsRdpClientNonScriptable5)rdpClient.GetOcx();
            //这是非常关键的一个属性设置 启用远程连接后是否把链接结果投射到该控件中
            rdpClient.AdvancedSettings9.EnableCredSspSupport = true;
            rdpClient.ConnectingText = $"正在连接[{item.name}]，请稍等... ";
            rdpClient.DisconnectedText = $"[{item.name}]，已断开连接";
            rdpClient.Connect();
        }

        private void RDPDesktop_FormClosed(object sender, FormClosedEventArgs e)
        {
            Singleton<RDPDesktop>.Instance = null;
            this.ShowState = false;
        }

        private void tabControl1_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            var index = this.tabControl1.SelectedIndex;
            foreach (var ctrl in this.tabControl1.TabPages[index].Controls)
            {
                var amns = (ctrl as AxMsRdpClient8NotSafeForScripting);
                if (amns != null)
                {
                    this.closeRDP(amns);
                    break;
                }
            }
            this.tabControl1.TabPages.RemoveAt(index);
        }
    }
}

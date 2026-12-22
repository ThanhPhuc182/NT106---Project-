using Newtonsoft.Json.Linq;
using PharmacyUi;
using System;
using System.Drawing;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyServer
{
    internal sealed class MonitorForm : Form
    {
        private readonly ServerEngine engine = new ServerEngine();
        private readonly NumericUpDown port = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = 15000, Width = 85 };
        private readonly CheckBox lan = new CheckBox { Text = "Lắng nghe LAN", AutoSize = true };
        private readonly TextBox password = new TextBox { Width = 215, UseSystemPasswordChar = true };
        private readonly Label status = Theme.Label("Đã dừng", 11, true);
        private readonly DataGridView online = Theme.Grid();
        private readonly ListBox log = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Deep, ForeColor = Color.White, BorderStyle = BorderStyle.None };
        private readonly Timer refresh = new Timer { Interval = 800 };
        private readonly Button start = Theme.Button("Bật Server", primary: true);
        private readonly Button stop = Theme.Button("Dừng Server");
        private bool busy;

        public MonitorForm()
        {
            Theme.Window(this, "Pharmacy • Server Monitor", 1080, 720);
            MinimumSize = new Size(850, 600);
            Text = "Pharmacy • Server Monitor";
            var rows = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(25), RowCount = 6, ColumnCount = 1 };
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
            var tools = Theme.Bar();
            tools.Controls.AddRange(new Control[] { Theme.Label("Cổng TCP"), port, lan, Theme.Label("Mật khẩu Admin lần đầu"), password,
                start, stop, Theme.Button("Ngắt máy đã chọn", async (s, e) => await Kick()), status });
            rows.Controls.Add(Theme.Label("Server Monitor", 27, true), 0, 0);
            rows.Controls.Add(tools, 0, 1);
            rows.Controls.Add(Theme.Label("Máy trạm kết nối", 13, true), 0, 2);
            rows.Controls.Add(online, 0, 3);
            rows.Controls.Add(Theme.Label("Nhật ký gói tin", 13, true), 0, 4);
            rows.Controls.Add(log, 0, 5);
            foreach (var column in new[] { "IP / Cổng", "Nhân viên", "Vai trò", "Màn hình", "Quầy" })
                online.Columns.Add("col" + online.Columns.Count, column);
            Controls.Add(rows);
            if (int.TryParse(Environment.GetEnvironmentVariable("PHARMACY_PORT"), out int configured) && configured >= 1 && configured <= 65535)
                port.Value = configured;
            stop.Enabled = false;
            engine.Log += AddLog;
            start.Click += async (s, e) => await Change(true);
            stop.Click += async (s, e) => await Change(false);
            refresh.Tick += (s, e) => UpdateOnline();
            refresh.Start();
            FormClosing += async (s, e) =>
            {
                if (!engine.Running && !busy) { refresh.Dispose(); return; }
                e.Cancel = true;
                if (busy) return;
                await Change(false);
                if (!engine.Running) Close();
            };
        }

        private void AddLog(string line)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke((Action)(() =>
            {
                if (log.Items.Count >= 500) log.Items.RemoveAt(0);
                log.Items.Add(line);
                log.TopIndex = log.Items.Count - 1;
            }));
        }

        private async Task Change(bool enable)
        {
            if (busy) return;
            busy = true;
            start.Enabled = stop.Enabled = false;
            try
            {
                if (enable)
                {
                    int selected = (int)port.Value;
                    string initial = string.IsNullOrEmpty(password.Text) ? Environment.GetEnvironmentVariable("PHARMACY_ADMIN_PASSWORD") : password.Text;
                    var address = lan.Checked ? IPAddress.Any : IPAddress.Loopback;
                    await Task.Run(() => engine.Start(selected, initial, address));
                    password.Clear();
                }
                else await engine.StopAsync();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally
            {
                busy = false;
                start.Enabled = !engine.Running;
                stop.Enabled = engine.Running;
                port.Enabled = lan.Enabled = password.Enabled = !engine.Running;
                status.Text = engine.Running ? "Đang chạy" : "Đã dừng";
                UpdateOnline();
            }
        }

        private void UpdateOnline()
        {
            string selected = online.CurrentRow?.Tag as string;
            online.Rows.Clear();
            foreach (JObject session in engine.Online())
            {
                int row = online.Rows.Add((string)session["Endpoint"], (string)session["Username"], (string)session["Role"],
                    (string)session["Display"], (string)session["Counter"]);
                online.Rows[row].Tag = (string)session["Id"];
                if (selected == (string)session["Id"]) online.CurrentCell = online.Rows[row].Cells[0];
            }
        }

        private async Task Kick()
        {
            if (!(online.CurrentRow?.Tag is string id)) return;
            try { await engine.KickLocalAsync(id); UpdateOnline(); }
            catch (Exception ex) { AddLog(ex.Message); }
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            // 
            // MonitorForm
            // 
            this.ClientSize = new System.Drawing.Size(282, 253);
            this.Name = "MonitorForm";
            this.ResumeLayout(false);

        }
    }
}

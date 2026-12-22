using Newtonsoft.Json.Linq;
using PharmacyUi;
using SharedModels;
using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyDisplay
{
    internal sealed class DisplayForm : Form
    {
        private readonly SocketClient socket = new SocketClient();
        private readonly TextBox host = new TextBox { Width = 140 };
        private readonly NumericUpDown port = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 72 };
        private readonly CheckBox tls = new CheckBox { Text = "TLS", AutoSize = true };
        private readonly ComboBox mode = new ComboBox { Width = 170, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox counter = new TextBox { Text = "Quầy 1", Width = 106, Enabled = false };
        private readonly FlowLayoutPanel controls = Theme.Bar();
        private readonly Label title = Theme.Label("Màn hình khách hàng", 29, true);
        private readonly Label state = Theme.Label("Chưa kết nối");
        private readonly Label total = Theme.Label("", 24, true);
        private readonly Label paymentInfo = Theme.Label("", 16, true);
        private readonly DataGridView list = Theme.Grid();
        private readonly Timer sync = new Timer { Interval = 600 };
        private readonly Button connect;
        private bool changing, subscribed, dirty, fullScreen;
        private string subscribedMode, subscribedCounter;
        private DateTimeOffset retryAfter;
        private int tickCount;
        private FormWindowState oldWindowState;

        public DisplayForm()
        {
            Theme.Window(this, "Pharmacy • Màn hình khách hàng", 1120, 680);
            MinimumSize = new Size(850, 580);
            KeyPreview = true;
            host.Text = socket.Host;
            port.Value = Math.Min(65535, Math.Max(1, socket.Port));
            tls.Checked = socket.UseTls;
            mode.Items.AddRange(new[] { "Gọi số", "Giỏ hàng" });
            mode.SelectedIndex = 0;
            mode.SelectedIndexChanged += (s, e) => counter.Enabled = mode.SelectedIndex == 1;
            connect = Theme.Button("Kết nối", async (s, e) => await Connect(), primary: true);
            controls.Controls.AddRange(new Control[] { Theme.Label("Server"), host, port, tls, mode, counter, connect,
                Theme.Button("Toàn màn hình · F11", (s, e) => ToggleFullScreen()) });

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(23, 15, 23, 14), ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            list.RowTemplate.Height = 56;
            list.Font = new Font("Segoe UI", 16F);
            list.ColumnHeadersHeight = 43;
            list.ColumnHeadersDefaultCellStyle.BackColor = Theme.Deep;
            list.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            list.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Deep;
            list.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
            list.ColumnHeadersDefaultCellStyle.Font = list.Font;
            Theme.EmptyGrid(list, "Đang chờ dữ liệu từ quầy");
            title.ForeColor = Theme.Deep;
            total.ForeColor = Theme.Teal;
            state.ForeColor = Theme.Muted;
            paymentInfo.Visible = false;
            layout.Controls.Add(controls, 0, 0);
            layout.Controls.Add(title, 0, 1);
            layout.Controls.Add(list, 0, 2);
            layout.Controls.Add(total, 0, 3);
            layout.Controls.Add(paymentInfo, 0, 4);
            layout.Controls.Add(state, 0, 5);
            Controls.Add(layout);
            SetColumns(false);
            sync.Tick += async (s, e) =>
            {
                if (changing || string.IsNullOrEmpty(subscribedMode)) return;
                if (!subscribed)
                {
                    if (DateTimeOffset.UtcNow >= retryAfter) await Subscribe();
                    return;
                }
                if (++tickCount % 15 == 0) dirty = true;
                if (dirty) await UpdateView();
            };
            sync.Start();
            socket.Push += HandlePush;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F11 || e.KeyCode == Keys.Escape && fullScreen) ToggleFullScreen(); };
            FormClosed += (s, e) => { sync.Dispose(); socket.Dispose(); };
        }

        private async Task Connect()
        {
            if (changing) return;
            subscribed = false;
            subscribedMode = mode.SelectedIndex == 0 ? "Queue" : "Cart";
            subscribedCounter = counter.Text.Trim();
            if (subscribedMode == "Cart" && subscribedCounter.Length == 0)
            {
                state.Text = "Nhập tên quầy.";
                subscribedMode = null;
                return;
            }
            changing = true;
            try
            {
                await socket.DisconnectAsync();
                socket.Host = host.Text.Trim();
                socket.Port = (int)port.Value;
                socket.UseTls = tls.Checked;
                SetColumns(subscribedMode == "Cart");
            }
            finally { changing = false; }
            await Subscribe();
        }

        private async Task Subscribe()
        {
            if (changing || IsDisposed) return;
            changing = true;
            connect.Enabled = false;
            state.Text = "Đang kết nối…";
            try
            {
                var packet = await socket.RequestAsync(CommandType.SUBSCRIBE, new { Mode = subscribedMode, Counter = subscribedCounter });
                if (!packet.Success) throw new InvalidOperationException(packet.Message);
                subscribed = true;
                title.Text = subscribedMode == "Cart" ? "Giỏ hàng · " + subscribedCounter : "Bảng gọi số";
                state.Text = "Đã kết nối";
                dirty = true;
            }
            catch (Exception ex)
            {
                await socket.DisconnectAsync();
                state.Text = ex.Message;
                retryAfter = DateTimeOffset.UtcNow.AddSeconds(4);
            }
            finally { changing = false; if (!IsDisposed) connect.Enabled = true; }
            if (subscribed) await UpdateView();
        }

        private void HandlePush(Packet packet)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed) return;
                    if (packet.Action == "DISCONNECTED" || packet.Action == "KICKED")
                    {
                        subscribed = false;
                        retryAfter = DateTimeOffset.UtcNow.AddSeconds(3);
                        Render(null);
                        state.Text = "Đang kết nối lại…";
                    }
                    else if (packet.Action == "QUEUE_CHANGED" || packet.Action == "DISPLAY_CHANGED") dirty = true;
                }));
            }
            catch (InvalidOperationException) { }
        }

        private async Task UpdateView()
        {
            changing = true;
            dirty = false;
            try
            {
                var packet = await socket.RequestAsync(subscribedMode == "Cart" ? CommandType.DISPLAY_GET : CommandType.QUEUE);
                if (!packet.Success) throw new InvalidOperationException(packet.Message);
                if (!IsDisposed) Render(packet.Data == null ? null : WireJson.Parse(packet.Data));
            }
            catch (Exception ex)
            {
                await socket.DisconnectAsync();
                if (!IsDisposed) { subscribed = false; state.Text = ex.Message; Render(null); }
            }
            finally { changing = false; }
        }

        private void SetColumns(bool cart)
        {
            list.Columns.Clear();
            foreach (string name in cart ? new[] { "Thuốc", "SL (viên)", "Thành tiền" } : new[] { "Số thứ tự", "Trạng thái", "Quầy nhận" }) list.Columns.Add(name, name);
            if (cart)
            {
                list.Columns[0].FillWeight = 190;
                list.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                list.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            }
            list.ClearSelection();
            total.Visible = cart;
            paymentInfo.Visible = false;
            Render(null);
        }

        private void Render(JToken snapshot)
        {
            list.Rows.Clear();
            if (subscribedMode == "Cart")
            {
                var current = snapshot as JObject;
                if (current?["Lines"] is JArray lines)
                    foreach (var line in lines.OfType<JObject>()) list.Rows.Add((string)line["Name"], (long)line["Quantity"], FormatMoney((long)line["Amount"]));

                if (current == null)
                {
                    total.Text = "Đang chờ giỏ hàng";
                    paymentInfo.Visible = false;
                }
                else
                {
                    long totalValue = (long?)current["Total"] ?? 0;
                    string status = (string)current["Status"] ?? "Cart";
                    string payment = (string)current["Payment"] ?? "";
                    long paid = (long?)current["Paid"] ?? 0;
                    long change = (long?)current["Change"] ?? 0;

                    string methodText = payment == "Cash" ? "Tiền mặt"
                        : payment == "Transfer" ? "Chuyển khoản"
                        : payment == "Card" ? "Thẻ" : "";

                    if (status == "Paid")
                    {
                        total.Text = "ĐÃ THANH TOÁN • " + FormatMoney(totalValue);
                        paymentInfo.Text = $"{methodText} · Đã thu {FormatMoney(paid)} · Tiền thối {FormatMoney(change)}";
                        paymentInfo.ForeColor = Theme.Teal;
                        paymentInfo.Visible = true;
                    }
                    else
                    {
                        total.Text = "Tổng tiền " + FormatMoney(totalValue);
                        paymentInfo.Text = "";
                        paymentInfo.Visible = false;
                    }
                }
            }
            else if (snapshot is JArray queue)
            {
                paymentInfo.Visible = false;
                foreach (var row in queue.OfType<JObject>().OrderBy(x => Priority((string)x["Status"])).ThenBy(x => (long)x["Number"]))
                {
                    string status = (string)row["Status"];
                    int index = list.Rows.Add(((long)row["Number"]).ToString("D3"), status == "Called" ? "Mời nhận" : status == "Preparing" ? "Đang soạn" : "Chờ soạn", (string)row["Counter"]);
                    if (status == "Called") list.Rows[index].DefaultCellStyle.BackColor = Theme.Mint;
                }
            }
            list.ClearSelection();
        }

        private static int Priority(string state) => state == "Called" ? 0 : state == "Preparing" ? 1 : 2;
        private static string FormatMoney(long value) => value.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫";

        private void ToggleFullScreen()
        {
            fullScreen = !fullScreen;
            if (fullScreen) oldWindowState = WindowState;
            FormBorderStyle = fullScreen ? FormBorderStyle.None : FormBorderStyle.Sizable;
            WindowState = fullScreen ? FormWindowState.Maximized : oldWindowState;
            controls.Visible = !fullScreen;
        }
    }
}

using Newtonsoft.Json.Linq;
using PharmacyUi;
using SharedModels;
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    internal sealed partial class Dashboard : Form
    {
        private readonly SocketClient socket = NetworkClient.Instance.Connection;
        private readonly UserDTO user;
        private readonly FlowLayoutPanel menu;
        private readonly Panel main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 12, 24, 10) };
        private readonly Label heading = Theme.Label("", 23, true);
        private readonly Label status = Theme.Label("");
        private readonly Timer refreshTimer = new Timer { Interval = 550 };
        private Func<Task> refresh;
        private bool busy, dirty, kicked;
        private Button selectedMenu;

        public Dashboard(UserDTO user)
        {
            this.user = user;
            Theme.Window(this, "Pharmacy • " + RoleName(user.Role), 1330, 810);
            MinimumSize = new Size(1100, 700);
            KeyPreview = true;
            var layout = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 222));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var sidebar = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1,
                BackColor = Theme.Deep, Padding = new Padding(14, 16, 10, 10) };
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            var brand = Theme.Label("✚  Nhà thuốc", 18, true);
            brand.ForeColor = Theme.Mint;
            var identity = Theme.Label(RoleName(user.Role) + "\n" + user.Username, 11, true);
            identity.ForeColor = Color.White;
            sidebar.Controls.Add(brand, 0, 0);
            sidebar.Controls.Add(identity, 0, 1);
            menu = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoScroll = true, BackColor = Theme.Deep };
            sidebar.Controls.Add(menu, 0, 2);
            var logout = Theme.Button("Đăng xuất", (s, e) => Close());
            logout.Dock = DockStyle.Fill;
            logout.FlatAppearance.BorderColor = Color.FromArgb(70, 109, 106);
            logout.BackColor = Theme.Deep;
            logout.ForeColor = Color.White;
            logout.FlatAppearance.MouseOverBackColor = Theme.Teal;
            sidebar.Controls.Add(logout, 0, 3);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 73));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = Color.White, Padding = new Padding(23, 0, 24, 0) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            heading.Anchor = AnchorStyles.Left;
            heading.Margin = new Padding(0);
            var connected = new AntdUI.Tag { Text = "Đã kết nối", BackColor = Color.FromArgb(224, 246, 239),
                ForeColor = Theme.Teal, Radius = 8, BorderWidth = 0, Size = new Size(114, 32),
                Anchor = AnchorStyles.Right, AccessibleName = "Trạng thái kết nối" };
            header.Controls.Add(heading, 0, 0);
            header.Controls.Add(connected, 1, 0);
            status.Dock = DockStyle.Top;
            status.Padding = new Padding(10, 6, 10, 6);
            status.Margin = new Padding(24, 0, 24, 8);
            status.Visible = false;
            status.SizeChanged += (s, e) => status.MaximumSize = new Size(Math.Max(100, body.ClientSize.Width - 48), 0);
            body.Controls.Add(header, 0, 0);
            body.Controls.Add(main, 0, 1);
            body.Controls.Add(status, 0, 2);
            layout.Controls.Add(sidebar, 0, 0);
            layout.Controls.Add(body, 1, 0);
            Controls.Add(layout);

            switch (user.Role)
            {
                case "Admin":
                    Nav("Tổng quan", () => Overview(false));
                    Nav("Nhân viên", Users);
                    Nav("Quản lý ca", ManageShifts);
                    Nav("Danh mục thuốc", Catalog);
                    Nav("Phê duyệt", Approvals);
                    Nav("Khuyến mãi", Promotions);
                    Nav("Lô cận hạn", Clearance);
                    Nav("Quy tắc tương tác", Rules);
                    Nav("Khách hàng", Customers);
                    Nav("Hóa đơn", Invoices);
                    Nav("Báo cáo", Reports);
                    Nav("Máy trạm", Workstations);
                    Nav("Nhật ký", () => Simple(CommandType.AUDIT, "At", "User", "IP", "Action", "Subject", "Details"));
                    break;
                case "Pharmacist":
                    Nav("Tổng quan", () => Overview(true));
                    Nav("Bán hàng POS", Pos);
                    Nav("Khách hàng", Customers);
                    Nav("Hóa đơn", Invoices);
                    Nav("Hàng đợi", QueuePage);
                    Nav("Ca làm việc", ShiftPage);
                    Nav("Phiếu của tôi", Approvals);
                    break;
                case "Warehouse":
                    Nav("Tổng quan kho", WarehouseOverview);
                    Nav("Danh mục thuốc", Catalog);
                    Nav("Lô hàng và kiểm kê", Lots);
                    Nav("Nhà cung cấp", Suppliers);
                    Nav("Phiếu kho và tiếp thuốc", Approvals);
                    Nav("Lô cận hạn", Clearance);
                    break;
            }
            if (user.Role != "Pharmacist") Nav("Cảnh báo", () => Simple(CommandType.ALERTS, "Type", "Product", "Details"));
            Nav("Trao đổi nội bộ", Chat);

            refreshTimer.Tick += async (s, e) =>
            {
                if (busy || !dirty || refresh == null) return;
                dirty = false;
                await Run(refresh, true);
            };
            Shown += (s, e) =>
            {
                refreshTimer.Start();
                if (menu.Controls.Count > 0) ((Button)menu.Controls[0]).PerformClick();
            };
            socket.Push += Pushed;
            FormClosed += (s, e) =>
            {
                refreshTimer.Dispose();
                socket.Push -= Pushed;
            };
        }

        internal bool WasKicked => kicked;
        private static string RoleName(string role) => role == "Admin" ? "Quản lý" : role == "Warehouse" ? "Thủ kho" : "Thu ngân / Dược sĩ";

        private void Nav(string name, Action show)
        {
            var button = Theme.Button(name);
            button.AutoSize = false;
            button.Width = 176;
            button.Height = 36;
            button.Margin = new Padding(0, 0, 3, 2);
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.BackColor = Theme.Deep;
            button.ForeColor = Color.FromArgb(224, 237, 237);
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(34, 72, 70);
            button.FlatAppearance.MouseDownBackColor = Theme.Teal;
            button.Click += async (s, e) =>
            {
                if (busy) return;
                if (selectedMenu != null) selectedMenu.BackColor = Theme.Deep;
                selectedMenu = button;
                button.BackColor = Theme.Teal;
                button.ForeColor = Color.White;
                heading.Text = name;
                Say("");
                refresh = null;
                activePush.Clear();
                dirty = false;
                while (main.Controls.Count != 0) main.Controls[0].Dispose();
                show();
                if (refresh != null) await Run(refresh, true);
            };
            menu.Controls.Add(button);
        }

        private readonly System.Collections.Generic.HashSet<string> activePush = new System.Collections.Generic.HashSet<string>();
        private void Listen(params string[] actions)
        {
            foreach (string action in actions) activePush.Add(action);
        }

        private void Pushed(Packet packet)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed) return;
                    if (packet.Action == "KICKED" || packet.Action == "DISCONNECTED")
                    {
                        if (kicked) return;
                        kicked = true;
                        MessageBox.Show(this, packet.Message, "Phiên nhà thuốc", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Close();
                    }
                    if (activePush.Contains(packet.Action)) dirty = true;
                    if (packet.Action == "ALERTS_CHANGED" && user.Role != "Pharmacist")
                        MarkUpdate("Cảnh báo", "Cảnh báo tồn kho và hạn dùng vừa cập nhật.");
                    if (packet.Action == "APPROVALS_CHANGED")
                    {
                        string page = user.Role == "Admin" ? "Phê duyệt" : user.Role == "Warehouse" ? "Phiếu kho và tiếp thuốc" : "Phiếu của tôi";
                        MarkUpdate(page, "Có cập nhật phiếu nghiệp vụ.");
                    }
                }));
            }
            catch (InvalidOperationException) { }
        }

        private void MarkUpdate(string page, string message)
        {
            if (heading.Text == page) return;
            var button = menu.Controls.OfType<Button>().FirstOrDefault(x => x.Text == page);
            if (button != null) button.ForeColor = Theme.Mint;
            if (!busy) Say(message);
        }

        private async Task Run(Func<Task> work, bool quiet = false)
        {
            if (busy || IsDisposed) return;
            busy = true;
            UseWaitCursor = true;
            if (!quiet) Say("Đang xử lý…");
            try { await work(); if (!quiet && status.Text == "Đang xử lý…") Say("Đã cập nhật."); }
            catch (Exception ex) { Say(ex.Message, true); }
            finally { busy = false; if (!IsDisposed) UseWaitCursor = false; }
        }

        private void Say(string text, bool error = false)
        {
            if (IsDisposed) return;
            status.ForeColor = error ? Theme.Danger : Theme.Deep;
            status.BackColor = error ? Color.FromArgb(253, 235, 239) : Color.FromArgb(229, 244, 241);
            status.Text = text;
            status.Visible = !string.IsNullOrWhiteSpace(text);
        }

        private Button ActionButton(string text, Func<Task> handler, bool primary = false) =>
            Theme.Button(text, async (s, e) => await Run(handler), primary);
        private async Task<Packet> Send(CommandType command, object data = null, byte[] file = null)
        {
            var packet = await socket.RequestAsync(command, data, file);
            if (!packet.Success) throw new InvalidOperationException(packet.Message);
            return packet;
        }
        private async Task<JToken> Api(CommandType command, object data = null, byte[] file = null)
        {
            string json = (await Send(command, data, file)).Data;
            return json == null ? JValue.CreateNull() : WireJson.Parse(json);
        }

        private TableLayoutPanel Page()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1, Margin = Padding.Empty };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            main.Controls.Add(page);
            return page;
        }

        private static void Row(TableLayoutPanel page, Control control, SizeType style = SizeType.AutoSize, float size = 0)
        {
            int row = page.RowStyles.Count;
            page.RowCount = row + 1;
            page.RowStyles.Add(new RowStyle(style, size));
            page.Controls.Add(control, 0, row);
        }

        private DataGridView List(TableLayoutPanel page, FlowLayoutPanel bar, params string[] fields)
        {
            bar.Controls.Add(ActionButton("Làm mới", async () => { if (refresh != null) await refresh(); }));
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty, BackColor = Color.Transparent };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Row(table, bar);
            var grid = Grid(fields);
            Row(table, grid, SizeType.Percent, 100);
            var surface = ClientTheme.Card(new Padding(10, 6, 10, 10), new Padding(0, 3, 0, 0));
            surface.Controls.Add(table);
            Row(page, surface, SizeType.Percent, 100);
            return grid;
        }

        private static DataGridView Grid(params string[] fields)
        {
            var grid = Theme.Grid();
            foreach (string field in fields)
            {
                var column = grid.Columns[grid.Columns.Add(field, Header(field))];
                if (new[] { "Price", "Total", "Amount", "Revenue", "Expected", "Actual", "Difference", "CashRefunds", "Quantity", "Stock" }.Contains(field))
                {
                    column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                    column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                }
                if (field == "Name") column.FillWeight = 150;
            }
            grid.CellFormatting += (s, e) =>
            {
                if (grid.Columns[e.ColumnIndex].Name != "Status") return;
                var row = grid.Rows[e.RowIndex].Tag as JObject;
                switch (Get(row, "Status"))
                {
                    case "Paid": case "Approved": case "Active": case "Called":
                        e.CellStyle.ForeColor = Theme.Teal;
                        break;
                    case "Voided": case "Rejected": case "Disabled":
                        e.CellStyle.ForeColor = Theme.Danger;
                        break;
                    case "Pending": case "Preparing":
                        e.CellStyle.ForeColor = Color.FromArgb(132, 82, 12);
                        break;
                }
            };
            Theme.EmptyGrid(grid, "Chưa có dữ liệu");
            return grid;
        }

        private static string Header(string field)
        {
            switch (field)
            {
                case "Id": return "Mã"; case "Name": return "Tên"; case "Username": return "Tài khoản";
                case "Status": return "Trạng thái"; case "Role": return "Vai trò"; case "Price": return "Giá / viên";
                case "Stock": return "Tồn (viên)"; case "Ingredients": return "Hoạt chất"; case "Barcode": return "Mã vạch";
                case "Product": return "Thuốc"; case "Batch": return "Số lô"; case "Expiry": return "Hạn dùng";
                case "Quantity": return "Số lượng"; case "Supplier": return "Nhà cung cấp"; case "Customer": return "SĐT khách";
                case "Packages": return "Quy cách"; case "Counter": return "Quầy"; case "Owner": return "Nhân viên"; case "Total": return "Tổng tiền";
                case "At": return "Thời điểm"; case "Day": return "Ngày"; case "Limit": return "Giới hạn";
                case "Used": return "Đã dùng"; case "Active": return "Hiệu lực"; case "Points": return "Điểm"; case "Boxes": return "Hộp nguyên"; case "Blisters": return "Vỉ nguyên"; case "Loose": return "Viên lẻ";
                case "Allergies": return "Dị ứng"; case "Payment": return "Thanh toán"; case "Type": return "Loại";
                case "Details": return "Chi tiết"; case "Kind": return "Loại phiếu"; case "Note": return "Ghi chú";
                case "Number": return "Số thứ tự"; case "Amount": return "Thành tiền"; case "Unit": return "Đơn vị";
                case "Revenue": return "Doanh thu"; case "Orders": return "Hóa đơn"; case "Period": return "Kỳ";
                case "Source": return "Nguồn"; case "Message": return "Nội dung"; case "File": return "Tệp";
                case "From": return "Từ"; case "To": return "Đến"; case "Phone": return "SĐT"; case "Address": return "Địa chỉ";
                case "Percent": return "% Giảm"; case "DecisionNote": return "Phản hồi"; case "Action": return "Thao tác";
                case "Subject": return "Đối tượng"; case "User": return "Nhân viên";
                case "LastSplit": return "Lần tách gần nhất"; case "MinStock": return "Tồn tối thiểu"; case "Rx": return "Kê đơn";
                case "Endpoint": return "IP / cổng"; case "Display": return "Chế độ";
                case "Expected": return "Quỹ dự kiến"; case "Actual": return "Quỹ thực tế"; case "Difference": return "Chênh lệch";
                case "CashRefunds": return "Hoàn tiền mặt"; case "ClosedBy": return "Người đóng";
                case "CloseReason": return "Lý do đóng"; case "RefundAmount": return "Tiền hoàn"; default: return field;
            }
        }

        private static void Fill(DataGridView grid, JToken rows)
        {
            if (grid.IsDisposed) return;
            var selected = Selected(grid);
            string key = Get(selected, "Id");
            grid.Rows.Clear();
            if (!(rows is JArray array)) return;
            foreach (var item in array.OfType<JObject>())
            {
                int index = grid.Rows.Add(grid.Columns.Cast<DataGridViewColumn>().Select(c => (object)Cell(item[c.Name], c.Name)).ToArray());
                grid.Rows[index].Tag = item;
                if (!string.IsNullOrEmpty(key) && key == Get(item, "Id")) grid.CurrentCell = grid.Rows[index].Cells[0];
            }
        }

        private static string Cell(JToken token, string field)
        {
            if (token == null || token.Type == JTokenType.Null) return "";
            if (field == "Kind") return KindName((string)token);
            if (field == "Unit" || field == "Payment" || field == "Role") return DisplayValue((string)token);
            if (field == "Status")
            {
                switch ((string)token)
                {
                    case "Waiting": return "Chờ soạn"; case "Preparing": return "Đang soạn"; case "Called": return "Mời nhận";
                    case "Pending": return "Chờ duyệt"; case "Approved": return "Đã duyệt"; case "Rejected": return "Đã từ chối";
                    case "Paid": return "Đã thanh toán"; case "Voided": return "Đã hủy";
                    case "Active": return "Hoạt động"; case "Disabled": return "Đã khóa";
                }
            }
            if (field == "At" && DateTimeOffset.TryParse((string)token, out var timestamp))
                return timestamp.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM HH:mm");
            if (new[] { "Price", "Total", "Amount", "Revenue" }.Contains(field)) return Money((long)token);
            if (token.Type == JTokenType.Boolean) return (bool)token ? "Có" : "Không";
            return token.ToString();
        }

        internal static string DisplayValue(string value)
        {
            switch (value)
            {
                case "Hop": return "Hộp"; case "Vi": return "Vỉ"; case "Vien": return "Viên";
                case "Cash": return "Tiền mặt"; case "Transfer": return "Chuyển khoản";
                case "Admin": case "Warehouse": case "Pharmacist": return RoleName(value);
                case "Active": return "Hoạt động"; case "Disabled": return "Đã khóa"; case "Pending": return "Chờ duyệt";
                case "Paid": return "Đã thanh toán"; case "Voided": return "Đã hủy";
                case "Open": return "Đang mở"; case "Closed": return "Đã đóng";
                case "true": return "Có"; case "false": return "Không";
                default: return value;
            }
        }

        private static JObject Selected(DataGridView grid) => grid.CurrentRow?.Tag as JObject;
        private static JObject Need(DataGridView grid) => Selected(grid) ?? throw new InvalidOperationException("Chọn một dòng trước.");
        private static string Get(JObject x, string key) => (string)x?[key];
        private static long Value(JToken x, string key) => (long?)x?[key] ?? 0L;
        private static string Money(long value) => value.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫";

        private void Simple(CommandType command, params string[] fields)
        {
            var grid = List(Page(), Theme.Bar(), fields);
            refresh = async () => Fill(grid, await Api(command));
            Listen("ALERTS_CHANGED", "STOCK_CHANGED");
        }

        private static bool Confirm(IWin32Window owner, string prompt) =>
            MessageBox.Show(owner, prompt, "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

        private static Tuple<string, byte[]> PickFile(IWin32Window owner, bool allowPdf)
        {
            using (var dialog = new OpenFileDialog { Filter = allowPdf ? "PNG, JPEG, PDF|*.png;*.jpg;*.jpeg;*.pdf" : "Ảnh PNG hoặc JPEG|*.png;*.jpg;*.jpeg" })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
                using (var input = File.OpenRead(dialog.FileName))
                {
                    if (input.Length == 0 || input.Length > TcpFraming.MaxAttachment) throw new InvalidOperationException("Tệp phải có kích thước từ 1 byte đến 5 MB.");
                    var content = new byte[(int)input.Length];
                    using (var reader = new BinaryReader(input)) content = reader.ReadBytes(content.Length);
                    return Tuple.Create(Path.GetFileName(dialog.FileName), content);
                }
            }
        }

        private async Task Download(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("Phiếu hoặc tin nhắn này chưa có tệp.");
            var packet = await Send(CommandType.FILE, new { Id = id });
            using (var save = new SaveFileDialog { FileName = (string)WireJson.Object(packet.Data)["Name"], Title = "Lưu tệp từ Server" })
                if (save.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(save.FileName, packet.Attachment);
        }
    }
}

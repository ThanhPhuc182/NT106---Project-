using Newtonsoft.Json.Linq;
using PharmacyUi;
using SharedModels;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    internal sealed partial class Dashboard
    {
        private readonly JArray cart = new JArray();
        private string rememberedCounter = "Quầy 1";
        private string customerPhone = "", voucher = "", prescriptionId = "";
        private bool mirrorCart;
        private JObject pendingSale;

        private string PendingSalePath()
        {
            string identity = (socket.Host + ":" + socket.Port + "/" + user.Username).ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                string file = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "") + ".bin";
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pharmacy", "PendingSales", file);
            }
        }

        private JObject ReadPendingSale()
        {
            string path = PendingSalePath();
            if (!File.Exists(path)) return null;
            byte[] data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            return WireJson.Object(Encoding.UTF8.GetString(data));
        }

        private void SavePendingSale(JObject sale)
        {
            string path = PendingSalePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string staging = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(sale.ToString()), null, DataProtectionScope.CurrentUser);
            try
            {
                using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(data, 0, data.Length);
                    output.Flush(true);
                }
                File.Move(staging, path);
            }
            finally { File.Delete(staging); }
        }

        private JObject CartPayload() => new JObject
        {
            ["Items"] = cart.DeepClone(), ["Customer"] = customerPhone.Trim(),
            ["Voucher"] = voucher.Trim(), ["RxId"] = prescriptionId.Trim()
        };

        private void Pos()
        {
            var page = Page();
            var shiftInfo = new AntdUI.Tag { Text = "Chưa mở ca", Width = 165, Height = 32, Radius = 8,
                ForeColor = Theme.Muted, BackColor = Color.White, BorderWidth = 1 };
            var options = Theme.Bar();
            var search = new AntdUI.Input { Dock = DockStyle.Fill, Height = 40, Radius = 8, AllowClear = true,
                PlaceholderText = "Tên thuốc hoặc mã vạch · F2", PlaceholderColor = Theme.Muted, AccessibleName = "Tìm thuốc" };
            var phone = new AntdUI.Input { Dock = DockStyle.Fill, Height = 38, Radius = 8, MaxLength = 16,
                PlaceholderText = "SĐT khách", PlaceholderColor = Theme.Muted, AccessibleName = "Số điện thoại khách" };
            var discount = new AntdUI.Input { Dock = DockStyle.Fill, Height = 38, Radius = 8,
                PlaceholderText = "Mã voucher", PlaceholderColor = Theme.Muted, AccessibleName = "Mã voucher" };
            var rxButton = Theme.Button("Chọn Rx");
            var mirror = new CheckBox { Text = "Đồng bộ màn hình quầy", AutoSize = true, Checked = mirrorCart, Margin = new Padding(8, 6, 4, 8) };
            phone.Text = customerPhone;
            discount.Text = voucher;
            options.Controls.AddRange(new Control[] { shiftInfo, mirror });
            Row(page, options);
            var productGrid = Grid("Id", "Name", "Ingredients", "Price", "Stock");
            var basketGrid = Grid("Name", "Unit", "Quantity");
            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            var catalog = PosPanel(columns, 0, new Padding(0, 0, 8, 0));
            var basket = PosPanel(columns, 1, new Padding(8, 0, 0, 0));
            Row(page, columns, SizeType.Percent, 100);
            Row(catalog, Theme.Label("Danh mục bán hàng", 15, true));
            var lookup = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Height = 46 };
            lookup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lookup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lookup.Controls.Add(search, 0, 0);
            lookup.Controls.Add(ActionButton("Tìm", async () => await refresh()), 1, 0);
            Row(catalog, lookup, SizeType.Absolute, 46);
            Row(catalog, productGrid, SizeType.Percent, 100);
            var catalogActions = Theme.Bar();
            Row(catalog, catalogActions);
            var cartTitle = Theme.Label("Giỏ hàng", 15, true);
            Row(basket, cartTitle);
            var customerFields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Height = 42 };
            customerFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            customerFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            customerFields.Controls.Add(phone, 0, 0);
            customerFields.Controls.Add(discount, 1, 0);
            Row(basket, customerFields, SizeType.Absolute, 42);
            Row(basket, basketGrid, SizeType.Percent, 100);
            var cartActions = Theme.Bar();
            Row(basket, cartActions);

            var warningPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                MinimumSize = new Size(0, 94), Margin = new Padding(0, 4, 0, 4), Visible = false, BackColor = Color.FromArgb(255, 246, 243) };
            warningPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            warningPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var warningTitle = new AntdUI.Alert { Text = "Kiểm tra giỏ hàng", BorderWidth = 0, Radius = 7, Dock = DockStyle.Fill };
            var warning = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, BackColor = warningPanel.BackColor,
                ForeColor = Theme.Danger, Margin = new Padding(9, 2, 6, 5), AccessibleName = "Chi tiết cảnh báo giỏ hàng" };
            warningPanel.Controls.Add(warningTitle, 0, 0);
            warningPanel.Controls.Add(warning, 0, 1);
            Row(basket, warningPanel);
            var summary = Theme.Label("0 ₫", 23, true);
            summary.ForeColor = Theme.Teal;
            var savings = Theme.Label("", 9);
            savings.ForeColor = Theme.Muted;
            var checkoutBar = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 2, Height = 84,
                BackColor = Color.FromArgb(237, 248, 245), Padding = new Padding(10, 6, 6, 5) };
            checkoutBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            checkoutBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var totals = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Margin = Padding.Empty };
            totals.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            totals.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            totals.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var totalCaption = Theme.Label("Tổng cần thu", 9, true);
            totalCaption.Margin = Padding.Empty;
            summary.Margin = Padding.Empty;
            savings.Margin = Padding.Empty;
            totals.Controls.Add(totalCaption, 0, 0);
            totals.Controls.Add(summary, 0, 1);
            totals.Controls.Add(savings, 0, 2);
            checkoutBar.Controls.Add(totals, 0, 0);
            Row(basket, checkoutBar, SizeType.Absolute, 84);
            bool shiftOpen = false;
            Button checkout = null;

            void SetWarning(string text, bool waiting = false)
            {
                warningTitle.Text = waiting ? "Chờ xác nhận giao dịch" : "Kiểm tra giỏ hàng";
                warning.Text = text;
                warningPanel.Visible = text.Length > 0;
            }

            async Task Calculate()
            {
                Fill(basketGrid, cart);
                cartTitle.Text = cart.Count == 0 ? "Giỏ hàng" : "Giỏ hàng · " + cart.Count + " dòng";
                savings.Text = "";
                checkout.Enabled = pendingSale != null || (shiftOpen && cart.Count > 0);
                checkout.Text = pendingSale != null ? "Kiểm tra lại" : "Thanh toán";
                if (pendingSale != null)
                {
                    summary.Text = Money(Value(pendingSale, "Total"));
                    SetWarning("Khoản đã thu đang chờ đối soát. Bấm Kiểm tra lại để xem hóa đơn, gửi lại hoặc xử lý hoàn khoản đã thu.", true);
                    return;
                }
                if (cart.Count == 0)
                {
                    summary.Text = Money(0);
                    SetWarning("");
                    return;
                }
                JObject result;
                try { result = (JObject)await Api(CommandType.QUOTE, CartPayload()); }
                catch (InvalidOperationException ex)
                {
                    checkout.Enabled = false;
                    summary.Text = "—";
                    SetWarning(ex.Message);
                    if (mirrorCart && shiftOpen) await Api(CommandType.DISPLAY, new { Clear = true });
                    return;
                }
                summary.Text = Money(Value(result, "Total"));
                long saved = Value(result, "Subtotal") - Value(result, "Total");
                if (saved > 0) savings.Text = "Đã giảm " + Money(saved);
                string findings = string.Join(Environment.NewLine, result["Findings"].Values<string>());
                SetWarning(findings);
                checkout.Enabled = shiftOpen && findings.Length == 0;
                if (mirrorCart && shiftOpen)
                {
                    try { await Api(CommandType.DISPLAY, CartPayload()); }
                    catch (InvalidOperationException ex) { Say(ex.Message, true); }
                }
            }

            async Task AddProduct()
            {
                EnsureCartEditable();
                var product = Need(productGrid);
                var input = Edit("Thêm " + Get(product, "Name"), null,
                    F("Unit", "Đơn vị", "Vien", "Hop", "Vi", "Vien"), F("Quantity", "Số lượng", "1"));
                if (input == null) return;
                if (!int.TryParse(Get(input, "Quantity"), out int quantity) || quantity < 1) throw new InvalidOperationException("Số lượng phải là số nguyên dương.");
                cart.Add(new JObject { ["Id"] = Guid.NewGuid().ToString("N"), ["Product"] = Get(product, "Id"), ["Name"] = Get(product, "Name"),
                    ["Unit"] = Get(input, "Unit"), ["Quantity"] = quantity });
                await Calculate();
            }

            void EnsureCartEditable()
            {
                if (pendingSale != null || File.Exists(PendingSalePath()))
                    throw new InvalidOperationException("Bấm Thanh toán để xử lý giao dịch đang chờ trước khi sửa giỏ.");
            }

            catalogActions.Controls.AddRange(new Control[] { ActionButton("Thêm vào giỏ", AddProduct, true),
                ActionButton("Yêu cầu tiếp thuốc", async () =>
                {
                    var row = Need(productGrid);
                    await StockForm("Restock", new JObject { ["Product"] = Get(row, "Id") });
                }) });
            cartActions.Controls.AddRange(new Control[] { ActionButton("Bỏ dòng", async () =>
            {
                EnsureCartEditable();
                Need(basketGrid).Remove();
                if (mirrorCart && cart.Count == 0) await Api(CommandType.DISPLAY, new { Clear = true });
                await Calculate();
            }), rxButton, ActionButton("Gửi ảnh Rx", async () =>
            {
                EnsureCartEditable();
                if (cart.Count == 0) throw new InvalidOperationException("Thêm thuốc vào giỏ trước.");
                var file = PickFile(this, false);
                if (file == null) return;
                var input = CartPayload();
                input["FileName"] = file.Item1;
                var result = (JObject)await Api(CommandType.RX_SUBMIT, input, file.Item2);
                prescriptionId = Get(result, "Id");
                rxButton.Text = "Rx đã chọn";
                Say("Đã gửi ảnh đơn đến quản lý. Mã phiếu " + prescriptionId);
                await Calculate();
            }) });

            checkout = ActionButton("Thanh toán", async () =>
            {
                pendingSale = ReadPendingSale();
                JObject invoice = null;
                if (pendingSale != null)
                {
                    string id = Get(pendingSale, "Id");
                    var status = (JObject)await Api(CommandType.SALE_RESOLVE, new { Id = id });
                    if (Get(status, "Resolution") == "Pending")
                    {
                        var action = Edit("Xử lý giao dịch đang chờ", null,
                            F("Action", "Thao tác", "Gửi lại giao dịch", "Gửi lại giao dịch", "Khóa để hoàn khoản đã thu"));
                        if (action == null) return;
                        if (Get(action, "Action") == "Khóa để hoàn khoản đã thu")
                        {
                            var cancel = (JObject)pendingSale.DeepClone();
                            cancel["Resolution"] = "Cancel";
                            status = (JObject)await Api(CommandType.SALE_RESOLVE, cancel);
                        }
                    }
                    if (Get(status, "Resolution") == "AwaitingRefund")
                    {
                        var confirmation = Edit("Giao dịch đã khóa • " + Money(Value(status, "Paid")), null,
                            Bool("Confirmed", "Đã hoàn đúng khoản thực nhận cho khách", false),
                            F("Note", "Ghi chú đối soát hoặc mã tham chiếu hoàn tiền"));
                        if (confirmation == null || (bool?)confirmation["Confirmed"] != true) return;
                        status = (JObject)await Api(CommandType.SALE_RESOLVE,
                            new { Id = id, Resolution = "ConfirmRefund", Note = Get(confirmation, "Note") });
                    }
                    if (Get(status, "Resolution") == "Refunded")
                    {
                        File.Delete(PendingSalePath());
                        pendingSale = null;
                        await Calculate();
                        Say("Đã đối soát khoản hoàn cho giao dịch " + id);
                        return;
                    }
                    invoice = status["Invoice"] as JObject;
                }
                else
                {
                    if (cart.Count == 0) throw new InvalidOperationException("Giỏ hàng đang trống.");
                    var shift = await Api(CommandType.SHIFT);
                    if ((string)shift["Status"] != "Open") throw new InvalidOperationException("Cần mở ca trước khi thanh toán.");
                    var payload = CartPayload();
                    var quote = (JObject)await Api(CommandType.QUOTE, payload);
                    var findings = quote["Findings"] as JArray;
                    if (findings != null && findings.Count > 0)
                    {
                        SetWarning(string.Join(Environment.NewLine, findings.Values<string>()));
                        throw new InvalidOperationException("Xử lý các cảnh báo trong giỏ trước khi thanh toán.");
                    }

                    long total = Value(quote, "Total");
                    var payment = Edit("Ghi nhận khoản đã thu • " + Money(total) + " • Chỉ trả tiền thừa khi có hóa đơn", null,
                        F("Payment", "Hình thức", "Cash", "Cash", "Transfer", "Card"),
                        F("Paid", "Số tiền thực nhận (VND)", total.ToString()));
                    if (payment == null) return;
                    string method = Get(payment, "Payment");
                    if (!long.TryParse(Get(payment, "Paid"), out long paid) || paid < total || (method != "Cash" && paid != total))
                        throw new InvalidOperationException("Tiền mặt phải đủ tổng tiền. Thẻ và chuyển khoản phải khớp tổng tiền.");

                    payload["Id"] = Guid.NewGuid().ToString("N");
                    payload["ShiftId"] = (string)shift["Id"];
                    payload["Total"] = total;
                    payload["Payment"] = method;
                    payload["Paid"] = paid;
                    payload["Mirror"] = mirrorCart;
                    SavePendingSale(payload);
                    pendingSale = payload;
                }

                if (invoice == null)
                {
                    await Calculate();
                    Packet response;
                    try { response = await socket.RequestAsync(CommandType.SALE, pendingSale); }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("Chưa rõ kết quả. Bấm Kiểm tra lại để đối soát cùng mã giao dịch.", ex);
                    }
                    if (!response.Success)
                    {
                        SetWarning(response.Message + "\nKhoản đã thu vẫn được lưu. Bấm Kiểm tra lại để đối soát.", true);
                        throw new InvalidOperationException(response.Message);
                    }
                    invoice = WireJson.Object(response.Data);
                }
                File.Delete(PendingSalePath());
                pendingSale = null;
                if (IsDisposed) return;

                cart.Clear();
                prescriptionId = "";
                rxButton.Text = "Chọn Rx";

                await Calculate();
                long change = Value(invoice, "Change");
                string msg = "Hóa đơn " + Get(invoice, "Id") + " • " + DisplayValue(Get(invoice, "Status"));
                if (change > 0 && Get(invoice, "Status") == "Paid") msg += " • Tiền thừa " + Money(change);
                Say(msg);
            }, true);
            checkout.MinimumSize = new Size(112, 42);
            checkout.Anchor = AnchorStyles.Right;
            checkout.Enabled = false;
            checkoutBar.Controls.Add(checkout, 1, 0);

            var shortcuts = new ToolTip();
            shortcuts.SetToolTip(search, "F2 · Tìm thuốc");
            shortcuts.SetToolTip(checkout, "F9 · Thanh toán hoặc kiểm tra giao dịch");
            KeyEventHandler posKeys = (s, e) =>
            {
                if (busy || !page.Visible) return;
                if (e.KeyCode == Keys.F2) search.Focus();
                else if (e.KeyCode == Keys.F9) checkout.PerformClick();
                else return;
                e.SuppressKeyPress = true;
            };
            KeyDown += posKeys;
            page.Disposed += (s, e) => { KeyDown -= posKeys; shortcuts.Dispose(); };

            productGrid.CellDoubleClick += async (s, e) => { if (e.RowIndex >= 0) await Run(AddProduct); };
            rxButton.Text = prescriptionId.Length == 0 ? "Chọn Rx" : "Rx đã chọn";
            rxButton.Click += async (s, e) => await Run(async () =>
            {
                EnsureCartEditable();
                var rows = (JArray)await Api(CommandType.APPROVALS);
                string id = ChooseRx(rows);
                if (id == null) return;
                prescriptionId = id;
                rxButton.Text = id.Length == 0 ? "Chọn Rx" : "Rx đã chọn";
                await Calculate();
            });
            search.KeyDown += async (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                await Run(async () =>
                {
                    await refresh();
                    if (productGrid.Rows.Count == 1 && string.Equals(Get(Selected(productGrid), "Barcode"), search.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                        await AddProduct();
                }, true);
            };
            phone.TextChanged += (s, e) => { customerPhone = phone.Text; dirty = true; };
            discount.TextChanged += (s, e) => { voucher = discount.Text; dirty = true; };
            mirror.CheckedChanged += async (s, e) =>
            {
                mirrorCart = mirror.Checked;
                if (busy) { dirty = true; return; }
                await Run(async () =>
                {
                    if (mirrorCart) await Calculate();
                    else await Api(CommandType.DISPLAY, new { Clear = true });
                });
            };
            refresh = async () =>
            {
                pendingSale = ReadPendingSale();
                var shift = await Api(CommandType.SHIFT);
                shiftOpen = (string)shift["Status"] == "Open";
                if (shiftOpen) rememberedCounter = (string)shift["Counter"];
                shiftInfo.Text = shiftOpen ? "Ca mở · " + rememberedCounter : "Chưa mở ca";
                shiftInfo.ForeColor = shiftOpen ? Theme.Teal : Theme.Muted;
                shiftInfo.BackColor = shiftOpen ? Color.FromArgb(224, 246, 239) : Color.White;
                mirror.Enabled = shiftOpen;
                var drugs = (JArray)await Api(CommandType.PRODUCTS, new { Search = search.Text });
                Fill(productGrid, new JArray(drugs.OfType<JObject>().Where(p => (bool?)p["Active"] == true)));
                await Calculate();
            };
            Listen("STOCK_CHANGED", "APPROVALS_CHANGED", "INVOICES_CHANGED");
        }

        private string ChooseRx(JArray rows)
        {
            using (var form = new Form())
            {
                Theme.Window(form, "Chọn đơn thuốc đã gửi", 860, 470);
                var grid = Grid("Status", "Customer", "At", "Note", "Id");
                var panel = Theme.Bar();
                panel.Dock = DockStyle.Bottom;
                string result = null;
                panel.Controls.Add(Theme.Button("Dùng phiếu đã chọn", (s, e) =>
                {
                    var row = Selected(grid);
                    if (row == null) return;
                    result = Get(row, "Id");
                    form.Close();
                }));
                panel.Controls.Add(Theme.Button("Bỏ chọn Rx", (s, e) => { result = ""; form.Close(); }));
                form.Controls.Add(grid);
                form.Controls.Add(panel);
                Fill(grid, new JArray(rows.OfType<JObject>().Where(x => Get(x, "Kind") == "Rx" && Get(x, "Status") == "Approved" &&
                    Get(x, "Day") == PharmacyTime.BusinessDay && (bool?)x["Consumed"] != true)));
                form.ShowDialog(this);
                return result;
            }
        }

        private static TableLayoutPanel PosPanel(TableLayoutPanel columns, int column, Padding margin)
        {
            var surface = ClientTheme.Card(new Padding(12), margin);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty, BackColor = Color.Transparent };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            surface.Controls.Add(layout);
            columns.Controls.Add(surface, column, 0);
            return layout;
        }

        private void ManageShifts()
        {
            var bar = Theme.Bar();
            DataGridView grid = null;
            bar.Controls.Add(ActionButton("Đóng ca thay nhân viên", async () =>
            {
                var row = Need(grid);
                if (Get(row, "Status") != "Open") throw new InvalidOperationException("Ca này đã đóng.");
                var data = Edit("Đóng ca tại " + Get(row, "Counter"), null,
                    F("Actual", "Tiền mặt kiểm đếm (VND)"), F("Reason", "Lý do đóng ca"));
                if (data == null) return;
                data["Id"] = Get(row, "Id");
                await Api(CommandType.SHIFT_CLOSE, data);
                await refresh();
            }));
            grid = List(Page(), bar, "Counter", "Owner", "Status", "Expected", "Actual", "Difference", "CashRefunds", "ClosedBy", "CloseReason");
            refresh = async () => Fill(grid, await Api(CommandType.SHIFTS));
            Listen("INVOICES_CHANGED");
        }

        private void ShiftPage()
        {
            var page = Page();
            var detail = Theme.Label("", 14);
            var bar = Theme.Bar();
            bar.Controls.AddRange(new Control[] { ActionButton("Mở ca", async () =>
            {
                var data = Edit("Mở ca làm việc", null, F("Counter", "Mã / tên quầy", rememberedCounter), F("Opening", "Quỹ đầu ca (VND)", "0"));
                if (data == null) return;
                await Api(CommandType.SHIFT_OPEN, data);
                await refresh();
            }), ActionButton("Chốt ca", async () =>
            {
                var current = await Api(CommandType.SHIFT);
                var input = Edit("Tiền mặt dự kiến " + Money(Value(current, "Expected")), null, F("Actual", "Quỹ tiền mặt thực tế (VND)"));
                if (input == null) return;
                await Api(CommandType.SHIFT_CLOSE, input);
                await refresh();
            }) });
            Row(page, bar);
            Row(page, detail);
            refresh = async () =>
            {
                var shift = await Api(CommandType.SHIFT);
                bool open = (string)shift["Status"] == "Open";
                if (open) rememberedCounter = (string)shift["Counter"];
                detail.Text = open ? "Đang mở tại " + rememberedCounter + "\n\nQuỹ đầu ca " + Money(Value(shift, "Opening")) +
                    "\nDoanh thu ca " + Money(Value(shift, "Revenue")) + "\nTiền mặt dự kiến " + Money(Value(shift, "Expected")) : "Chưa có ca đang mở.";
                if (!open && shift["Ended"] != null)
                    detail.Text = "Ca gần nhất đã đóng tại " + (string)shift["Counter"] + "  •  Chênh lệch " + Money(Value(shift, "Difference")) +
                        "\n\nQuỹ đầu ca " + Money(Value(shift, "Opening")) + "\nTiền mặt dự kiến " + Money(Value(shift, "Expected")) +
                        "\nTiền mặt thực tế " + Money(Value(shift, "Actual")) + "\nDoanh thu ca " + Money(Value(shift, "Revenue"));
            };
            Listen("INVOICES_CHANGED");
        }
    }
}

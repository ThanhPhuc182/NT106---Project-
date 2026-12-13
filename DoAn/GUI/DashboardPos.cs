using Newtonsoft.Json.Linq;
using PharmacyUi;
using SharedModels;
using System;
using System.Drawing;
using System.Linq;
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
        private bool holdingPaidDisplay;
        private int paidDisplaySeq;

        private JObject CartPayload() => new JObject
        {
            ["Items"] = cart.DeepClone(), ["Customer"] = customerPhone.Trim(),
            ["Voucher"] = voucher.Trim(), ["RxId"] = prescriptionId.Trim()
        };

        private void Pos()
        {
            var page = Page();
            var options = Theme.Bar();
            var search = SearchBox(195);
            var phone = SearchBox(125);
            var discount = SearchBox(103);
            var rxButton = Theme.Button("Chọn Rx");
            var mirror = new CheckBox { Text = "Đồng bộ màn hình quầy", AutoSize = true, Checked = mirrorCart, Margin = new Padding(8, 6, 4, 8) };
            phone.Text = customerPhone;
            discount.Text = voucher;
            options.Controls.AddRange(new Control[] { Theme.Label("Tìm thuốc"), search, ActionButton("Tìm", async () => await refresh()),
                Theme.Label("SĐT"), phone, Theme.Label("Voucher"), discount, rxButton, mirror });
            Row(page, options);
            var productGrid = Grid("Id", "Name", "Ingredients", "Price", "Stock");
            var basketGrid = Grid("Name", "Unit", "Quantity");
            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            columns.Controls.Add(PosPanel("Thuốc đang bán", productGrid), 0, 0);
            columns.Controls.Add(PosPanel("Giỏ hàng", basketGrid), 1, 0);
            Row(page, columns, SizeType.Percent, 100);
            var controls = Theme.Bar();
            var warning = new Label { AutoSize = false, Dock = DockStyle.Fill, ForeColor = Theme.Danger, Padding = new Padding(6, 5, 0, 0) };
            var summary = Theme.Label("0 ₫", 22, true);
            Row(page, controls);
            Row(page, summary);
            Row(page, warning, SizeType.Absolute, 75);

            async Task Calculate()
            {
                Fill(basketGrid, cart);
                if (cart.Count == 0)
                {
                    summary.Text = Money(0);
                    warning.Text = "";
                    if (mirrorCart && !holdingPaidDisplay) await Api(CommandType.DISPLAY, new { Clear = true });
                    return;
                }
                holdingPaidDisplay = false;
                var result = (JObject)await Api(CommandType.QUOTE, CartPayload());
                summary.Text = Money(Value(result, "Total"));
                long saved = Value(result, "Subtotal") - Value(result, "Total");
                if (saved > 0) summary.Text += "   •   Giảm " + Money(saved);
                warning.Text = string.Join("\n", result["Findings"].Values<string>());
                if (mirrorCart)
                {
                    try { await Api(CommandType.DISPLAY, CartPayload()); }
                    catch (InvalidOperationException ex) { Say(ex.Message, true); }
                }
            }

            async Task AddProduct()
            {
                var product = Need(productGrid);
                var input = Edit("Thêm " + Get(product, "Name"), null,
                    F("Unit", "Đơn vị", "Vien", "Hop", "Vi", "Vien"), F("Quantity", "Số lượng", "1"));
                if (input == null) return;
                if (!int.TryParse(Get(input, "Quantity"), out int quantity) || quantity < 1) throw new InvalidOperationException("Số lượng phải là số nguyên dương.");
                cart.Add(new JObject { ["Id"] = Guid.NewGuid().ToString("N"), ["Product"] = Get(product, "Id"), ["Name"] = Get(product, "Name"),
                    ["Unit"] = Get(input, "Unit"), ["Quantity"] = quantity });
                await Calculate();
            }

            controls.Controls.AddRange(new Control[] { ActionButton("Thêm thuốc", AddProduct), ActionButton("Bỏ dòng", async () =>
            {
                Need(basketGrid).Remove();
                await Calculate();
            }), ActionButton("Tính lại", async () => { await Calculate(); }), ActionButton("Gửi ảnh Rx", async () =>
            {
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
            }), ActionButton("Yêu cầu tiếp thuốc", async () =>
            {
                var row = Need(productGrid);
                await StockForm("Restock", new JObject { ["Product"] = Get(row, "Id") });
            }) });

            controls.Controls.Add(ActionButton("Thanh toán", async () =>
            {
                if (cart.Count == 0) throw new InvalidOperationException("Giỏ hàng đang trống.");

                var quote = (JObject)await Api(CommandType.QUOTE, CartPayload());
                var findings = quote["Findings"] as JArray;
                if (findings != null && findings.Count > 0)
                    throw new InvalidOperationException(string.Join("\n", findings.Value<string>()));

                long total = Value(quote, "Total");

                var payment = Edit("Thanh toán • Tổng " + Money(total), null,
                    F("Payment", "Hình thức", "Cash", "Transfer", "Card", "Cash"),
                    F("Paid", "Khách đưa (VND)", total.ToString()));
                if (payment == null) return;

                if (!long.TryParse(Get(payment, "Paid"), out long paid) || paid < total)
                    throw new InvalidOperationException("Số tiền khách đưa phải lớn hơn hoặc bằng " + Money(total) + ".");

                var payload = CartPayload();
                payload["Id"] = Guid.NewGuid().ToString("N");
                payload["Total"] = total;
                payload["Payment"] = Get(payment, "Payment");
                payload["Paid"] = paid;

                var invoice = (JObject)await Api(CommandType.SALE, payload);
                long change = paid - total;

                var paidDisplay = CartPayload();
                paidDisplay["Payment"] = Get(payment, "Payment");
                paidDisplay["Paid"] = paid;
                paidDisplay["Status"] = "Paid";

                cart.Clear();
                prescriptionId = "";
                rxButton.Text = "Chọn Rx";

                if (mirrorCart)
                {
                    holdingPaidDisplay = true;
                    int seq = ++paidDisplaySeq;
                    await Api(CommandType.DISPLAY, paidDisplay);
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(5000);
                        if (!IsDisposed)
                        {
                            BeginInvoke((Action)(async () =>
                            {
                                if (!IsDisposed && holdingPaidDisplay && paidDisplaySeq == seq && cart.Count == 0)
                                {
                                    holdingPaidDisplay = false;
                                    if (mirrorCart)
                                    {
                                        try { await Api(CommandType.DISPLAY, new { Clear = true }); }
                                        catch { }
                                    }
                                }
                            }));
                        }
                    });
                }

                await refresh();

                string msg = "Thanh toán thành công! Mã HĐ: " + Get(invoice, "Id");
                if (change > 0) msg += ". Tiền thừa: " + Money(change);
                Say(msg);
            }));

            productGrid.CellDoubleClick += async (s, e) => { if (e.RowIndex >= 0) await Run(AddProduct); };
            rxButton.Text = prescriptionId.Length == 0 ? "Chọn Rx" : "Rx đã chọn";
            rxButton.Click += async (s, e) => await Run(async () =>
            {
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
                var shift = await Api(CommandType.SHIFT);
                if ((string)shift["Status"] == "Open") rememberedCounter = (string)shift["Counter"];
                mirror.Enabled = (string)shift["Status"] == "Open";
                var drugs = (JArray)await Api(CommandType.PRODUCTS, new { Search = search.Text });
                Fill(productGrid, new JArray(drugs.OfType<JObject>().Where(p => (bool?)p["Active"] == true)));
                await Calculate();
            };
            Listen("STOCK_CHANGED", "APPROVALS_CHANGED");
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

        private static Control PosPanel(string title, DataGridView grid)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, BackColor = Color.White, Padding = new Padding(8) };
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.Controls.Add(Theme.Label(title, 13, true), 0, 0);
            panel.Controls.Add(grid, 0, 1);
            return panel;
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

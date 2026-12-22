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
        private static Label Metric(TableLayoutPanel cards, int column, string caption)
        {
            var surface = ClientTheme.Card(new Padding(14, 10, 12, 8),
                new Padding(0, 0, column == cards.ColumnCount - 1 ? 0 : 12, 0));
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, BackColor = Color.Transparent };
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var value = Theme.Label("—", 22, true);
            value.ForeColor = Theme.Teal;
            var name = Theme.Label(caption, 10, true);
            name.ForeColor = Theme.Muted;
            card.Controls.Add(name, 0, 0);
            card.Controls.Add(value, 0, 1);
            surface.Controls.Add(card);
            cards.Controls.Add(surface, column, 0);
            return value;
        }

        private static TableLayoutPanel Cards(int count)
        {
            var cards = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = count };
            for (int i = 0; i < count; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / count));
            return cards;
        }

        private void Overview(bool cashier)
        {
            var page = Page();
            var cards = Cards(3);
            var orders = Metric(cards, 0, cashier ? "Hóa đơn của tôi" : "Hóa đơn đã ghi nhận");
            var today = Metric(cards, 1, "Doanh thu thuần hôm nay");
            var revenue = Metric(cards, 2, "Tổng doanh thu thuần");
            Row(page, cards, SizeType.Absolute, 107);
            Row(page, Theme.Label("Hóa đơn gần đây", 15, true));
            var grid = List(page, Theme.Bar(), "At", "Customer", "Owner", "Total", "Payment", "Status");
            refresh = async () =>
            {
                var report = await Api(CommandType.REPORT);
                orders.Text = Value(report, "Orders").ToString("N0");
                today.Text = Money(Value(report, "Today"));
                revenue.Text = Money(Value(report, "Revenue"));
                Fill(grid, await Api(CommandType.INVOICES));
            };
            Listen("INVOICES_CHANGED");
        }

        private void WarehouseOverview()
        {
            var page = Page();
            var cards = Cards(3);
            var products = Metric(cards, 0, "Thuốc đang kinh doanh");
            var lotCount = Metric(cards, 1, "Lô còn hàng");
            var alerts = Metric(cards, 2, "Cảnh báo kho");
            Row(page, cards, SizeType.Absolute, 107);
            Row(page, Theme.Label("Cảnh báo tồn kho và hạn dùng", 15, true));
            var grid = List(page, Theme.Bar(), "Type", "Product", "Details");
            refresh = async () =>
            {
                var drugs = (JArray)await Api(CommandType.PRODUCTS);
                var lots = (JArray)await Api(CommandType.LOTS);
                var current = (JArray)await Api(CommandType.ALERTS);
                products.Text = drugs.Count(x => (bool?)x["Active"] == true).ToString("N0");
                lotCount.Text = lots.Count(x => Value(x, "Quantity") > 0).ToString("N0");
                alerts.Text = current.Count.ToString("N0");
                Fill(grid, current);
            };
            Listen("STOCK_CHANGED", "ALERTS_CHANGED");
        }

        private void Invoices()
        {
            var bar = Theme.Bar();
            var from = SearchBox(103);
            var to = SearchBox(103);
            var customer = SearchBox(125);
            var counter = SearchBox(95);
            var page = Theme.Label("");
            const int pageSize = 50;
            int offset = 0;
            DataGridView grid = null;
            var previous = ActionButton("Trang trước", async () => { offset -= pageSize; await refresh(); });
            var next = ActionButton("Trang sau", async () => { offset += pageSize; await refresh(); });
            bar.Controls.AddRange(new Control[] { Theme.Label("Từ ngày"), from, Theme.Label("Đến ngày"), to, Theme.Label("SĐT"), customer,
                ActionButton("Xem hóa đơn", () => ShowInvoice(Get(Need(grid), "Id"))),
                ActionButton("Nhận thuốc trả", async () => await RequestReturnedStock(Get(Need(grid), "Id"))),
                ActionButton("Yêu cầu hủy", async () =>
                {
                    var row = Need(grid);
                    var input = Edit("Yêu cầu hủy hóa đơn", null, F("Note", "Lý do hủy"));
                    if (input == null) return;
                    await Api(CommandType.VOID_REQUEST, new { Id = Get(row, "Id"), Note = Get(input, "Note") });
                    Say("Đã gửi yêu cầu hủy đến quản lý.");
                }) });
            bar.Controls.AddRange(new Control[] { Theme.Label("Quầy"), counter, previous, page, next });
            grid = List(Page(), bar, "Day", "Id", "Customer", "Owner", "Counter", "Total", "Payment", "Status");
            grid.CellDoubleClick += async (s, e) => { if (e.RowIndex >= 0) await Run(() => ShowInvoice(Get(Need(grid), "Id"))); };
            refresh = async () =>
            {
                while (true)
                {
                    var rows = (JArray)await Api(CommandType.INVOICES, new { From = from.Text, To = to.Text,
                        Customer = customer.Text, Counter = counter.Text, Limit = pageSize + 1, Offset = offset });
                    if (rows.Count > 0 || offset == 0)
                    {
                        Fill(grid, new JArray(rows.Take(pageSize)));
                        previous.Enabled = offset > 0;
                        next.Enabled = rows.Count > pageSize;
                        page.Text = "Trang " + (offset / pageSize + 1);
                        break;
                    }
                    offset -= pageSize;
                }
            };
            foreach (var filter in new[] { from, to, customer, counter })
                filter.TextChanged += (s, e) => { offset = 0; previous.Enabled = false; next.Enabled = false; };
            Listen("INVOICES_CHANGED");
        }

        private async Task RequestReturnedStock(string id)
        {
            var invoice = (JObject)await Api(CommandType.INVOICE, new { Id = id });
            if (Get(invoice, "Status") != "Voided" || (bool?)invoice["SeparateStockReturn"] != true)
                throw new InvalidOperationException("Chỉ lập phiếu cho hóa đơn đã hủy theo quy trình nhận hàng riêng.");
            var lots = invoice["Allocations"]?.OfType<JObject>().Select(x => Get(x, "Lot")).Distinct().ToArray();
            if (lots == null || lots.Length == 0) throw new InvalidOperationException("Hóa đơn không có lô để nhận lại.");
            var input = Edit("Lập phiếu nhận thuốc trả", null, F("Lot", "Mã thuốc | số lô", lots[0], lots),
                F("Boxes", "Hộp nguyên", "0"), F("Blisters", "Vỉ nguyên", "0"), F("Loose", "Viên lẻ", "0"),
                Bool("Restockable", "Đủ điều kiện nhập lại kho", false), F("Note", "Tình trạng thuốc / lý do"));
            if (input == null) return;
            input["Kind"] = "SaleReturn";
            input["Invoice"] = id;
            await Api(CommandType.APPROVAL_CREATE, input);
            Say("Đã gửi phiếu nhận thuốc trả để quản lý duyệt.");
        }

        private async Task ShowInvoice(string id)
        {
            var invoice = (JObject)await Api(CommandType.INVOICE, new { Id = id });
            var lines = invoice["Lines"].OfType<JObject>().Select(x => new[]
            {
                Get(x, "Product"), Get(x, "Name"), Get(x, "Packages"), Value(x, "Quantity").ToString(),
                Money(Value(x, "Price")), Money(Value(x, "Amount"))
            }).ToList();
            string paymentDetails = Get(invoice, "Day") + " • " + Get(invoice, "Owner") +
                " • " + Cell(invoice["Status"], "Status") + " • Tổng tiền " + Money(Value(invoice, "Total"));
            if (invoice["Paid"] != null && invoice["Paid"].Type != JTokenType.Null)
                paymentDetails += " • Đã thu " + Money(Value(invoice, "Paid")) + " • Thối " + Money(Value(invoice, "Change"));
            if (invoice["RefundedOn"] != null)
                paymentDetails += " • Hoàn " + Money(Value(invoice, "RefundAmount")) + " ngày " + Get(invoice, "RefundedOn");
            var document = new TabularDocument("Hóa đơn " + id, paymentDetails,
                new[] { "Mã thuốc", "Thuốc", "Quy cách", "Số viên", "Giá / viên", "Thành tiền" }, lines);
            using (var form = new Form())
            {
                Theme.Window(form, "Hóa đơn bán lẻ", 1010, 580);
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18) };
                Row(layout, Theme.Label("Hóa đơn bán lẻ", 19, true));
                Row(layout, Theme.Label(document.Subtitle));
                Row(layout, Theme.Label(id, 10));
                var grid = Grid("Product", "Name", "Packages", "Quantity", "Price", "Amount");
                Fill(grid, invoice["Lines"]);
                Row(layout, grid, SizeType.Percent, 100);
                var buttons = Theme.Bar();
                buttons.Controls.Add(Theme.Button("In hóa đơn", (s, e) => ExportSafe(form, () => document.Print(form))));
                buttons.Controls.Add(Theme.Button("Lưu PDF", (s, e) => ExportSafe(form, () => document.Pdf(form, "HoaDon-" + id))));
                Row(layout, buttons);
                form.Controls.Add(layout);
                form.ShowDialog(this);
            }
        }

        private void Reports()
        {
            var bar = Theme.Bar();
            var start = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = PharmacyTime.Today.AddDays(-29), Width = 116 };
            var end = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = PharmacyTime.Today, Width = 116 };
            var period = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
            var counter = SearchBox(95);
            period.Items.AddRange(new object[] { "Theo ngày", "Theo tháng" });
            period.SelectedIndex = 0;
            var page = Page();
            var summary = Theme.Label("", 15, true);
            var chart = new RevenueChart();
            var top = Grid("Product", "Name", "Quantity", "Revenue");
            TabularDocument revenueDoc = null, topDoc = null;
            bar.Controls.AddRange(new Control[] { start, end, period, Theme.Label("Quầy"), counter, ActionButton("Xem", async () => await refresh()),
                ActionButton("Xuất Excel", () =>
                {
                    if (revenueDoc != null) TabularDocument.Excel(this, revenueDoc, topDoc);
                    return Task.CompletedTask;
                }), ActionButton("Xuất PDF", () =>
                {
                    if (revenueDoc != null) revenueDoc.Pdf(this, "BaoCaoDoanhThu", topDoc);
                    return Task.CompletedTask;
                }) });
            Row(page, bar);
            Row(page, summary);
            Row(page, chart, SizeType.Percent, 53);
            Row(page, Theme.Label("Thuốc bán chạy theo số viên", 13, true));
            Row(page, top, SizeType.Percent, 47);
            refresh = async () =>
            {
                string from = start.Value.ToString("yyyy-MM-dd"), to = end.Value.ToString("yyyy-MM-dd");
                string selectedCounter = counter.Text.Trim();
                string range = from + " → " + to + (selectedCounter.Length > 0 ? "   |   Quầy " + selectedCounter : "");
                var report = await Api(CommandType.REPORT, new { From = from, To = to, Counter = selectedCounter,
                    Group = period.SelectedIndex == 1 ? "Month" : "Day" });
                summary.Text = Value(report, "Orders") + " hóa đơn   •   Thuần " + Money(Value(report, "Revenue")) +
                    "   •   Hoàn " + Money(Value(report, "Refunds"));
                var series = (JArray)report["Series"];
                chart.SetSeries(series);
                Fill(top, report["Top"]);
                revenueDoc = new TabularDocument("Doanh thu", range + "   |   " + summary.Text,
                    new[] { "Kỳ", "Hóa đơn", "Bán (VND)", "Hoàn (VND)", "Thuần (VND)" },
                    series.OfType<JObject>().Select(x => new[] { Get(x, "Period"), Value(x, "Orders").ToString(),
                        Value(x, "Gross").ToString(), Value(x, "Refunds").ToString(), Value(x, "Revenue").ToString() }).ToList(), 1, 2, 3, 4);
                topDoc = new TabularDocument("Thuốc bán chạy", range,
                    new[] { "Mã thuốc", "Tên", "Số lượng", "Doanh thu trước CK chung" },
                    report["Top"].OfType<JObject>().Select(x => new[] { Get(x, "Product"), Get(x, "Name"), Value(x, "Quantity").ToString(), Value(x, "Revenue").ToString() }).ToList(), 2, 3);
            };
            Listen("INVOICES_CHANGED");
        }

        private static void ExportSafe(Form owner, Action action)
        {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(owner, ex.Message, "Xuất tài liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private sealed class RevenueChart : Control
        {
            private JObject[] series = Array.Empty<JObject>();
            public RevenueChart() { Dock = DockStyle.Fill; BackColor = Color.White; DoubleBuffered = true; ResizeRedraw = true; }

            public void SetSeries(JArray input)
            {
                series = input.OfType<JObject>().Reverse().Take(21).Reverse().ToArray();
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                using (var text = new SolidBrush(Theme.Ink))
                using (var bars = new SolidBrush(Theme.Teal))
                using (var axis = new Pen(Theme.Paper, 2))
                {
                    g.DrawString(series.Length == 0 ? "Chưa có doanh thu trong kỳ" : "Doanh thu • tối đa 21 kỳ gần nhất có giao dịch", Font, text, 12, 11);
                    if (series.Length == 0 || Width < 100 || Height < 105) return;
                    float bottom = Height - 32, width = (Width - 48f) / series.Length;
                    long min = Math.Min(0, series.Min(x => Value(x, "Revenue")));
                    long max = Math.Max(0, series.Max(x => Value(x, "Revenue")));
                    float scale = (bottom - 40) / (float)Math.Max(1, max - min);
                    float y = bottom + min * scale;
                    g.DrawLine(axis, 18, y, Width - 12, y);
                    for (int i = 0; i < series.Length; i++)
                    {
                        float x = 22 + i * width, h = Value(series[i], "Revenue") * scale;
                        g.FillRectangle(bars, x, y - Math.Max(0, h), Math.Min(70, width * .66f), Math.Abs(h));
                        if (width >= 75 || i % (width < 45 ? 4 : 2) == 0)
                            g.DrawString(Get(series[i], "Period").Substring(5), Font, text, x, bottom + 5);
                    }
                }
            }
        }
    }
}

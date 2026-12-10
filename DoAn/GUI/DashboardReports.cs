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
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Teal, Margin = new Padding(0, 0, 12, 0), Padding = new Padding(16, 10, 8, 5), RowCount = 2, ColumnCount = 1 };
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            var value = Theme.Label("…", 21, true);
            value.ForeColor = Color.White;
            var name = Theme.Label(caption, 10);
            name.ForeColor = Theme.Mint;
            card.Controls.Add(value, 0, 0);
            card.Controls.Add(name, 0, 1);
            cards.Controls.Add(card, column, 0);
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
            var orders = Metric(cards, 0, cashier ? "Hóa đơn của tôi" : "Hóa đơn đã thanh toán");
            var today = Metric(cards, 1, "Doanh thu hôm nay");
            var revenue = Metric(cards, 2, "Tổng doanh thu");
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
            DataGridView grid = null;
            bar.Controls.AddRange(new Control[] { Theme.Label("Từ ngày"), from, Theme.Label("Đến ngày"), to, Theme.Label("SĐT"), customer,
                ActionButton("Xem hóa đơn", () => ShowInvoice(Get(Need(grid), "Id"))),
                ActionButton("Yêu cầu hủy", async () =>
                {
                    var row = Need(grid);
                    var input = Edit("Yêu cầu hủy hóa đơn", null, F("Note", "Lý do hủy"));
                    if (input == null) return;
                    await Api(CommandType.VOID_REQUEST, new { Id = Get(row, "Id"), Note = Get(input, "Note") });
                    Say("Đã gửi yêu cầu hủy đến quản lý.");
                }) });
            grid = List(Page(), bar, "Day", "Id", "Customer", "Owner", "Total", "Payment", "Status");
            grid.CellDoubleClick += async (s, e) => { if (e.RowIndex >= 0) await Run(() => ShowInvoice(Get(Need(grid), "Id"))); };
            refresh = async () => Fill(grid, await Api(CommandType.INVOICES, new { From = from.Text, To = to.Text, Customer = customer.Text }));
            Listen("INVOICES_CHANGED");
        }

        private async Task ShowInvoice(string id)
        {
            var invoice = (JObject)await Api(CommandType.INVOICE, new { Id = id });
            var lines = invoice["Lines"].OfType<JObject>().Select(x => new[]
            {
                Get(x, "Product"), Get(x, "Name"), Value(x, "Quantity").ToString(), Money(Value(x, "Price")), Money(Value(x, "Amount"))
            }).ToList();
            var document = new TabularDocument("Hóa đơn " + id, Get(invoice, "Day") + " • " + Get(invoice, "Owner") +
                " • " + Cell(invoice["Status"], "Status") + " • Tổng tiền " + Money(Value(invoice, "Total")),
                new[] { "Mã thuốc", "Thuốc", "Số viên", "Giá / viên", "Thành tiền" }, lines);
            using (var form = new Form())
            {
                Theme.Window(form, "Hóa đơn bán lẻ", 1010, 580);
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18) };
                Row(layout, Theme.Label("Hóa đơn bán lẻ", 19, true));
                Row(layout, Theme.Label(document.Subtitle));
                Row(layout, Theme.Label(id, 10));
                var grid = Grid("Product", "Name", "Quantity", "Price", "Amount");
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
            period.Items.AddRange(new object[] { "Theo ngày", "Theo tháng" });
            period.SelectedIndex = 0;
            var page = Page();
            var summary = Theme.Label("", 15, true);
            var chart = new RevenueChart();
            var top = Grid("Product", "Name", "Quantity", "Revenue");
            TabularDocument revenueDoc = null, topDoc = null;
            bar.Controls.AddRange(new Control[] { start, end, period, ActionButton("Xem", async () => await refresh()),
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
                var report = await Api(CommandType.REPORT, new { From = from, To = to, Group = period.SelectedIndex == 1 ? "Month" : "Day" });
                summary.Text = Value(report, "Orders") + " hóa đơn   •   " + Money(Value(report, "Revenue"));
                var series = (JArray)report["Series"];
                chart.SetSeries(series);
                Fill(top, report["Top"]);
                revenueDoc = new TabularDocument("Doanh thu", from + " → " + to + "   |   " + summary.Text,
                    new[] { "Kỳ", "Hóa đơn", "Doanh thu (VND)" },
                    series.OfType<JObject>().Select(x => new[] { Get(x, "Period"), Value(x, "Orders").ToString(), Value(x, "Revenue").ToString() }).ToList(), 1, 2);
                topDoc = new TabularDocument("Thuốc bán chạy", from + " → " + to,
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
                    float y = Height - 32, width = (Width - 48f) / series.Length;
                    long max = Math.Max(1, series.Max(x => Value(x, "Revenue")));
                    g.DrawLine(axis, 18, y, Width - 12, y);
                    for (int i = 0; i < series.Length; i++)
                    {
                        float x = 22 + i * width, h = (Height - 78) * (float)Value(series[i], "Revenue") / max;
                        g.FillRectangle(bars, x, y - h, Math.Min(70, width * .66f), h);
                        if (width >= 75 || i % (width < 45 ? 4 : 2) == 0)
                            g.DrawString(Get(series[i], "Period").Substring(5), Font, text, x, y + 5);
                    }
                }
            }
        }
    }
}

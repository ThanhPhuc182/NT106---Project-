using Newtonsoft.Json.Linq;
using PharmacyUi;
using SharedModels;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    internal sealed partial class Dashboard
    {
        private static Field F(string key, string label, string value = "", params string[] choices) => new Field(key, label, value, choices);
        private static Field Bool(string key, string label, bool value) => F(key, label, value ? "true" : "false", "true", "false");
        private static TextBox SearchBox(int width = 220) => new TextBox { Width = width, Margin = new Padding(0, 4, 8, 7) };

        private JObject Edit(string title, JObject original, params Field[] fields)
        {
            using (var dialog = new EditDialog(title, original, fields))
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Values() : null;
        }

        private void Editable(CommandType read, CommandType write, string noun, string[] columns, Field[] fields, bool search = false)
        {
            var bar = Theme.Bar();
            var query = SearchBox();
            DataGridView grid = null;
            async Task Save(JObject row)
            {
                var data = Edit(noun, row, fields);
                if (data == null) return;
                await Api(write, data);
                await refresh();
            }
            bar.Controls.Add(ActionButton("Thêm", () => Save(null)));
            bar.Controls.Add(ActionButton("Sửa dòng chọn", () => Save(Need(grid))));
            if (search)
            {
                bar.Controls.Add(Theme.Label("Tìm kiếm"));
                bar.Controls.Add(query);
                bar.Controls.Add(ActionButton("Tìm", async () => await refresh()));
                query.KeyDown += async (s, e) =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    await Run(refresh, true);
                };
            }
            grid = List(Page(), bar, columns);
            refresh = async () => Fill(grid, await Api(read, new { Search = query.Text }));
            Listen("STOCK_CHANGED");
        }

        private void Users() => Editable(CommandType.USERS, CommandType.USER_SAVE, "Hồ sơ nhân viên",
            new[] { "Username", "Email", "Role", "Status" },
            new[] { F("Username", "Tên đăng nhập"), F("Email", "Email"), F("Password", "Mật khẩu mới (ít nhất 8 ký tự)"),
                F("Role", "Vai trò", "Pharmacist", "Pharmacist", "Warehouse", "Admin"),
                F("Status", "Trạng thái", "Active", "Active", "Disabled", "Pending") });

        private void Catalog() => Editable(CommandType.PRODUCTS, CommandType.PRODUCT_SAVE, "Thông tin thuốc",
            new[] { "Id", "Name", "Barcode", "Ingredients", "Price", "Stock", "MinStock", "Rx", "Active" },
            new[] { F("Id", "Mã thuốc"), F("Name", "Tên thuốc"), F("Barcode", "Mã vạch"), F("Ingredients", "Hoạt chất, cách nhau bằng dấu ;"),
                F("Price", "Giá một viên (VND)"), F("MinStock", "Tồn tối thiểu (viên)", "0"), F("BlistersPerBox", "Số vỉ một hộp", "1"),
                F("PillsPerBlister", "Số viên một vỉ", "1"), Bool("Rx", "Thuốc kê đơn", false), Bool("Active", "Đang kinh doanh", true) }, true);

        private void Suppliers() => Editable(CommandType.SUPPLIERS, CommandType.SUPPLIER_SAVE, "Nhà cung cấp",
            new[] { "Id", "Name", "Phone", "Address" },
            new[] { F("Id", "Mã NCC"), F("Name", "Tên"), F("Phone", "Số điện thoại"), F("Address", "Địa chỉ") });

        private void Customers()
        {
            var bar = Theme.Bar();
            var search = SearchBox();
            DataGridView grid = null;
            async Task Save(JObject original)
            {
                var input = Edit("Hồ sơ khách hàng", original, F("Id", "Số điện thoại"), F("Name", "Họ tên"),
                    F("Allergies", "Hoạt chất dị ứng, cách nhau bằng dấu ;"));
                if (input == null) return;
                await Api(CommandType.CUSTOMER_SAVE, input);
                await refresh();
            }
            bar.Controls.AddRange(new Control[] { Theme.Label("Tên / SĐT"), search, ActionButton("Tìm", async () => await refresh()),
                ActionButton("Thêm khách", () => Save(null)), ActionButton("Cập nhật", () => Save(Need(grid))),
                ActionButton("Lịch sử mua", async () =>
                {
                    string id = Get(Need(grid), "Id");
                    var rows = await Api(CommandType.CUSTOMER_HISTORY, new { Customer = id });
                    using (var form = new Form())
                    {
                        Theme.Window(form, "Lịch sử mua • " + id, 900, 490);
                        var items = Grid("Day", "Owner", "Total", "Payment", "Status", "Id");
                        form.Controls.Add(items);
                        Fill(items, rows);
                        form.ShowDialog(this);
                    }
                }) });
            grid = List(Page(), bar, "Id", "Name", "Allergies", "Points");
            grid.Columns["Id"].HeaderText = "SĐT";
            refresh = async () => Fill(grid, await Api(CommandType.CUSTOMERS, new { Search = search.Text }));
            Listen("STOCK_CHANGED", "INVOICES_CHANGED");
        }

        private void Promotions()
        {
            var page = Page();
            var actions = Theme.Bar();
            DataGridView grid = null;
            async Task Save(JObject source)
            {
                var row = Edit("Voucher", source, F("Id", "Mã voucher"), F("Percent", "Mức giảm (%)", "5"),
                    F("Limit", "Giới hạn lượt dùng", "10"), F("Expiry", "Hạn (yyyy-MM-dd)", PharmacyTime.BusinessDay), Bool("Active", "Bật voucher", true));
                if (row == null) return;
                await Api(CommandType.VOUCHER_SAVE, row);
                await refresh();
            }
            actions.Controls.AddRange(new Control[] { ActionButton("Thêm voucher", () => Save(null)), ActionButton("Sửa voucher", () => Save(Need(grid))),
                ActionButton("Khuyến mãi lô cận hạn", () =>
                {
                    foreach (Button button in menu.Controls)
                    {
                        if (button.Text != "Lô cận hạn") continue;
                        BeginInvoke((Action)(() => button.PerformClick()));
                        break;
                    }
                    return Task.CompletedTask;
                }) });
            grid = List(page, actions, "Id", "Percent", "Limit", "Used", "Expiry", "Active");
            refresh = async () => Fill(grid, await Api(CommandType.VOUCHERS));
            Listen("STOCK_CHANGED");
        }

        private void Rules() => Editable(CommandType.RULES, CommandType.RULE_SAVE, "Quy tắc tương tác nghiêm trọng",
            new[] { "A", "B", "Note", "Source", "Active" },
            new[] { F("A", "Hoạt chất A"), F("B", "Hoạt chất B"), F("Note", "Nội dung cảnh báo"), F("Source", "Nguồn tra cứu đã kiểm chứng"), Bool("Active", "Áp dụng", true) });

        private void Lots()
        {
            var actions = Theme.Bar();
            DataGridView grid = null;
            actions.Controls.AddRange(new Control[] {
                ActionButton("Lập phiếu nhập", () => StockForm("Receipt", null)),
                ActionButton("Trả NCC", () => StockForm("Return", Need(grid))),
                ActionButton("Hủy lô hết hạn", () => StockForm("Dispose", Need(grid))),
                ActionButton("Ghi kiểm kê", () => StockForm("Count", Need(grid))),
                ActionButton("Tách lẻ", () => StockForm("Split", Need(grid))) });
            grid = List(Page(), actions, "Product", "Batch", "Expiry", "Supplier", "Quantity", "Boxes", "Blisters", "Loose", "LastSplit");
            refresh = async () => Fill(grid, await Api(CommandType.LOTS));
            Listen("STOCK_CHANGED");
        }

        private async Task StockForm(string kind, JObject original)
        {
            var fields = new System.Collections.Generic.List<Field> { F("Product", "Mã thuốc") };
            if (kind != "Restock") fields.Add(F("Batch", "Số lô"));
            if (kind == "Receipt") fields.Add(F("Expiry", "Hạn (yyyy-MM-dd)", PharmacyTime.BusinessDay));
            if (kind == "Receipt" || kind == "Return") fields.Add(F("Supplier", "Mã nhà cung cấp"));
            if (kind == "Restock") fields.Add(F("Counter", "Tên quầy", rememberedCounter));
            if (kind == "Count")
            {
                fields.AddRange(new[] { F("Boxes", "Hộp nguyên kiểm đếm", "0"), F("Blisters", "Vỉ nguyên kiểm đếm", "0"),
                    F("Loose", "Viên lẻ kiểm đếm", "0") });
            }
            else
            {
                if (kind != "Restock") fields.Add(kind == "Split" ? F("Unit", "Tách từ", "Hop", "Hop", "Vi") : F("Unit", "Đơn vị", "Vien", "Vien", "Vi", "Hop"));
                fields.Add(F("Quantity", "Số lượng", "1"));
            }
            fields.Add(F("Note", "Ghi chú"));
            var defaults = original == null ? null : (JObject)original.DeepClone();
            defaults?.Remove("Quantity");
            if (kind == "Count" && defaults != null)
            {
                defaults.Remove("Boxes");
                defaults.Remove("Blisters");
                defaults.Remove("Loose");
            }
            var row = Edit("Lập phiếu • " + KindName(kind), defaults, fields.ToArray());
            if (row == null) return;
            row["Kind"] = kind;
            await Api(CommandType.APPROVAL_CREATE, row);
            Say("Đã gửi phiếu " + KindName(kind).ToLowerInvariant() + " để xử lý.");
        }

        private static string KindName(string kind)
        {
            switch (kind)
            {
                case "Receipt": return "Nhập kho"; case "Return": return "Trả NCC"; case "Dispose": return "Hủy lô";
                case "Count": return "Kiểm kê"; case "Split": return "Tách lẻ"; case "Restock": return "Tiếp thuốc";
                case "Void": return "Hủy hóa đơn"; case "SaleReturn": return "Nhận thuốc trả"; case "Rx": return "Đơn thuốc Rx"; default: return kind;
            }
        }

        private void Approvals()
        {
            var bar = Theme.Bar();
            DataGridView grid = null;
            async Task Decide(bool approve)
            {
                var row = Need(grid);
                bool refund = approve && Get(row, "Kind") == "Void" && Value(row, "Total") > 0;
                var fields = new System.Collections.Generic.List<Field> { F("Note", "Phản hồi") };
                if (approve && Get(row, "Kind") == "SaleReturn" && (bool?)row["Restockable"] == true)
                    fields.Add(Bool("StockConfirmed", "Đã kiểm tra thuốc đủ điều kiện nhập lại", false));
                if (refund)
                {
                    fields.Add(Bool("RefundConfirmed", "Đã hoàn " + Money(Value(row, "Total")), false));
                    if (Get(row, "Payment") == "Cash") fields.Add(F("RefundCounter", "Quầy đang mở ca hoàn tiền"));
                }
                var data = Edit((approve ? "Duyệt " : "Từ chối ") + KindName(Get(row, "Kind")), null, fields.ToArray());
                if (data == null) return;
                data["Id"] = Get(row, "Id");
                data["Approved"] = approve;
                await Api(CommandType.APPROVAL_DECIDE, data);
                await refresh();
            }
            bar.Controls.Add(ActionButton("Chi tiết phiếu", async () => await ApprovalDetails(Need(grid))));
            bar.Controls.Add(ActionButton("Lưu ảnh đơn", async () => await Download(Get(Need(grid), "File"))));
            if (user.Role == "Admin" || user.Role == "Warehouse")
                bar.Controls.AddRange(new Control[] { ActionButton("Duyệt", () => Decide(true)), ActionButton("Từ chối", () => Decide(false)) });
            grid = List(Page(), bar, "Kind", "Status", "Owner", "Product", "Batch", "Quantity", "Counter", "At", "Note", "DecisionNote");
            refresh = async () => Fill(grid, await Api(CommandType.APPROVALS));
            Listen("APPROVALS_CHANGED");
        }

        private async Task ApprovalDetails(JObject row)
        {
            string id = Get(row, "File");
            string text = string.Join(Environment.NewLine, row.Properties()
                .Where(p => p.Name != "Items" && p.Name != "ClinicalWarnings" && p.Name != "Consumed" && p.Name != "File" && p.Value.Type != JTokenType.Null)
                .Select(p => Header(p.Name) + "  " + Cell(p.Value, p.Name)));
            if (row["Items"] is JArray items)
                text += "\n\nThuốc trong giỏ\n" + string.Join("\n", items.OfType<JObject>().Select(x => Get(x, "Name") + " × " + Value(x, "Quantity") + " viên"));
            if (row["ClinicalWarnings"] is JArray warnings)
                text += warnings.Count == 0 ? "" : "\n\n" + string.Join("\n", warnings.Values<string>());
            using (var dialog = new Form())
            {
                Theme.Window(dialog, KindName(Get(row, "Kind")), 1040, 650);
                var note = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, Text = text, BorderStyle = BorderStyle.None };
                if (!string.IsNullOrEmpty(id))
                {
                    var packet = await Send(CommandType.FILE, new { Id = id });
                    using (var stream = new MemoryStream(packet.Attachment, false))
                    using (var source = Image.FromStream(stream, false, true))
                    using (var bitmap = new Bitmap(source))
                    {
                        var split = new SplitContainer { Dock = DockStyle.Fill, Size = dialog.ClientSize, SplitterDistance = 345 };
                        split.Panel1.Controls.Add(note);
                        split.Panel2.Controls.Add(new PictureBox { Dock = DockStyle.Fill, Image = bitmap, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White });
                        dialog.Controls.Add(split);
                        dialog.ShowDialog(this);
                    }
                }
                else { dialog.Controls.Add(note); dialog.ShowDialog(this); }
            }
        }

        private void Clearance()
        {
            var bar = Theme.Bar();
            DataGridView grid = null;
            if (user.Role == "Admin")
                bar.Controls.Add(ActionButton("Đặt ưu đãi cho lô", async () =>
                {
                    var selected = Need(grid);
                    var data = Edit("Xả hàng cận hạn", selected, F("Product", "Mã thuốc"), F("Batch", "Số lô"), F("Percent", "Mức giảm (%)", "10"), Bool("Active", "Bật ưu đãi", true));
                    if (data != null) { await Api(CommandType.CLEARANCE_SAVE, data); await refresh(); }
                }));
            grid = List(Page(), bar, "Product", "Batch", "Expiry", "Quantity", "Supplier", "Percent", "Active");
            refresh = async () => Fill(grid, await Api(CommandType.NEAR_DATE));
            Listen("STOCK_CHANGED", "ALERTS_CHANGED");
        }

        private void Workstations()
        {
            var bar = Theme.Bar();
            DataGridView grid = null;
            bar.Controls.Add(ActionButton("Ngắt phiên đã chọn", async () =>
            {
                var row = Need(grid);
                if (Confirm(this, "Ngắt kết nối " + Get(row, "Endpoint") + "?"))
                { await Api(CommandType.KICK, new { Id = Get(row, "Id") }); await refresh(); }
            }));
            grid = List(Page(), bar, "Endpoint", "Username", "Role", "Display", "Counter");
            refresh = async () => Fill(grid, await Api(CommandType.SESSIONS));
            Listen("SESSIONS_CHANGED");
        }

        private void Chat()
        {
            var toolbar = Theme.Bar();
            DataGridView grid = null;
            async Task SendChat(bool attach)
            {
                var row = Edit("Soạn tin", null, F("To", "Tài khoản, *, @Admin, @Warehouse, @Pharmacist", "*"), F("Message", "Nội dung"));
                if (row == null) return;
                var file = attach ? PickFile(this, true) : null;
                if (attach && file == null) return;
                row["FileName"] = file?.Item1;
                await Api(CommandType.CHAT_SEND, row, file?.Item2);
                await refresh();
            }
            toolbar.Controls.AddRange(new Control[] { ActionButton("Soạn tin", () => SendChat(false)), ActionButton("Gửi kèm ảnh / PDF", () => SendChat(true)),
                ActionButton("Lưu tệp đã chọn", () => Download(Get(Need(grid), "File"))) });
            grid = List(Page(), toolbar, "At", "From", "To", "Message", "File");
            refresh = async () => Fill(grid, await Api(CommandType.CHAT));
            Listen("CHAT_CHANGED");
        }

        private void QueuePage()
        {
            var bar = Theme.Bar();
            DataGridView grid = null;
            bar.Controls.AddRange(new Control[] { ActionButton("Cấp số", async () =>
            {
                var row = await Api(CommandType.QUEUE_ADD);
                Say("Đã cấp số " + Value(row, "Number") + ".");
                await refresh();
            }), ActionButton("Chuyển trạng thái / gọi số", async () =>
            {
                var row = Need(grid);
                string state = Get(row, "Status");
                string counter = rememberedCounter;
                if (state == "Preparing")
                {
                    var data = Edit("Mời nhận tại quầy", null, F("Counter", "Quầy nhận thuốc", counter));
                    if (data == null) return;
                    counter = Get(data, "Counter");
                }
                await Api(CommandType.QUEUE_NEXT, new { Id = Get(row, "Id"), Status = state, Counter = counter });
                await refresh();
            }) });
            grid = List(Page(), bar, "Number", "Status", "Counter", "Day");
            refresh = async () => Fill(grid, await Api(CommandType.QUEUE));
            Listen("QUEUE_CHANGED");
        }
    }
}

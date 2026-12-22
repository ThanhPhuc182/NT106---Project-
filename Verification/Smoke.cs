using Newtonsoft.Json.Linq;
using PharmacyServer;
using SharedModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Smoke
{
    private const string Password = "Van-hanh-2026-test";
    private const string HistoricalInvoiceId = "00000000000000000000000000000010";
    private static string directory;
    private static readonly string Day = PharmacyTime.BusinessDay;
    private static readonly byte[] ImageBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/k4sAAAAASUVORK5CYII=");

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            directory = args[0];
            Run().GetAwaiter().GetResult();
            ExportSamples();
            Console.WriteLine("PASS: TCP, đối soát giao dịch, đơn vị đóng gói, kiểm kê, hàng trả, phân trang SQLite và xuất PDF/XLSX.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static async Task Run()
    {
        Environment.SetEnvironmentVariable("PHARMACY_LEGACY_SQL", null);
        Environment.SetEnvironmentVariable("PHARMACY_TLS_PFX", null);
        Environment.SetEnvironmentVariable("PHARMACY_TLS", null);
        int port = FreePort();
        var engine = new ServerEngine { DatabasePath = Path.Combine(directory, "smoke.db"), AlertInterval = TimeSpan.FromMilliseconds(250) };
        SeedHistoricalInvoice(engine.DatabasePath);
        engine.Log += line => { if (line.Contains("Lỗi")) Console.WriteLine(line); };
        engine.Start(port, Password);
        try
        {
            using (var admin = Make(port))
            using (var pos = Make(port))
            using (var pos2 = Make(port))
            using (var warehouse = Make(port))
            using (var duplicate = Make(port))
            using (var queue = Make(port))
            using (var cart = Make(port))
            using (var otherCart = Make(port))
            {
                await Login(admin, "admin");
                await Failed(duplicate, CommandType.LOGIN, new { Username = "ADMIN", Password });
                await Failed(duplicate, CommandType.PRODUCTS);
                await Failed(duplicate, CommandType.RESET_PASS, new { Email = "p@example.test", NewPassword = Password, ConfirmPassword = Password });

                await Ok(admin, CommandType.USER_SAVE, User("pos", "Pharmacist"));
                await Ok(admin, CommandType.USER_SAVE, User("pos2", "Pharmacist"));
                await Ok(admin, CommandType.USER_SAVE, User("warehouse", "Warehouse"));
                await Ok(duplicate, CommandType.REGISTER, new { Username = "pending", Email = "pending@example.test", Password, ConfirmPassword = Password });
                await Failed(duplicate, CommandType.LOGIN, new { Username = "pending", Password });
                await Login(pos, "pos");
                await Login(pos2, "pos2");
                await Login(warehouse, "warehouse");
                await Failed(pos, CommandType.AUDIT);
                await Failed(warehouse, CommandType.SALE);
                await Ok(queue, CommandType.SUBSCRIBE, new { Mode = "Queue" });
                await Ok(cart, CommandType.SUBSCRIBE, new { Mode = "Cart", Counter = "Q1" });
                await Ok(otherCart, CommandType.SUBSCRIBE, new { Mode = "Cart", Counter = "Q2" });
                await Failed(queue, CommandType.QUEUE_ADD);
                await Failed(cart, CommandType.PRODUCTS);

                await Ok(admin, CommandType.PRODUCT_SAVE, Drug("A", "ACT-A", 10000, false));
                await Ok(admin, CommandType.PRODUCT_SAVE, Drug("B", "ACT-B", 20000, true));
                await Ok(warehouse, CommandType.SUPPLIER_SAVE, new { Id = "SUP", Name = "Nhà cung cấp thử" });
                await Ok(pos, CommandType.CUSTOMER_SAVE, new { Id = "0900000000", Name = "Khách thử", Allergies = "act-a" });
                await ApproveStock(warehouse, admin, new { Kind = "Receipt", Product = "A", Batch = "LATE", Supplier = "SUP", Expiry = PharmacyTime.Today.AddDays(60).ToString("yyyy-MM-dd"), Quantity = 1, Unit = "Hop" });
                var alertPush = Watch(warehouse, "ALERTS_CHANGED");
                await ApproveStock(warehouse, admin, new { Kind = "Receipt", Product = "A", Batch = "FIRST", Supplier = "SUP", Expiry = PharmacyTime.Today.AddDays(5).ToString("yyyy-MM-dd"), Quantity = 2, Unit = "Vien" });
                await Pushed(alertPush);
                await ApproveStock(warehouse, admin, new { Kind = "Receipt", Product = "B", Batch = "BATCH", Supplier = "SUP", Expiry = PharmacyTime.Today.AddDays(60).ToString("yyyy-MM-dd"), Quantity = 3, Unit = "Vien" });
                await ApproveStock(warehouse, admin, new { Kind = "Split", Product = "A", Batch = "LATE", Quantity = 1, Unit = "Hop" });
                Check((long)Find(await Ok(warehouse, CommandType.LOTS), "A|LATE")["Blisters"] == 2, "Split package ledger");
                var alerts = await Ok(warehouse, CommandType.ALERTS);
                Check(alerts.Any(x => (string)x["Type"] == "Cận hạn"), "Expiry alert");
                await Ok(pos, CommandType.SHIFT_OPEN, new { Opening = 50000, Counter = "Q1" });
                await Failed(pos2, CommandType.SHIFT_OPEN, new { Opening = 0, Counter = "Q1" });
                var secondShift = await Ok(pos2, CommandType.SHIFT_OPEN, new { Opening = 20000, Counter = "Q2" });

                var allergic = Basket("A", 1);
                allergic["Customer"] = "0900000000";
                var quote = await Ok(pos, CommandType.QUOTE, allergic);
                Check(quote["Findings"].Values<string>().Any(x => x.Contains("DỊ ỨNG")), "Immediate allergy alert");
                await Ok(admin, CommandType.RULE_SAVE, new { A = "ACT-A", B = "ACT-B", Note = "Quy tắc thử", Source = "Dữ liệu giả lập kiểm thử", Active = true });
                var rxCart = Basket("B", 1);
                var mixed = (JObject)rxCart.DeepClone();
                ((JArray)mixed["Items"]).Add(new JObject { ["Product"] = "A", ["Quantity"] = 1, ["Unit"] = "Vien" });
                quote = await Ok(pos, CommandType.QUOTE, mixed);
                Check(quote["Findings"].Values<string>().Any(x => x.Contains("TƯƠNG TÁC")), "Interaction rule");
                Check((await Ok(pos, CommandType.QUOTE, rxCart))["Findings"].Values<string>().Any(x => x.Contains("đã duyệt")), "Rx approval required");
                await Ok(pos, CommandType.CUSTOMER_SAVE, new { Id = "0900000001", Name = "Khách Rx", Allergies = "" });
                rxCart["Customer"] = "0900000001";
                rxCart["FileName"] = "rx-test.png";
                var rx = await Ok(pos, CommandType.RX_SUBMIT, rxCart, ImageBytes);
                await Failed(pos2, CommandType.FILE, new { Id = Id(rx) });
                var image = await admin.RequestAsync(CommandType.FILE, new { Id = Id(rx) });
                Check(image.Success && image.Attachment.SequenceEqual(ImageBytes), "Binary Rx attachment");
                await Ok(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(rx), Approved = true });
                rxCart["RxId"] = Id(rx);
                Check(!(await Ok(pos, CommandType.QUOTE, rxCart))["Findings"].Any(), "Approved Rx can be quoted");
                Check((await Ok(pos2, CommandType.CUSTOMER_HISTORY, new { Customer = "0900000001" })).Any(x => Id(x) == HistoricalInvoiceId),
                    "Existing customer history shared across counters");

                var queuePush = Watch(queue, "QUEUE_CHANGED");
                var number = await Ok(pos, CommandType.QUEUE_ADD);
                await Pushed(queuePush);
                await Ok(pos, CommandType.QUEUE_NEXT, new { Id = Id(number), Status = "Waiting" });
                await Ok(pos, CommandType.QUEUE_NEXT, new { Id = Id(number), Status = "Preparing", Counter = "Q1" });
                Check((string)Find(await Ok(queue, CommandType.QUEUE), Id(number))["Status"] == "Called", "Queue kiosk");
                var displayPush = Watch(cart, "DISPLAY_CHANGED");
                var displaySale = Basket("A", 1);
                await Ok(pos, CommandType.DISPLAY, displaySale);
                await Pushed(displayPush);
                var view = await Ok(cart, CommandType.DISPLAY_GET);
                Check((long)view["Total"] == 10000 && view["Lines"].Count() == 1 && view["Qr"] == null, "Paired basket without payment data");
                Check(view["Customer"] == null && (await Ok(otherCart, CommandType.DISPLAY_GET)).Type == JTokenType.Null, "Kiosk isolation");
                await Ok(admin, CommandType.CLEARANCE_SAVE, new { Product = "A", Batch = "FIRST", Percent = 20, Active = true });
                Check((long)(await Ok(cart, CommandType.DISPLAY_GET))["Total"] == 8000, "Dynamic lot price on paired kiosk");
                await Ok(admin, CommandType.CLEARANCE_SAVE, new { Product = "A", Batch = "FIRST", Percent = 20, Active = false });

                await Ok(admin, CommandType.VOUCHER_SAVE, new { Id = "LAST", Percent = 10, Limit = 1, Active = true, Expiry = Day });
                JObject draft = Basket("A", 1);
                draft["Voucher"] = "LAST";
                Check((long)(await Ok(pos, CommandType.QUOTE, draft))["Total"] == 9000, "Voucher still affects quote");
                draft["Id"] = Guid.NewGuid().ToString("N");
                draft["Payment"] = "Cash";
                draft["Total"] = 9000;
                draft["Paid"] = 8000;
                draft["Mirror"] = true;
                var rejected = await pos.RequestAsync(CommandType.SALE, draft);
                Check(!rejected.Success && rejected.Rejected, "Insufficient amount rejected");
                Check((long)Find(await Ok(admin, CommandType.VOUCHERS), "LAST")["Used"] == 0, "Rejected checkout leaves voucher untouched");
                Check((long)Find(await Ok(warehouse, CommandType.LOTS), "A|FIRST")["Quantity"] == 2, "Rejected checkout leaves stock untouched");

                draft["Paid"] = 10000;
                var receiptPush = Watch(cart, "DISPLAY_CHANGED");
                var invoice = await Ok(pos, CommandType.SALE, draft);
                await Pushed(receiptPush);
                var receipt = await Ok(cart, CommandType.DISPLAY_GET);
                Check((string)receipt["Status"] == "Paid" && (long)receipt["Total"] == 9000 &&
                    (long)receipt["Paid"] == 10000 && (long)receipt["Change"] == 1000, "Display uses committed receipt and change");
                Check((await Ok(otherCart, CommandType.DISPLAY_GET)).Type == JTokenType.Null, "Paid receipt scoped to its counter");
                Check((long)(await Ok(pos, CommandType.INVOICE, new { Id = Id(invoice) }))["Paid"] == 10000, "Amount tendered persisted");
                Check(Id(await Ok(pos, CommandType.SALE, draft)) == Id(invoice), "Retry returns existing invoice");
                var changedDraft = (JObject)draft.DeepClone();
                changedDraft["Items"][0]["Product"] = "B";
                var mismatch = await pos.RequestAsync(CommandType.SALE, changedDraft);
                Check(!mismatch.Success && mismatch.Message.Contains("giỏ hàng"), "Same payment and ID with different basket rejected");
                Check((string)(await Ok(pos, CommandType.SALE_RESOLVE, new { Id = Id(invoice) }))["Resolution"] == "Invoice",
                    "An already booked invoice wins over resolution");
                Check((long)Find(await Ok(admin, CommandType.VOUCHERS), "LAST")["Used"] == 1, "Retry consumes voucher once");
                Check((long)Find(await Ok(warehouse, CommandType.LOTS), "A|FIRST")["Quantity"] == 1, "Retry decrements FEFO lot once");

                var staleCount = await Ok(warehouse, CommandType.APPROVAL_CREATE, new { Kind = "Count", Product = "A", Batch = "FIRST", Quantity = 1, Unit = "Vien" });
                await ApproveStock(warehouse, admin, new { Kind = "Count", Product = "A", Batch = "FIRST", Quantity = 0, Unit = "Vien" });
                await Failed(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(staleCount), Approved = true });
                Check((long)Find(await Ok(warehouse, CommandType.LOTS), "A|FIRST")["Quantity"] == 0, "No negative stock");
                await Ok(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(staleCount), Approved = false });

                var restock = await Ok(pos, CommandType.APPROVAL_CREATE, new { Kind = "Restock", Product = "A", Quantity = 10, Counter = "Q1" });
                await Ok(warehouse, CommandType.APPROVAL_DECIDE, new { Id = Id(restock), Approved = true });
                var chatPush = Watch(warehouse, "CHAT_CHANGED");
                var message = await Ok(pos, CommandType.CHAT_SEND, new { To = "warehouse", Message = "Nhờ tiếp thuốc", FileName = "stock.pdf" },
                    System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF"));
                await Pushed(chatPush);
                Check((await warehouse.RequestAsync(CommandType.FILE, new { Id = Id(message) })).Success, "Unicast attachment");
                await Failed(pos2, CommandType.FILE, new { Id = Id(message) });
                await Ok(pos, CommandType.CHAT_SEND, new { To = "*", Message = "Thông báo thử" });
                Check((await Ok(warehouse, CommandType.CHAT)).Count() == 2, "Broadcast chat");
                var report = await Ok(admin, CommandType.REPORT, new { From = Day, To = Day, Group = "Month" });
                Check((long)report["Revenue"] == 128000 && (long)report["Orders"] == 2, "Historical and new invoice contribute to revenue");
                var shift = await Ok(pos, CommandType.SHIFT);
                Check((long)(await Ok(pos, CommandType.SHIFT_CLOSE, new { Actual = (long)shift["Expected"] + 500 }))["Difference"] == 500, "Shift reconciliation");
                Check((long)(await Ok(pos, CommandType.SHIFT))["Difference"] == 500, "Closed shift reconciliation remains available");
                var voidRequest = await Ok(pos, CommandType.VOID_REQUEST, new { Id = Id(invoice), Note = "Khách trả hàng" });
                await Failed(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(voidRequest), Approved = true });
                await Ok(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(voidRequest), Approved = true, RefundConfirmed = true, RefundCounter = "Q2" });
                var originalShift = await Ok(pos, CommandType.SHIFT);
                Check((long)originalShift["Revenue"] == 9000 && (long)originalShift["Difference"] == 500, "Closed shift snapshot preserved after refund");
                var refundShift = await Ok(pos2, CommandType.SHIFT);
                Check((long)refundShift["Expected"] == 11000 && (long)refundShift["CashRefunds"] == 9000, "Refund debits the actual open drawer");
                report = await Ok(admin, CommandType.REPORT, new { From = Day, To = Day, Group = "Month" });
                Check((long)Find(await Ok(warehouse, CommandType.LOTS), "A|FIRST")["Quantity"] == 0,
                    "Refund alone does not put pills back");
                Check((long)report["Gross"] == 128000 && (long)report["Refunds"] == 9000 && (long)report["Revenue"] == 119000,
                    "Refund reported separately from sales");
                var byCounter = await Ok(admin, CommandType.REPORT, new { From = Day, To = Day, Counter = "Q2" });
                Check((long)byCounter["Gross"] == 0 && (long)byCounter["Refunds"] == 9000,
                    "Cash refund is reported at the actual refund counter");
                Check((await Ok(admin, CommandType.AUDIT)).Any(x => (string)x["Action"] == "APPROVAL_DECIDE" && (string)x["IP"] == "127.0.0.1"), "Read-only audit IP");
                var session = (await Ok(admin, CommandType.SESSIONS)).First(x => (string)x["Username"] == "pos2");
                var kick = Watch(pos2, "KICKED");
                await Ok(admin, CommandType.KICK, new { Id = Id(session) });
                await Pushed(kick);
                await Ok(admin, CommandType.USER_SAVE, new { Username = "pos2", Role = "Pharmacist", Status = "Disabled" });
                await Failed(pos, CommandType.SHIFT_OPEN, new { Opening = 0, Counter = "Q2" });
                Check((await Ok(admin, CommandType.SHIFTS)).Any(x => Id(x) == Id(secondShift) && (string)x["Status"] == "Open"),
                    "Admin can find open shifts belonging to disabled users");
                await Failed(admin, CommandType.SHIFT_CLOSE, new { Id = Id(secondShift), Actual = 11000 });
                var adminClose = await Ok(admin, CommandType.SHIFT_CLOSE, new { Id = Id(secondShift), Actual = 11000, Reason = "Bàn giao ca" });
                Check((string)adminClose["ClosedBy"] == "admin" && (long)adminClose["Difference"] == 0, "Manager closes blocked drawer");
                var testShift = await Ok(pos, CommandType.SHIFT_OPEN, new { Opening = 0, Counter = "Q2" });
                await VerifyStockAndPayments(admin, pos, warehouse, Id(testShift));
                await Ok(pos, CommandType.SHIFT_CLOSE, new { Actual = 0 });
                await Ok(warehouse, CommandType.LOGOUT);
            }
        }
        finally { await engine.StopAsync(); }

        engine.Start(port, null);
        try
        {
            using (var admin = Make(port))
            {
                await Login(admin, "admin");
                Check((long)(await Ok(admin, CommandType.REPORT))["Revenue"] == 119000, "SQLite restart persistence");
            }
        }
        finally { await engine.StopAsync(); }
    }

    private static async Task VerifyStockAndPayments(SocketClient admin, SocketClient pos, SocketClient warehouse, string shiftId)
    {
        await Ok(admin, CommandType.PRODUCT_SAVE, Drug("PACK", "ACT-PACK", 10000, false));
        await ApproveStock(warehouse, admin, new { Kind = "Receipt", Product = "PACK", Batch = "SHELF", Supplier = "SUP",
            Expiry = PharmacyTime.Today.AddDays(60).ToString("yyyy-MM-dd"), Quantity = 1, Unit = "Hop" });
        var count = await Ok(warehouse, CommandType.APPROVAL_CREATE,
            new { Kind = "Count", Product = "PACK", Batch = "SHELF", Boxes = 1, Blisters = 0, Loose = 0 });
        await ApproveStock(warehouse, admin, new { Kind = "Split", Product = "PACK", Batch = "SHELF", Quantity = 1, Unit = "Hop" });
        await Failed(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(count), Approved = true });
        var lot = Find(await Ok(warehouse, CommandType.LOTS), "PACK|SHELF");
        Check((long)lot["Blisters"] == 2 && (long)lot["Quantity"] == 10, "Equal-pill split invalidates pending stock count");

        var order = Basket("PACK", 1);
        order["Items"][0]["Unit"] = "Hop";
        Check((await Ok(pos, CommandType.QUOTE, order))["Findings"].Values<string>().Any(x => x.Contains("hộp")),
            "A box cannot be made from two blisters");
        await ApproveStock(warehouse, admin, new { Kind = "Count", Product = "PACK", Batch = "SHELF", Boxes = 1, Blisters = 1, Loose = 2 });
        lot = Find(await Ok(warehouse, CommandType.LOTS), "PACK|SHELF");
        Check((long)lot["Boxes"] == 1 && (long)lot["Blisters"] == 1 && (long)lot["Loose"] == 2 && (long)lot["Quantity"] == 17,
            "Mixed package count updates each stock field");

        order["Id"] = Guid.NewGuid().ToString("N");
        order["ShiftId"] = shiftId;
        order["Payment"] = "Cash";
        order["Paid"] = 100000;
        order["Total"] = 100000;
        order["Voucher"] = "LAST";
        await Failed(pos, CommandType.SALE, order);
        Check((string)(await Ok(pos, CommandType.SALE_RESOLVE, new { Id = Id(order) }))["Resolution"] == "Pending",
            "Rejected checkout can be reconciled without creating an invoice");
        await Failed(pos, CommandType.SALE_RESOLVE, new { Id = Id(order), Resolution = "ConfirmRefund", Note = "test" });
        order["Resolution"] = "Cancel";
        Check((string)(await Ok(pos, CommandType.SALE_RESOLVE, order))["Resolution"] == "AwaitingRefund",
            "Server reserves the cancellation before money is returned");
        order.Remove("Resolution");
        order.Remove("Voucher");
        await Failed(pos, CommandType.SALE, order);
        var resolve = new { Id = Id(order), Resolution = "ConfirmRefund", Note = "Khách đã nhận đủ" };
        Check((string)(await Ok(pos, CommandType.SALE_RESOLVE, resolve))["Resolution"] == "Refunded" &&
            (string)(await Ok(pos, CommandType.SALE_RESOLVE, resolve))["Resolution"] == "Refunded", "Refund acknowledgement is retry-safe");
        await Failed(pos, CommandType.SALE, order);

        await Ok(admin, CommandType.VOUCHER_SAVE, new { Id = "TESTPACK", Percent = 100, Limit = 1, Active = true, Expiry = Day });
        order["Id"] = Guid.NewGuid().ToString("N");
        order["Voucher"] = "TESTPACK";
        order["Total"] = 0;
        order["Paid"] = 0;
        var invoice = await Ok(pos, CommandType.SALE, order);
        var cancel = await Ok(pos, CommandType.VOID_REQUEST, new { Id = Id(invoice), Note = "Nhận lại hộp nguyên" });
        await Ok(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(cancel), Approved = true });
        lot = Find(await Ok(warehouse, CommandType.LOTS), "PACK|SHELF");
        Check((long)lot["Boxes"] == 0 && (long)lot["Quantity"] == 7, "Void leaves sold box out of stock");
        var receipt = new { Kind = "SaleReturn", Invoice = Id(invoice), Lot = "PACK|SHELF", Boxes = 1, Blisters = 0, Loose = 0,
            Restockable = true, Note = "Hộp nguyên đủ điều kiện" };
        var returned = await Ok(pos, CommandType.APPROVAL_CREATE, receipt);
        var duplicate = await Ok(pos, CommandType.APPROVAL_CREATE, receipt);
        await Failed(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(returned), Approved = true });
        await Ok(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(returned), Approved = true, StockConfirmed = true });
        await Failed(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(duplicate), Approved = true, StockConfirmed = true });
        lot = Find(await Ok(warehouse, CommandType.LOTS), "PACK|SHELF");
        Check((long)lot["Boxes"] == 1 && (long)lot["Loose"] == 2 && (long)lot["Quantity"] == 17,
            "Returned sealed box is recorded once and stays sealed");

        var filters = new { From = Day, To = Day, Counter = "q2", Limit = 1, Offset = 0 };
        var page = await Ok(admin, CommandType.INVOICES, filters);
        Check(page.Count() == 1 && Id(page.First) == Id(invoice), "Invoice index filters date and counter");
        Check(!(await Ok(admin, CommandType.INVOICES, new { From = Day, To = Day, Counter = "Q2", Limit = 1, Offset = 1 })).Any(),
            "Out-of-range page is empty");
        var firstPage = await Ok(admin, CommandType.INVOICES, new { From = Day, To = Day, Limit = 1 });
        var secondPage = await Ok(admin, CommandType.INVOICES, new { From = Day, To = Day, Limit = 1, Offset = 1 });
        Check(firstPage.Count() == 1 && secondPage.Count() == 1 && Id(firstPage.First) != Id(secondPage.First),
            "Paging uses stable ordering");
    }

    private static void ExportSamples()
    {
        var client = Assembly.LoadFrom(Path.Combine(directory, "Pharmacy.Client.exe"));
        var display = Assembly.LoadFrom(Path.Combine(directory, "Pharmacy.Display.exe"));
        var cls = client.GetType("PharmacyClient.GUI.TabularDocument", true);
        var sections = Array.CreateInstance(cls, 2);
        sections.SetValue(Activator.CreateInstance(cls, "Doanh thu", "01/12 - 09/12 · 119.000 ₫", new[] { "Kỳ", "Số hóa đơn", "Doanh thu" },
            new List<string[]> { new[] { "2026-12", "2", "119000" } }, new[] { 1, 2 }), 0);
        sections.SetValue(Activator.CreateInstance(cls, "Thuốc bán chạy", "Theo số viên", new[] { "Tên thuốc", "Số lượng" },
            new List<string[]> { new[] { "Thuốc kiểm thử", "12" } }, new[] { 1 }), 1);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        cls.GetMethod("SaveWorkbook", flags).Invoke(null, new object[] { Path.Combine(directory, "report.xlsx"), sections });
        cls.GetMethod("SavePdf", flags).Invoke(null, new object[] { Path.Combine(directory, "report.pdf"), sections });
        using (var stream = File.OpenRead(Path.Combine(directory, "report.xlsx")))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            Check(archive.Entries.Count == 6, "Two worksheet workbook");
        int port = FreePort();
        var engine = new ServerEngine { DatabasePath = Path.Combine(directory, "smoke.db") };
        engine.Start(port, null);
        try
        {
            var clientType = client.GetType("PharmacyClient.NetworkClient", true);
            var instance = clientType.GetProperty("Instance").GetValue(null);
            var socket = (SocketClient)clientType.GetProperty("Connection").GetValue(instance);
            socket.Host = "127.0.0.1";
            socket.Port = port;
            socket.UseTls = false;
            CaptureLogin(client, "admin", "admin.png", "Nhân viên", "admin-users.png");
            CaptureLogin(client, "pos", "pos.png", "Bán hàng POS", "pos-basket.png");
            CaptureLogin(client, "warehouse", "warehouse.png", "Lô hàng và kiểm kê", "warehouse-lots.png");

            Environment.SetEnvironmentVariable("PHARMACY_PORT", port.ToString());
            using (var kiosk = (Form)Activator.CreateInstance(display.GetType("PharmacyDisplay.DisplayForm", true)))
            {
                kiosk.Show();
                var connect = ControlsOf(kiosk).OfType<Button>().First(b => b.Text == "Kết nối");
                connect.PerformClick();
                PumpUntil(() => ControlsOf(kiosk).OfType<DataGridView>().Any(g => g.Rows.Count > 0), 3500, "Display subscribes from WinForms");
                Check(ControlsOf(kiosk).OfType<ComboBox>().Single().Items.Cast<string>().SequenceEqual(new[] { "Gọi số", "Giỏ hàng" }),
                    "Display offers queue and cart");
                Check(!ControlsOf(kiosk).OfType<PictureBox>().Any(), "Display has no payment image");
                Capture(kiosk, "display.png");
            }
        }
        finally { engine.StopAsync().GetAwaiter().GetResult(); }
    }

    private static void CaptureLogin(Assembly client, string user, string main, string menu, string detail)
    {
        using (var form = (Form)Activator.CreateInstance(client.GetType("PharmacyClient.GUI.Login", true)))
        using (var timer = new System.Windows.Forms.Timer { Interval = 80 })
        {
            Exception failure = null;
            int stage = 0;
            var deadline = DateTime.UtcNow.AddSeconds(12);
            timer.Tick += (s, e) =>
            {
                var dashboard = Application.OpenForms.Cast<Form>().FirstOrDefault(x => x.GetType().Name == "Dashboard");
                try
                {
                    if (DateTime.UtcNow >= deadline) throw new TimeoutException("Dashboard flow " + user + " / " + menu);
                    if (dashboard == null || !ControlsOf(dashboard).OfType<DataGridView>().Any(g => g.Rows.Count > 0)) return;
                    if (stage++ == 0)
                    {
                        Capture(dashboard, main);
                        ControlsOf(dashboard).OfType<Button>().First(b => b.Text == menu).PerformClick();
                        return;
                    }
                    if (menu == "Bán hàng POS")
                    {
                        var checkout = ControlsOf(dashboard).OfType<Button>().Single(b => b.Text == "Thanh toán");
                        Check(!checkout.Enabled, "POS prevents checkout while the basket is empty");
                        Check(ControlsOf(dashboard).Any(c => c.GetType().FullName == "AntdUI.Input" && c.AccessibleName == "Tìm thuốc"),
                            "POS search uses the AntdUI input");
                    }
                    Capture(dashboard, detail);
                    timer.Stop();
                    dashboard.Close();
                }
                catch (Exception ex)
                {
                    timer.Stop();
                    failure = ex;
                    dashboard?.Close();
                    foreach (var box in Application.OpenForms.Cast<Form>().Where(x => x != form).ToArray()) box.Close();
                }
            };
            form.Show();
            if (user == "admin") Capture(form, "login.png");
            ControlsOf(form).OfType<TextBox>().First(t => t.Name == "txt_username").Text = user;
            ControlsOf(form).OfType<TextBox>().First(t => t.Name == "txt_password").Text = Password;
            var login = ControlsOf(form).OfType<Button>().First(b => b.Name == "btn_SignIn");
            timer.Start();
            login.PerformClick();
            PumpUntil(() => !timer.Enabled && login.Enabled, 15000, "WinForms login returns");
            if (failure != null) throw failure;
        }
    }

    private static IEnumerable<Control> ControlsOf(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(ControlsOf(x)));

    private static void PumpUntil(Func<bool> ready, int timeout, string context)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeout);
        while (!ready() && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(15); }
        Check(ready(), context);
    }

    private static void Capture(Form form, string name)
    {
        using (var preview = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(preview, new Rectangle(0, 0, preview.Width, preview.Height));
            preview.Save(Path.Combine(directory, name));
        }
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }

    private static SocketClient Make(int port) => new SocketClient { Host = "127.0.0.1", Port = port, UseTls = false };
    private static Task<JToken> Login(SocketClient socket, string username) => Ok(socket, CommandType.LOGIN, new { Username = username, Password });
    private static object User(string username, string role) => new { Username = username, Email = username + "@example.test", Password, Role = role, Status = "Active" };
    private static object Drug(string id, string active, int price, bool rx) =>
        new { Id = id, Name = "Thuốc " + id, Ingredients = active, Barcode = "EAN" + id, Price = price, MinStock = 5,
            BlistersPerBox = 2, PillsPerBlister = 5, Rx = rx, Active = true };

    private static JObject Basket(string id, int quantity) => new JObject
    {
        ["Items"] = new JArray(new JObject { ["Product"] = id, ["Unit"] = "Vien", ["Quantity"] = quantity })
    };

    private static void SeedHistoricalInvoice(string path)
    {
        var type = typeof(ServerEngine).Assembly.GetType("PharmacyServer.DAL.SqliteStore", true);
        using (var store = (IDisposable)Activator.CreateInstance(type, path))
        {
            var invoice = new JObject
            {
                ["Id"] = HistoricalInvoiceId, ["Owner"] = "pos", ["Customer"] = "0900000001", ["Total"] = 119000,
                ["Status"] = "Paid", ["Payment"] = "Cash", ["At"] = DateTimeOffset.UtcNow.ToString("o"), ["Day"] = Day,
                ["Lines"] = new JArray(new JObject { ["Product"] = "A", ["Name"] = "Thuốc A", ["Quantity"] = 1, ["Amount"] = 119000 })
            };
            type.GetMethod("Put").Invoke(store, new object[] { "invoice", HistoricalInvoiceId, invoice });
            // Simulate an invoice saved by a release without the metadata index.
            type.GetMethod("Run", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(store, new object[] { "DELETE FROM invoice_index WHERE id=?", new object[] { HistoricalInvoiceId } });
        }
    }

    private static async Task ApproveStock(SocketClient warehouse, SocketClient admin, object input)
    {
        var request = await Ok(warehouse, CommandType.APPROVAL_CREATE, input);
        await Ok(admin, CommandType.APPROVAL_DECIDE, new { Id = Id(request), Approved = true });
    }

    private static async Task<JToken> Ok(SocketClient socket, CommandType action, object input = null, byte[] file = null)
    {
        var packet = await socket.RequestAsync(action, input, file);
        Check(packet.Success, action + ": " + packet.Message);
        return packet.Data == null ? JValue.CreateNull() : WireJson.Parse(packet.Data);
    }

    private static async Task Failed(SocketClient socket, CommandType action, object input = null)
    {
        var packet = await socket.RequestAsync(action, input);
        Check(!packet.Success, "Expected failure for " + action);
    }

    private static Task<Packet> Watch(SocketClient socket, string action)
    {
        var completion = new TaskCompletionSource<Packet>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Packet> handler = null;
        handler = packet => { if (packet.Action == action) { socket.Push -= handler; completion.TrySetResult(packet); } };
        socket.Push += handler;
        return completion.Task;
    }

    private static async Task Pushed(Task<Packet> task)
    {
        Check(await Task.WhenAny(task, Task.Delay(2500)) == task, "Expected real-time push");
        await task;
    }

    private static string Id(JToken row) => (string)row["Id"];
    private static JToken Find(JToken list, string id) => list.First(row => Id(row) == id);
    private static void Check(bool condition, string context) { if (!condition) throw new InvalidOperationException(context); }
}

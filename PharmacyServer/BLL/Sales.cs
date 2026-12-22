using Newtonsoft.Json.Linq;
using SharedModels;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PharmacyServer.BLL
{
    internal sealed partial class PharmacyService
    {
        private static IEnumerable<string> Ingredients(string value) =>
            (value ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Key).Where(x => x.Length > 0).Distinct();

        private static JArray SaleItems(JObject data)
        {
            var input = data["Items"] as JArray;
            Require(input != null && input.Count >= 1 && input.Count <= 100 && input.All(x => x is JObject),
                "Giỏ cần 1 đến 100 dòng hợp lệ.");
            return Rows(input.OfType<JObject>().Select(row =>
            {
                string unit = Required(row, "Unit");
                Require(unit == "Hop" || unit == "Vi" || unit == "Vien", "Đơn vị phải là Hop, Vi hoặc Vien.");
                return new { Product = Code(row, "Product"), Unit = unit, Quantity = Count(row, "Quantity", 1) };
            }).GroupBy(row => new { row.Product, row.Unit })
              .OrderBy(group => group.Key.Product, StringComparer.Ordinal)
              .ThenBy(group => group.Key.Unit, StringComparer.Ordinal)
              .Select(group => new JObject { ["Product"] = group.Key.Product, ["Unit"] = group.Key.Unit,
                  ["Quantity"] = group.Sum(row => (long)row.Quantity) }));
        }

        private Dictionary<string, long> Basket(JObject data) => Basket(SaleItems(data));

        private Dictionary<string, long> Basket(JArray items)
        {
            var basket = new Dictionary<string, long>();
            foreach (var row in items.OfType<JObject>())
            {
                string id = Text(row, "Product");
                var product = Find("product", id);
                Require(Flag(product, "Active"), "Thuốc đã ngưng bán: " + id);
                basket.TryGetValue(id, out long previous);
                basket[id] = checked(previous + Long(row, "Quantity") * UnitFactor(product, Text(row, "Unit")));
            }
            return basket;
        }

        private static JObject SaleIdentity(JObject data) => new JObject
        {
            ["Items"] = SaleItems(data), ["Customer"] = Text(data, "Customer") ?? "",
            ["Voucher"] = Key(Text(data, "Voucher") ?? ""), ["RxId"] = Text(data, "RxId") ?? "",
            ["ShiftId"] = Text(data, "ShiftId") ?? ""
        };

        private static string BasketKey(Dictionary<string, long> basket) =>
            string.Join(";", basket.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Value.ToString(CultureInfo.InvariantCulture)));

        private JObject Quote(ClientSession session, JObject data, bool purchase)
        {
            var saleItems = SaleItems(data);
            var items = saleItems.OfType<JObject>().ToLookup(row => Text(row, "Product"));
            var basket = Basket(saleItems);
            var findings = new JArray();
            string customerId = Text(data, "Customer") ?? "";
            var customer = string.IsNullOrWhiteSpace(customerId) ? null : Find("customer", customerId);
            var allergies = new HashSet<string>(Ingredients(Text(customer, "Allergies")));
            var active = new HashSet<string>();
            var lots = Lots();
            var promotions = db.All("clearance").ToDictionary(x => Text(x, "Id"));
            var lines = new JArray();
            var allocations = new JArray();
            long subtotal = 0, cleared = 0;
            bool rxRequired = false;
            foreach (var entry in basket)
            {
                var product = Find("product", entry.Key);
                long price = Long(product, "Price");
                long amount = checked(price * entry.Value);
                subtotal = checked(subtotal + amount);
                rxRequired |= Flag(product, "Rx");
                foreach (string ingredient in Ingredients(Text(product, "Ingredients")))
                {
                    active.Add(ingredient);
                    if (allergies.Contains(ingredient)) findings.Add("DỊ ỨNG: " + Text(product, "Name") + " • " + ingredient);
                }
                var clearancePills = new Dictionary<string, long>();
                var candidates = AvailableLots(lots, entry.Key).ToList();
                // Allocate boxes before blisters and loose pills so smaller units cannot consume reserved packs.
                foreach (var row in items[entry.Key])
                {
                    string unit = Text(row, "Unit");
                    long pending = Long(row, "Quantity");
                    foreach (var lot in candidates)
                    {
                        long picked = PickSaleUnits(lot, unit, pending, product);
                        if (picked == 0) continue;
                        string lotId = Text(lot, "Id");
                        long pills = picked * UnitFactor(product, unit);
                        allocations.Add(new JObject { ["Lot"] = lotId, ["Unit"] = unit, ["Entered"] = picked, ["Quantity"] = pills });
                        if (promotions.TryGetValue(lotId, out var promo) && Flag(promo, "Active") && NearExpiry(lot))
                        {
                            clearancePills.TryGetValue(lotId, out long previous);
                            clearancePills[lotId] = previous + pills;
                        }
                        pending -= picked;
                        if (pending == 0) break;
                    }
                    if (pending != 0)
                        findings.Add("Không đủ tồn theo đơn vị " + (unit == "Hop" ? "hộp" : unit == "Vi" ? "vỉ" : "viên") + ": " + Text(product, "Name"));
                }
                long discount = clearancePills.Sum(x => Percent(checked(price * x.Value), Long(promotions[x.Key], "Percent")));
                cleared = checked(cleared + discount);
                lines.Add(new JObject { ["Product"] = entry.Key, ["Name"] = Text(product, "Name"), ["Quantity"] = entry.Value,
                    ["Price"] = price, ["Amount"] = amount - discount,
                    ["Packages"] = string.Join(" + ", items[entry.Key].Select(row =>
                        Long(row, "Quantity") + " " + (Text(row, "Unit") == "Hop" ? "hộp" : Text(row, "Unit") == "Vi" ? "vỉ" : "viên"))) });
            }
            foreach (var rule in db.All("interaction").Where(x => Flag(x, "Active") && active.Contains(Text(x, "A")) && active.Contains(Text(x, "B"))))
                findings.Add("TƯƠNG TÁC: " + Text(rule, "A") + " / " + Text(rule, "B") + " • " + Text(rule, "Note") + " • " + Text(rule, "Source"));
            string rx = Text(data, "RxId");
            if (rxRequired)
            {
                var prescription = string.IsNullOrEmpty(rx) ? null : db.Get("approval", rx);
                bool verified = prescription != null && Text(prescription, "Kind") == "Rx" &&
                    Same(Text(prescription, "Owner"), session.Username) && Text(prescription, "Status") == "Approved" &&
                    !Flag(prescription, "Consumed") && Text(prescription, "Day") == PharmacyTime.BusinessDay &&
                    Text(prescription, "Basket") == BasketKey(basket) && Text(prescription, "Customer") == customerId;
                if (!verified) findings.Add("Cần đơn thuốc đã duyệt cho đúng giỏ và khách hàng hôm nay.");
            }
            string voucherId = Text(data, "Voucher") ?? "";
            long points = Long(customer, "Points");
            long memberRate = points >= 500 ? 5 : points >= 100 ? 2 : 0;
            long memberDiscount = Percent(subtotal - cleared, memberRate);
            long voucherDiscount = 0;
            if (voucherId.Length > 0)
            {
                voucherId = Key(voucherId);
                var voucher = db.Get("voucher", voucherId);
                if (voucher == null || !Flag(voucher, "Active") || Long(voucher, "Used") >= Long(voucher, "Limit") ||
                    string.CompareOrdinal(Text(voucher, "Expiry"), PharmacyTime.BusinessDay) < 0)
                    findings.Add("Voucher đã hết hạn, hết lượt hoặc ngưng áp dụng.");
                else voucherDiscount = Percent(subtotal - cleared - memberDiscount, Long(voucher, "Percent"));
            }
            long total = subtotal - cleared - memberDiscount - voucherDiscount;
            if (purchase) Require(findings.Count == 0, string.Join(Environment.NewLine, findings.Values<string>()));
            var result = new JObject { ["Lines"] = lines, ["Subtotal"] = subtotal, ["Clearance"] = cleared, ["MemberDiscount"] = memberDiscount,
                ["VoucherDiscount"] = voucherDiscount, ["Total"] = total, ["Findings"] = findings, ["RxRequired"] = rxRequired };
            if (purchase)
            {
                result["Allocations"] = allocations;
                result["Customer"] = customerId;
                result["Voucher"] = voucherId;
                result["RxId"] = rxRequired ? rx : null;
            }
            return result;
        }

        private static long Percent(long amount, long rate) => checked(amount / 100 * rate + amount % 100 * rate / 100);

        // Gọi từ nhánh SALE trong giao dịch Execute, sau khi Server xác minh khoản thu.
        private JObject FinalizeSale(ClientSession session, JObject data, long confirmedTotal, string recordedMethod, long paid)
        {
            string id = Required(data, "Id", 32);
            Require(Guid.TryParseExact(id, "N", out var saleId), "Mã giao dịch không hợp lệ.");
            id = saleId.ToString("N");
            var previous = db.Get("invoice", id);
            Require(db.Get("saleResolution", id) == null, "Giao dịch đã khóa để hoàn khoản đã thu.");
            var identity = SaleIdentity(data);
            if (previous != null)
            {
                Require(Same(session.Username, Text(previous, "Owner")), "Mã hóa đơn đã được dùng.");
                Require(Long(previous, "Total") == confirmedTotal && Text(previous, "Payment") == recordedMethod &&
                    (previous["Paid"] == null || Long(previous, "Paid") == paid), "Mã giao dịch đã được ghi với thông tin thanh toán khác.");
                Require(previous["SaleRequest"] != null, "Hóa đơn cũ đã tồn tại. Kiểm tra bằng mã giao dịch trước khi thao tác tiếp.");
                Require(JToken.DeepEquals(previous["SaleRequest"], identity), "Mã giao dịch đã được ghi với giỏ hàng hoặc thông tin khác.");
                return InvoiceSummary(previous);
            }
            var shift = CurrentShift(session);
            Require(shift != null, "Cần mở ca trước khi ghi hóa đơn.");
            Require(string.IsNullOrEmpty(Text(data, "ShiftId")) || Text(data, "ShiftId") == Text(shift, "Id"),
                "Ca của giao dịch đã đóng. Kiểm tra khoản tiền đã nhận trước khi tạo hóa đơn mới.");
            var sale = Quote(session, data, true);
            long total = Long(sale, "Total");
            Require(total == confirmedTotal, "Giá hoặc khuyến mãi đã đổi. Kiểm tra lại tổng tiền.");
            foreach (var claim in sale["Allocations"].OfType<JObject>())
            {
                var lot = Find("lot", Text(claim, "Lot"));
                long picked = PickSaleUnits(lot, Text(claim, "Unit"), Long(claim, "Entered"), Find("product", Text(lot, "Product")));
                Require(picked == Long(claim, "Entered"), "Tồn đóng gói đã thay đổi.");
                SaveLot(lot);
            }
            if (!string.IsNullOrEmpty(Text(sale, "Voucher")))
            {
                var voucher = Find("voucher", Text(sale, "Voucher"));
                voucher["Used"] = Long(voucher, "Used") + 1;
                db.Put("voucher", Text(voucher, "Id"), voucher);
            }
            if (Flag(sale, "RxRequired"))
            {
                var prescription = Find("approval", Text(sale, "RxId"));
                prescription["Consumed"] = true;
                SaveApproval(prescription);
            }
            long points = total / 10000;
            if (!string.IsNullOrEmpty(Text(sale, "Customer")))
            {
                var customer = Find("customer", Text(sale, "Customer"));
                customer["Points"] = Long(customer, "Points") + points;
                db.Put("customer", Text(customer, "Id"), customer);
            }
            sale["Id"] = id;
            sale["SaleRequest"] = identity;
            sale["Owner"] = session.Username;
            sale["At"] = Now();
            sale["Day"] = PharmacyTime.BusinessDay;
            sale["Shift"] = Text(shift, "Id");
            sale["Counter"] = Text(shift, "Counter");
            sale["Payment"] = recordedMethod;
            sale["Paid"] = paid;
            sale["Change"] = paid - total;
            sale["Status"] = "Paid";
            sale["Points"] = points;
            db.Put("invoice", id, sale);
            var result = InvoiceSummary(sale);
            result["DisplayReceipt"] = new JObject
            {
                ["Lines"] = Rows(sale["Lines"].OfType<JObject>().Select(line => new JObject
                {
                    ["Name"] = Text(line, "Name"), ["Quantity"] = Long(line, "Quantity"), ["Amount"] = Long(line, "Amount")
                })),
                ["Total"] = total, ["Payment"] = recordedMethod, ["Paid"] = paid, ["Change"] = paid - total, ["Status"] = "Paid"
            };
            return result;
        }

        private JObject ResolveSale(ClientSession session, JObject data)
        {
            string input = Required(data, "Id", 32);
            Require(Guid.TryParseExact(input, "N", out var saleId), "Mã giao dịch không hợp lệ.");
            string id = saleId.ToString("N");
            var invoice = db.Get("invoice", id);
            if (invoice != null)
            {
                Require(Same(session.Username, Text(invoice, "Owner")), "Mã hóa đơn đã được dùng.");
                return new JObject { ["Id"] = id, ["Resolution"] = "Invoice", ["Invoice"] = InvoiceSummary(invoice) };
            }
            var resolution = db.Get("saleResolution", id);
            string action = Text(data, "Resolution");
            if (resolution == null && action == "Cancel")
            {
                string method = Required(data, "Payment", 20);
                Require(method == "Cash" || method == "Transfer" || method == "Card", "Hình thức thanh toán không hợp lệ.");
                resolution = new JObject { ["Id"] = id, ["Resolution"] = "AwaitingRefund", ["Owner"] = session.Username,
                    ["Paid"] = Number(data, "Paid"), ["Payment"] = method, ["Shift"] = Text(data, "ShiftId"), ["At"] = Now() };
                db.Put("saleResolution", id, resolution);
            }
            Require(resolution == null || Same(session.Username, Text(resolution, "Owner")), "Mã giao dịch đã được dùng.");
            if (action == "ConfirmRefund")
            {
                Require(resolution != null, "Cần khóa giao dịch trước khi hoàn khoản đã thu.");
                if (Text(resolution, "Resolution") != "Refunded")
                {
                    resolution["Resolution"] = "Refunded";
                    resolution["Note"] = Required(data, "Note", 300);
                    resolution["RefundedAt"] = Now();
                    db.Put("saleResolution", id, resolution);
                }
            }
            return resolution ?? new JObject { ["Id"] = id, ["Resolution"] = "Pending" };
        }

        private JObject CurrentShift(ClientSession session)
        {
            var index = db.Get("openShift", Key(session.Username));
            return index == null ? null : Find("shift", Text(index, "Id"));
        }

        private JObject ShiftView(ClientSession session)
        {
            var shift = CurrentShift(session);
            if (shift == null)
                return db.All("shift").Where(x => Same(Text(x, "Owner"), session.Username) && Text(x, "Status") == "Closed")
                    .OrderByDescending(x => Text(x, "Ended")).FirstOrDefault() ?? new JObject { ["Status"] = "Closed" };
            return MeasureOpenShift(shift);
        }

        private static bool RecognizedSale(JObject invoice) => Text(invoice, "Status") == "Paid" || invoice["RefundedOn"] != null;

        private JObject MeasureOpenShift(JObject shift)
        {
            string id = Text(shift, "Id");
            var invoices = db.ShiftInvoices(id);
            var sales = invoices.Where(x => Text(x, "Shift") == id && RecognizedSale(x)).ToList();
            long refundedCash = invoices.Where(x => Text(x, "RefundShift") == id).Sum(x => Long(x, "RefundAmount"));
            shift["CashRefunds"] = refundedCash;
            shift["Revenue"] = sales.Sum(x => Long(x, "Total")) - refundedCash;
            shift["Expected"] = Long(shift, "Opening") + sales.Where(x => Text(x, "Payment") == "Cash").Sum(x => Long(x, "Total")) - refundedCash;
            return shift;
        }

        private JArray ListShifts()
        {
            return Rows(db.All("shift").OrderByDescending(x => Text(x, "Status") == "Open").ThenByDescending(x => Text(x, "At"))
                .Take(100).Select(x => Text(x, "Status") == "Open" ? MeasureOpenShift(x) : x));
        }

        private JObject OpenShift(ClientSession session, JObject data)
        {
            Require(CurrentShift(session) == null, "Bạn đang có ca mở.");
            string counter = Required(data, "Counter", 40);
            Require(!db.All("openShift").Any(index => Same(Text(Find("shift", Text(index, "Id")), "Counter"), counter)),
                "Quầy này đang có ca mở.");
            var shift = new JObject { ["Id"] = NewId(), ["Status"] = "Open", ["Owner"] = session.Username,
                ["At"] = Now(), ["Opening"] = Number(data, "Opening"), ["Counter"] = counter };
            db.Put("shift", Text(shift, "Id"), shift);
            db.Put("openShift", Key(session.Username), new JObject { ["Id"] = Text(shift, "Id") });
            return shift;
        }

        private JObject CloseShift(ClientSession session, JObject data)
        {
            bool manager = session.Role == "Admin";
            var shift = manager ? Find("shift", Required(data, "Id", 32)) : CurrentShift(session);
            Require(Text(shift, "Status") == "Open", "Ca này không còn mở.");
            if (manager) shift["CloseReason"] = Required(data, "Reason", 300);
            MeasureOpenShift(shift);
            shift["Actual"] = Number(data, "Actual");
            shift["Difference"] = Long(shift, "Actual") - Long(shift, "Expected");
            shift["Status"] = "Closed";
            shift["Ended"] = Now();
            shift["ClosedBy"] = session.Username;
            db.Put("shift", Text(shift, "Id"), shift);
            db.Delete("openShift", Key(Text(shift, "Owner")));
            return shift;
        }

        private JObject Invoice(ClientSession session, string id)
        {
            var invoice = Find("invoice", id);
            Require(session.Role == "Admin" || Same(Text(invoice, "Owner"), session.Username), "Bạn không có quyền xem hóa đơn.");
            return invoice;
        }

        private static JObject InvoiceSummary(JObject invoice) => new JObject
        {
            ["Id"] = Text(invoice, "Id"), ["Day"] = Text(invoice, "Day"), ["At"] = Text(invoice, "At"),
            ["Owner"] = Text(invoice, "Owner"), ["Customer"] = Text(invoice, "Customer"), ["Total"] = Long(invoice, "Total"),
            ["Payment"] = Text(invoice, "Payment"), ["Status"] = Text(invoice, "Status"), ["Counter"] = Text(invoice, "Counter"),
            ["Paid"] = invoice["Paid"], ["Change"] = invoice["Change"]
        };

        private List<JObject> Invoices(ClientSession session, JObject data, bool report, bool refunds = false)
        {
            string from = string.IsNullOrEmpty(Text(data, "From")) ? (report ? "0001-01-01" : null) : Date(data, "From");
            string to = string.IsNullOrEmpty(Text(data, "To")) ? (report ? "9999-12-31" : null) : Date(data, "To");
            Require(from == null || to == null || string.CompareOrdinal(from, to) <= 0, "Khoảng ngày không hợp lệ.");
            string owner = session.Role == "Admin" ? null : Key(session.Username);
            string counter = Text(data, "Counter")?.ToUpperInvariant();
            int limit = report ? 0 : (data["Limit"] == null ? 500 : (int)Number(data, "Limit", 1, 500));
            int offset = report || data["Offset"] == null ? 0 : Count(data, "Offset");
            return db.Invoices(from, to, owner, Text(data, "Customer"), counter, report && !refunds, refunds, limit, offset);
        }

        private JObject Report(ClientSession session, JObject data)
        {
            var invoices = Invoices(session, data, true);
            var refunds = Invoices(session, data, true, true);
            bool monthly = Text(data, "Group") == "Month";
            string Period(string day) => monthly ? day.Substring(0, 7) : day;
            var salesByPeriod = invoices.ToLookup(x => Period(Text(x, "Day")));
            var refundsByPeriod = refunds.ToLookup(x => Period(Text(x, "RefundedOn")));
            var series = salesByPeriod.Select(g => g.Key).Union(refundsByPeriod.Select(g => g.Key)).OrderBy(key => key).Select(key =>
            {
                long gross = salesByPeriod[key].Sum(x => Long(x, "Total"));
                long refunded = refundsByPeriod[key].Sum(x => Long(x, "RefundAmount"));
                return new JObject { ["Period"] = key, ["Orders"] = salesByPeriod[key].Count(),
                    ["Gross"] = gross, ["Refunds"] = refunded, ["Revenue"] = gross - refunded };
            });
            var top = invoices.SelectMany(x => x["Lines"].OfType<JObject>()).GroupBy(x => Text(x, "Product"))
                .Select(g => new JObject { ["Product"] = g.Key, ["Name"] = Text(g.First(), "Name"), ["Quantity"] = g.Sum(x => Long(x, "Quantity")),
                    ["Revenue"] = g.Sum(x => Long(x, "Amount")) }).OrderByDescending(x => Long(x, "Quantity")).Take(20);
            long grossTotal = invoices.Sum(x => Long(x, "Total"));
            long refundTotal = refunds.Sum(x => Long(x, "RefundAmount"));
            return new JObject { ["Orders"] = invoices.Count, ["Revenue"] = grossTotal - refundTotal, ["Gross"] = grossTotal, ["Refunds"] = refundTotal,
                ["Today"] = invoices.Where(x => Text(x, "Day") == PharmacyTime.BusinessDay).Sum(x => Long(x, "Total")) -
                    refunds.Where(x => Text(x, "RefundedOn") == PharmacyTime.BusinessDay).Sum(x => Long(x, "RefundAmount")),
                ["Series"] = Rows(series), ["Top"] = Rows(top) };
        }

        private JObject RequestVoid(ClientSession session, JObject data)
        {
            string id = Required(data, "Id");
            var invoice = Invoice(session, id);
            Require(Text(invoice, "Status") == "Paid", "Hóa đơn đã hủy.");
            Require(!db.All("approval").Any(x => Text(x, "Invoice") == id && Text(x, "Status") == "Pending"), "Hóa đơn đang chờ duyệt hủy.");
            var row = NewApproval(session, "Void", Required(data, "Note"));
            row["Invoice"] = id;
            row["Payment"] = Text(invoice, "Payment");
            row["Total"] = Long(invoice, "Total");
            SaveApproval(row);
            return ApprovalSummary(row);
        }

        private JObject RequestSaleReturn(ClientSession session, JObject data)
        {
            string id = Required(data, "Invoice", 32);
            var invoice = Invoice(session, id);
            Require(Text(invoice, "Status") == "Voided" && Flag(invoice, "SeparateStockReturn"),
                "Cần hoàn tiền trước khi lập phiếu. Hóa đơn đã hủy theo quy trình cũ không được nhập lại lần nữa.");
            string lotId = Required(data, "Lot", 129);
            var lot = Find("lot", lotId);
            var product = Find("product", Text(lot, "Product"));
            var packages = ReadPackages(data);
            long quantity = PackageQuantity(packages, product);
            var request = NewApproval(session, "SaleReturn", Required(data, "Note", 300));
            request["Invoice"] = id;
            request["Lot"] = lotId;
            request["Product"] = Text(lot, "Product");
            request["Batch"] = Text(lot, "Batch");
            request["ReturnedPackages"] = packages;
            request["Quantity"] = quantity;
            request["Restockable"] = Flag(data, "Restockable");
            ValidateSaleReturn(invoice, request, product);
            SaveApproval(request);
            return ApprovalSummary(request);
        }

        private static void ValidateSaleReturn(JObject invoice, JObject request, JObject product)
        {
            string lotId = Text(request, "Lot");
            var sold = (invoice["Allocations"] as JArray ?? new JArray()).OfType<JObject>()
                .Where(x => Text(x, "Lot") == lotId).ToList();
            var packages = (JObject)request["ReturnedPackages"];
            var received = invoice["SaleReturns"]?[lotId] as JObject;
            long quantity = Long(request, "Quantity");
            Require(quantity > 0 && quantity + Long(received, "Quantity") <= sold.Sum(x => Long(x, "Quantity")),
                "Số lượng nhận lại vượt quá phần đã bán của lô.");
            // Older allocations only recorded pill equivalents. For typed allocations, forbid reassembling larger packs.
            if (sold.All(x => x["Unit"] != null))
            {
                long boxes = Long(received, "Boxes") + Long(packages, "Boxes");
                long blisters = Long(received, "Blisters") + Long(packages, "Blisters");
                long soldBoxes = sold.Where(x => Text(x, "Unit") == "Hop").Sum(x => Long(x, "Entered"));
                long soldBlisters = sold.Where(x => Text(x, "Unit") == "Vi").Sum(x => Long(x, "Entered"));
                Require(boxes <= soldBoxes && blisters <= soldBlisters + (soldBoxes - boxes) * Long(product, "BlistersPerBox"),
                    "Quy cách hàng trả vượt số hộp hoặc vỉ đã bán của lô.");
            }
        }

        private void ApplySaleReturn(JObject request)
        {
            var invoice = Find("invoice", Text(request, "Invoice"));
            string lotId = Text(request, "Lot");
            var lot = Find("lot", lotId);
            var product = Find("product", Text(lot, "Product"));
            ValidateSaleReturn(invoice, request, product);
            var packages = (JObject)request["ReturnedPackages"];
            if (Flag(request, "Restockable"))
            {
                Require(Usable(lot), "Lô đã hết hạn. Chỉ có thể ghi nhận hàng trả không nhập lại.");
                AddPackageCounts(lot, packages, product);
                SaveLot(lot);
            }
            if (invoice["SaleReturns"] == null) invoice["SaleReturns"] = new JObject();
            var all = (JObject)invoice["SaleReturns"];
            var received = all[lotId] as JObject ?? new JObject();
            foreach (string field in new[] { "Boxes", "Blisters", "Loose" })
                received[field] = Long(received, field) + Long(packages, field);
            received["Quantity"] = Long(received, "Quantity") + Long(request, "Quantity");
            all[lotId] = received;
            db.Put("invoice", Text(invoice, "Id"), invoice);
        }

        private void ApplyVoid(ClientSession session, JObject request, JObject decision)
        {
            var invoice = Find("invoice", Text(request, "Invoice"));
            Require(Text(invoice, "Status") == "Paid", "Hóa đơn đã hủy.");
            long total = Long(invoice, "Total");
            JObject cashShift = null;
            if (total > 0)
            {
                Require(Flag(decision, "RefundConfirmed"), "Xác nhận đã hoàn tiền trước khi duyệt hủy.");
                if (Text(invoice, "Payment") == "Cash")
                {
                    string counter = Required(decision, "RefundCounter", 40);
                    cashShift = db.All("openShift").Select(x => Find("shift", Text(x, "Id")))
                        .FirstOrDefault(x => Same(Text(x, "Counter"), counter));
                    Require(cashShift != null, "Quầy hoàn tiền chưa có ca mở.");
                }
            }
            invoice["SeparateStockReturn"] = true;
            if (!string.IsNullOrEmpty(Text(invoice, "Voucher")))
            {
                var voucher = Find("voucher", Text(invoice, "Voucher"));
                voucher["Used"] = Math.Max(0, Long(voucher, "Used") - 1);
                db.Put("voucher", Text(voucher, "Id"), voucher);
            }
            if (!string.IsNullOrEmpty(Text(invoice, "Customer")))
            {
                var customer = Find("customer", Text(invoice, "Customer"));
                customer["Points"] = Math.Max(0, Long(customer, "Points") - Long(invoice, "Points"));
                db.Put("customer", Text(customer, "Id"), customer);
            }
            invoice["Status"] = "Voided";
            invoice["VoidedAt"] = Now();
            invoice["RefundedOn"] = PharmacyTime.BusinessDay;
            invoice["RefundAmount"] = total;
            invoice["RefundedBy"] = session.Username;
            invoice["RefundShift"] = Text(cashShift, "Id");
            invoice["RefundCounter"] = Text(cashShift, "Counter");
            request["RefundedOn"] = invoice["RefundedOn"];
            request["RefundAmount"] = total;
            request["RefundCounter"] = invoice["RefundCounter"];
            db.Put("invoice", Text(invoice, "Id"), invoice);
        }
    }
}

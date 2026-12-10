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

        private Dictionary<string, long> Basket(JObject data)
        {
            var input = data["Items"] as JArray;
            Require(input != null && input.Count >= 1 && input.Count <= 100, "Giỏ cần 1 đến 100 dòng.");
            var basket = new Dictionary<string, long>();
            foreach (var row in input.OfType<JObject>())
            {
                string id = Code(row, "Product");
                var product = Find("product", id);
                Require(Flag(product, "Active"), "Thuốc đã ngưng bán: " + id);
                long quantity = checked(Count(row, "Quantity", 1) * UnitFactor(product, Required(row, "Unit")));
                basket.TryGetValue(id, out long previous);
                basket[id] = checked(previous + quantity);
            }
            Require(input.All(x => x is JObject), "Dòng giỏ hàng không hợp lệ.");
            return basket;
        }

        private static string BasketKey(Dictionary<string, long> basket) =>
            string.Join(";", basket.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Value.ToString(CultureInfo.InvariantCulture)));

        private JObject Quote(ClientSession session, JObject data, bool purchase)
        {
            var basket = Basket(data);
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
                long pending = entry.Value;
                long discount = 0;
                foreach (var lot in AvailableLots(lots, entry.Key))
                {
                    string lotId = Text(lot, "Id");
                    long picked = Math.Min(Long(lot, "Quantity"), pending);
                    allocations.Add(new JObject { ["Lot"] = lotId, ["Quantity"] = picked });
                    if (promotions.TryGetValue(lotId, out var promo) && Flag(promo, "Active") && NearExpiry(lot))
                        discount = checked(discount + Percent(checked(price * picked), Long(promo, "Percent")));
                    pending -= picked;
                    if (pending == 0) break;
                }
                if (pending != 0) findings.Add("Không đủ tồn khả dụng: " + Text(product, "Name"));
                cleared = checked(cleared + discount);
                lines.Add(new JObject { ["Product"] = entry.Key, ["Name"] = Text(product, "Name"), ["Quantity"] = entry.Value,
                    ["Price"] = price, ["Amount"] = amount - discount });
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
        private JObject FinalizeSale(ClientSession session, JObject data, long confirmedTotal, string recordedMethod)
        {
            string id = Required(data, "Id", 32);
            Require(Guid.TryParseExact(id, "N", out _), "Mã giao dịch không hợp lệ.");
            var previous = db.Get("invoice", id);
            if (previous != null)
            {
                Require(Same(session.Username, Text(previous, "Owner")), "Mã hóa đơn đã được dùng.");
                return InvoiceSummary(previous);
            }
            var shift = CurrentShift(session);
            Require(shift != null, "Cần mở ca trước khi ghi hóa đơn.");
            var sale = Quote(session, data, true);
            long total = Long(sale, "Total");
            Require(total == confirmedTotal, "Giá hoặc khuyến mãi đã đổi. Kiểm tra lại tổng tiền.");
            foreach (var claim in sale["Allocations"].OfType<JObject>())
            {
                var lot = Find("lot", Text(claim, "Lot"));
                TakePackages(lot, Long(claim, "Quantity"), Find("product", Text(lot, "Product")));
                db.Put("lot", Text(lot, "Id"), lot);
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
            sale["Owner"] = session.Username;
            sale["At"] = Now();
            sale["Day"] = PharmacyTime.BusinessDay;
            sale["Shift"] = Text(shift, "Id");
            sale["Counter"] = Text(shift, "Counter");
            sale["Payment"] = recordedMethod;
            sale["Status"] = "Paid";
            sale["Points"] = points;
            db.Put("invoice", id, sale);
            return InvoiceSummary(sale);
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
            var sales = db.All("invoice").Where(x => Text(x, "Shift") == Text(shift, "Id") && Text(x, "Status") == "Paid").ToList();
            shift["Revenue"] = sales.Sum(x => Long(x, "Total"));
            shift["Expected"] = Long(shift, "Opening") + sales.Where(x => Text(x, "Payment") == "Cash").Sum(x => Long(x, "Total"));
            return shift;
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
            var shift = ShiftView(session);
            Require(Text(shift, "Status") == "Open", "Bạn chưa mở ca.");
            shift["Actual"] = Number(data, "Actual");
            shift["Difference"] = Long(shift, "Actual") - Long(shift, "Expected");
            shift["Status"] = "Closed";
            shift["Ended"] = Now();
            db.Put("shift", Text(shift, "Id"), shift);
            db.Delete("openShift", Key(session.Username));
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
            ["Payment"] = Text(invoice, "Payment"), ["Status"] = Text(invoice, "Status"), ["Counter"] = Text(invoice, "Counter")
        };

        private IEnumerable<JObject> Invoices(ClientSession session, JObject data, bool paid)
        {
            string from = string.IsNullOrEmpty(Text(data, "From")) ? "0001-01-01" : Date(data, "From");
            string to = string.IsNullOrEmpty(Text(data, "To")) ? "9999-12-31" : Date(data, "To");
            Require(string.CompareOrdinal(from, to) <= 0, "Khoảng ngày không hợp lệ.");
            string customer = Text(data, "Customer");
            return db.All("invoice").Where(x => (session.Role == "Admin" || Same(Text(x, "Owner"), session.Username)) &&
                (!paid || Text(x, "Status") == "Paid") && string.CompareOrdinal(Text(x, "Day"), from) >= 0 &&
                string.CompareOrdinal(Text(x, "Day"), to) <= 0 && (string.IsNullOrEmpty(customer) || Text(x, "Customer") == customer));
        }

        private JObject Report(ClientSession session, JObject data)
        {
            var invoices = Invoices(session, data, true).ToList();
            bool monthly = Text(data, "Group") == "Month";
            var series = invoices.GroupBy(x => monthly ? Text(x, "Day").Substring(0, 7) : Text(x, "Day")).OrderBy(g => g.Key)
                .Select(g => new JObject { ["Period"] = g.Key, ["Orders"] = g.Count(), ["Revenue"] = g.Sum(x => Long(x, "Total")) });
            var top = invoices.SelectMany(x => x["Lines"].OfType<JObject>()).GroupBy(x => Text(x, "Product"))
                .Select(g => new JObject { ["Product"] = g.Key, ["Name"] = Text(g.First(), "Name"), ["Quantity"] = g.Sum(x => Long(x, "Quantity")),
                    ["Revenue"] = g.Sum(x => Long(x, "Amount")) }).OrderByDescending(x => Long(x, "Quantity")).Take(20);
            return new JObject { ["Orders"] = invoices.Count, ["Revenue"] = invoices.Sum(x => Long(x, "Total")),
                ["Today"] = invoices.Where(x => Text(x, "Day") == PharmacyTime.BusinessDay).Sum(x => Long(x, "Total")),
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
            SaveApproval(row);
            return ApprovalSummary(row);
        }

        private void ApplyVoid(JObject request)
        {
            var invoice = Find("invoice", Text(request, "Invoice"));
            Require(Text(invoice, "Status") == "Paid", "Hóa đơn đã hủy.");
            foreach (var allocation in invoice["Allocations"].OfType<JObject>())
            {
                var lot = Find("lot", Text(allocation, "Lot"));
                AddPackages(lot, "Vien", Long(allocation, "Quantity"), Find("product", Text(lot, "Product")));
                db.Put("lot", Text(lot, "Id"), lot);
            }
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
            db.Put("invoice", Text(invoice, "Id"), invoice);
        }
    }
}

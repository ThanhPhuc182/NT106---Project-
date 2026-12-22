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
        private static string LotId(string product, string batch) => product + "|" + batch;
        private static string Code(JObject data, string field)
        {
            string value = Key(Required(data, field, 64));
            Require(value.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'), field + " chỉ nhận chữ, số và dấu -_.");
            return value;
        }

        private JObject SaveProduct(ClientSession session, JObject data)
        {
            string id = Code(data, "Id");
            var old = db.Get("product", id);
            var barcode = Text(data, "Barcode");
            Require(string.IsNullOrEmpty(barcode) || barcode.Length <= 64, "Mã vạch quá dài.");
            Require(string.IsNullOrEmpty(barcode) || !db.All("product").Any(p => Text(p, "Id") != id && Same(Text(p, "Barcode"), barcode)), "Mã vạch đã được dùng.");
            long box = Count(data, "BlistersPerBox", 1);
            long blister = Count(data, "PillsPerBlister", 1);
            Require(box * blister <= 100000, "Quy đổi vượt giới hạn.");
            if (old != null && Lots().Any(l => Text(l, "Product") == id) &&
                (Long(old, "BlistersPerBox") != box || Long(old, "PillsPerBlister") != blister))
                throw new DomainException("Thuốc đã có lô. Hãy tạo mã thuốc mới để thay đổi quy đổi.");
            if (session.Role == "Warehouse" && old != null)
                Require(Long(old, "Price") == Number(data, "Price", 1), "Quản lý mới có quyền thay đổi giá.");
            var item = new JObject { ["Id"] = id, ["Name"] = Required(data, "Name"), ["Ingredients"] = Required(data, "Ingredients"),
                ["Barcode"] = barcode, ["Price"] = Number(data, "Price", 1, 1000000000), ["MinStock"] = Count(data, "MinStock"),
                ["BlistersPerBox"] = box, ["PillsPerBlister"] = blister, ["Rx"] = Flag(data, "Rx"), ["Active"] = Flag(data, "Active") };
            db.Put("product", id, item);
            return item;
        }

        private JObject SaveSupplier(JObject data)
        {
            string id = Code(data, "Id");
            var supplier = new JObject { ["Id"] = id, ["Name"] = Required(data, "Name"), ["Phone"] = Text(data, "Phone"), ["Address"] = Text(data, "Address") };
            db.Put("supplier", id, supplier);
            return supplier;
        }

        private JObject SaveCustomer(JObject data)
        {
            string phone = Required(data, "Id", 16);
            Require(phone.Length >= 8 && phone.All(c => c >= '0' && c <= '9'), "SĐT cần từ 8 đến 16 chữ số.");
            var old = db.Get("customer", phone);
            var customer = new JObject { ["Id"] = phone, ["Name"] = Required(data, "Name"), ["Allergies"] = Text(data, "Allergies"), ["Points"] = Long(old, "Points") };
            db.Put("customer", phone, customer);
            return customer;
        }

        private List<JObject> Lots() => db.All("lot");
        private static bool Usable(JObject lot) => string.CompareOrdinal(Text(lot, "Expiry"), PharmacyTime.BusinessDay) >= 0;
        private static bool NearExpiry(JObject lot) =>
            Usable(lot) && string.CompareOrdinal(Text(lot, "Expiry"), PharmacyTime.Today.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) < 0;
        private IEnumerable<JObject> NearDate()
        {
            var promos = db.All("clearance").ToDictionary(x => Text(x, "Id"));
            return Lots().Where(x => NearExpiry(x) && Long(x, "Quantity") > 0).OrderBy(x => Text(x, "Expiry"))
                .Select(lot =>
                {
                    if (promos.TryGetValue(Text(lot, "Id"), out var promo))
                    {
                        lot["Active"] = Flag(promo, "Active");
                        lot["Percent"] = Long(promo, "Percent");
                    }
                    return lot;
                });
        }

        private JArray Products(string search)
        {
            var lots = Lots().Where(Usable).ToLookup(x => Text(x, "Product"));
            var clearance = db.All("clearance").ToDictionary(x => Text(x, "Id"));
            return Rows(db.All("product").Where(x => Matches(search, x, "Id", "Name", "Ingredients", "Barcode")).Select(p =>
            {
                string id = Text(p, "Id");
                p["Stock"] = lots[id].Sum(x => Long(x, "Quantity"));
                var firstLot = AvailableLots(lots[id], id).FirstOrDefault();
                if (firstLot != null && clearance.TryGetValue(Text(firstLot, "Id"), out var promo) && NearExpiry(firstLot) && Flag(promo, "Active"))
                    p["ClearancePercent"] = Long(promo, "Percent");
                return p;
            }));
        }

        private JArray Alerts()
        {
            var products = Products(null).OfType<JObject>()
                .Where(p => Flag(p, "Active") && Long(p, "Stock") < Long(p, "MinStock"))
                .Select(p => new JObject { ["Type"] = "Tồn dưới định mức", ["Product"] = Text(p, "Id"), ["Details"] = Text(p, "Name") + " | " + Long(p, "Stock") + "/" + Long(p, "MinStock") });
            var expiring = Lots().Where(x => Long(x, "Quantity") > 0 && (!Usable(x) || NearExpiry(x)))
                .Select(x => new JObject { ["Type"] = Usable(x) ? "Cận hạn" : "Hết hạn", ["Product"] = Text(x, "Product"), ["Details"] = Text(x, "Batch") + " | " + Text(x, "Expiry") });
            return Rows(products.Concat(expiring));
        }

        public JArray StockAlerts() { lock (gate) return Alerts(); }

        private static IEnumerable<JObject> AvailableLots(IEnumerable<JObject> lots, string product) =>
            lots.Where(x => Text(x, "Product") == product && Usable(x) && Long(x, "Quantity") > 0)
                .OrderBy(x => Text(x, "Expiry"), StringComparer.Ordinal).ThenBy(x => Text(x, "Id"), StringComparer.Ordinal);

        private JObject SaveVoucher(JObject data)
        {
            string id = Code(data, "Id");
            var old = db.Get("voucher", id);
            long limit = Count(data, "Limit", 1);
            Require(limit >= Long(old, "Used"), "Giới hạn phải >= số lượt đã dùng.");
            var row = new JObject { ["Id"] = id, ["Percent"] = Number(data, "Percent", 1, 100), ["Limit"] = limit,
                ["Used"] = Long(old, "Used"), ["Active"] = Flag(data, "Active"), ["Expiry"] = Date(data, "Expiry") };
            db.Put("voucher", id, row);
            return row;
        }

        private JObject SaveClearance(JObject data)
        {
            string id = LotId(Code(data, "Product"), Code(data, "Batch"));
            Require(NearExpiry(Find("lot", id)), "Xả hàng chỉ áp dụng cho lô còn hạn và cận hạn dưới 30 ngày.");
            var promo = new JObject { ["Id"] = id, ["Percent"] = Number(data, "Percent", 1, 100), ["Active"] = Flag(data, "Active") };
            db.Put("clearance", id, promo);
            return promo;
        }

        private JObject SaveRule(JObject data)
        {
            string[] names = { Key(Required(data, "A")), Key(Required(data, "B")) };
            Array.Sort(names, StringComparer.Ordinal);
            Require(names[0] != names[1] && names.All(n => !n.Contains("|")), "Cần hai hoạt chất khác nhau.");
            string id = string.Join("|", names);
            var rule = new JObject { ["Id"] = id, ["A"] = names[0], ["B"] = names[1],
                ["Note"] = Required(data, "Note", 500), ["Source"] = Required(data, "Source", 500), ["Active"] = Flag(data, "Active") };
            db.Put("interaction", id, rule);
            return rule;
        }

        private JObject CreateStockRequest(ClientSession session, JObject data)
        {
            string kind = Required(data, "Kind");
            if (kind == "SaleReturn")
            {
                Permit(session, "Admin", "Pharmacist");
                return RequestSaleReturn(session, data);
            }
            if (kind == "Restock") Permit(session, "Pharmacist");
            else Permit(session, "Warehouse", "Admin");
            Require(new[] { "Receipt", "Dispose", "Return", "Count", "Split", "Restock" }.Contains(kind), "Loại phiếu không hợp lệ.");
            string product = Code(data, "Product");
            var drug = Find("product", product);
            JObject request = NewApproval(session, kind, Text(data, "Note"));
            request["Product"] = product;
            if (kind == "Restock")
            {
                request["Quantity"] = Count(data, "Quantity", 1);
                request["Counter"] = Required(data, "Counter", 40);
            }
            else
            {
                string batch = Code(data, "Batch");
                string id = LotId(product, batch);
                request["Batch"] = batch;
                var existing = db.Get("lot", id);
                if (kind == "Receipt" || kind == "Return")
                {
                    string supplier = Code(data, "Supplier");
                    Find("supplier", supplier);
                    request["Supplier"] = supplier;
                }
                if (kind == "Receipt")
                {
                    string expiry = Date(data, "Expiry");
                    Require(string.CompareOrdinal(expiry, PharmacyTime.BusinessDay) >= 0, "Lô nhập đã hết hạn.");
                    request["Expiry"] = expiry;
                }
                else
                {
                    Require(existing != null, "Không tìm thấy lô.");
                    if (kind == "Count") request["SnapshotRevision"] = Long(existing, "Revision");
                }
                if (kind == "Count" && data["Boxes"] != null)
                {
                    var packages = ReadPackages(data);
                    request["CountedPackages"] = packages;
                    request["Quantity"] = PackageQuantity(packages, drug);
                    SaveApproval(request);
                    return ApprovalSummary(request);
                }
                long entered = Count(data, "Quantity", kind == "Count" ? 0 : 1);
                string unit = Text(data, "Unit") ?? "Vien";
                request["Entered"] = entered;
                request["Unit"] = unit;
                request["Quantity"] = checked(entered * UnitFactor(drug, unit));
                if (kind == "Split")
                {
                    string from = Required(data, "Unit");
                    Require(from == "Hop" || from == "Vi", "Tách lẻ chỉ áp dụng từ Hộp hoặc Vỉ.");
                    request["FromUnit"] = from;
                    request["Note"] = (from == "Hop" ? "Hộp → Vỉ" : "Vỉ → Viên") + " | " + Text(data, "Note");
                }
            }
            SaveApproval(request);
            return ApprovalSummary(request);
        }

        private void ApplyStock(JObject req)
        {
            string kind = Text(req, "Kind");
            string id = LotId(Text(req, "Product"), Text(req, "Batch"));
            var lot = db.Get("lot", id);
            var product = Find("product", Text(req, "Product"));
            long quantity = Long(req, "Quantity");
            if (kind == "Receipt")
            {
                lot = lot ?? new JObject { ["Id"] = id, ["Product"] = Text(req, "Product"), ["Batch"] = Text(req, "Batch"),
                    ["Expiry"] = Text(req, "Expiry"), ["Supplier"] = Text(req, "Supplier"), ["Quantity"] = 0 };
                Require(Usable(lot) && Text(lot, "Expiry") == Text(req, "Expiry") && Text(lot, "Supplier") == Text(req, "Supplier"),
                    "Hạn hoặc nhà cung cấp của số lô không khớp.");
                AddPackages(lot, Text(req, "Unit") ?? "Vien", Text(req, "Unit") == null ? quantity : Long(req, "Entered"), product);
            }
            else
            {
                Require(lot != null, "Lô không còn tồn tại.");
                long current = Long(lot, "Quantity");
                switch (kind)
                {
                    case "Dispose": Require(!Usable(lot), "Phiếu hủy chỉ áp dụng lô hết hạn."); goto case "Return";
                    case "Return":
                        if (kind == "Return") Require(Text(lot, "Supplier") == Text(req, "Supplier"), "Nhà cung cấp không khớp số lô.");
                        Require(current >= quantity, "Lô không đủ số lượng.");
                        TakePackages(lot, quantity, product);
                        break;
                    case "Count":
                        Require(req["SnapshotRevision"] != null && Long(lot, "Revision") == Long(req, "SnapshotRevision"),
                            "Tồn kho đã thay đổi hoặc phiếu dùng mẫu cũ. Hãy lập phiếu kiểm kê mới.");
                        lot["Quantity"] = lot["Boxes"] = lot["Blisters"] = lot["Loose"] = 0;
                        if (req["CountedPackages"] is JObject counted) AddPackageCounts(lot, counted, product);
                        else AddPackages(lot, Text(req, "Unit") ?? "Vien", Text(req, "Unit") == null ? quantity : Long(req, "Entered"), product);
                        break;
                    case "Split":
                        Require(Usable(lot) && current >= quantity, "Lô không đủ số lượng đủ hạn để tách.");
                        EnsurePackages(lot);
                        long packs = quantity / UnitFactor(product, Text(req, "FromUnit"));
                        if (Text(req, "FromUnit") == "Hop")
                        {
                            Require(Long(lot, "Boxes") >= packs, "Lô không đủ hộp nguyên để tách.");
                            lot["Boxes"] = Long(lot, "Boxes") - packs;
                            lot["Blisters"] = Long(lot, "Blisters") + packs * Long(product, "BlistersPerBox");
                        }
                        else
                        {
                            Require(Long(lot, "Blisters") >= packs, "Lô không đủ vỉ nguyên để tách.");
                            lot["Blisters"] = Long(lot, "Blisters") - packs;
                            lot["Loose"] = Long(lot, "Loose") + quantity;
                        }
                        lot["LastSplit"] = Text(req, "Note");
                        lot["LastSplitAt"] = Now();
                        break;
                }
            }
            SaveLot(lot);
        }

        private void SaveLot(JObject lot)
        {
            lot["Revision"] = checked(Long(lot, "Revision") + 1);
            db.Put("lot", Text(lot, "Id"), lot);
        }

        private static JObject ReadPackages(JObject data) => new JObject
        {
            ["Boxes"] = Count(data, "Boxes"), ["Blisters"] = Count(data, "Blisters"), ["Loose"] = Count(data, "Loose")
        };

        private static long PackageQuantity(JObject counts, JObject product) =>
            Long(counts, "Boxes") * UnitFactor(product, "Hop") +
            Long(counts, "Blisters") * UnitFactor(product, "Vi") + Long(counts, "Loose");

        private static void AddPackageCounts(JObject lot, JObject counts, JObject product)
        {
            AddPackages(lot, "Hop", Long(counts, "Boxes"), product);
            AddPackages(lot, "Vi", Long(counts, "Blisters"), product);
            AddPackages(lot, "Vien", Long(counts, "Loose"), product);
        }

        private static long PickSaleUnits(JObject lot, string unit, long requested, JObject product)
        {
            EnsurePackages(lot);
            long boxes = Long(lot, "Boxes"), blisters = Long(lot, "Blisters"), loose = Long(lot, "Loose");
            long perBox = Long(product, "BlistersPerBox"), perBlister = Long(product, "PillsPerBlister");
            long picked;
            if (unit == "Hop")
            {
                picked = Math.Min(requested, boxes);
                boxes -= picked;
            }
            else if (unit == "Vi")
            {
                picked = Math.Min(requested, blisters + boxes * perBox);
                long opened = (Math.Max(0, picked - blisters) + perBox - 1) / perBox;
                boxes -= opened;
                blisters += opened * perBox - picked;
            }
            else
            {
                picked = Math.Min(requested, Long(lot, "Quantity"));
                long openBlisters = (Math.Max(0, picked - loose) + perBlister - 1) / perBlister;
                long openBoxes = (Math.Max(0, openBlisters - blisters) + perBox - 1) / perBox;
                boxes -= openBoxes;
                blisters += openBoxes * perBox - openBlisters;
                loose += openBlisters * perBlister - picked;
            }
            lot["Boxes"] = boxes;
            lot["Blisters"] = blisters;
            lot["Loose"] = loose;
            lot["Quantity"] = Long(lot, "Quantity") - picked * UnitFactor(product, unit);
            return picked;
        }

        private static long UnitFactor(JObject product, string unit)
        {
            switch (unit)
            {
                case "Vien": return 1;
                case "Vi": return Long(product, "PillsPerBlister");
                case "Hop": return Long(product, "PillsPerBlister") * Long(product, "BlistersPerBox");
                default: throw new DomainException("Đơn vị phải là Hop, Vi hoặc Vien.");
            }
        }

        private static void EnsurePackages(JObject lot)
        {
            if (lot["Loose"] != null) return;
            lot["Boxes"] = 0;
            lot["Blisters"] = 0;
            lot["Loose"] = Long(lot, "Quantity");
        }

        private static void AddPackages(JObject lot, string unit, long amount, JObject product)
        {
            EnsurePackages(lot);
            string field = unit == "Hop" ? "Boxes" : unit == "Vi" ? "Blisters" : "Loose";
            lot[field] = checked(Long(lot, field) + amount);
            lot["Quantity"] = checked(Long(lot, "Quantity") + amount * UnitFactor(product, unit));
        }

        private static void TakePackages(JObject lot, long quantity, JObject product)
        {
            EnsurePackages(lot);
            Require(quantity <= Long(lot, "Quantity"), "Lô không đủ số lượng.");
            long boxes = Long(lot, "Boxes"), blisters = Long(lot, "Blisters"), loose = Long(lot, "Loose");
            long blisterSize = UnitFactor(product, "Vi"), boxSize = UnitFactor(product, "Hop");
            // Use intact packs for exact multiples and open only enough packs for the remainder.
            long useBoxes = Math.Min(boxes, quantity / boxSize);
            boxes -= useBoxes;
            long left = quantity - useBoxes * boxSize;
            long useBlisters = Math.Min(blisters, left / blisterSize);
            blisters -= useBlisters;
            left -= useBlisters * blisterSize;
            if (left > loose)
            {
                long neededBlisters = (left - loose + blisterSize - 1) / blisterSize;
                if (neededBlisters > blisters)
                {
                    long perBox = Long(product, "BlistersPerBox");
                    long openBoxes = (neededBlisters - blisters + perBox - 1) / perBox;
                    boxes -= openBoxes;
                    blisters += openBoxes * perBox;
                }
                blisters -= neededBlisters;
                loose += neededBlisters * blisterSize;
            }
            lot["Boxes"] = boxes;
            lot["Blisters"] = blisters;
            lot["Loose"] = loose - left;
            lot["Quantity"] = Long(lot, "Quantity") - quantity;
        }
    }
}

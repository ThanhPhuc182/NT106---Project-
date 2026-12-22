using Newtonsoft.Json.Linq;
using SharedModels;
using System;
using System.IO;
using System.Linq;

namespace PharmacyServer.BLL
{
    internal sealed partial class PharmacyService
    {
        private static JObject NewApproval(ClientSession session, string kind, string note) => new JObject
        {
            ["Id"] = NewId(), ["Kind"] = kind, ["Owner"] = session.Username, ["At"] = Now(),
            ["Day"] = PharmacyTime.BusinessDay, ["Status"] = "Pending", ["Note"] = note
        };

        private void SaveApproval(JObject item) => db.Put("approval", Text(item, "Id"), item);

        private JObject ApprovalSummary(JObject item)
        {
            var summary = (JObject)item.DeepClone();
            summary.Remove("Basket");
            summary.Remove("Snapshot");
            summary.Remove("SnapshotRevision");
            if (Text(item, "Kind") == "Void" && summary["Total"] == null)
            {
                var invoice = db.Get("invoice", Text(item, "Invoice"));
                summary["Total"] = Long(invoice, "Total");
                summary["Payment"] = Text(invoice, "Payment");
            }
            return summary;
        }

        private JObject Decide(ClientSession session, JObject data)
        {
            var item = Find("approval", Required(data, "Id"));
            string kind = Text(item, "Kind");
            if (kind == "Restock") Permit(session, "Admin", "Warehouse");
            else Permit(session, "Admin");
            Require(Text(item, "Status") == "Pending", "Phiếu đã được xử lý.");
            bool approved = Flag(data, "Approved");
            if (approved)
            {
                switch (kind)
                {
                    case "Void": ApplyVoid(session, item, data); break;
                    case "SaleReturn":
                        Require(!Flag(item, "Restockable") || Flag(data, "StockConfirmed"),
                            "Xác nhận thuốc đủ điều kiện nhập lại.");
                        ApplySaleReturn(item);
                        break;
                    case "Rx": case "Restock": break;
                    default: ApplyStock(item); break;
                }
            }
            item["Status"] = approved ? "Approved" : "Rejected";
            item["DecidedBy"] = session.Username;
            item["DecidedAt"] = Now();
            item["DecisionNote"] = Text(data, "Note");
            SaveApproval(item);
            return ApprovalSummary(item);
        }

        private JObject SubmitRx(ClientSession session, JObject data, byte[] file)
        {
            var prescription = NewApproval(session, "Rx", Text(data, "Note"));
            string customer = Text(data, "Customer") ?? "";
            if (customer.Length > 0) Find("customer", customer);
            var basket = Basket(data);
            prescription["Basket"] = BasketKey(basket);
            prescription["Items"] = Rows(basket.Select(x => new JObject
            {
                ["Product"] = x.Key, ["Name"] = Text(Find("product", x.Key), "Name"), ["Quantity"] = x.Value
            }));
            prescription["ClinicalWarnings"] = new JArray(Quote(session, data, false)["Findings"].Values<string>()
                .Where(x => x.StartsWith("DỊ ỨNG:", StringComparison.Ordinal) || x.StartsWith("TƯƠNG TÁC:", StringComparison.Ordinal)));
            prescription["Customer"] = customer;
            string id = Text(prescription, "Id");
            prescription["File"] = SaveAttachment(id, session.Username, "Rx", Required(data, "FileName"), file, false);
            SaveApproval(prescription);
            return ApprovalSummary(prescription);
        }

        private static bool CanReadChat(ClientSession session, JObject chat) =>
            Same(Text(chat, "From"), session.Username) || Text(chat, "To") == "*" ||
            Same(Text(chat, "To"), session.Username) || Same(Text(chat, "To"), "@" + session.Role);

        private JObject SendChat(ClientSession session, JObject data, byte[] file)
        {
            string to = Required(data, "To", 64);
            string message = Text(data, "Message");
            Require((message?.Length ?? 0) <= 2000 && (!string.IsNullOrEmpty(message) || file != null), "Nhập tin nhắn hoặc đính kèm tệp.");
            if (to != "*" && !new[] { "@Admin", "@Pharmacist", "@Warehouse" }.Contains(to))
                Require(Text(db.Get("user", Key(to)), "Status") == "Active", "Không tìm thấy người nhận đang hoạt động.");
            string id = NewId();
            var row = new JObject { ["Id"] = id, ["From"] = session.Username, ["To"] = to, ["Message"] = message, ["At"] = Now() };
            if (file != null) row["File"] = SaveAttachment(id, session.Username, "Chat", Required(data, "FileName"), file, true);
            db.Put("chat", id, row);
            return row;
        }

        private string SaveAttachment(string id, string owner, string type, string name, byte[] file, bool pdfAllowed)
        {
            Require(file != null && file.Length >= 8 && file.Length <= TcpFraming.MaxAttachment, "Cần tệp hợp lệ, tối đa 5 MB.");
            string extension = Path.GetExtension(name).ToLowerInvariant();
            bool png = extension == ".png" && file.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            bool jpg = (extension == ".jpg" || extension == ".jpeg") && file[0] == 255 && file[1] == 216 && file[2] == 255;
            bool pdf = pdfAllowed && extension == ".pdf" && file.Take(5).SequenceEqual(new byte[] { 37, 80, 68, 70, 45 });
            Require(png || jpg || pdf, pdfAllowed ? "Chỉ nhận PNG, JPEG hoặc PDF." : "Ảnh đơn thuốc phải là PNG hoặc JPEG.");
            db.SaveFile(id, file);
            db.Put("file", id, new JObject { ["Id"] = id, ["Owner"] = owner, ["Type"] = type, ["Name"] = Path.GetFileName(name) });
            return id;
        }

        private JArray Queue() => Rows(db.All("queue").Where(q => Text(q, "Day") == PharmacyTime.BusinessDay && Text(q, "Status") != "Done")
            .OrderBy(q => Long(q, "Number")).Take(500));

        private JObject AddQueue()
        {
            string day = PharmacyTime.BusinessDay;
            long number = Long(db.Get("queueSequence", day), "Number") + 1;
            string id = day + "/" + number;
            var queue = new JObject { ["Id"] = id, ["Day"] = day, ["Number"] = number, ["Status"] = "Waiting", ["Counter"] = "" };
            db.Put("queueSequence", day, new JObject { ["Number"] = number });
            db.Put("queue", id, queue);
            return queue;
        }

        private JObject AdvanceQueue(JObject data)
        {
            var row = Find("queue", Required(data, "Id"));
            Require(Text(row, "Day") == PharmacyTime.BusinessDay, "Số thứ tự đã qua ngày.");
            string expected = Required(data, "Status");
            Require(expected == Text(row, "Status"), "Trạng thái đã thay đổi, hãy tải lại.");
            switch (expected)
            {
                case "Waiting": row["Status"] = "Preparing"; break;
                case "Preparing": row["Status"] = "Called"; row["Counter"] = Required(data, "Counter", 40); break;
                case "Called": row["Status"] = "Done"; break;
                default: throw new DomainException("Số thứ tự đã hoàn tất.");
            }
            db.Put("queue", Text(row, "Id"), row);
            return row;
        }

        public JObject DisplayCart(ClientSession session, JObject data, out string counter)
        {
            Permit(session, "Pharmacist");
            lock (gate)
            {
                var shift = CurrentShift(session);
                Require(shift != null, "Mở ca để ghép với màn hình khách.");
                counter = Text(shift, "Counter");
                if (Flag(data, "Clear")) return new JObject { ["Lines"] = new JArray(), ["Total"] = 0 };
                var quote = Quote(session, data, false);
                var lines = quote["Lines"].OfType<JObject>().Select(x => new JObject
                {
                    ["Name"] = Text(x, "Name"),
                    ["Quantity"] = Long(x, "Quantity"),
                    ["Amount"] = Long(x, "Amount")
                });
                return new JObject
                {
                    ["Lines"] = Rows(lines),
                    ["Total"] = Long(quote, "Total"),
                    ["Status"] = "Cart"
                };
            }
        }
    }
}

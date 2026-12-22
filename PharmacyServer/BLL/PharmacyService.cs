using Newtonsoft.Json.Linq;
using PharmacyServer.DAL;
using SharedModels;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Security.Cryptography;

namespace PharmacyServer.BLL
{
    internal sealed partial class PharmacyService : IDisposable
    {
        private readonly SqliteStore db;
        private readonly object gate = new object();

        public PharmacyService(string path, string initialPassword)
        {
            db = new SqliteStore(path);
            try
            {
                db.Transaction(() =>
                {
                    if (db.All("user").Count == 0)
                    {
                        Require(!string.IsNullOrWhiteSpace(initialPassword) && initialPassword.Length >= 8,
                            "Lần đầu chạy cần mật khẩu Admin từ 8 ký tự.");
                        SaveUser(new JObject { ["Username"] = "admin", ["Password"] = initialPassword, ["Role"] = "Admin", ["Status"] = "Active" });
                        string connection = Environment.GetEnvironmentVariable("PHARMACY_LEGACY_SQL");
                        if (!string.IsNullOrWhiteSpace(connection))
                            foreach (var user in UserDAL.ReadLegacyUsers(connection))
                            {
                                string id = Key(Text(user, "Username"));
                                if (id == "ADMIN")
                                {
                                    var admin = Find("user", id);
                                    admin["Email"] = user["Email"];
                                    db.Put("user", id, admin);
                                    continue;
                                }
                                user["Id"] = id;
                                db.Put("user", id, user);
                            }
                    }
                    return true;
                });
            }
            catch { db.Dispose(); throw; }
        }


        private readonly Dictionary<string, (int Fails, DateTimeOffset LockUntil)> loginGuard =
            new Dictionary<string, (int, DateTimeOffset)>(StringComparer.OrdinalIgnoreCase);
        public UserDTO Login(JObject data, string clientIp = "unknown")
        {
            string rawUser = Required(data, "Username", 64);
            string key = Key(rawUser);
            string password = (string)data["Password"] ?? "";
            JObject user;
            lock (gate)
            {
                if (loginGuard.TryGetValue(key, out var state) && state.LockUntil > DateTimeOffset.UtcNow)
                    throw new DomainException("Tài khoản bị khóa 5 phút do đăng nhập sai quá nhiều lần.");
                user = db.Get("user", key);
                bool valid = password.Length > 0 && password.Length <= 256 && user != null &&
                             SecurityHelper.VerifyPassword(password, Text(user, "Hash")) &&
                             Text(user, "Status") == "Active";

                if (!valid)
                {
                    int fails = loginGuard.TryGetValue(key, out var cur) ? cur.Fails + 1 : 1;
                    var lockUntil = fails >= 5 ? DateTimeOffset.UtcNow.AddMinutes(5) : DateTimeOffset.MinValue;
                    loginGuard[key] = (fails >= 5 ? 0 : fails, lockUntil);

                    db.Audit(new JObject
                    {
                        ["At"] = Now(),
                        ["User"] = rawUser,
                        ["IP"] = clientIp,
                        ["Action"] = "LOGIN_FAILED",
                        ["Subject"] = key,
                        ["Details"] = "Lần thử sai: " + fails
                    });
                    throw new DomainException("Thông tin đăng nhập không hợp lệ hoặc tài khoản đã khóa.");
                }

                loginGuard.Remove(key);
                db.Audit(new JObject
                {
                    ["At"] = Now(),
                    ["User"] = Text(user, "Username"),
                    ["IP"] = clientIp,
                    ["Action"] = "LOGIN_SUCCESS",
                    ["Subject"] = key
                });
            }
            return PublicUser(user).ToObject<UserDTO>();
        }

        public JToken Execute(ClientSession session, CommandType command, JObject data, byte[] file, out byte[] download)
        {
            download = null;
            if (command == CommandType.FILE)
            {
                Employees(session);
                lock (gate)
                {
                    var item = Find("file", Required(data, "Id"));
                    string type = Text(item, "Type");
                    Require((session.Role == "Admin" && type == "Rx") || Same(Text(item, "Owner"), session.Username) ||
                        (type == "Chat" && CanReadChat(session, Find("chat", Text(item, "Id")))), "Bạn không có quyền tải tệp.");
                    download = db.ReadFile(Text(item, "Id"));
                    return item;
                }
            }

            if (command == CommandType.FORGOT_PASS)
            {
                string email = Required(data, "Email");
                string otp = CreateOtp();
                bool send;
                lock (gate) send = db.Transaction(() => SaveOtp(email, otp));
                if (send)
                {
                    try { EmailHelper.SendOtpEmail(email, otp); }
                    catch
                    {
                        lock (gate)
                        {
                            JObject current = db.Get("otp", Key(email));
                            if (Text(current, "Hash") == OtpHash(email, otp)) db.Delete("otp", Key(email));
                        }
                        throw;
                    }
                }
                return JValue.CreateNull();
            }

            lock (gate)
            {
                if (IsRead(command)) return Read(session, command, data);
                return db.Transaction(() =>
                {
                    JToken result = Write(session, command, data, file);
                    if (Audited(command) || (command == CommandType.SALE_RESOLVE &&
                        (Text(data, "Resolution") == "Cancel" || Text(data, "Resolution") == "ConfirmRefund") &&
                        Text(result as JObject, "Resolution") != "Invoice"))
                    {
                        string subject = (string)(result as JObject)?["Id"] ?? Text(data, "Id") ?? Text(data, "Username");
                        db.Audit(new JObject
                        {
                            ["At"] = DateTimeOffset.UtcNow.ToString("o"), ["User"] = session.Username,
                            ["IP"] = session.Address, ["Action"] = command.ToString(), ["Subject"] = subject,
                            ["Details"] = AuditDetails(command, data)
                        });
                    }
                    return result;
                });
            }
        }

        private static string AuditDetails(CommandType command, JObject data)
        {
            switch (command)
            {
                case CommandType.PRODUCT_SAVE: return "Giá: " + Text(data, "Price");
                case CommandType.APPROVAL_DECIDE: return "Duyệt: " + Text(data, "Approved") + " | " + Text(data, "Note");
                case CommandType.APPROVAL_CREATE: return Text(data, "Kind") + " | SL: " + Text(data, "Quantity");
                case CommandType.SHIFT_CLOSE: return Text(data, "Reason");
                case CommandType.SALE_RESOLVE: return Text(data, "Resolution") + " | " + Text(data, "Note");
                case CommandType.USER_SAVE: return Text(data, "Role") + " | " + Text(data, "Status");
                default: return null;
            }
        }

        private static bool Audited(CommandType command) =>
            command == CommandType.USER_SAVE || command == CommandType.PRODUCT_SAVE || command == CommandType.APPROVAL_CREATE ||
            command == CommandType.APPROVAL_DECIDE || command == CommandType.SALE || command == CommandType.VOID_REQUEST ||
            command == CommandType.VOUCHER_SAVE || command == CommandType.CLEARANCE_SAVE || command == CommandType.RULE_SAVE ||
            command == CommandType.SHIFT_OPEN || command == CommandType.SHIFT_CLOSE || command == CommandType.RX_SUBMIT ||
            command == CommandType.CUSTOMER_SAVE || command == CommandType.SUPPLIER_SAVE || command == CommandType.RESET_PASS;

        public void RecordKick(ClientSession actor, ClientSession target)
        {
            lock (gate) db.Audit(new JObject
            {
                ["At"] = DateTimeOffset.UtcNow.ToString("o"), ["User"] = actor?.Username ?? "Server Monitor", ["IP"] = actor?.Address ?? "local",
                ["Action"] = "KICK", ["Subject"] = target.Username, ["Details"] = target.Endpoint
            });
        }

        private static bool IsRead(CommandType command)
        {
            switch (command)
            {
                case CommandType.USERS: case CommandType.AUDIT: case CommandType.PRODUCTS: case CommandType.LOTS:
                case CommandType.CUSTOMERS: case CommandType.CUSTOMER_HISTORY: case CommandType.SUPPLIERS: case CommandType.VOUCHERS: case CommandType.RULES:
                case CommandType.SHIFT: case CommandType.SHIFTS: case CommandType.QUOTE: case CommandType.INVOICES: case CommandType.INVOICE:
                case CommandType.APPROVALS: case CommandType.QUEUE: case CommandType.CHAT: case CommandType.ALERTS:
                case CommandType.REPORT: case CommandType.NEAR_DATE: return true;
                default: return false;
            }
        }

        private JToken Read(ClientSession session, CommandType command, JObject data)
        {
            if (command == CommandType.QUEUE && session.DisplayMode == "Queue") return Queue();
            Employees(session);
            switch (command)
            {
                case CommandType.USERS: Permit(session, "Admin"); return Rows(db.All("user").Select(PublicUser));
                case CommandType.AUDIT: Permit(session, "Admin"); return Rows(db.Audits());
                case CommandType.PRODUCTS: return Products(Text(data, "Search"));
                case CommandType.LOTS: Permit(session, "Admin", "Warehouse"); return Rows(Lots());
                case CommandType.CUSTOMERS: Permit(session, "Admin", "Pharmacist"); return Rows(db.All("customer").Where(x => Matches(Text(data, "Search"), x, "Id", "Name")));
                case CommandType.CUSTOMER_HISTORY:
                    Permit(session, "Admin", "Pharmacist");
                    string phone = Required(data, "Customer", 16);
                    Find("customer", phone);
                    return Rows(db.Invoices(null, null, null, phone, null, limit: 500).Select(InvoiceSummary));
                case CommandType.SUPPLIERS: Permit(session, "Admin", "Warehouse"); return Rows(db.All("supplier"));
                case CommandType.VOUCHERS: Permit(session, "Admin"); return Rows(db.All("voucher"));
                case CommandType.RULES: Permit(session, "Admin"); return Rows(db.All("interaction"));
                case CommandType.SHIFT: Permit(session, "Pharmacist"); return ShiftView(session);
                case CommandType.SHIFTS: Permit(session, "Admin"); return ListShifts();
                case CommandType.QUOTE: Permit(session, "Pharmacist"); return Quote(session, data, false);
                case CommandType.INVOICES: Permit(session, "Admin", "Pharmacist"); return Rows(Invoices(session, data, false).Select(InvoiceSummary));
                case CommandType.INVOICE: Permit(session, "Admin", "Pharmacist"); return Invoice(session, Required(data, "Id"));
                case CommandType.APPROVALS:
                    return Rows(db.All("approval").Where(x => session.Role == "Admin" ||
                        (session.Role == "Warehouse" && Text(x, "Kind") == "Restock") || Same(session.Username, Text(x, "Owner")))
                        .OrderByDescending(x => Text(x, "At")).Take(500).Select(ApprovalSummary));
                case CommandType.QUEUE: return Queue();
                case CommandType.CHAT: return Rows(db.All("chat").Where(x => CanReadChat(session, x)).OrderByDescending(x => Text(x, "At")).Take(100));
                case CommandType.ALERTS: Permit(session, "Admin", "Warehouse"); return Alerts();
                case CommandType.NEAR_DATE: Permit(session, "Admin", "Warehouse"); return Rows(NearDate());
                case CommandType.REPORT: Permit(session, "Admin", "Pharmacist"); return Report(session, data);
                default: throw new DomainException("Lệnh đọc không hợp lệ.");
            }
        }

        private JToken Write(ClientSession session, CommandType command, JObject data, byte[] file)
        {
            switch (command)
            {
                case CommandType.REGISTER: return Register(data);
                case CommandType.VERIFY_OTP: return VerifyOtp(session, data);
                case CommandType.RESET_PASS: return ResetPassword(session, data);
            }
            Employees(session);
            switch (command)
            {
                case CommandType.USER_SAVE: Permit(session, "Admin"); return SaveUser(data);
                case CommandType.PRODUCT_SAVE: Permit(session, "Admin", "Warehouse"); return SaveProduct(session, data);
                case CommandType.CUSTOMER_SAVE: Permit(session, "Admin", "Pharmacist"); return SaveCustomer(data);
                case CommandType.SUPPLIER_SAVE: Permit(session, "Admin", "Warehouse"); return SaveSupplier(data);
                case CommandType.VOUCHER_SAVE: Permit(session, "Admin"); return SaveVoucher(data);
                case CommandType.RULE_SAVE: Permit(session, "Admin"); return SaveRule(data);
                case CommandType.CLEARANCE_SAVE: Permit(session, "Admin"); return SaveClearance(data);
                case CommandType.SHIFT_OPEN: Permit(session, "Pharmacist"); return OpenShift(session, data);
                case CommandType.SHIFT_CLOSE: Permit(session, "Pharmacist", "Admin"); return CloseShift(session, data);
                case CommandType.SALE_RESOLVE: Permit(session, "Pharmacist"); return ResolveSale(session, data);
                case CommandType.SALE:
                    Permit(session, "Pharmacist");
                    long confirmedTotal = Number(data, "Total");
                    string recordedMethod = Required(data, "Payment", 20);
                    Require(recordedMethod == "Cash" || recordedMethod == "Transfer" || recordedMethod == "Card", "Hình thức thanh toán không hợp lệ.");
                    long paid = Number(data, "Paid");
                    Require(paid >= confirmedTotal, "Số tiền khách đưa chưa đủ.");
                    Require(recordedMethod == "Cash" || paid == confirmedTotal, "Số tiền thẻ hoặc chuyển khoản phải bằng tổng hóa đơn.");
                    return FinalizeSale(session, data, confirmedTotal, recordedMethod, paid);
                case CommandType.APPROVAL_CREATE: return CreateStockRequest(session, data);
                case CommandType.APPROVAL_DECIDE: return Decide(session, data);
                case CommandType.VOID_REQUEST: Permit(session, "Pharmacist", "Admin"); return RequestVoid(session, data);
                case CommandType.RX_SUBMIT: Permit(session, "Pharmacist"); return SubmitRx(session, data, file);
                case CommandType.QUEUE_ADD: Permit(session, "Pharmacist"); return AddQueue();
                case CommandType.QUEUE_NEXT: Permit(session, "Pharmacist"); return AdvanceQueue(data);
                case CommandType.CHAT_SEND: return SendChat(session, data, file);
                default: throw new DomainException("Lệnh ghi không hợp lệ.");
            }
        }

        private JObject SaveUser(JObject data)
        {
            string name = Required(data, "Username", 64);
            Require(name.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_'), "Tên đăng nhập không hợp lệ.");
            string id = Key(name);
            var old = db.Get("user", id);
            string email = Text(data, "Email") ?? Text(old, "Email");
            if (!string.IsNullOrEmpty(email))
            {
                Require(email.Length <= 254 && new MailAddress(email).Address == email, "Email không hợp lệ.");
                Require(!db.All("user").Any(u => Text(u, "Id") != id && Same(Text(u, "Email"), email)), "Email đã được sử dụng.");
            }
            string role = Required(data, "Role");
            string status = Required(data, "Status");
            Require(new[] { "Admin", "Pharmacist", "Warehouse" }.Contains(role), "Vai trò không hợp lệ.");
            Require(new[] { "Active", "Disabled", "Pending" }.Contains(status), "Trạng thái không hợp lệ.");
            Require(id != "ADMIN" || (role == "Admin" && status == "Active"), "Tài khoản quản trị gốc phải hoạt động.");
            string password = (string)data["Password"];
            string hash = Text(old, "Hash");
            if (!string.IsNullOrEmpty(password))
            {
                Require(password.Length >= 8 && password.Length <= 256, "Mật khẩu cần từ 8 đến 256 ký tự.");
                hash = SecurityHelper.HashPassword(password);
            }
            Require(hash != null, "Cần mật khẩu cho tài khoản mới.");
            var user = new JObject { ["Id"] = id, ["Username"] = name, ["Email"] = email, ["Hash"] = hash, ["Role"] = role, ["Status"] = status };
            db.Put("user", id, user);
            return PublicUser(user);
        }

        private JToken Register(JObject data)
        {
            var name = Required(data, "Username", 64);
            Require(db.Get("user", Key(name)) == null, "Tên đăng nhập đã tồn tại.");
            Require((string)data["Password"] == (string)data["ConfirmPassword"], "Mật khẩu xác nhận không khớp.");
            return SaveUser(new JObject { ["Username"] = name, ["Email"] = Required(data, "Email", 254),
                ["Password"] = (string)data["Password"], ["Role"] = "Pharmacist", ["Status"] = "Pending" });
        }

        private static string CreateOtp()
        {
            var bytes = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return (BitConverter.ToUInt32(bytes, 0) % 1000000).ToString("D6", CultureInfo.InvariantCulture);
        }

        private static string OtpHash(string email, string otp)
        {
            byte[] keyBytes = System.Text.Encoding.UTF8.GetBytes(Key(email));
            using (var hmac = new HMACSHA256(keyBytes))
                return Convert.ToBase64String(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(otp)));

        }

        private bool SaveOtp(string email, string otp)
        {
            string id = Key(email);
            var user = db.All("user").FirstOrDefault(x => Same(Text(x, "Email"), email) && Text(x, "Status") == "Active");
            if (user == null) return false;
            var existing = db.Get("otp", id);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Require(existing == null || Long(existing, "Expiry") - 240 <= now, "Vui lòng đợi một phút trước khi yêu cầu lại.");
            db.Put("otp", id, new JObject { ["Hash"] = OtpHash(email, otp), ["User"] = Text(user, "Id"), ["Expiry"] = now + 300, ["Attempts"] = 0 });
            return true;
        }

        private JToken VerifyOtp(ClientSession session, JObject data)
        {
            string email = Key(Required(data, "Email", 254));
            session.ResetEmail = null;
            var record = db.Get("otp", email);
            if (record == null || Long(record, "Expiry") <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() || Long(record, "Attempts") >= 5)
                return new JValue(false);
            record["Attempts"] = Long(record, "Attempts") + 1;
            db.Put("otp", email, record);
            bool valid = SecurityHelper.FixedTimeEquals(Convert.FromBase64String(Text(record, "Hash")), Convert.FromBase64String(OtpHash(email, Required(data, "Otp", 6))));
            if (valid)
            {
                session.ResetEmail = email;
                session.ResetProof = Text(record, "Hash");
            }
            return new JValue(valid);
        }

        private JToken ResetPassword(ClientSession session, JObject data)
        {
            string email = Key(Required(data, "Email", 254));
            string password = (string)data["NewPassword"];
            var record = db.Get("otp", email);
            Require(session.ResetEmail == email && record != null && Text(record, "Hash") == session.ResetProof &&
                Long(record, "Expiry") > DateTimeOffset.UtcNow.ToUnixTimeSeconds(), "Cần xác minh lại OTP.");
            Require(password != null && password.Length >= 8 && password.Length <= 256 && password == (string)data["ConfirmPassword"],
                "Mật khẩu cần ít nhất 8 ký tự và phải khớp.");
            var user = Find("user", Text(record, "User"));
            Require(Same(Text(user, "Email"), email) && Text(user, "Status") == "Active", "Tài khoản đã thay đổi.");
            user["Hash"] = SecurityHelper.HashPassword(password);
            db.Put("user", Text(user, "Id"), user);
            db.Delete("otp", email);
            session.ResetEmail = null;
            return new JObject { ["Username"] = Text(user, "Username") };
        }

        private static JObject PublicUser(JObject x) => new JObject
        { ["Username"] = Text(x, "Username"), ["Email"] = Text(x, "Email"), ["Role"] = Text(x, "Role"), ["Status"] = Text(x, "Status") };

        private JObject Find(string kind, string id)
        {
            var record = db.Get(kind, id);
            Require(record != null, "Không tìm thấy dữ liệu: " + id);
            return record;
        }

        private static string Text(JObject x, string field) => ((string)x?[field])?.Trim();
        private static string Required(JObject x, string field, int max = 200)
        {
            string value = Text(x, field);
            Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max, "Kiểm tra trường " + field + ".");
            return value;
        }
        private static long Long(JObject x, string field) => (long?)x?[field] ?? 0;
        private static long Number(JObject x, string field, long min = 0, long max = 1000000000000)
        {
            Require(long.TryParse(Text(x, field), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) &&
                value >= min && value <= max, "Kiểm tra số nguyên " + field + ".");
            return value;
        }
        private static int Count(JObject x, string field, int min = 0) => (int)Number(x, field, min, 100000000);
        private static bool Flag(JObject x, string field) => (bool?)x?[field] ?? false;
        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static string Key(string value) => value.Trim().ToUpperInvariant();
        private static string NewId() => Guid.NewGuid().ToString("N");
        private static string Now() => DateTimeOffset.UtcNow.ToString("o");
        private static JArray Rows(IEnumerable<JObject> rows) => new JArray(rows);
        private static void Require(bool ok, string reason) { if (!ok) throw new DomainException(reason); }
        internal static void Permit(ClientSession s, params string[] roles) => Require(roles.Contains(s.Role), "Bạn không có quyền thực hiện thao tác này.");
        internal static void Employees(ClientSession s) => Permit(s, "Admin", "Pharmacist", "Warehouse");
        private static bool Matches(string search, JObject record, params string[] fields) =>
            string.IsNullOrWhiteSpace(search) || fields.Any(field => (Text(record, field) ?? "").IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0);
        private static string Date(JObject x, string field)
        {
            string input = Required(x, field, 10);
            Require(DateTime.TryParseExact(input, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), "Ngày cần theo định dạng yyyy-MM-dd.");
            return input;
        }
        public void Dispose() { lock (gate) db.Dispose(); }
    }

    internal sealed class DomainException : Exception
    {
        public DomainException(string message) : base(message) { }
    }
}

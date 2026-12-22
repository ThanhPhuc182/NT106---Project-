using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PharmacyServer.BLL;
using SharedModels;
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace PharmacyServer
{
    public sealed class ServerEngine
    {
        private readonly ConcurrentDictionary<string, ClientSession> sessions = new ConcurrentDictionary<string, ClientSession>();
        private readonly ConcurrentDictionary<string, CartSubscription> displays = new ConcurrentDictionary<string, CartSubscription>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Task> workers = new ConcurrentDictionary<string, Task>();
        private readonly object identity = new object();
        private TcpListener listener;
        private PharmacyService service;
        private CancellationTokenSource stopping;
        private Task accepting;
        private Task alerts;
        private X509Certificate2 certificate;

        public event Action<string> Log;
        public bool Running => listener != null;
        public TimeSpan AlertInterval { get; set; } = TimeSpan.FromSeconds(30);
        public string DatabasePath { get; set; } = Environment.GetEnvironmentVariable("PHARMACY_DB") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pharmacy", "pharmacy.db");

        public void Start(int port, string initialPassword, IPAddress address = null)
        {
            if (Running) throw new InvalidOperationException("Server đang chạy.");
            var next = new TcpListener(address ?? IPAddress.Loopback, port);
            try
            {
                string certificatePath = Environment.GetEnvironmentVariable("PHARMACY_TLS_PFX");
                if (!string.IsNullOrWhiteSpace(certificatePath))
                    certificate = new X509Certificate2(certificatePath, Environment.GetEnvironmentVariable("PHARMACY_TLS_PASSWORD"));
                next.Start();
                service = new PharmacyService(DatabasePath, initialPassword);
                stopping = new CancellationTokenSource();
                listener = next;
                accepting = AcceptAsync(next, stopping.Token);
                alerts = AlertLoopAsync(stopping.Token);
                WriteLog("TCP " + next.LocalEndpoint + (certificate == null ? "" : " • TLS"));
            }
            catch { next.Stop(); certificate?.Dispose(); certificate = null; throw; }
        }

        public async Task StopAsync()
        {
            if (!Running) return;
            stopping.Cancel();
            listener.Stop();
            foreach (var session in sessions.Values) session.TcpClient.Close();
            await accepting.ConfigureAwait(false);
            foreach (var session in sessions.Values) session.TcpClient.Close();
            await Task.WhenAll(workers.Values).ConfigureAwait(false);
            await alerts.ConfigureAwait(false);
            service.Dispose();
            certificate?.Dispose();
            certificate = null;
            stopping.Dispose();
            displays.Clear();
            listener = null;
            WriteLog("Server đã dừng.");
        }

        public JArray Online() => new JArray(sessions.Values.Select(s => new JObject
        {
            ["Id"] = s.SessionId, ["Endpoint"] = s.Endpoint, ["Username"] = s.Username, ["Role"] = s.Role,
            ["Display"] = s.DisplayMode, ["Counter"] = s.Counter
        }));

        public Task KickLocalAsync(string id) => KickAsync(id, null);

        private async Task AcceptAsync(TcpListener source, CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient tcp;
                try { tcp = await source.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException)
                {
                    if (!stop.IsCancellationRequested) WriteLog("Lỗi lắng nghe: " + ex.Message);
                    break;
                }
                if (sessions.Count >= 200 || stop.IsCancellationRequested) { tcp.Close(); continue; }
                var session = new ClientSession(tcp);
                sessions[session.SessionId] = session;
                WriteLog("+ " + session.Endpoint);
                var worker = Task.Run(() => HandleAsync(session, stop));
                workers[session.SessionId] = worker;
                _ = worker.ContinueWith(t => workers.TryRemove(session.SessionId, out _), TaskScheduler.Default);
            }
        }

        private async Task HandleAsync(ClientSession session, CancellationToken stop)
        {
            try
            {
                if (certificate != null)
                {
                    var tls = new SslStream(session.Stream, false);
                    session.Stream = tls;
                    var handshake = tls.AuthenticateAsServerAsync(certificate, false, SslProtocols.Tls12, false);
                    if (await Task.WhenAny(handshake, Task.Delay(10000, stop)).ConfigureAwait(false) != handshake)
                    {
                        session.TcpClient.Close();
                        try { await handshake.ConfigureAwait(false); } catch (Exception) { }
                        return;
                    }
                    await handshake.ConfigureAwait(false);
                }
                while (!stop.IsCancellationRequested)
                {
                    var packet = await TcpFraming.ReceivePacketAsync(session.Stream).ConfigureAwait(false);
                    if (packet == null) break;
                    WriteLog("← " + session.Endpoint + " " + session.Username + " " + (packet.Action ?? "").Substring(0, Math.Min(40, (packet.Action ?? "").Length)));
                    await RouteAsync(session, packet).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                if (!stop.IsCancellationRequested) WriteLog("Kết nối " + session.Endpoint + ": " + ex.GetType().Name);
            }
            finally
            {
                sessions.TryRemove(session.SessionId, out _);
                session.Stream.Dispose();
                session.TcpClient.Close();
                foreach (var cart in displays.Where(x => x.Value.Session == session).ToArray())
                {
                    if (((System.Collections.Generic.ICollection<System.Collections.Generic.KeyValuePair<string, CartSubscription>>)displays).Remove(cart))
                        await NotifyCounterAsync(cart.Key).ConfigureAwait(false);
                }
                if (!stop.IsCancellationRequested) await PushAsync("SESSIONS_CHANGED", s => s.Role == "Admin").ConfigureAwait(false);
                WriteLog("− " + session.Endpoint);
            }
        }

        private async Task RouteAsync(ClientSession session, Packet request)
        {
            var response = new Packet { RequestId = request.RequestId, Action = request.Action + "_RES" };
            CommandType command = default(CommandType);
            JToken result = null;
            JObject data = null;
            string counter = null;
            try
            {
                if (!Enum.TryParse(request.Action, false, out command) || command.ToString() != request.Action)
                    throw new DomainException("Lệnh không được hỗ trợ.");
                data = string.IsNullOrWhiteSpace(request.Data) ? new JObject() : WireJson.Object(request.Data);
                switch (command)
                {
                    case CommandType.LOGIN:
                        lock (identity)
                        {
                            if (session.Role != "Guest") throw new DomainException("Phiên đã được sử dụng.");
                            var user = service.Login(data, session.Address);
                            if (sessions.Values.Any(s => s != session && string.Equals(s.Username, user.Username, StringComparison.OrdinalIgnoreCase)))
                                throw new DomainException("Tài khoản đang đăng nhập ở máy khác.");
                            session.Username = user.Username;
                            session.Role = user.Role;
                            result = JObject.FromObject(user);
                            ((JObject)result).Remove("PasswordHash");
                        }
                        break;
                    case CommandType.LOGOUT: PharmacyService.Employees(session); break;
                    case CommandType.SESSIONS: PharmacyService.Permit(session, "Admin"); result = Online(); break;
                    case CommandType.KICK:
                        PharmacyService.Permit(session, "Admin");
                        string target = (string)data["Id"];
                        if (target == session.SessionId) throw new DomainException("Hãy dùng Đăng xuất để đóng phiên hiện tại.");
                        await KickAsync(target, session).ConfigureAwait(false);
                        break;
                    case CommandType.SUBSCRIBE:
                        if (session.Role != "Guest") throw new DomainException("Phiên đã được sử dụng.");
                        string mode = (string)data["Mode"];
                        string pair = ((string)data["Counter"])?.Trim();
                        if (mode != "Queue" && (mode != "Cart" || string.IsNullOrWhiteSpace(pair) || pair.Length > 40))
                            throw new DomainException("Chọn Queue hoặc Cart kèm tên quầy.");
                        session.Counter = mode == "Cart" ? pair : null;
                        session.DisplayMode = mode;
                        session.Role = "Display";
                        break;
                    case CommandType.DISPLAY:
                        result = service.DisplayCart(session, data, out counter);
                        if ((bool?)data["Clear"] == true) displays.TryRemove(counter, out _);
                        else displays[counter] = new CartSubscription(session, data);
                        break;
                    case CommandType.DISPLAY_GET:
                        if (session.Role != "Display" || session.DisplayMode != "Cart") throw new DomainException("Chỉ màn hình giỏ hàng được đọc.");
                        displays.TryGetValue(session.Counter, out var cart);
                        if (cart != null && IsStaff(cart.Session))
                        {
                            try
                            {
                                if (cart.ReceiptUntil.HasValue)
                                {
                                    if (cart.ReceiptUntil.Value > DateTimeOffset.UtcNow) result = cart.Payload;
                                }
                                else
                                {
                                    var snapshot = service.DisplayCart(cart.Session, cart.Payload, out var currentCounter);
                                    if (string.Equals(session.Counter, currentCounter, StringComparison.OrdinalIgnoreCase)) result = snapshot;
                                }
                            }
                            catch (DomainException) { }
                        }
                        break;
                    default:
                        if (session.Role == "Display" && command != CommandType.QUEUE) throw new DomainException("Màn hình chỉ có quyền xem.");
                        result = service.Execute(session, command, data, request.Attachment, out var attachment);
                        response.Attachment = attachment;
                        break;
                }
                response.Success = command != CommandType.VERIFY_OTP || (bool)result;
                response.Message = command == CommandType.REGISTER ? "Đã gửi đăng ký. Quản lý cần kích hoạt tài khoản." :
                    response.Success ? "Thành công." : "Mã OTP không hợp lệ hoặc đã hết hạn.";
                if (result is JObject invoice && command == CommandType.SALE)
                {
                    var summary = (JObject)invoice.DeepClone();
                    summary.Remove("DisplayReceipt");
                    response.Data = summary.ToString(Formatting.None);
                }
                else response.Data = result?.ToString(Formatting.None);
            }
            catch (DomainException ex)
            {
                response.Message = ex.Message;
                response.Rejected = command == CommandType.SALE && session.Role == "Pharmacist";
            }
            catch (Exception ex) when (ex is JsonException || ex is FormatException || ex is ArgumentException || ex is OverflowException)
            { response.Message = "Dữ liệu gửi lên không hợp lệ."; }
            catch (Exception ex)
            {
                WriteLog("Lỗi xử lý " + command + ": " + ex.GetType().Name);
                response.Message = "Server không xử lý được yêu cầu. Kiểm tra cấu hình và nhật ký.";
            }

            await TrySendAsync(session, response).ConfigureAwait(false);
            if (response.Success) await PublishAsync(session, command, data, result, counter).ConfigureAwait(false);
        }

        private async Task PublishAsync(ClientSession session, CommandType command, JObject data, JToken result, string counter)
        {
            switch (command)
            {
                case CommandType.LOGIN: case CommandType.SUBSCRIBE:
                    await PushAsync("SESSIONS_CHANGED", s => s.Role == "Admin").ConfigureAwait(false);
                    break;
                case CommandType.LOGOUT:
                    lock (identity) { session.Role = "Guest"; session.Username = ""; session.ResetEmail = null; }
                    session.TcpClient.Close();
                    break;
                case CommandType.USER_SAVE:
                case CommandType.RESET_PASS:
                    string changed = (string)result["Username"];
                    await Task.WhenAll(sessions.Values.Where(s => string.Equals(s.Username, changed, StringComparison.OrdinalIgnoreCase))
                        .Select(s => DisconnectAsync(s, "Tài khoản đã thay đổi. Vui lòng đăng nhập lại."))).ConfigureAwait(false);
                    break;
                case CommandType.SALE:
                    // Only the first successful commit supplies a snapshot.
                    if (!(result["DisplayReceipt"] is JObject receipt)) break;
                    string saleCounter = (string)result["Counter"];
                    if ((bool?)data["Mirror"] == true && !string.IsNullOrEmpty(saleCounter))
                    {
                        var subscription = new CartSubscription(session, receipt, DateTimeOffset.UtcNow.AddSeconds(5));
                        displays[saleCounter] = subscription;
                        _ = ExpireReceiptAsync(saleCounter, subscription);
                    }
                    else if (!string.IsNullOrEmpty(saleCounter)) displays.TryRemove(saleCounter, out _);
                    await PushAsync("INVOICES_CHANGED", s => s.Role == "Admin" || s.Role == "Pharmacist").ConfigureAwait(false);
                    await PushAsync("STOCK_CHANGED", IsStaff).ConfigureAwait(false);
                    await NotifyCounterAsync(null).ConfigureAwait(false);
                    break;
                case CommandType.SHIFT_CLOSE:
                    string shiftCounter = (string)result["Counter"];
                    if (!string.IsNullOrEmpty(shiftCounter))
                    {
                        displays.TryRemove(shiftCounter, out _);
                        await NotifyCounterAsync(shiftCounter).ConfigureAwait(false);
                    }
                    await PushAsync("INVOICES_CHANGED", s => s.Role == "Admin" || s.Role == "Pharmacist").ConfigureAwait(false);
                    break;
                case CommandType.PRODUCT_SAVE: case CommandType.VOUCHER_SAVE: case CommandType.CLEARANCE_SAVE:
                case CommandType.APPROVAL_DECIDE: case CommandType.RULE_SAVE: case CommandType.CUSTOMER_SAVE:
                    await NotifyCounterAsync(null).ConfigureAwait(false);
                    await PushAsync("STOCK_CHANGED", IsStaff).ConfigureAwait(false);
                    if (command == CommandType.APPROVAL_DECIDE)
                    {
                        await PushApprovalAsync(result).ConfigureAwait(false);
                        await PushAsync("INVOICES_CHANGED", s => s.Role == "Admin" || s.Role == "Pharmacist").ConfigureAwait(false);
                    }
                    break;
                case CommandType.APPROVAL_CREATE: case CommandType.VOID_REQUEST: case CommandType.RX_SUBMIT:
                    await PushApprovalAsync(result).ConfigureAwait(false);
                    break;
                case CommandType.QUEUE_ADD: case CommandType.QUEUE_NEXT:
                    await PushAsync("QUEUE_CHANGED", s => IsStaff(s) || s.DisplayMode == "Queue").ConfigureAwait(false);
                    break;
                case CommandType.DISPLAY:
                    await PushAsync("DISPLAY_CHANGED", s => s.DisplayMode == "Cart" && string.Equals(s.Counter, counter, StringComparison.OrdinalIgnoreCase)).ConfigureAwait(false);
                    break;
                case CommandType.CHAT_SEND:
                    string to = (string)result["To"];
                    await PushAsync("CHAT_CHANGED", s => IsStaff(s) && (s == session || to == "*" ||
                        string.Equals(s.Username, to, StringComparison.OrdinalIgnoreCase) || "@" + s.Role == to)).ConfigureAwait(false);
                    break;
            }
        }

        private async Task ExpireReceiptAsync(string counter, CartSubscription receipt)
        {
            await Task.Delay(5000).ConfigureAwait(false);
            var entry = new System.Collections.Generic.KeyValuePair<string, CartSubscription>(counter, receipt);
            if (((System.Collections.Generic.ICollection<System.Collections.Generic.KeyValuePair<string, CartSubscription>>)displays).Remove(entry))
                await NotifyCounterAsync(counter).ConfigureAwait(false);
        }

        private Task NotifyCounterAsync(string counter) =>
            PushAsync("DISPLAY_CHANGED", s => s.DisplayMode == "Cart" &&
                (string.IsNullOrWhiteSpace(counter) || string.Equals(counter, s.Counter, StringComparison.OrdinalIgnoreCase)));

        private Task PushApprovalAsync(JToken item) => PushAsync("APPROVALS_CHANGED", s =>
            s.Role == "Admin" || (s.Role == "Warehouse" && (string)item["Kind"] == "Restock") ||
            (IsStaff(s) && string.Equals(s.Username, (string)item["Owner"], StringComparison.OrdinalIgnoreCase)));

        private async Task KickAsync(string id, ClientSession actor)
        {
            if (string.IsNullOrWhiteSpace(id) || !sessions.TryGetValue(id, out var target)) throw new DomainException("Máy trạm đã ngắt kết nối.");
            service.RecordKick(actor, target);
            await DisconnectAsync(target, "Server đã ngắt phiên máy trạm.").ConfigureAwait(false);
        }

        private async Task DisconnectAsync(ClientSession target, string message)
        {
            await TrySendAsync(target, new Packet { Action = "KICKED", Message = message }).ConfigureAwait(false);
            target.TcpClient.Close();
        }

        private static bool IsStaff(ClientSession s) => s.Role == "Admin" || s.Role == "Warehouse" || s.Role == "Pharmacist";

        private async Task AlertLoopAsync(CancellationToken stop)
        {
            string previous = null;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var tick = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using (stop.Register(() => tick.TrySetCanceled()))
                    using (new Timer(_ => tick.TrySetResult(true), null, AlertInterval, Timeout.InfiniteTimeSpan))
                        await tick.Task.ConfigureAwait(false);
                    string current = service.StockAlerts().ToString(Formatting.None);
                    if (current != previous)
                    {
                        previous = current;
                        await PushAsync("ALERTS_CHANGED", s => s.Role == "Admin" || s.Role == "Warehouse").ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { WriteLog("Lỗi kiểm tra cảnh báo: " + ex.GetType().Name); }
        }

        private Task PushAsync(string action, Func<ClientSession, bool> filter) =>
            Task.WhenAll(sessions.Values.Where(filter).Select(s => TrySendAsync(s, new Packet { Action = action, Success = true })));

        private async Task TrySendAsync(ClientSession session, Packet packet)
        {
            if (!await session.WriteLock.WaitAsync(5000).ConfigureAwait(false))
            {
                session.TcpClient.Close();
                return;
            }
            try
            {
                var send = TcpFraming.SendPacketAsync(session.Stream, packet);
                if (await Task.WhenAny(send, Task.Delay(5000)).ConfigureAwait(false) != send) session.TcpClient.Close();
                await send.ConfigureAwait(false);
                WriteLog("→ " + session.Endpoint + " " + packet.Action);
            }
            catch (Exception) { session.TcpClient.Close(); }
            finally { session.WriteLock.Release(); }
        }

        private void WriteLog(string message) => Log?.Invoke(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message);

        private sealed class CartSubscription
        {
            public readonly ClientSession Session;
            public readonly JObject Payload;
            public readonly DateTimeOffset? ReceiptUntil;
            public CartSubscription(ClientSession session, JObject payload, DateTimeOffset? receiptUntil = null)
            { Session = session; Payload = payload; ReceiptUntil = receiptUntil; }
        }
    }
}

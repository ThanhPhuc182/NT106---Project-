using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Configuration;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace SharedModels
{
    public sealed class SocketClient : IDisposable
    {
        private readonly SemaphoreSlim connectLock = new SemaphoreSlim(1, 1);
        private volatile Connection current;
        private bool disposed;

        public string Host { get; set; } = Environment.GetEnvironmentVariable("PHARMACY_HOST") ?? ConfigurationManager.AppSettings["ServerHost"] ?? "127.0.0.1";
        public int Port { get; set; } = int.TryParse(Environment.GetEnvironmentVariable("PHARMACY_PORT") ?? ConfigurationManager.AppSettings["ServerPort"], out int port) ? port : 15000;
        public bool UseTls { get; set; } = string.Equals(Environment.GetEnvironmentVariable("PHARMACY_TLS") ?? ConfigurationManager.AppSettings["ServerTls"], "true", StringComparison.OrdinalIgnoreCase);
        public event Action<Packet> Push;

        public async Task ConnectAsync()
        {
            await connectLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (disposed) throw new ObjectDisposedException(nameof(SocketClient));
                if (current != null) return;
                var tcp = new TcpClient { NoDelay = true };
                try
                {
                    await Timeout(tcp.ConnectAsync(Host, Port), 6000).ConfigureAwait(false);
                    Stream stream = tcp.GetStream();
                    if (UseTls)
                    {
                        var tls = new SslStream(stream, false);
                        await Timeout(tls.AuthenticateAsClientAsync(Host, null, SslProtocols.Tls12, false), 6000).ConfigureAwait(false);
                        stream = tls;
                    }
                    var connection = new Connection { Tcp = tcp, Stream = stream };
                    current = connection;
                    _ = ReceiveAsync(connection);
                }
                catch { tcp.Close(); throw; }
            }
            finally { connectLock.Release(); }
        }

        public Task<Packet> RequestAsync(CommandType command, object payload = null, byte[] attachment = null) => RequestAsync(command.ToString(), payload, attachment);

        public async Task<Packet> RequestAsync(string action, object payload, byte[] attachment = null)
        {
            await ConnectAsync().ConfigureAwait(false);
            var connection = current ?? throw new IOException("Kết nối đã đóng.");
            string id = Guid.NewGuid().ToString("N");
            var completion = new TaskCompletionSource<Packet>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.Pending[id] = completion;
            try
            {
                if (!await connection.Write.WaitAsync(6000).ConfigureAwait(false)) throw new TimeoutException("Máy trạm đang bận gửi dữ liệu.");
                try
                {
                    var packet = new Packet { RequestId = id, Action = action, Attachment = attachment,
                        Data = payload == null ? null : JsonConvert.SerializeObject(payload) };
                    await Timeout(TcpFraming.SendPacketAsync(connection.Stream, packet), 12000).ConfigureAwait(false);
                }
                catch { connection.Tcp.Close(); throw; }
                finally { connection.Write.Release(); }
                return await Timeout(completion.Task, 20000).ConfigureAwait(false);
            }
            finally { connection.Pending.TryRemove(id, out _); }
        }

        private static async Task Timeout(Task operation, int ms)
        {
            if (await Task.WhenAny(operation, Task.Delay(ms)).ConfigureAwait(false) != operation)
            {
                _ = operation.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("Server không phản hồi đúng hạn.");
            }
            await operation.ConfigureAwait(false);
        }

        private static async Task<T> Timeout<T>(Task<T> operation, int ms)
        {
            await Timeout((Task)operation, ms).ConfigureAwait(false);
            return await operation.ConfigureAwait(false);
        }

        private async Task ReceiveAsync(Connection connection)
        {
            try
            {
                while (true)
                {
                    var packet = await TcpFraming.ReceivePacketAsync(connection.Stream).ConfigureAwait(false);
                    if (packet == null) break;
                    if (string.IsNullOrEmpty(packet.RequestId)) Push?.Invoke(packet);
                    else if (connection.Pending.TryRemove(packet.RequestId, out var completion)) completion.TrySetResult(packet);
                }
            }
            catch (Exception) { }
            finally
            {
                bool notify = Interlocked.CompareExchange(ref connection.Notifying, 1, 0) == 0;
                await connectLock.WaitAsync().ConfigureAwait(false);
                try { if (current == connection) current = null; else notify = false; }
                finally { connectLock.Release(); }
                connection.Tcp.Close();
                foreach (var request in connection.Pending.Values)
                    request.TrySetException(new IOException("Đã mất kết nối đến Server."));
                if (notify) Push?.Invoke(new Packet { Action = "DISCONNECTED", Message = "Đã mất kết nối đến Server." });
            }
        }

        public async Task DisconnectAsync()
        {
            await connectLock.WaitAsync().ConfigureAwait(false);
            try { CloseConnection(); }
            finally { connectLock.Release(); }
        }

        private void CloseConnection()
        {
            var connection = current;
            current = null;
            connection?.Tcp.Close();
        }

        public void Dispose()
        {
            connectLock.Wait();
            try { disposed = true; CloseConnection(); }
            finally { connectLock.Release(); }
        }

        private sealed class Connection
        {
            public TcpClient Tcp;
            public Stream Stream;
            public readonly SemaphoreSlim Write = new SemaphoreSlim(1, 1);
            public readonly ConcurrentDictionary<string, TaskCompletionSource<Packet>> Pending = new ConcurrentDictionary<string, TaskCompletionSource<Packet>>();
            public int Notifying;
        }
    }
}

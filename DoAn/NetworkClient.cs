using Newtonsoft.Json;
using SharedModels;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PharmacyClient
{
    public class NetworkClient
    {
        public static NetworkClient Instance { get; } = new NetworkClient();

        private TcpClient client;
        private NetworkStream stream;
        private readonly SemaphoreSlim Writelock = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<Packet>> pending =
            new ConcurrentDictionary<string, TaskCompletionSource<Packet>>();

        public string ServerHost { get; set; } = ConfigurationManager.AppSettings["ServerHost"] ?? "127.0.0.1";
        public int ServerPort { get; set; } = int.Parse(ConfigurationManager.AppSettings["ServerPort"] ?? "15000");

        public event Action<Packet> OnServerPush;

        public async Task ConnectAsync ()
        {
            if (client != null && client.Connected) return;
            
            client = new TcpClient();
            await client.ConnectAsync(ServerHost, ServerPort);
            stream = client.GetStream();
            _ = Task.Run(() => ReceiveLoopAsync());   
        }

        private async Task ReceiveLoopAsync()
        {
            try
            {
                while(client != null && client.Connected)
                {
                    Packet packet = await TcpFraming.ReceivePacketAsync(stream);
                    if (packet == null) return;

                    if(!String.IsNullOrEmpty(packet.RequestId)
                        && pending.TryRemove(packet.RequestId, out var tcs))
                    {
                        tcs.TrySetResult(packet);
                    }
                    else
                    {
                        OnServerPush?.Invoke(packet);
                    }
                }
            }
            catch { }
        }

        public async Task<Packet> SendRequestAsync(string action, Object payloadObj)
        {
            await ConnectAsync();

            string ReqId = Guid.NewGuid().ToString();
            var tcs = new TaskCompletionSource<Packet>();
            pending[ReqId] = tcs;

            var packet = new Packet
            {
                RequestId = ReqId,
                Action = action,
                Data = payloadObj != null ? JsonConvert.SerializeObject(payloadObj) : null
            };

            await Writelock.WaitAsync();
            try
            {
                await TcpFraming.SendPacketAsync(stream, packet);
            }
            finally
            {
                Writelock.Release();
            }

            Task completed = await Task.WhenAny(tcs.Task, Task.Delay(10000));
            if (completed == tcs.Task) return await tcs.Task;

            pending.TryRemove(ReqId, out _);
            return new Packet { Success = false, Message = "Server không phản hồi (Timeout)." };
        }

        public async Task SendPushAsync(string action, object payloadObj)
        {
            await ConnectAsync();
            var packet = new Packet
            {
                Action = action,
                Data = payloadObj != null ? JsonConvert.SerializeObject(payloadObj) : null
            };

            await Writelock.WaitAsync();
            try
            {
                await TcpFraming.SendPacketAsync(stream, packet);
            }
            finally
            {
                Writelock.Release();
            }
        }
    }
}

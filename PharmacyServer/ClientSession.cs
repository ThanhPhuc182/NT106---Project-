using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PharmacyServer
{
    public class ClientSession
    {
        public string SessionId { get; set; } = Guid.NewGuid().ToString("N");
        public TcpClient TcpClient { get; }
        public NetworkStream Stream { get; }
        public string Username { get; set; } = "Chưa đăng nhập";
        public string Role { get; set; } = "Guest";
        public SemaphoreSlim WriteLock { get; } = new SemaphoreSlim(1, 1);

        public ClientSession (TcpClient client)
        {
            TcpClient = client;
            Stream = client.GetStream();
        }
    }
}

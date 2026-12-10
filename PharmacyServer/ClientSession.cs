using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace PharmacyServer
{
    public sealed class ClientSession
    {
        internal ClientSession(TcpClient client)
        {
            TcpClient = client;
            client.NoDelay = true;
            var remote = (IPEndPoint)client.Client.RemoteEndPoint;
            Endpoint = remote.ToString();
            Address = remote.Address.ToString();
            Stream = client.GetStream();
        }

        public string SessionId { get; } = Guid.NewGuid().ToString("N");
        public string Endpoint { get; }
        public string Address { get; }
        public string Username { get; internal set; } = "";
        public string Role { get; internal set; } = "Guest";
        internal TcpClient TcpClient { get; }
        internal Stream Stream { get; set; }
        internal SemaphoreSlim WriteLock { get; } = new SemaphoreSlim(1, 1);
        internal string DisplayMode { get; set; }
        internal string Counter { get; set; }
        internal string ResetEmail { get; set; }
        internal string ResetProof { get; set; }
    }
}

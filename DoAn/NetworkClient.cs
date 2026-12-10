using SharedModels;
using System.Threading.Tasks;

namespace PharmacyClient
{
    public sealed class NetworkClient
    {
        public static NetworkClient Instance { get; } = new NetworkClient();
        public SocketClient Connection { get; } = new SocketClient();

        public Task ConnectAsync() => Connection.ConnectAsync();
        public Task<Packet> SendRequestAsync(string action, object payload) => Connection.RequestAsync(action, payload);
    }
}

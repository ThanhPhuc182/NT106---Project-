using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web;

namespace SharedModels
{
    public static class TcpFraming
    {
        public static async Task SendPacketAsync(NetworkStream stream, Packet packet)
        {
            string json = JsonConvert.SerializeObject(packet);
            byte[] payLoadBytes = Encoding.UTF8.GetBytes(json);
            byte[] lengthPrefix = BitConverter.GetBytes(payLoadBytes.Length);

            await stream.WriteAsync(lengthPrefix, 0, 4);
            await stream.WriteAsync(payLoadBytes, 0, payLoadBytes.Length);

            await stream.FlushAsync();
        }

        public static async Task<Packet> ReceivePacketAsync(NetworkStream stream)
        {
            byte[] lengthPrefix = await ReadBytesAsync(stream, 4);
            if (lengthPrefix == null) return null;

            int payloadLength = BitConverter.ToInt32(lengthPrefix, 0);
            if (payloadLength < 0 && payloadLength > 10 * 1024 * 1024)
                throw new InvalidDataException("Kích thước gói tin không hợp lệ!!!");

            byte[] payloadBytes = await ReadBytesAsync(stream, payloadLength);
            if (payloadBytes == null) return null;

            string json = Encoding.UTF8.GetString(payloadBytes);
            return JsonConvert.DeserializeObject<Packet>(json);
        }

        public static async Task<byte[]> ReadBytesAsync(NetworkStream stream, int count)
        {
            byte[] buffet = new byte[count];
            int totalRead = 0;
            while (totalRead < count)
            {
                int bytesRead = await stream.ReadAsync(buffet, totalRead, count - totalRead);
                if (bytesRead == 0) return null;
                totalRead += bytesRead;
            }

            return buffet;
        }
    }
}

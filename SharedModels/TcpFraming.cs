using Newtonsoft.Json;
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SharedModels
{
    public static class TcpFraming
    {
        public const int MaxAttachment = 5 * 1024 * 1024;
        private const int MaxJson = 10 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static async Task SendPacketAsync(Stream stream, Packet packet)
        {
            byte[] json = Utf8.GetBytes(JsonConvert.SerializeObject(packet));
            byte[] file = packet.Attachment;
            if (json.Length > MaxJson || (file?.Length ?? 0) > MaxAttachment)
                throw new InvalidDataException("Gói tin vượt giới hạn.");
            bool hasFile = file != null && file.Length > 0;
            await WriteAsync(stream, BitConverter.GetBytes(hasFile ? -json.Length : json.Length)).ConfigureAwait(false);
            await WriteAsync(stream, json).ConfigureAwait(false);
            if (hasFile)
            {
                await WriteAsync(stream, BitConverter.GetBytes(file.Length)).ConfigureAwait(false);
                await WriteAsync(stream, file).ConfigureAwait(false);
            }
            await stream.FlushAsync().ConfigureAwait(false);
        }

        public static async Task<Packet> ReceivePacketAsync(Stream stream)
        {
            var header = await ReadAsync(stream, 4, true).ConfigureAwait(false);
            if (header == null) return null;
            int signedLength = BitConverter.ToInt32(header, 0);
            if (signedLength == 0 || signedLength < -MaxJson || signedLength > MaxJson)
                throw new InvalidDataException("Kích thước gói tin không hợp lệ.");
            var json = await ReadAsync(stream, Math.Abs(signedLength)).ConfigureAwait(false);
            var packet = JsonConvert.DeserializeObject<Packet>(Utf8.GetString(json));
            if (packet == null) throw new InvalidDataException("Gói tin rỗng.");
            if (signedLength < 0)
            {
                var fileHeader = await ReadAsync(stream, 4).ConfigureAwait(false);
                int size = BitConverter.ToInt32(fileHeader, 0);
                if (size <= 0 || size > MaxAttachment) throw new InvalidDataException("Kích thước tệp không hợp lệ.");
                packet.Attachment = await ReadAsync(stream, size).ConfigureAwait(false);
            }
            return packet;
        }

        private static Task WriteAsync(Stream stream, byte[] bytes) => stream.WriteAsync(bytes, 0, bytes.Length);

        private static async Task<byte[]> ReadAsync(Stream stream, int size, bool allowEof = false)
        {
            var bytes = new byte[size];
            int offset = 0;
            while (offset < size)
            {
                int count = await stream.ReadAsync(bytes, offset, size - offset).ConfigureAwait(false);
                if (count == 0)
                {
                    if (allowEof && offset == 0) return null;
                    throw new EndOfStreamException("Kết nối đóng giữa gói tin.");
                }
                offset += count;
            }
            return bytes;
        }
    }
}

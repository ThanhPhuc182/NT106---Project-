using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO;

namespace SharedModels
{
    public static class WireJson
    {
        public static JToken Parse(string json)
        {
            using (var text = new StringReader(json))
            using (var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None, MaxDepth = 32 })
            {
                var token = JToken.ReadFrom(reader);
                if (reader.Read()) throw new JsonReaderException("Dữ liệu JSON dư.");
                return token;
            }
        }

        public static JObject Object(string json) =>
            Parse(json) as JObject ?? throw new JsonReaderException("Cần đối tượng JSON.");
    }
}

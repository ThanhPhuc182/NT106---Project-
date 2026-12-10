using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Data.SqlClient;

namespace PharmacyServer.DAL
{
    internal static class UserDAL
    {
        // The original SQL Server schema was used by the authentication screens only.
        public static List<JObject> ReadLegacyUsers(string connectionString)
        {
            var accounts = new List<JObject>();
            using (var connection = new SqlConnection(connectionString))
            using (var command = new SqlCommand("SELECT username,email,password,role,status FROM dbo.users", connection))
            {
                connection.Open();
                using (var rows = command.ExecuteReader())
                {
                    while (rows.Read())
                    {
                        if (rows.IsDBNull(0)) continue;
                        string name = rows.GetString(0).Trim();
                        string hash = rows.GetString(2);
                        string role = rows.GetString(3).Trim();
                        string status = rows.GetString(4).Trim();
                        if (string.IsNullOrEmpty(name) || !hash.StartsWith("PBKDF2$", StringComparison.Ordinal)) continue;
                        if (string.Equals(role, "Cashier", StringComparison.OrdinalIgnoreCase)) role = "Pharmacist";
                        if (!Array.Exists(new[] { "Admin", "Pharmacist", "Warehouse" }, x => x == role)) continue;
                        accounts.Add(new JObject { ["Username"] = name, ["Email"] = rows.GetString(1).Trim(),
                            ["Hash"] = hash, ["Role"] = role,
                            ["Status"] = string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase) ? "Active" : "Disabled" });
                    }
                }
            }
            return accounts;
        }
}
}

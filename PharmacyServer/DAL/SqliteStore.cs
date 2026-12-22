using Newtonsoft.Json;
using SharedModels;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PharmacyServer.DAL
{
    internal sealed class SqliteStore : IDisposable
    {
        private IntPtr database;
        private static readonly IntPtr Transient = new IntPtr(-1);

        public SqliteStore(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            try
            {
                Check(sqlite3_open_v2(Utf8(path), out database, 6, IntPtr.Zero));
                Run("PRAGMA busy_timeout=5000");
                Run("PRAGMA journal_mode=WAL");
                Run("CREATE TABLE IF NOT EXISTS records(kind TEXT NOT NULL, id TEXT NOT NULL, data TEXT NOT NULL, PRIMARY KEY(kind,id))");
                Run("CREATE TABLE IF NOT EXISTS files(id TEXT PRIMARY KEY, content BLOB NOT NULL)");
                Run("CREATE TABLE IF NOT EXISTS audit(sequence INTEGER PRIMARY KEY, data TEXT NOT NULL)");
                CreateInvoiceIndex();
            }
            catch { Dispose(); throw; }
        }

        public JObject Get(string kind, string id)
        {
            using (var stmt = Prepare("SELECT data FROM records WHERE kind=? AND id=?", kind, id))
                return stmt.Step() ? WireJson.Object(stmt.String(0)) : null;
        }

        public List<JObject> All(string kind)
        {
            var rows = new List<JObject>();
            using (var stmt = Prepare("SELECT data FROM records WHERE kind=? ORDER BY id", kind))
                while (stmt.Step()) rows.Add(WireJson.Object(stmt.String(0)));
            return rows;
        }

        public void Put(string kind, string id, JObject item)
        {
            Run("INSERT OR REPLACE INTO records(kind,id,data) VALUES(?,?,?)", kind, id, item.ToString(Formatting.None));
            if (kind == "invoice") IndexInvoice(id, item);
        }

        public void Delete(string kind, string id)
        {
            Run("DELETE FROM records WHERE kind=? AND id=?", kind, id);
            if (kind == "invoice") Run("DELETE FROM invoice_index WHERE id=?", id);
        }

        private void CreateInvoiceIndex()
        {
            Transaction(() =>
            {
                Run(@"CREATE TABLE IF NOT EXISTS invoice_index(
                    id TEXT PRIMARY KEY, day TEXT, refunded_on TEXT, at TEXT, owner TEXT, customer TEXT,
                    counter TEXT, refund_counter TEXT, shift TEXT, refund_shift TEXT, recognized INTEGER NOT NULL)");
                Run("CREATE INDEX IF NOT EXISTS invoice_day ON invoice_index(day)");
                Run("CREATE INDEX IF NOT EXISTS invoice_refund_day ON invoice_index(refunded_on)");
                Run("CREATE INDEX IF NOT EXISTS invoice_at ON invoice_index(at DESC,id DESC)");
                Run("CREATE INDEX IF NOT EXISTS invoice_owner_at ON invoice_index(owner,at DESC,id DESC)");
                Run("CREATE INDEX IF NOT EXISTS invoice_customer_at ON invoice_index(customer,at DESC,id DESC)");
                Run("CREATE INDEX IF NOT EXISTS invoice_counter_day ON invoice_index(counter,day)");
                Run("CREATE INDEX IF NOT EXISTS invoice_refund_counter_day ON invoice_index(refund_counter,refunded_on)");
                Run("CREATE INDEX IF NOT EXISTS invoice_shift ON invoice_index(shift)");
                Run("CREATE INDEX IF NOT EXISTS invoice_refund_shift ON invoice_index(refund_shift)");
                // Backfill records written before this version, preserving the original invoice JSON.
                var missing = new List<KeyValuePair<string, JObject>>();
                using (var stmt = Prepare(@"SELECT r.id,r.data FROM records r LEFT JOIN invoice_index i ON i.id=r.id
                    WHERE r.kind='invoice' AND i.id IS NULL"))
                    while (stmt.Step()) missing.Add(new KeyValuePair<string, JObject>(stmt.String(0), WireJson.Object(stmt.String(1))));
                foreach (var row in missing) IndexInvoice(row.Key, row.Value);
                return true;
            });
        }

        private void IndexInvoice(string id, JObject item)
        {
            string refund = ((string)item["RefundedOn"])?.Trim();
            string counter = ((string)item["Counter"])?.Trim().ToUpperInvariant();
            string refundCounter = ((string)item["RefundCounter"])?.Trim().ToUpperInvariant() ?? counter;
            Run(@"INSERT OR REPLACE INTO invoice_index
                (id,day,refunded_on,at,owner,customer,counter,refund_counter,shift,refund_shift,recognized) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                id, ((string)item["Day"])?.Trim(), refund, ((string)item["At"])?.Trim(),
                ((string)item["Owner"])?.Trim().ToUpperInvariant(), ((string)item["Customer"])?.Trim(),
                counter, refundCounter, ((string)item["Shift"])?.Trim(),
                ((string)item["RefundShift"])?.Trim(), (string)item["Status"] == "Paid" || refund != null ? "1" : "0");
        }

        private const string InvoiceSelect = @"SELECT r.data FROM invoice_index i
            JOIN records r ON r.kind='invoice' AND r.id=i.id ";

        public List<JObject> Invoices(string from, string to, string owner, string customer, string counter,
            bool recognizedOnly = false, bool refunds = false, int limit = 0, int offset = 0)
        {
            string sql = InvoiceSelect + "WHERE 1=1";
            var args = new List<object>();
            string day = refunds ? "i.refunded_on" : "i.day";
            if (from != null) { sql += " AND " + day + ">=?"; args.Add(from); }
            if (to != null) { sql += " AND " + day + "<=?"; args.Add(to); }
            if (recognizedOnly) sql += " AND i.recognized=1";
            if (!string.IsNullOrEmpty(owner)) { sql += " AND i.owner=?"; args.Add(owner); }
            if (!string.IsNullOrEmpty(customer)) { sql += " AND i.customer=?"; args.Add(customer); }
            if (!string.IsNullOrEmpty(counter))
            {
                sql += refunds ? " AND i.refund_counter=?" : " AND i.counter=?";
                args.Add(counter);
            }
            if (limit > 0)
            {
                sql += " ORDER BY i.at DESC,i.id DESC LIMIT ? OFFSET ?";
                args.Add(limit.ToString(CultureInfo.InvariantCulture));
                args.Add(offset.ToString(CultureInfo.InvariantCulture));
            }
            return ReadInvoices(sql, args.ToArray());
        }

        public List<JObject> ShiftInvoices(string id) =>
            ReadInvoices(InvoiceSelect + "WHERE i.shift=? OR i.refund_shift=?", id, id);

        private List<JObject> ReadInvoices(string sql, params object[] args)
        {
            var invoices = new List<JObject>();
            using (var stmt = Prepare(sql, args))
                while (stmt.Step()) invoices.Add(WireJson.Object(stmt.String(0)));
            return invoices;
        }
        public void SaveFile(string id, byte[] bytes) => Run("INSERT INTO files VALUES(?,?)", id, bytes);

        public byte[] ReadFile(string id)
        {
            using (var stmt = Prepare("SELECT content FROM files WHERE id=?", id))
                return stmt.Step() ? stmt.Bytes(0) : null;
        }

        public void Audit(JObject entry) => Run("INSERT INTO audit(data) VALUES(?)", entry.ToString(Formatting.None));

        public List<JObject> Audits()
        {
            var rows = new List<JObject>();
            using (var stmt = Prepare("SELECT data FROM audit ORDER BY sequence DESC LIMIT 500"))
                while (stmt.Step()) rows.Add(WireJson.Object(stmt.String(0)));
            return rows;
        }

        public T Transaction<T>(Func<T> action)
        {
            Run("BEGIN IMMEDIATE");
            try { T result = action(); Run("COMMIT"); return result; }
            catch { Run("ROLLBACK"); throw; }
        }

        private void Run(string sql, params object[] args)
        {
            using (var stmt = Prepare(sql, args))
                while (stmt.Step()) { }
        }

        private Statement Prepare(string sql, params object[] args)
        {
            Check(sqlite3_prepare_v2(database, Utf8(sql), -1, out var handle, IntPtr.Zero));
            var statement = new Statement(this, handle);
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == null)
                        Check(sqlite3_bind_null(handle, i + 1));
                    else if (args[i] is byte[] blob)
                        Check(sqlite3_bind_blob(handle, i + 1, blob, blob.Length, Transient));
                    else
                    {
                        byte[] bytes = Utf8((string)args[i]);
                        Check(sqlite3_bind_text(handle, i + 1, bytes, bytes.Length - 1, Transient));
                    }
                }
                return statement;
            }
            catch { statement.Dispose(); throw; }
        }

        private void Check(int status)
        {
            if (status == 0) return;
            throw new IOException("SQLite " + status + ": " + Marshal.PtrToStringAnsi(sqlite3_errmsg(database)));
        }

        private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

        public void Dispose()
        {
            if (database == IntPtr.Zero) return;
            sqlite3_close(database);
            database = IntPtr.Zero;
        }

        private sealed class Statement : IDisposable
        {
            private readonly SqliteStore owner;
            private readonly IntPtr handle;
            public Statement(SqliteStore owner, IntPtr handle) { this.owner = owner; this.handle = handle; }
            public bool Step()
            {
                int result = sqlite3_step(handle);
                if (result == 100) return true;
                if (result == 101) return false;
                owner.Check(result);
                return false;
            }
            public byte[] Bytes(int column)
            {
                IntPtr pointer = sqlite3_column_blob(handle, column);
                var bytes = new byte[sqlite3_column_bytes(handle, column)];
                if (bytes.Length != 0) Marshal.Copy(pointer, bytes, 0, bytes.Length);
                return bytes;
            }
            public string String(int column) => Encoding.UTF8.GetString(Bytes(column));
            public void Dispose() => sqlite3_finalize(handle);
        }

        private const string Library = "winsqlite3.dll";
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_errmsg(IntPtr db);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr stmt, IntPtr tail);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_null(IntPtr stmt, int index);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] value, int length, IntPtr destructor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_blob(IntPtr stmt, int index, byte[] value, int length, IntPtr destructor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int index);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr stmt, int index);
    }
}

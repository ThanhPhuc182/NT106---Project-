using Newtonsoft.Json;
using SharedModels;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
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

        public void Put(string kind, string id, JObject item) =>
            Run("INSERT OR REPLACE INTO records(kind,id,data) VALUES(?,?,?)", kind, id, item.ToString(Formatting.None));

        public void Delete(string kind, string id) => Run("DELETE FROM records WHERE kind=? AND id=?", kind, id);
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
                    if (args[i] is byte[] blob)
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
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] value, int length, IntPtr destructor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_blob(IntPtr stmt, int index, byte[] value, int length, IntPtr destructor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int index);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr stmt, int index);
    }
}

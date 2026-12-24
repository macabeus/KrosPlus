// A small SQLite binding over the library the operating system already has: /usr/lib/libsqlite3
// on macOS, winsqlite3.dll on Windows 10 and 11, libsqlite3.so.0 on Linux. KrosPlus ships no
// native code. This file is compiled into both the mod (the game's Mono) and the krosplus CLI.

#nullable disable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace KrosPlus
{
    public sealed class SqliteException : Exception
    {
        public SqliteException(string message) : base(message) { }
    }

    public sealed class Sqlite : IDisposable
    {
        const int OK = 0, ROW = 100, DONE = 101;
        const int OPEN_READWRITE = 0x2, OPEN_CREATE = 0x4, OPEN_READONLY = 0x1, OPEN_FULLMUTEX = 0x10000;
        static readonly IntPtr Transient = new IntPtr(-1);

        IntPtr db;
        readonly Api api;

        public Sqlite(string path, bool readOnly = false)
        {
            api = Api.ForPlatform();
            if (!readOnly) { OpenWith(path, OPEN_READWRITE | OPEN_CREATE); return; }
            // A reader of a WAL database needs its -shm and -wal files, and a connection opened
            // read-only cannot create them: it fails with "unable to open database file" whenever
            // no writer has the file open. So readers open read-write (never creating the database)
            // and switch writes off; plain read-only is the fallback for a folder they cannot write.
            try { OpenWith(path, OPEN_READWRITE); }
            catch (SqliteException) { OpenWith(path, OPEN_READONLY); }
            Exec("PRAGMA query_only = 1");
        }

        void OpenWith(string path, int flags)
        {
            int rc = api.Open(Utf8(path), out db, flags | OPEN_FULLMUTEX, IntPtr.Zero);
            if (rc != OK) { var msg = Error(); api.Close(db); db = IntPtr.Zero; throw new SqliteException($"cannot open {path}: {msg}"); }
            api.BusyTimeout(db, 3000);
        }

        public void Dispose()
        {
            if (db != IntPtr.Zero) { api.Close(db); db = IntPtr.Zero; }
        }

        // Runs one or more statements without parameters.
        public void Exec(string sql)
        {
            int rc = api.Exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out var err);
            if (rc != OK) throw new SqliteException(Error() + " in: " + Short(sql));
        }

        public long LastInsertRowId => api.LastInsertRowId(db);

        public Statement Prepare(string sql)
        {
            var bytes = Utf8(sql);
            int rc = api.Prepare(db, bytes, bytes.Length, out var stmt, IntPtr.Zero);
            if (rc != OK) throw new SqliteException(Error() + " in: " + Short(sql));
            return new Statement(this, stmt);
        }

        // Runs a statement with positional parameters (?1, ?2... or plain ?), returning changes.
        public void Run(string sql, params object[] args)
        {
            using (var s = Prepare(sql)) { s.Bind(args); s.Step(); }
        }

        public List<object[]> Query(string sql, params object[] args) => Query(sql, out _, args);

        public List<object[]> Query(string sql, out string[] columns, params object[] args)
        {
            using (var s = Prepare(sql))
            {
                s.Bind(args);
                var rows = new List<object[]>();
                columns = s.Columns();
                while (s.Step()) rows.Add(s.Row());
                return rows;
            }
        }

        public object Scalar(string sql, params object[] args)
        {
            var rows = Query(sql, args);
            return rows.Count == 0 || rows[0].Length == 0 ? null : rows[0][0];
        }

        string Error()
        {
            var p = api.ErrMsg(db);
            return p == IntPtr.Zero ? "unknown error" : FromUtf8(p, -1);
        }

        static string Short(string sql) => sql.Length > 120 ? sql.Substring(0, 120) + "..." : sql;

        static byte[] Utf8(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            var z = new byte[b.Length + 1];
            Buffer.BlockCopy(b, 0, z, 0, b.Length);
            return z;
        }

        static string FromUtf8(IntPtr p, int len)
        {
            if (p == IntPtr.Zero) return null;
            if (len < 0) { len = 0; while (Marshal.ReadByte(p, len) != 0) len++; }
            var b = new byte[len];
            Marshal.Copy(p, b, 0, len);
            return Encoding.UTF8.GetString(b);
        }

        public sealed class Statement : IDisposable
        {
            readonly Sqlite owner;
            IntPtr stmt;

            internal Statement(Sqlite owner, IntPtr stmt) { this.owner = owner; this.stmt = stmt; }

            public void Dispose()
            {
                if (stmt != IntPtr.Zero) { owner.api.Finalize(stmt); stmt = IntPtr.Zero; }
            }

            public void Reset()
            {
                owner.api.Reset(stmt);
                owner.api.ClearBindings(stmt);
            }

            public void Bind(params object[] args)
            {
                if (args == null) return;
                for (int i = 0; i < args.Length; i++)
                {
                    int idx = i + 1, rc;
                    switch (args[i])
                    {
                        case null: rc = owner.api.BindNull(stmt, idx); break;
                        case string s: { var b = Encoding.UTF8.GetBytes(s); rc = owner.api.BindText(stmt, idx, b, b.Length, Transient); break; }
                        case byte[] blob: rc = owner.api.BindBlob(stmt, idx, blob, blob.Length, Transient); break;
                        case bool v: rc = owner.api.BindInt64(stmt, idx, v ? 1 : 0); break;
                        case float f: rc = owner.api.BindDouble(stmt, idx, f); break;
                        case double d: rc = owner.api.BindDouble(stmt, idx, d); break;
                        case IConvertible c: rc = owner.api.BindInt64(stmt, idx, c.ToInt64(null)); break;
                        default: throw new SqliteException("cannot bind " + args[i].GetType().Name);
                    }
                    if (rc != OK) throw new SqliteException(owner.Error());
                }
            }

            // true while there is a row to read.
            public bool Step()
            {
                int rc = owner.api.Step(stmt);
                if (rc == ROW) return true;
                if (rc == DONE) return false;
                throw new SqliteException(owner.Error());
            }

            public string[] Columns()
            {
                int n = owner.api.ColumnCount(stmt);
                var names = new string[n];
                for (int i = 0; i < n; i++) names[i] = FromUtf8(owner.api.ColumnName(stmt, i), -1);
                return names;
            }

            public object[] Row()
            {
                int n = owner.api.ColumnCount(stmt);
                var row = new object[n];
                for (int i = 0; i < n; i++)
                {
                    switch (owner.api.ColumnType(stmt, i))
                    {
                        case 1: row[i] = owner.api.ColumnInt64(stmt, i); break;
                        case 2: row[i] = owner.api.ColumnDouble(stmt, i); break;
                        case 3: row[i] = FromUtf8(owner.api.ColumnText(stmt, i), owner.api.ColumnBytes(stmt, i)); break;
                        case 4:
                        {
                            int len = owner.api.ColumnBytes(stmt, i);
                            var b = new byte[len];
                            if (len > 0) Marshal.Copy(owner.api.ColumnBlob(stmt, i), b, 0, len);
                            row[i] = b;
                            break;
                        }
                        default: row[i] = null; break;
                    }
                }
                return row;
            }
        }

        // The native entry points, bound per platform: the library name differs, and Windows'
        // winsqlite3 uses the stdcall convention on 32-bit x86 (the Windows game is 32-bit).
        abstract class Api
        {
            public abstract int Open(byte[] path, out IntPtr db, int flags, IntPtr vfs);
            public abstract int Close(IntPtr db);
            public abstract int BusyTimeout(IntPtr db, int ms);
            public abstract int Exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr arg, out IntPtr err);
            public abstract IntPtr ErrMsg(IntPtr db);
            public abstract long LastInsertRowId(IntPtr db);
            public abstract int Prepare(IntPtr db, byte[] sql, int n, out IntPtr stmt, IntPtr tail);
            public abstract int Finalize(IntPtr stmt);
            public abstract int Reset(IntPtr stmt);
            public abstract int ClearBindings(IntPtr stmt);
            public abstract int Step(IntPtr stmt);
            public abstract int BindNull(IntPtr stmt, int i);
            public abstract int BindInt64(IntPtr stmt, int i, long v);
            public abstract int BindDouble(IntPtr stmt, int i, double v);
            public abstract int BindText(IntPtr stmt, int i, byte[] v, int n, IntPtr destructor);
            public abstract int BindBlob(IntPtr stmt, int i, byte[] v, int n, IntPtr destructor);
            public abstract int ColumnCount(IntPtr stmt);
            public abstract IntPtr ColumnName(IntPtr stmt, int i);
            public abstract int ColumnType(IntPtr stmt, int i);
            public abstract long ColumnInt64(IntPtr stmt, int i);
            public abstract double ColumnDouble(IntPtr stmt, int i);
            public abstract IntPtr ColumnText(IntPtr stmt, int i);
            public abstract IntPtr ColumnBlob(IntPtr stmt, int i);
            public abstract int ColumnBytes(IntPtr stmt, int i);

            static Api cached;

            public static Api ForPlatform()
            {
                if (cached != null) return cached;
                if (Environment.OSVersion.Platform == PlatformID.Win32NT) return cached = new Windows();
                if (System.IO.File.Exists("/usr/lib/libsqlite3.dylib") || System.IO.Directory.Exists("/System/Library")) return cached = new Mac();
                return cached = new Linux();
            }
        }

        sealed class Mac : Api
        {
            const string L = "/usr/lib/libsqlite3.dylib";
            [DllImport(L)] static extern int sqlite3_open_v2(byte[] p, out IntPtr db, int f, IntPtr v);
            [DllImport(L)] static extern int sqlite3_close_v2(IntPtr db);
            [DllImport(L)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
            [DllImport(L)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr a, out IntPtr e);
            [DllImport(L)] static extern IntPtr sqlite3_errmsg(IntPtr db);
            [DllImport(L)] static extern long sqlite3_last_insert_rowid(IntPtr db);
            [DllImport(L)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr s, IntPtr t);
            [DllImport(L)] static extern int sqlite3_finalize(IntPtr s);
            [DllImport(L)] static extern int sqlite3_reset(IntPtr s);
            [DllImport(L)] static extern int sqlite3_clear_bindings(IntPtr s);
            [DllImport(L)] static extern int sqlite3_step(IntPtr s);
            [DllImport(L)] static extern int sqlite3_bind_null(IntPtr s, int i);
            [DllImport(L)] static extern int sqlite3_bind_int64(IntPtr s, int i, long v);
            [DllImport(L)] static extern int sqlite3_bind_double(IntPtr s, int i, double v);
            [DllImport(L)] static extern int sqlite3_bind_text(IntPtr s, int i, byte[] v, int n, IntPtr d);
            [DllImport(L)] static extern int sqlite3_bind_blob(IntPtr s, int i, byte[] v, int n, IntPtr d);
            [DllImport(L)] static extern int sqlite3_column_count(IntPtr s);
            [DllImport(L)] static extern IntPtr sqlite3_column_name(IntPtr s, int i);
            [DllImport(L)] static extern int sqlite3_column_type(IntPtr s, int i);
            [DllImport(L)] static extern long sqlite3_column_int64(IntPtr s, int i);
            [DllImport(L)] static extern double sqlite3_column_double(IntPtr s, int i);
            [DllImport(L)] static extern IntPtr sqlite3_column_text(IntPtr s, int i);
            [DllImport(L)] static extern IntPtr sqlite3_column_blob(IntPtr s, int i);
            [DllImport(L)] static extern int sqlite3_column_bytes(IntPtr s, int i);
            public override int Open(byte[] p, out IntPtr db, int f, IntPtr v) => sqlite3_open_v2(p, out db, f, v);
            public override int Close(IntPtr db) => sqlite3_close_v2(db);
            public override int BusyTimeout(IntPtr db, int ms) => sqlite3_busy_timeout(db, ms);
            public override int Exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr a, out IntPtr e) => sqlite3_exec(db, sql, cb, a, out e);
            public override IntPtr ErrMsg(IntPtr db) => sqlite3_errmsg(db);
            public override long LastInsertRowId(IntPtr db) => sqlite3_last_insert_rowid(db);
            public override int Prepare(IntPtr db, byte[] sql, int n, out IntPtr s, IntPtr t) => sqlite3_prepare_v2(db, sql, n, out s, t);
            public override int Finalize(IntPtr s) => sqlite3_finalize(s);
            public override int Reset(IntPtr s) => sqlite3_reset(s);
            public override int ClearBindings(IntPtr s) => sqlite3_clear_bindings(s);
            public override int Step(IntPtr s) => sqlite3_step(s);
            public override int BindNull(IntPtr s, int i) => sqlite3_bind_null(s, i);
            public override int BindInt64(IntPtr s, int i, long v) => sqlite3_bind_int64(s, i, v);
            public override int BindDouble(IntPtr s, int i, double v) => sqlite3_bind_double(s, i, v);
            public override int BindText(IntPtr s, int i, byte[] v, int n, IntPtr d) => sqlite3_bind_text(s, i, v, n, d);
            public override int BindBlob(IntPtr s, int i, byte[] v, int n, IntPtr d) => sqlite3_bind_blob(s, i, v, n, d);
            public override int ColumnCount(IntPtr s) => sqlite3_column_count(s);
            public override IntPtr ColumnName(IntPtr s, int i) => sqlite3_column_name(s, i);
            public override int ColumnType(IntPtr s, int i) => sqlite3_column_type(s, i);
            public override long ColumnInt64(IntPtr s, int i) => sqlite3_column_int64(s, i);
            public override double ColumnDouble(IntPtr s, int i) => sqlite3_column_double(s, i);
            public override IntPtr ColumnText(IntPtr s, int i) => sqlite3_column_text(s, i);
            public override IntPtr ColumnBlob(IntPtr s, int i) => sqlite3_column_blob(s, i);
            public override int ColumnBytes(IntPtr s, int i) => sqlite3_column_bytes(s, i);
        }

        sealed class Windows : Api
        {
            const string L = "winsqlite3.dll";
            const CallingConvention C = CallingConvention.StdCall;
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_open_v2(byte[] p, out IntPtr db, int f, IntPtr v);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_close_v2(IntPtr db);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr a, out IntPtr e);
            [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_errmsg(IntPtr db);
            [DllImport(L, CallingConvention = C)] static extern long sqlite3_last_insert_rowid(IntPtr db);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr s, IntPtr t);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_finalize(IntPtr s);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_reset(IntPtr s);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_clear_bindings(IntPtr s);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_step(IntPtr s);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_null(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_int64(IntPtr s, int i, long v);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_double(IntPtr s, int i, double v);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_text(IntPtr s, int i, byte[] v, int n, IntPtr d);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_bind_blob(IntPtr s, int i, byte[] v, int n, IntPtr d);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_column_count(IntPtr s);
            [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_column_name(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_column_type(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern long sqlite3_column_int64(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern double sqlite3_column_double(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_column_text(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern IntPtr sqlite3_column_blob(IntPtr s, int i);
            [DllImport(L, CallingConvention = C)] static extern int sqlite3_column_bytes(IntPtr s, int i);
            public override int Open(byte[] p, out IntPtr db, int f, IntPtr v) => sqlite3_open_v2(p, out db, f, v);
            public override int Close(IntPtr db) => sqlite3_close_v2(db);
            public override int BusyTimeout(IntPtr db, int ms) => sqlite3_busy_timeout(db, ms);
            public override int Exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr a, out IntPtr e) => sqlite3_exec(db, sql, cb, a, out e);
            public override IntPtr ErrMsg(IntPtr db) => sqlite3_errmsg(db);
            public override long LastInsertRowId(IntPtr db) => sqlite3_last_insert_rowid(db);
            public override int Prepare(IntPtr db, byte[] sql, int n, out IntPtr s, IntPtr t) => sqlite3_prepare_v2(db, sql, n, out s, t);
            public override int Finalize(IntPtr s) => sqlite3_finalize(s);
            public override int Reset(IntPtr s) => sqlite3_reset(s);
            public override int ClearBindings(IntPtr s) => sqlite3_clear_bindings(s);
            public override int Step(IntPtr s) => sqlite3_step(s);
            public override int BindNull(IntPtr s, int i) => sqlite3_bind_null(s, i);
            public override int BindInt64(IntPtr s, int i, long v) => sqlite3_bind_int64(s, i, v);
            public override int BindDouble(IntPtr s, int i, double v) => sqlite3_bind_double(s, i, v);
            public override int BindText(IntPtr s, int i, byte[] v, int n, IntPtr d) => sqlite3_bind_text(s, i, v, n, d);
            public override int BindBlob(IntPtr s, int i, byte[] v, int n, IntPtr d) => sqlite3_bind_blob(s, i, v, n, d);
            public override int ColumnCount(IntPtr s) => sqlite3_column_count(s);
            public override IntPtr ColumnName(IntPtr s, int i) => sqlite3_column_name(s, i);
            public override int ColumnType(IntPtr s, int i) => sqlite3_column_type(s, i);
            public override long ColumnInt64(IntPtr s, int i) => sqlite3_column_int64(s, i);
            public override double ColumnDouble(IntPtr s, int i) => sqlite3_column_double(s, i);
            public override IntPtr ColumnText(IntPtr s, int i) => sqlite3_column_text(s, i);
            public override IntPtr ColumnBlob(IntPtr s, int i) => sqlite3_column_blob(s, i);
            public override int ColumnBytes(IntPtr s, int i) => sqlite3_column_bytes(s, i);
        }

        sealed class Linux : Api
        {
            const string L = "libsqlite3.so.0";
            [DllImport(L)] static extern int sqlite3_open_v2(byte[] p, out IntPtr db, int f, IntPtr v);
            [DllImport(L)] static extern int sqlite3_close_v2(IntPtr db);
            [DllImport(L)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
            [DllImport(L)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr a, out IntPtr e);
            [DllImport(L)] static extern IntPtr sqlite3_errmsg(IntPtr db);
            [DllImport(L)] static extern long sqlite3_last_insert_rowid(IntPtr db);
            [DllImport(L)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr s, IntPtr t);
            [DllImport(L)] static extern int sqlite3_finalize(IntPtr s);
            [DllImport(L)] static extern int sqlite3_reset(IntPtr s);
            [DllImport(L)] static extern int sqlite3_clear_bindings(IntPtr s);
            [DllImport(L)] static extern int sqlite3_step(IntPtr s);
            [DllImport(L)] static extern int sqlite3_bind_null(IntPtr s, int i);
            [DllImport(L)] static extern int sqlite3_bind_int64(IntPtr s, int i, long v);
            [DllImport(L)] static extern int sqlite3_bind_double(IntPtr s, int i, double v);
            [DllImport(L)] static extern int sqlite3_bind_text(IntPtr s, int i, byte[] v, int n, IntPtr d);
            [DllImport(L)] static extern int sqlite3_bind_blob(IntPtr s, int i, byte[] v, int n, IntPtr d);
            [DllImport(L)] static extern int sqlite3_column_count(IntPtr s);
            [DllImport(L)] static extern IntPtr sqlite3_column_name(IntPtr s, int i);
            [DllImport(L)] static extern int sqlite3_column_type(IntPtr s, int i);
            [DllImport(L)] static extern long sqlite3_column_int64(IntPtr s, int i);
            [DllImport(L)] static extern double sqlite3_column_double(IntPtr s, int i);
            [DllImport(L)] static extern IntPtr sqlite3_column_text(IntPtr s, int i);
            [DllImport(L)] static extern IntPtr sqlite3_column_blob(IntPtr s, int i);
            [DllImport(L)] static extern int sqlite3_column_bytes(IntPtr s, int i);
            public override int Open(byte[] p, out IntPtr db, int f, IntPtr v) => sqlite3_open_v2(p, out db, f, v);
            public override int Close(IntPtr db) => sqlite3_close_v2(db);
            public override int BusyTimeout(IntPtr db, int ms) => sqlite3_busy_timeout(db, ms);
            public override int Exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr a, out IntPtr e) => sqlite3_exec(db, sql, cb, a, out e);
            public override IntPtr ErrMsg(IntPtr db) => sqlite3_errmsg(db);
            public override long LastInsertRowId(IntPtr db) => sqlite3_last_insert_rowid(db);
            public override int Prepare(IntPtr db, byte[] sql, int n, out IntPtr s, IntPtr t) => sqlite3_prepare_v2(db, sql, n, out s, t);
            public override int Finalize(IntPtr s) => sqlite3_finalize(s);
            public override int Reset(IntPtr s) => sqlite3_reset(s);
            public override int ClearBindings(IntPtr s) => sqlite3_clear_bindings(s);
            public override int Step(IntPtr s) => sqlite3_step(s);
            public override int BindNull(IntPtr s, int i) => sqlite3_bind_null(s, i);
            public override int BindInt64(IntPtr s, int i, long v) => sqlite3_bind_int64(s, i, v);
            public override int BindDouble(IntPtr s, int i, double v) => sqlite3_bind_double(s, i, v);
            public override int BindText(IntPtr s, int i, byte[] v, int n, IntPtr d) => sqlite3_bind_text(s, i, v, n, d);
            public override int BindBlob(IntPtr s, int i, byte[] v, int n, IntPtr d) => sqlite3_bind_blob(s, i, v, n, d);
            public override int ColumnCount(IntPtr s) => sqlite3_column_count(s);
            public override IntPtr ColumnName(IntPtr s, int i) => sqlite3_column_name(s, i);
            public override int ColumnType(IntPtr s, int i) => sqlite3_column_type(s, i);
            public override long ColumnInt64(IntPtr s, int i) => sqlite3_column_int64(s, i);
            public override double ColumnDouble(IntPtr s, int i) => sqlite3_column_double(s, i);
            public override IntPtr ColumnText(IntPtr s, int i) => sqlite3_column_text(s, i);
            public override IntPtr ColumnBlob(IntPtr s, int i) => sqlite3_column_blob(s, i);
            public override int ColumnBytes(IntPtr s, int i) => sqlite3_column_bytes(s, i);
        }
    }
}

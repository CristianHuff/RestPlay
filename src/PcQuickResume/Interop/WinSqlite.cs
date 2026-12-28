using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PcQuickResume.Interop
{
    internal static class WinSqlite
    {
        private const int SQLITE_OK = 0;
        private const int SQLITE_ROW = 100;
        private const int SQLITE_OPEN_READONLY = 0x00000001;

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] filenameUtf8, out IntPtr db, int flags, IntPtr zVfs);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sqlUtf8, int nByte, out IntPtr stmt, IntPtr pzTail);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_bytes(IntPtr stmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_int(IntPtr stmt, int iCol);

        public readonly struct RowReader
        {
            private readonly IntPtr _stmt;

            internal RowReader(IntPtr stmt)
            {
                _stmt = stmt;
            }

            public string GetString(int columnIndex)
            {
                IntPtr ptr = sqlite3_column_text(_stmt, columnIndex);
                if (ptr == IntPtr.Zero)
                    return string.Empty;

                int byteLen = sqlite3_column_bytes(_stmt, columnIndex);
                if (byteLen <= 0)
                    return string.Empty;

                byte[] buffer = new byte[byteLen];
                Marshal.Copy(ptr, buffer, 0, byteLen);
                return Encoding.UTF8.GetString(buffer);
            }

            public int GetInt32(int columnIndex) => sqlite3_column_int(_stmt, columnIndex);
        }

        public static List<T> QueryRows<T>(string dbPath, string sql, Func<RowReader, T> map)
        {
            var results = new List<T>();
            if (string.IsNullOrWhiteSpace(dbPath) || !System.IO.File.Exists(dbPath))
                return results;

            byte[] pathBytes = Encoding.UTF8.GetBytes(dbPath + "\0");
            if (sqlite3_open_v2(pathBytes, out IntPtr db, SQLITE_OPEN_READONLY, IntPtr.Zero) != SQLITE_OK)
            {
                if (db != IntPtr.Zero)
                    sqlite3_close(db);
                return results;
            }

            IntPtr stmt = IntPtr.Zero;
            try
            {
                byte[] sqlBytes = Encoding.UTF8.GetBytes(sql + "\0");
                if (sqlite3_prepare_v2(db, sqlBytes, -1, out stmt, IntPtr.Zero) != SQLITE_OK)
                    return results;

                var reader = new RowReader(stmt);
                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    results.Add(map(reader));
                }
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                    sqlite3_finalize(stmt);
                sqlite3_close(db);
            }

            return results;
        }
    }
}

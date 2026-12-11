using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace AccesoQR
{
    /// <summary>
    /// Puente mínimo entre C# y SQLite.
    ///
    /// SQLite es una librería escrita en C. Las versiones compiladas para cada
    /// sistema están en Assets/Plugins:
    ///   Android  -> Plugins/Android/libs/arm64-v8a/libe_sqlite3.so (y armeabi-v7a)
    ///   Windows  -> Plugins/x86_64/e_sqlite3.dll   (para el Editor y builds de PC)
    ///   Mac      -> Plugins/macOS/libe_sqlite3.dylib
    /// Con [DllImport] le decimos a C# "esta función existe en esa librería".
    ///
    /// Uso:
    ///   var db = new Sqlite("ruta/acceso.db");
    ///   db.Ejecutar("UPDATE codigos SET usado = 1 WHERE codigo = ?", "G7KQ2M9XH4T");
    ///   List&lt;object[]&gt; filas = db.Filas("SELECT codigo, numero FROM codigos WHERE tipo = ?", "GENERICO");
    /// Los "?" se reemplazan, en orden, por los valores que pasás después.
    /// Nunca armes el SQL pegando texto a mano: con "?" es imposible la inyección SQL.
    /// </summary>
    public class Sqlite : IDisposable
    {
        // ------------------------------------------------------------
        //  Funciones de la librería de C que usamos
        // ------------------------------------------------------------
        const string LIB = "e_sqlite3";

        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] archivo, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr resto);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_text(IntPtr stmt, int indice, byte[] valor, int bytes, IntPtr destructor);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_int64(IntPtr stmt, int indice, long valor);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_double(IntPtr stmt, int indice, double valor);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_null(IntPtr stmt, int indice);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_type(IntPtr stmt, int columna);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr stmt, int columna);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern double sqlite3_column_double(IntPtr stmt, int columna);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int columna);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_bytes(IntPtr stmt, int columna);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_changes(IntPtr db);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg(IntPtr db);
        [DllImport(LIB, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        // Códigos de respuesta de SQLite
        const int OK = 0, FILA = 100, TERMINADO = 101;
        const int TIPO_ENTERO = 1, TIPO_DECIMAL = 2, TIPO_TEXTO = 3, TIPO_NULO = 5;
        const int ABRIR_LECTURA_ESCRITURA = 0x2, ABRIR_CREAR = 0x4;
        static readonly IntPtr COPIAR_TEXTO = new IntPtr(-1); // SQLITE_TRANSIENT: SQLite se guarda su propia copia

        IntPtr db;

        public Sqlite(string rutaArchivo)
        {
            int r = sqlite3_open_v2(Utf8(rutaArchivo), out db, ABRIR_LECTURA_ESCRITURA | ABRIR_CREAR, IntPtr.Zero);
            if (r != OK) throw new Exception("No se pudo abrir la base (" + r + "): " + rutaArchivo);
            sqlite3_busy_timeout(db, 3000);
        }

        // ------------------------------------------------------------
        //  Lo que usa el resto de la app
        // ------------------------------------------------------------

        /// <summary>INSERT / UPDATE / DELETE. Devuelve cuántas filas cambió.</summary>
        public int Ejecutar(string sql, params object[] valores)
        {
            IntPtr stmt = Preparar(sql, valores);
            try
            {
                int r;
                while ((r = sqlite3_step(stmt)) == FILA) { } // por si la consulta devuelve filas, las ignoramos
                if (r != TERMINADO) throw Error("Ejecutar");
                return sqlite3_changes(db);
            }
            finally { sqlite3_finalize(stmt); }
        }

        /// <summary>SELECT: devuelve todas las filas. Cada fila es un array con las columnas (long, double, string o null).</summary>
        public List<object[]> Filas(string sql, params object[] valores)
        {
            var filas = new List<object[]>();
            IntPtr stmt = Preparar(sql, valores);
            try
            {
                int columnas = sqlite3_column_count(stmt);
                int r;
                while ((r = sqlite3_step(stmt)) == FILA)
                {
                    var fila = new object[columnas];
                    for (int c = 0; c < columnas; c++) fila[c] = LeerColumna(stmt, c);
                    filas.Add(fila);
                }
                if (r != TERMINADO) throw Error("Leer");
            }
            finally { sqlite3_finalize(stmt); }
            return filas;
        }

        /// <summary>SELECT de un solo valor (ej: SELECT COUNT(*) ...). Null si no hay filas.</summary>
        public object Valor(string sql, params object[] valores)
        {
            var filas = Filas(sql, valores);
            return filas.Count > 0 && filas[0].Length > 0 ? filas[0][0] : null;
        }

        /// <summary>Varias sentencias separadas por ";" (para crear las tablas).</summary>
        public void Script(string sql)
        {
            foreach (string parte in sql.Split(';'))
                if (parte.Trim().Length > 0) Ejecutar(parte);
        }

        /// <summary>
        /// Hace todo lo de adentro como una sola operación: o se guarda todo, o nada.
        /// Además es MUCHO más rápido para muchos INSERT seguidos.
        /// </summary>
        public void Transaccion(Action trabajo)
        {
            Ejecutar("BEGIN IMMEDIATE");
            try
            {
                trabajo();
                Ejecutar("COMMIT");
            }
            catch
            {
                try { Ejecutar("ROLLBACK"); } catch { }
                throw;
            }
        }

        public void Dispose()
        {
            if (db != IntPtr.Zero) { sqlite3_close_v2(db); db = IntPtr.Zero; }
        }

        // ------------------------------------------------------------
        //  Interno
        // ------------------------------------------------------------

        IntPtr Preparar(string sql, object[] valores)
        {
            IntPtr stmt;
            byte[] bytes = Utf8(sql);
            if (sqlite3_prepare_v2(db, bytes, bytes.Length, out stmt, IntPtr.Zero) != OK)
                throw Error("SQL inválido: " + sql.Trim());

            for (int i = 0; i < valores.Length; i++)
            {
                object v = valores[i];
                int n = i + 1; // en SQLite los "?" se cuentan desde 1
                int r;
                if (v == null) r = sqlite3_bind_null(stmt, n);
                else if (v is string) { byte[] t = Utf8((string)v); r = sqlite3_bind_text(stmt, n, t, t.Length - 1, COPIAR_TEXTO); }
                else if (v is bool) r = sqlite3_bind_int64(stmt, n, (bool)v ? 1 : 0);
                else if (v is int || v is long) r = sqlite3_bind_int64(stmt, n, Convert.ToInt64(v));
                else if (v is float || v is double) r = sqlite3_bind_double(stmt, n, Convert.ToDouble(v));
                else { byte[] t = Utf8(v.ToString()); r = sqlite3_bind_text(stmt, n, t, t.Length - 1, COPIAR_TEXTO); }
                if (r != OK) { sqlite3_finalize(stmt); throw Error("Parámetro " + n); }
            }
            return stmt;
        }

        static object LeerColumna(IntPtr stmt, int c)
        {
            switch (sqlite3_column_type(stmt, c))
            {
                case TIPO_ENTERO: return sqlite3_column_int64(stmt, c);
                case TIPO_DECIMAL: return sqlite3_column_double(stmt, c);
                case TIPO_NULO: return null;
                default:
                    IntPtr p = sqlite3_column_text(stmt, c);
                    int largo = sqlite3_column_bytes(stmt, c);
                    if (p == IntPtr.Zero || largo == 0) return "";
                    var buffer = new byte[largo];
                    Marshal.Copy(p, buffer, 0, largo);
                    return Encoding.UTF8.GetString(buffer);
            }
        }

        Exception Error(string donde)
        {
            string mensaje = "";
            IntPtr p = sqlite3_errmsg(db);
            if (p != IntPtr.Zero)
            {
                var bytes = new List<byte>();
                for (int i = 0; ; i++) { byte b = Marshal.ReadByte(p, i); if (b == 0) break; bytes.Add(b); }
                mensaje = Encoding.UTF8.GetString(bytes.ToArray());
            }
            return new Exception("SQLite: " + mensaje + " [" + donde + "]");
        }

        /// <summary>Texto -> bytes UTF-8 terminados en 0 (como los espera C).</summary>
        static byte[] Utf8(string s)
        {
            byte[] sinCero = Encoding.UTF8.GetBytes(s);
            var conCero = new byte[sinCero.Length + 1];
            Buffer.BlockCopy(sinCero, 0, conCero, 0, sinCero.Length);
            return conCero;
        }
    }
}

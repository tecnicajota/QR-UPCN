using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AccesoQR
{
    // ------------------------------------------------------------------
    //  Tipos de datos que usa toda la app
    // ------------------------------------------------------------------

    public enum TipoQR { Generico, Personalizado }

    /// <summary>Qué pasó al escanear.</summary>
    public enum Estado
    {
        Valido,   // existía y estaba libre -> entra (y queda quemado)
        YaUsado,  // existía pero ya se había usado
        Invalido  // no existe en la base (QR trucho, de otro evento, mal leído)
    }

    /// <summary>Datos de una persona de la lista de invitados.</summary>
    public class Invitado
    {
        public string Nombre = "";
        public string Apellido = "";
        public string Dni = "";
        public string Empresa = "";
        public string Extra = ""; // otras columnas del CSV, tipo "Mesa: 4 | Cargo: Gerente"

        public string NombreCompleto { get { return (Nombre + " " + Apellido).Trim(); } }
    }

    /// <summary>Un código de la base (una fila de la tabla "codigos").</summary>
    public class Codigo
    {
        public string Texto;       // lo que va adentro del QR, ej: G7KQ2M9XH4T
        public TipoQR Tipo;
        public int Numero;         // 1, 2, 3... sirve para ordenar e imprimir
        public bool Usado;
        public string FechaUso;    // "2026-12-20 21:15:03.120" o "" si no se usó
        public bool Manual;        // true si el ingreso lo marcó una persona en el modo manual
        public Invitado Invitado;  // solo en los personalizados (null en los genéricos)

        public string Etiqueta { get { return (Tipo == TipoQR.Generico ? "GEN #" : "PER #") + Numero.ToString("0000"); } }

        /// <summary>Nombre del PNG: G_0001.png o P_0001_Perez_Juan.png</summary>
        public string NombreArchivo
        {
            get
            {
                if (Tipo == TipoQR.Generico) return "G_" + Numero.ToString("0000") + ".png";
                string quien = Invitado == null ? "" : ParaNombreDeArchivo(Invitado.Apellido + " " + Invitado.Nombre);
                return "P_" + Numero.ToString("0000") + (quien.Length > 0 ? "_" + quien : "") + ".png";
            }
        }

        static string ParaNombreDeArchivo(string s)
        {
            s = Textos.SinAcentos(s).Trim();
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            string r = sb.ToString().Trim('_');
            return r.Length > 40 ? r.Substring(0, 40) : r;
        }
    }

    public class ResultadoEscaneo
    {
        public Estado Estado;
        public string Leido;  // lo que llegó del lector, ya normalizado
        public Codigo Codigo; // null si es Invalido
    }

    public class Contadores
    {
        public int GenericosCreados, PersonalizadosCreados;
        public int GenericosQR, PersonalizadosQR;           // ingresos marcados (por QR o a mano)
        public int AjusteGenericos, AjustePersonalizados;   // sumas/restas manuales (+3, -1...)
        public int Rechazados;                              // escaneos "ya usado" + "no válido"

        public int Genericos { get { return GenericosQR + AjusteGenericos; } }
        public int Personalizados { get { return PersonalizadosQR + AjustePersonalizados; } }
        public int TotalIngresos { get { return Genericos + Personalizados; } }
    }

    // ------------------------------------------------------------------
    //  La base de datos
    // ------------------------------------------------------------------

    /// <summary>
    /// Todo lo que toca la base está acá. No usa nada de Unity.
    ///
    /// Tablas:
    ///   codigos   -> TODOS los QR (genéricos y personalizados). "usado" es lo que los quema.
    ///   invitados -> los datos de cada personalizado, unidos a su código.
    ///   ajustes   -> sumas y restas manuales a los contadores (ingresos sin QR, correcciones).
    ///   registro  -> cada lectura y cada acción manual, con fecha (para auditar después).
    /// </summary>
    public class AccesoDB : IDisposable
    {
        const string GENERICO = "GENERICO";
        const string PERSONALIZADO = "PERSONALIZADO";

        readonly Sqlite db;
        public string Ruta { get; private set; }

        public AccesoDB(string ruta)
        {
            Ruta = ruta;
            db = new Sqlite(ruta);
            db.Ejecutar("PRAGMA foreign_keys = ON");
            CrearTablas();
        }

        void CrearTablas()
        {
            // (sin ";" dentro de los comentarios: Script() separa las sentencias por ";")
            db.Script(@"
                CREATE TABLE IF NOT EXISTS codigos (
                    codigo    TEXT PRIMARY KEY,           -- lo que va dentro del QR
                    tipo      TEXT NOT NULL,              -- GENERICO / PERSONALIZADO
                    numero    INTEGER NOT NULL,           -- 1..1500 / 1..500
                    usado     INTEGER NOT NULL DEFAULT 0, -- 0 libre, 1 quemado
                    fecha_uso TEXT,                       -- cuándo se quemó
                    via       TEXT,                       -- QR o MANUAL
                    creado    TEXT NOT NULL,
                    UNIQUE (tipo, numero)
                );
                CREATE TABLE IF NOT EXISTS invitados (
                    codigo   TEXT PRIMARY KEY REFERENCES codigos(codigo),
                    nombre   TEXT, apellido TEXT, dni TEXT, empresa TEXT, extra TEXT,
                    busqueda TEXT,                        -- todo junto en minúsculas sin tildes, para buscar
                    clave    TEXT                         -- nombre + apellido normalizado, para detectar repetidos
                );
                CREATE TABLE IF NOT EXISTS ajustes (
                    id       INTEGER PRIMARY KEY AUTOINCREMENT,
                    fecha    TEXT NOT NULL,
                    tipo     TEXT NOT NULL,               -- GENERICO / PERSONALIZADO
                    cantidad INTEGER NOT NULL,            -- +1, -1...
                    nota     TEXT
                );
                CREATE TABLE IF NOT EXISTS registro (
                    id     INTEGER PRIMARY KEY AUTOINCREMENT,
                    fecha  TEXT NOT NULL,
                    codigo TEXT,
                    accion TEXT NOT NULL                  -- VALIDO, YA_USADO, INVALIDO, MANUAL_..., AJUSTE
                );
                CREATE INDEX IF NOT EXISTS idx_codigos_uso ON codigos(usado, fecha_uso);
            ");
        }

        // ==============================================================
        //  1) CREAR CÓDIGOS
        // ==============================================================

        /// <summary>
        /// Crea genéricos hasta llegar a "totalDeseado" (ej: hay 1500 y pedís 1700 -> crea 200 más,
        /// del #1501 al #1700). Nunca borra: si pedís menos de los que hay, no hace nada.
        /// Devuelve cuántos creó.
        /// </summary>
        public int CrearGenericos(int totalDeseado)
        {
            int yaHay = CantidadCreados(TipoQR.Generico);
            int creados = 0;
            if (totalDeseado <= yaHay) return 0;

            db.Transaccion(() =>
            {
                int siguiente = MayorNumero(TipoQR.Generico) + 1;
                for (int i = yaHay; i < totalDeseado; i++)
                {
                    InsertarCodigoNuevo('G', TipoQR.Generico, siguiente++);
                    creados++;
                }
            });
            return creados;
        }

        /// <summary>
        /// Carga invitados del CSV y le crea un código personalizado a cada uno.
        /// Si una persona ya estaba (mismo DNI, o mismo nombre y apellido si no tiene DNI) la saltea.
        /// </summary>
        public int ImportarInvitados(List<Invitado> lista, out int omitidos)
        {
            int creados = 0, salteados = 0;
            db.Transaccion(() =>
            {
                foreach (var inv in lista)
                {
                    if (InvitadoYaExiste(inv, null) != null) { salteados++; continue; }
                    InsertarInvitado(inv);
                    creados++;
                }
            });
            omitidos = salteados;
            return creados;
        }

        /// <summary>Un invitado nuevo cargado a mano. Devuelve su código (para mostrar el QR).</summary>
        public Codigo CrearInvitadoManual(Invitado inv)
        {
            if (inv.NombreCompleto.Length == 0) throw new Exception("Poné al menos el nombre o el apellido.");
            Codigo repetido = InvitadoYaExiste(inv, null);
            if (repetido != null) throw new Exception("Esa persona ya está cargada: " + repetido.Etiqueta);

            string codigo = null;
            db.Transaccion(() => { codigo = InsertarInvitado(inv); });
            Registrar(codigo, "MANUAL_NUEVO");
            return BuscarCodigo(codigo);
        }

        string InsertarInvitado(Invitado inv)
        {
            string codigo = InsertarCodigoNuevo('P', TipoQR.Personalizado, MayorNumero(TipoQR.Personalizado) + 1);
            db.Ejecutar("INSERT INTO invitados (codigo, nombre, apellido, dni, empresa, extra, busqueda, clave) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
                        codigo, inv.Nombre.Trim(), inv.Apellido.Trim(), inv.Dni.Trim(), inv.Empresa.Trim(), inv.Extra.Trim(),
                        TextoDeBusqueda(inv), ClavePersona(inv));
            return codigo;
        }

        /// <summary>Devuelve el código de esa persona si ya está cargada (sin contar "exceptoCodigo").</summary>
        Codigo InvitadoYaExiste(Invitado inv, string exceptoCodigo)
        {
            object encontrado;
            if (inv.Dni.Trim().Length > 0)
                encontrado = db.Valor("SELECT codigo FROM invitados WHERE dni = ? AND codigo IS NOT ?", inv.Dni.Trim(), exceptoCodigo);
            else
                encontrado = db.Valor("SELECT codigo FROM invitados WHERE clave = ? AND codigo IS NOT ?", ClavePersona(inv), exceptoCodigo);
            return encontrado == null ? null : BuscarCodigo((string)encontrado);
        }

        /// <summary>Inventa un código, se fija que no exista y lo guarda.</summary>
        string InsertarCodigoNuevo(char prefijo, TipoQR tipo, int numero)
        {
            while (true)
            {
                string codigo = CodigoUnico.Nuevo(prefijo);
                // Con 31^10 combinaciones es casi imposible que se repita, pero lo chequeamos igual.
                if (Entero(db.Valor("SELECT COUNT(*) FROM codigos WHERE codigo = ?", codigo)) > 0) continue;
                db.Ejecutar("INSERT INTO codigos (codigo, tipo, numero, creado) VALUES (?, ?, ?, ?)",
                            codigo, TipoATexto(tipo), numero, Ahora());
                return codigo;
            }
        }

        // ==============================================================
        //  2) ESCANEAR Y QUEMAR
        // ==============================================================

        /// <summary>
        /// El corazón de la app. Recibe lo que leyó el lector y:
        ///  - si el código existe y está libre  -> lo quema          -> Valido
        ///  - si existe pero ya estaba usado     -> YaUsado (con hora)
        ///  - si no existe                       -> Invalido
        /// Sirve para los dos tipos a la vez: no hay "modos".
        /// </summary>
        public ResultadoEscaneo Quemar(string leido)
        {
            var r = new ResultadoEscaneo { Leido = CodigoUnico.Normalizar(leido) };

            db.Transaccion(() =>
            {
                // El truco: "AND usado = 0". El UPDATE solo cambia la fila si estaba libre.
                // 1 fila cambiada = la quemamos ahora. 0 = no existe o ya estaba quemada.
                // Es una sola operación: imposible que el mismo QR entre dos veces.
                int cambiadas = db.Ejecutar("UPDATE codigos SET usado = 1, fecha_uso = ?, via = 'QR' WHERE codigo = ? AND usado = 0",
                                            Ahora(), r.Leido);

                r.Codigo = r.Leido.Length > 0 ? BuscarCodigo(r.Leido) : null;
                if (r.Codigo == null) r.Estado = Estado.Invalido;
                else if (cambiadas == 1) r.Estado = Estado.Valido;
                else r.Estado = Estado.YaUsado;

                Registrar(r.Leido, r.Estado == Estado.Valido ? "VALIDO" : r.Estado == Estado.YaUsado ? "YA_USADO" : "INVALIDO");
            });
            return r;
        }

        // ==============================================================
        //  3) MODO MANUAL
        // ==============================================================

        /// <summary>Marca un código como ingresado (true) o lo libera (false) a mano.</summary>
        public void MarcarUsado(string codigo, bool usado)
        {
            if (usado)
                db.Ejecutar("UPDATE codigos SET usado = 1, fecha_uso = ?, via = 'MANUAL' WHERE codigo = ?", Ahora(), codigo);
            else
                db.Ejecutar("UPDATE codigos SET usado = 0, fecha_uso = NULL, via = NULL WHERE codigo = ?", codigo);
            Registrar(codigo, usado ? "MANUAL_INGRESO" : "MANUAL_LIBERAR");
        }

        /// <summary>Cambia los datos de un invitado.</summary>
        public void EditarInvitado(string codigo, Invitado inv)
        {
            if (inv.NombreCompleto.Length == 0) throw new Exception("El nombre y el apellido no pueden quedar los dos vacíos.");
            Codigo repetido = InvitadoYaExiste(inv, codigo);
            if (repetido != null) throw new Exception("Ese DNI / nombre ya lo tiene " + repetido.Etiqueta);

            db.Ejecutar("UPDATE invitados SET nombre = ?, apellido = ?, dni = ?, empresa = ?, extra = ?, busqueda = ?, clave = ? WHERE codigo = ?",
                        inv.Nombre.Trim(), inv.Apellido.Trim(), inv.Dni.Trim(), inv.Empresa.Trim(), inv.Extra.Trim(),
                        TextoDeBusqueda(inv), ClavePersona(inv), codigo);
            Registrar(codigo, "MANUAL_EDICION");
        }

        /// <summary>
        /// Saca a un invitado: borra su código y sus datos. Su QR pasa a ser NO VÁLIDO.
        /// Si ya había ingresado, deja de contar como ingreso. Solo para personalizados.
        /// </summary>
        public void EliminarInvitado(string codigo)
        {
            Codigo c = BuscarCodigo(codigo);
            if (c == null) throw new Exception("Ese código ya no existe.");
            if (c.Tipo != TipoQR.Personalizado) throw new Exception("Solo se pueden eliminar invitados (QR personalizados).");
            db.Transaccion(() =>
            {
                db.Ejecutar("DELETE FROM invitados WHERE codigo = ?", codigo);
                db.Ejecutar("DELETE FROM codigos WHERE codigo = ?", codigo);
            });
            Registrar(codigo, "MANUAL_ELIMINADO " + c.Etiqueta + " " + c.Invitado.NombreCompleto);
        }

        /// <summary>Todos los invitados personalizados, ordenados por apellido y nombre.</summary>
        public List<Codigo> ListarInvitados()
        {
            var lista = LeerLista(SELECT_CODIGO + "WHERE c.tipo = 'PERSONALIZADO' ORDER BY c.numero");
            // Ordenamos acá (y no en SQL) para que "Álvarez" quede con la A y no al final
            lista.Sort((a, b) =>
            {
                int r = string.CompareOrdinal(Textos.Buscable(a.Invitado.Apellido), Textos.Buscable(b.Invitado.Apellido));
                if (r == 0) r = string.CompareOrdinal(Textos.Buscable(a.Invitado.Nombre), Textos.Buscable(b.Invitado.Nombre));
                return r != 0 ? r : a.Numero.CompareTo(b.Numero);
            });
            return lista;
        }

        /// <summary>
        /// Suma o resta a un contador sin tocar ningún QR (ej: entró alguien sin QR: +1,
        /// o se contó de más: -1). Queda guardado aparte, con fecha, en la tabla "ajustes".
        /// </summary>
        public void Ajustar(TipoQR tipo, int cantidad, string nota)
        {
            db.Ejecutar("INSERT INTO ajustes (fecha, tipo, cantidad, nota) VALUES (?, ?, ?, ?)", Ahora(), TipoATexto(tipo), cantidad, nota ?? "");
            Registrar(null, "AJUSTE " + TipoATexto(tipo) + " " + (cantidad > 0 ? "+" : "") + cantidad);
        }

        /// <summary>
        /// Busca por código, número, nombre, apellido, DNI o empresa (sin importar tildes ni mayúsculas).
        /// "juan acme" encuentra a Juan Pérez de Acme. "123" encuentra GEN #0123, PER #0123 y DNIs con 123.
        /// </summary>
        public List<Codigo> Buscar(string consulta, int maximo)
        {
            consulta = (consulta ?? "").Trim();
            if (consulta.Length == 0) return new List<Codigo>();

            // ¿Es un código exacto?
            Codigo exacto = BuscarCodigo(CodigoUnico.Normalizar(consulta));
            if (exacto != null) return new List<Codigo> { exacto };

            var condiciones = new List<string>();
            var valores = new List<object>();

            int numero;
            if (int.TryParse(consulta, out numero))
            {
                condiciones.Add("c.numero = ?");
                valores.Add(numero);
            }

            // Cada palabra tiene que aparecer en algún dato del invitado
            var palabras = new List<string>();
            foreach (string p in Textos.Buscable(consulta).Split(' '))
                if (p.Length > 0) palabras.Add("i.busqueda LIKE ?");
            if (palabras.Count > 0)
            {
                condiciones.Add("(" + string.Join(" AND ", palabras.ToArray()) + ")");
                foreach (string p in Textos.Buscable(consulta).Split(' '))
                    if (p.Length > 0) valores.Add("%" + p + "%");
            }

            if (condiciones.Count == 0) return new List<Codigo>();
            valores.Add(maximo);
            return LeerLista(SELECT_CODIGO + "WHERE " + string.Join(" OR ", condiciones.ToArray()) +
                             " ORDER BY c.tipo DESC, c.numero LIMIT ?", valores.ToArray());
        }

        // "Ana GÓMEZ" y "ana gomez" dan la misma clave -> se detecta que es la misma persona
        static string ClavePersona(Invitado i) { return Textos.Buscable(i.Nombre + " " + i.Apellido); }

        static string TextoDeBusqueda(Invitado i)
        {
            return Textos.Buscable(i.Nombre + " " + i.Apellido + " " + i.Dni + " " + i.Empresa + " " + i.Extra);
        }

        // ==============================================================
        //  4) LEER: códigos, contadores, listas
        // ==============================================================

        // Columnas que leemos siempre igual (codigos + invitados juntos)
        const string SELECT_CODIGO = @"SELECT c.codigo, c.tipo, c.numero, c.usado, c.fecha_uso, c.via,
                                              i.nombre, i.apellido, i.dni, i.empresa, i.extra
                                       FROM codigos c LEFT JOIN invitados i ON i.codigo = c.codigo ";

        public Codigo BuscarCodigo(string codigo)
        {
            if (string.IsNullOrEmpty(codigo)) return null;
            var lista = LeerLista(SELECT_CODIGO + "WHERE c.codigo = ?", codigo);
            return lista.Count > 0 ? lista[0] : null;
        }

        public Contadores LeerContadores()
        {
            var c = new Contadores();
            object[] f = db.Filas(@"SELECT
                    COUNT(CASE WHEN tipo = 'GENERICO' THEN 1 END),
                    COUNT(CASE WHEN tipo = 'GENERICO' AND usado = 1 THEN 1 END),
                    COUNT(CASE WHEN tipo = 'PERSONALIZADO' THEN 1 END),
                    COUNT(CASE WHEN tipo = 'PERSONALIZADO' AND usado = 1 THEN 1 END)
                FROM codigos")[0];
            c.GenericosCreados = Entero(f[0]);
            c.GenericosQR = Entero(f[1]);
            c.PersonalizadosCreados = Entero(f[2]);
            c.PersonalizadosQR = Entero(f[3]);
            c.AjusteGenericos = Entero(db.Valor("SELECT COALESCE(SUM(cantidad), 0) FROM ajustes WHERE tipo = 'GENERICO'"));
            c.AjustePersonalizados = Entero(db.Valor("SELECT COALESCE(SUM(cantidad), 0) FROM ajustes WHERE tipo = 'PERSONALIZADO'"));
            c.Rechazados = Entero(db.Valor("SELECT COUNT(*) FROM registro WHERE accion IN ('YA_USADO', 'INVALIDO')"));
            return c;
        }

        /// <summary>Los últimos que entraron (el más reciente primero).</summary>
        public List<Codigo> UltimosIngresos(int cuantos, bool soloPersonalizados)
        {
            string filtro = soloPersonalizados ? "AND c.tipo = 'PERSONALIZADO' " : "";
            return LeerLista(SELECT_CODIGO + "WHERE c.usado = 1 " + filtro + "ORDER BY c.fecha_uso DESC LIMIT ?", cuantos);
        }

        /// <summary>Todos los códigos de un tipo, por número (para generar PNGs y listas).</summary>
        public List<Codigo> ListarCodigos(TipoQR tipo)
        {
            return LeerLista(SELECT_CODIGO + "WHERE c.tipo = ? ORDER BY c.numero", TipoATexto(tipo));
        }

        /// <summary>Todos los invitados (personalizados) ordenados por apellido y nombre.</summary>
        public List<Codigo> ListarInvitadosPorApellido()
        {
            return LeerLista(SELECT_CODIGO + "WHERE c.tipo = 'PERSONALIZADO' ORDER BY lower(i.apellido), lower(i.nombre), c.numero");
        }

        public int CantidadCreados(TipoQR tipo)
        {
            return Entero(db.Valor("SELECT COUNT(*) FROM codigos WHERE tipo = ?", TipoATexto(tipo)));
        }

        int MayorNumero(TipoQR tipo)
        {
            return Entero(db.Valor("SELECT MAX(numero) FROM codigos WHERE tipo = ?", TipoATexto(tipo))); // sin filas: NULL -> 0
        }

        List<Codigo> LeerLista(string sql, params object[] valores)
        {
            var lista = new List<Codigo>();
            foreach (object[] f in db.Filas(sql, valores))
            {
                var c = new Codigo
                {
                    Texto = Txt(f[0]),
                    Tipo = Txt(f[1]) == PERSONALIZADO ? TipoQR.Personalizado : TipoQR.Generico,
                    Numero = Entero(f[2]),
                    Usado = Entero(f[3]) == 1,
                    FechaUso = Txt(f[4]),
                    Manual = Txt(f[5]) == "MANUAL"
                };
                if (c.Tipo == TipoQR.Personalizado)
                    c.Invitado = new Invitado { Nombre = Txt(f[6]), Apellido = Txt(f[7]), Dni = Txt(f[8]), Empresa = Txt(f[9]), Extra = Txt(f[10]) };
                lista.Add(c);
            }
            return lista;
        }

        // ==============================================================
        //  5) EXPORTAR A CSV (se abre con Excel)
        // ==============================================================

        /// <summary>Todos los que entraron, en orden de llegada. Si hubo ajustes manuales, van al final.</summary>
        public int ExportarIngresos(string rutaCsv)
        {
            var lista = LeerLista(SELECT_CODIGO + "WHERE c.usado = 1 ORDER BY c.fecha_uso");
            var sb = new StringBuilder();
            sb.AppendLine("fecha_hora;tipo;numero;codigo;como;nombre;apellido;dni;empresa;extra");
            foreach (var c in lista)
            {
                var i = c.Invitado ?? new Invitado();
                sb.AppendLine(Csv(c.FechaUso, TipoATexto(c.Tipo), c.Numero.ToString(), c.Texto, c.Manual ? "MANUAL" : "QR",
                                  i.Nombre, i.Apellido, i.Dni, i.Empresa, i.Extra));
            }

            var ajustes = db.Filas("SELECT fecha, tipo, cantidad, nota FROM ajustes ORDER BY id");
            if (ajustes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("AJUSTES MANUALES DE CONTADORES");
                sb.AppendLine("fecha_hora;tipo;cantidad;nota");
                foreach (var a in ajustes)
                {
                    int n = Entero(a[2]);
                    sb.AppendLine(Csv(Txt(a[0]), Txt(a[1]), (n > 0 ? "+" : "") + n, Txt(a[3])));
                }
            }
            GuardarCsv(rutaCsv, sb);
            return lista.Count;
        }

        /// <summary>Lista de códigos con el nombre de su PNG (para imprenta o para mandar por mail).</summary>
        public void ExportarCodigos(TipoQR tipo, string rutaCsv)
        {
            var sb = new StringBuilder();
            sb.AppendLine(tipo == TipoQR.Generico ? "numero;codigo;archivo"
                                                  : "numero;codigo;archivo;nombre;apellido;dni;empresa;extra");
            foreach (var c in ListarCodigos(tipo))
            {
                if (tipo == TipoQR.Generico)
                    sb.AppendLine(Csv(c.Numero.ToString(), c.Texto, c.NombreArchivo));
                else
                    sb.AppendLine(Csv(c.Numero.ToString(), c.Texto, c.NombreArchivo, c.Invitado.Nombre,
                                      c.Invitado.Apellido, c.Invitado.Dni, c.Invitado.Empresa, c.Invitado.Extra));
            }
            GuardarCsv(rutaCsv, sb);
        }

        static string Csv(params string[] celdas)
        {
            for (int k = 0; k < celdas.Length; k++)
            {
                string s = celdas[k] ?? "";
                if (s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0)
                    s = "\"" + s.Replace("\"", "\"\"") + "\"";
                celdas[k] = s;
            }
            return string.Join(";", celdas);
        }

        static void GuardarCsv(string ruta, StringBuilder sb)
        {
            File.WriteAllText(ruta, sb.ToString(), new UTF8Encoding(true)); // con BOM: Excel muestra bien las tildes
        }

        // ==============================================================
        //  6) REINICIAR Y RESETEAR
        // ==============================================================

        /// <summary>
        /// "Des-quema" todos los códigos, borra los ajustes y el registro.
        /// Los códigos y los invitados SE MANTIENEN (los QR impresos siguen sirviendo).
        /// </summary>
        public void ReiniciarIngresos()
        {
            db.Transaccion(() =>
            {
                db.Ejecutar("UPDATE codigos SET usado = 0, fecha_uso = NULL, via = NULL");
                db.Ejecutar("DELETE FROM ajustes");
                db.Ejecutar("DELETE FROM registro");
            });
        }

        /// <summary>
        /// BORRA TODO: códigos, invitados, ingresos, ajustes y registro.
        /// Antes guarda una copia completa de la base en "rutaCopia" (por si te arrepentís).
        /// OJO: los QR que ya imprimiste dejan de servir.
        /// </summary>
        public void ResetearTodo(string rutaCopia)
        {
            if (!string.IsNullOrEmpty(rutaCopia))
                db.Ejecutar("VACUUM INTO ?", rutaCopia); // copia exacta y consistente de la base

            db.Transaccion(() =>
            {
                db.Ejecutar("DELETE FROM invitados");
                db.Ejecutar("DELETE FROM codigos");
                db.Ejecutar("DELETE FROM ajustes");
                db.Ejecutar("DELETE FROM registro");
                db.Ejecutar("DELETE FROM sqlite_sequence"); // los contadores autoincrementales vuelven a 1
            });
            db.Ejecutar("VACUUM"); // achica el archivo
        }

        /// <summary>Copia exacta de la base a otro archivo (para respaldar o compartir).</summary>
        public void CopiarBase(string rutaDestino)
        {
            if (File.Exists(rutaDestino)) File.Delete(rutaDestino);
            db.Ejecutar("VACUUM INTO ?", rutaDestino);
        }

        // ==============================================================
        //  Ayudantes
        // ==============================================================

        void Registrar(string codigo, string accion)
        {
            db.Ejecutar("INSERT INTO registro (fecha, codigo, accion) VALUES (?, ?, ?)", Ahora(), codigo, accion);
        }

        static int Entero(object v) { return v == null ? 0 : Convert.ToInt32(v); }
        static string Txt(object v) { return v == null ? "" : Convert.ToString(v); }
        static string TipoATexto(TipoQR t) { return t == TipoQR.Generico ? GENERICO : PERSONALIZADO; }

        // Con milésimas para que el orden de llegada sea exacto aunque entren dos en el mismo segundo
        static string Ahora() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"); }

        public void Dispose() { db.Dispose(); }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace AccesoQR
{
    /// <summary>
    /// EL CEREBRO DE LA APP.
    /// Uso: creá un GameObject vacío en la escena, agregale este script y dale Play.
    /// Él solo agrega los lectores (cámara y pistola USB), arma las pantallas y abre la base.
    ///
    /// Dónde quedan los archivos (acceso.db, invitados.csv, QR_genericos/, QR_personalizados/, copias/...):
    ///   Tablet Android -> Android/data/(nombre del paquete)/files   (se ve conectando la tablet a la PC por USB)
    ///   PC / Editor    -> Documentos/AccesoQR
    ///
    /// Qué pasa con cada QR que se lee:
    ///   - Pantalla normal          -> se quema (VÁLIDO / YA USADO / NO VÁLIDO); en modo
    ///                                 "pantalla completa" el resultado aparece además en un popup
    ///   - Popup abierto            -> se ignora (hay que cerrarlo con la X)
    ///   - Modo manual abierto      -> NO se quema: se abre su ficha para editarlo
    ///   - Admin o teclado abiertos -> se ignora
    /// </summary>
    public class ControlAcceso : MonoBehaviour
    {
        [Header("Imágenes")]
        [Tooltip("Tamaño de cada PNG en píxeles. 600 alcanza para imprimir a ~5 cm.")]
        public int tamanioPng = 600;

        [Header("Lectura")]
        [Tooltip("Mientras el MISMO QR se siga viendo, se ignora. Si desaparece por este tiempo (segundos) y vuelve, se procesa de nuevo (y va a decir YA USADO).")]
        public float segundosParaRepetir = 1.5f;

        [Tooltip("Cuántos ingresos mostrar en la lista de la pantalla principal.")]
        public int filasEnLista = 22;

        [Header("Cámara")]
        [Tooltip("Destildalo para probar sin cámara (por ejemplo, si la webcam de la PC traba Unity). Se puede prender después desde ADMIN > Cámara.")]
        public bool encenderCamaraAlIniciar = true;

        public string CarpetaDatos { get; private set; }
        string CarpetaGenericos { get { return Path.Combine(CarpetaDatos, "QR_genericos"); } }
        string CarpetaPersonalizados { get { return Path.Combine(CarpetaDatos, "QR_personalizados"); } }
        string RutaBase { get { return Path.Combine(CarpetaDatos, "acceso.db"); } }

        AccesoDB db;
        InterfazAcceso ui;
        PanelAdmin admin;
        PanelManual manual;
        TecladoNumerico tecladoNum;
        EscanerTeclado pistola;
        EscanerCamara camara;
        AudioSource parlante;
        AudioClip sonidoValido, sonidoYaUsado, sonidoInvalido;

        bool vertical;
        bool trabajando;          // generando QRs (para no apretar dos veces)
        bool listaSoloPersonalizados;
        string ultimoCodigo = "";
        float ultimaVezVisto = -999f;

        // =====================================================================
        //  ARRANQUE
        // =====================================================================

        void Awake()
        {
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep; // la tablet no se apaga sola durante el evento

#if UNITY_ANDROID && !UNITY_EDITOR
            CarpetaDatos = Application.persistentDataPath;
#else
            CarpetaDatos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AccesoQR");
#endif
            Directory.CreateDirectory(CarpetaDatos);

            ui = gameObject.AddComponent<InterfazAcceso>();
            admin = gameObject.AddComponent<PanelAdmin>();
            manual = gameObject.AddComponent<PanelManual>();
            tecladoNum = gameObject.AddComponent<TecladoNumerico>();
            pistola = gameObject.AddComponent<EscanerTeclado>();
            camara = gameObject.AddComponent<EscanerCamara>();
            parlante = gameObject.AddComponent<AudioSource>();
            parlante.playOnAwake = false;

            sonidoValido   = CrearSonido("valido",   new[] { 880f, 1320f }, 0.09f);
            sonidoYaUsado  = CrearSonido("yausado",  new[] { 660f, 0f, 660f }, 0.10f);
            sonidoInvalido = CrearSonido("invalido", new[] { 220f, 165f }, 0.18f);
        }

        void Start()
        {
            // ---- Conectar botones con acciones ----
            ui.AlTocarAdmin = PedirPinYAbrirAdmin;
            ui.AlCambiarLista = solo => { listaSoloPersonalizados = solo; RefrescarPantalla(); };

            admin.AlCambiarCantidad   = CambiarCantidad;
            admin.AlGenerarGenericos  = () => { if (!trabajando) StartCoroutine(GenerarGenericos()); };
            admin.AlImportarInvitados = () => { if (!trabajando) ElegirInvitados(); };
            admin.AlCargarBase        = () => { if (!trabajando) ElegirBase(); };
            admin.AlExportarIngresos  = ExportarIngresos;
            admin.AlCompartir         = () => { if (!trabajando) StartCoroutine(CompartirTodo()); };
            admin.AlAbrirManual       = AbrirManual;
            admin.AlCambiarPantalla   = () => { Configuracion.PantallaCompleta = !Configuracion.PantallaCompleta; ArmarPantallas(); };
            admin.AlCambiarCamara     = CambiarCamara;
            admin.AlCambiarSonido     = () => { Configuracion.Sonido = !Configuracion.Sonido; MostrarEstadoAdmin(); };
            admin.AlCambiarPin        = CambiarPin;
            admin.AlReiniciarIngresos = ReiniciarIngresos;
            admin.AlResetearTodo      = ResetearTodo;
            admin.AlCerrar            = () => admin.Cerrar();

            manual.AlCambiarDatos = RefrescarPantalla;
            manual.AlCerrar = () => manual.Cerrar();
            manual.carpetaPersonalizados = CarpetaPersonalizados;
            manual.tamanioPng = tamanioPng;

            vertical = Screen.height > Screen.width;
            ArmarPantallas();

            // ---- Abrir la base ----
            try
            {
                db = new AccesoDB(RutaBase);
                manual.db = db;
            }
            catch (DllNotFoundException e)
            {
                ui.MostrarError("Falta la librería de SQLite", "Revisá Assets/Plugins (ver LEEME). " + e.Message);
                Debug.LogException(e);
                return;
            }
            catch (Exception e)
            {
                ui.MostrarError("No se pudo abrir la base de datos", e.Message);
                Debug.LogException(e);
                return;
            }

            // Los dos lectores mandan al mismo lugar: no hay "modos" para genéricos/personalizados
            pistola.CodigoLeido += AlLeerCodigo;
            camara.CodigoLeido += AlLeerCodigo;
            if (encenderCamaraAlIniciar) camara.Encender(Configuracion.Camara);

            admin.Info(TextoCarpeta());
            RefrescarPantalla();
        }

        /// <summary>Arma (o rearma) todas las pantallas para la orientación y el modo actuales.</summary>
        void ArmarPantallas()
        {
            ui.Reconstruir(vertical, Configuracion.PantallaCompleta);
            camara.LimpiarVistas();
            camara.AgregarVista(ui.MarcoCamara, ui.VistaCamara);
            camara.AgregarVista(ui.MarcoCamaraGrande, ui.VistaCamaraGrande);
            admin.Reconstruir(vertical);
            manual.Reconstruir(vertical);
            camara.AgregarVista(manual.MarcoCamara, manual.VistaCamara); // la cámara también se ve en el modo manual
            tecladoNum.Reconstruir(vertical);
            MostrarEstadoAdmin();
        }

        void Update()
        {
            // ¿Giraron la tablet?
            bool ahoraVertical = Screen.height > Screen.width;
            if (ahoraVertical != vertical) { vertical = ahoraVertical; ArmarPantallas(); }

            // Botón "atrás" de Android: cierra lo que esté arriba (nunca cierra la app)
            if (UIKit.AtrasPresionado())
            {
                if (tecladoNum.Abierto) tecladoNum.Cerrar();
                else if (manual.Abierto && manual.VisorAbierto) manual.CerrarVisor();
                else if (manual.Abierto) manual.Cerrar();
                else if (admin.Abierto) admin.Cerrar();
                else if (ui.PopupAbierto) ui.CerrarPopup();
                else if (ui.CamaraGrandeAbierta) ui.CerrarCamaraGrande();
            }

            // La cámara tarda en arrancar / pedir permiso: actualizamos el texto de vez en cuando
            if (Time.frameCount % 30 == 0) ui.MostrarEstadoCamara(camara.Descripcion);
        }

        // =====================================================================
        //  ESCANEO (llega de la pistola o de la cámara)
        // =====================================================================

        void AlLeerCodigo(string crudo)
        {
            if (db == null) return;

            string codigo = CodigoUnico.Normalizar(crudo);
            if (codigo.Length == 0) return;

            // Anti-rebote: la cámara lee el mismo QR ~6 veces por segundo mientras
            // la persona lo sostiene. Si es el mismo de recién y se siguió viendo, se ignora.
            float ahora = Time.unscaledTime;
            if (codigo == ultimoCodigo && ahora - ultimaVezVisto < segundosParaRepetir)
            {
                ultimaVezVisto = ahora;
                return;
            }
            ultimoCodigo = codigo;
            ultimaVezVisto = ahora;

            if (tecladoNum.Abierto) return;                     // escribiendo un PIN o una cantidad
            if (manual.Abierto)                                 // modo manual: seleccionar, no quemar
            {
                manual.SeleccionarPorCodigo(codigo);
                Sonar(sonidoValido);
                return;
            }
            if (admin.Abierto) return;                          // configurando: lectura en pausa
            if (ui.PopupAbierto) return;                        // hay que cerrar el popup con la X para seguir

            ResultadoEscaneo r;
            try
            {
                r = db.Quemar(codigo);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ui.MostrarError("Error de base de datos", e.Message);
                Sonar(sonidoInvalido);
                return;
            }

            ui.MostrarResultado(r);
            Sonar(r.Estado == Estado.Valido ? sonidoValido : r.Estado == Estado.YaUsado ? sonidoYaUsado : sonidoInvalido);
            RefrescarPantalla();
        }

        void RefrescarPantalla()
        {
            if (db == null) return;
            ui.MostrarContadores(db.LeerContadores());
            ui.MostrarLista(db.UltimosIngresos(filasEnLista, listaSoloPersonalizados), listaSoloPersonalizados);
            ui.MostrarEstadoCamara(camara.Descripcion);
        }

        // =====================================================================
        //  ADMIN: PIN, cantidad, cámara...
        // =====================================================================

        void PedirPinYAbrirAdmin()
        {
            if (Configuracion.Pin.Length == 0) { AbrirAdmin(); return; }
            tecladoNum.Pedir("PIN de administración", "", true, 8, valor =>
            {
                if (valor != Configuracion.Pin) return "PIN incorrecto";
                AbrirAdmin();
                return null;
            });
        }

        void AbrirAdmin()
        {
            MostrarEstadoAdmin();
            admin.Abrir();
        }

        void MostrarEstadoAdmin()
        {
            string cam = Configuracion.Camara == -2 && camara.IndiceActual < 0 ? "automática"
                       : EscanerCamara.NombreCamara(camara.IndiceActual);
            admin.MostrarEstado(Configuracion.CantidadGenericos, Configuracion.PantallaCompleta, cam,
                                Configuracion.Sonido, Configuracion.Pin.Length > 0);
        }

        void CambiarCantidad()
        {
            int creados = db != null ? db.CantidadCreados(TipoQR.Generico) : 0;
            tecladoNum.Pedir("Cantidad TOTAL de QR genéricos", Configuracion.CantidadGenericos.ToString(), false, 5, valor =>
            {
                int n;
                if (!int.TryParse(valor, out n) || n < 1) return "Poné un número mayor a 0";
                if (n > 20000) return "Máximo 20000";
                if (n < creados) return "Ya hay " + creados + " creados. Para bajar, usá RESETEAR TODO";
                Configuracion.CantidadGenericos = n;
                MostrarEstadoAdmin();
                admin.Info("Cantidad de genéricos: " + n + (n > creados && creados > 0 ? " (al generar se crean " + (n - creados) + " más)" : "") +
                           ". Tocá \"Generar QR genéricos\".");
                return null;
            });
        }

        void CambiarPin()
        {
            tecladoNum.Pedir("Nuevo PIN (vacío = sin PIN)", "", false, 8, valor =>
            {
                if (valor.Length > 0 && valor.Length < 4) return "Mínimo 4 números (o vacío)";
                Configuracion.Pin = valor;
                MostrarEstadoAdmin();
                admin.Info(valor.Length > 0 ? "PIN cambiado." : "<color=#FACC15>Sin PIN: cualquiera puede abrir ADMIN.</color>");
                return null;
            });
        }

        void CambiarCamara()
        {
            Configuracion.Camara = camara.Siguiente();
            MostrarEstadoAdmin();
            ui.MostrarEstadoCamara(camara.Descripcion);
        }

        void AbrirManual()
        {
            if (db == null) return;
            admin.Cerrar();
            manual.Abrir();
        }

        string TextoCarpeta()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return "Carpeta de datos:\n" + CarpetaDatos +
                   "\nDesde la PC (cable USB): Este equipo > tablet > Android > data > " + Application.identifier + " > files";
#else
            return "Carpeta de datos:\n" + CarpetaDatos;
#endif
        }

        // =====================================================================
        //  GENERAR
        // =====================================================================

        IEnumerator GenerarGenericos()
        {
            if (db == null) yield break;
            trabajando = true;
            admin.Bloquear(true);

            List<Codigo> lista = null;
            try
            {
                int nuevos = db.CrearGenericos(Configuracion.CantidadGenericos);
                lista = db.ListarCodigos(TipoQR.Generico);
                db.ExportarCodigos(TipoQR.Generico, Path.Combine(CarpetaDatos, "codigos_genericos.csv"));
                Directory.CreateDirectory(CarpetaGenericos);
                admin.Info(nuevos + " códigos genéricos nuevos en la base (total " + lista.Count + ").\nCreando imágenes...");
            }
            catch (Exception e) { FallaAdmin("No se pudieron crear los genéricos", e); }

            if (lista != null) yield return EscribirPngs(lista, CarpetaGenericos, "genéricos");

            trabajando = false;
            admin.Bloquear(false);
            RefrescarPantalla();
        }

        // =====================================================================
        //  ELEGIR ARCHIVOS (Drive, Descargas, WhatsApp...)
        //  En la tablet la carpeta de la app está oculta, así que en vez de pedir que
        //  copies los archivos ahí, se abre el selector de archivos de Android.
        //  En el Editor abre el explorador de Windows. (Plugin: Plugins/NativeFilePicker)
        // =====================================================================

        void ElegirInvitados()
        {
#if UNITY_ANDROID || UNITY_EDITOR
            admin.Info("Elegí el CSV de invitados (Drive, Descargas, WhatsApp...).");
            NativeFilePicker.PickFile(ruta =>
            {
                if (ruta == null) { admin.Info("No se eligió ningún archivo."); return; }
                try
                {
                    // Guardamos una copia como invitados.csv (queda en la carpeta de la app)
                    File.Copy(ruta, Path.Combine(CarpetaDatos, "invitados.csv"), true);
                }
                catch (Exception e) { FallaAdmin("No se pudo copiar el archivo", e); return; }
                if (!trabajando) StartCoroutine(ImportarInvitados());
            }, TiposCsv());
#else
            StartCoroutine(ImportarInvitados()); // build de PC: lee invitados.csv de la carpeta de datos
#endif
        }

        static string[] TiposCsv()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // Cada app (Drive, Descargas, WhatsApp) le pone un "tipo" distinto a los CSV: aceptamos todos
            return new[] { "text/csv", "text/comma-separated-values", "application/csv", "text/plain", "application/vnd.ms-excel" };
#else
            return new[] { "csv" };
#endif
        }

        void ElegirBase()
        {
#if UNITY_ANDROID || UNITY_EDITOR
            admin.Info("Elegí el acceso.db o el .zip de COMPARTIR (por ejemplo, desde Drive).");
            NativeFilePicker.PickFile(ruta =>
            {
                if (ruta == null) { admin.Info("No se eligió ningún archivo."); return; }
                CargarBase(ruta);
            }); // sin filtro: los .db no tienen un "tipo" fijo en Android
#else
            admin.Info("En la PC: cerrá la app y reemplazá el archivo acceso.db en\n" + CarpetaDatos);
#endif
        }

        /// <summary>
        /// Reemplaza la base actual por la elegida (antes guarda una copia de la actual en copias/).
        /// Sirve para generar todo en la PC y pasarlo a la tablet sin cable.
        /// </summary>
        void CargarBase(string rutaElegida)
        {
            string prueba = Path.Combine(Application.temporaryCachePath, "base_a_cargar.db");
            try
            {
                // 1) ¿Es una base de esta app y tiene códigos?
                //    Acepta el acceso.db suelto o el .zip que arma COMPARTIR (saca la base de adentro)
                CopiarBaseElegida(rutaElegida, prueba);
                Contadores c;
                using (var nueva = new AccesoDB(prueba)) c = nueva.LeerContadores();
                if (c.GenericosCreados + c.PersonalizadosCreados == 0)
                    throw new Exception("Ese archivo no tiene códigos de esta app. ¿Es el acceso.db correcto?");

                // 2) Copia de seguridad de la actual
                string carpetaCopias = Path.Combine(CarpetaDatos, "copias");
                Directory.CreateDirectory(carpetaCopias);
                string copia = Path.Combine(carpetaCopias, "acceso_antes_de_cargar_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                if (db != null) db.CopiarBase(copia);

                // 3) Cerrar la actual, reemplazarla y volver a abrir
                if (db != null) { db.Dispose(); db = null; }
                File.Copy(prueba, RutaBase, true);
                db = new AccesoDB(RutaBase);
                manual.db = db;

                ultimoCodigo = "";
                ui.MostrarEspera();
                RefrescarPantalla();
                admin.Info("Base cargada: " + c.GenericosCreados + " genéricos, " + c.PersonalizadosCreados + " personalizados, " +
                           c.TotalIngresos + " ingresos.\nLa base anterior quedó en copias/" + Path.GetFileName(copia));
            }
            catch (Exception e)
            {
                if (db == null) // si algo falló a mitad de camino, volvemos a abrir la que haya
                {
                    try { db = new AccesoDB(RutaBase); manual.db = db; } catch (Exception) { }
                }
                FallaAdmin("No se pudo cargar la base", e);
            }
            finally
            {
                try { if (File.Exists(prueba)) File.Delete(prueba); } catch (Exception) { }
            }
        }

        /// <summary>Copia la base elegida a "destino". Si es un .zip (empieza con "PK"), saca el acceso.db de adentro.</summary>
        static void CopiarBaseElegida(string origen, string destino)
        {
            bool esZip;
            using (var f = File.OpenRead(origen))
                esZip = f.Length > 4 && f.ReadByte() == 'P' && f.ReadByte() == 'K';

            if (!esZip) { File.Copy(origen, destino, true); return; }

            using (var archivo = File.OpenRead(origen))
            using (var zip = new ZipArchive(archivo, ZipArchiveMode.Read))
            {
                ZipArchiveEntry baseAdentro = null;
                foreach (var e in zip.Entries)
                    if (e.Name.EndsWith(".db", StringComparison.OrdinalIgnoreCase)) { baseAdentro = e; if (e.Name == "acceso.db") break; }
                if (baseAdentro == null) throw new Exception("Ese .zip no tiene ninguna base (acceso.db) adentro.");
                using (Stream entrada = baseAdentro.Open())
                using (FileStream salida = File.Create(destino))
                    entrada.CopyTo(salida);
            }
        }

        IEnumerator ImportarInvitados()
        {
            if (db == null) yield break;
            string rutaCsv = Path.Combine(CarpetaDatos, "invitados.csv");
            if (!File.Exists(rutaCsv))
            {
                admin.Info("No encontré el archivo:\n" + rutaCsv +
                           "\n\nPrimera fila con títulos: Nombre, Apellido, DNI, Empresa (y las que quieras). " +
                           "También podés cargar gente en MODO MANUAL.");
                yield break;
            }

            trabajando = true;
            admin.Bloquear(true);

            List<Codigo> lista = null;
            try
            {
                List<Invitado> invitados = CsvInvitados.Leer(rutaCsv);
                int omitidos;
                int nuevos = db.ImportarInvitados(invitados, out omitidos);
                lista = db.ListarCodigos(TipoQR.Personalizado);
                db.ExportarCodigos(TipoQR.Personalizado, Path.Combine(CarpetaDatos, "codigos_personalizados.csv"));
                Directory.CreateDirectory(CarpetaPersonalizados);
                admin.Info("CSV leído: " + invitados.Count + " personas. Nuevas: " + nuevos +
                           ", ya cargadas antes: " + omitidos + ". Total personalizados: " + lista.Count + ".\nCreando imágenes...");
            }
            catch (Exception e) { FallaAdmin("No se pudo importar invitados.csv", e); }

            if (lista != null) yield return EscribirPngs(lista, CarpetaPersonalizados, "personalizados");

            trabajando = false;
            admin.Bloquear(false);
            RefrescarPantalla();
        }

        /// <summary>Crea los PNG que falten (si ya existe, no lo pisa). Va de a poco para que se vea el avance.</summary>
        IEnumerator EscribirPngs(List<Codigo> lista, string carpeta, string queSon)
        {
            int revisados = 0, escritos = 0;
            foreach (var c in lista)
            {
                bool fallo = false;
                try
                {
                    string ruta = Path.Combine(carpeta, c.NombreArchivo);
                    if (!File.Exists(ruta))
                    {
                        QRImagen.GuardarPng(c.Texto, ruta, tamanioPng);
                        escritos++;
                    }
                }
                catch (Exception e)
                {
                    FallaAdmin("Error escribiendo " + c.NombreArchivo, e);
                    fallo = true;
                }
                if (fallo) yield break;

                revisados++;
                if (revisados % 20 == 0)
                {
                    admin.Info("Creando imágenes " + queSon + ": " + revisados + " / " + lista.Count);
                    yield return null; // un frame de respiro
                }
            }
            admin.Info("Listo: " + lista.Count + " QR " + queSon + " (" + escritos + " imágenes nuevas).\n" + TextoCarpeta());
        }

        // =====================================================================
        //  EXPORTAR / REINICIAR / RESETEAR
        // =====================================================================

        void ExportarIngresos()
        {
            if (db == null) return;
            try
            {
                string ruta = Path.Combine(CarpetaDatos, "ingresos_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                int n = db.ExportarIngresos(ruta);
                admin.Info("Exportados " + n + " ingresos a " + Path.GetFileName(ruta) + "\n" + TextoCarpeta());
                Compartir(ruta, "text/csv", "Ingresos " + DateTime.Now.ToString("dd/MM HH:mm"));
            }
            catch (Exception e) { FallaAdmin("No se pudo exportar", e); }
        }

        // =====================================================================
        //  COMPARTIR (Drive, WhatsApp, mail...)
        // =====================================================================

        /// <summary>
        /// Arma un .zip con todo (imágenes QR, listas, ingresos y una copia de la base)
        /// y abre el menú "Compartir" de Android para mandarlo a Drive, WhatsApp, mail, etc.
        /// En la PC, en cambio, abre la carpeta donde quedó el zip.
        /// </summary>
        IEnumerator CompartirTodo()
        {
            if (db == null) yield break;
            trabajando = true;
            admin.Bloquear(true);
            admin.Info("Armando el archivo para compartir...");
            yield return null;

            // 1) Juntar la lista de archivos: (ruta en el equipo, nombre adentro del zip)
            var archivos = new List<KeyValuePair<string, string>>();
            string temporal = Path.Combine(Application.temporaryCachePath, "compartir");
            string rutaZip = null;
            try
            {
                if (Directory.Exists(temporal)) Directory.Delete(temporal, true); // borra zips viejos
                Directory.CreateDirectory(temporal);

                string copiaBase = Path.Combine(temporal, "acceso.db");
                db.CopiarBase(copiaBase);
                archivos.Add(new KeyValuePair<string, string>(copiaBase, "acceso.db"));

                string ingresos = Path.Combine(temporal, "ingresos.csv");
                db.ExportarIngresos(ingresos);
                archivos.Add(new KeyValuePair<string, string>(ingresos, "ingresos.csv"));

                foreach (string lista in new[] { "codigos_genericos.csv", "codigos_personalizados.csv" })
                {
                    string ruta = Path.Combine(CarpetaDatos, lista);
                    if (File.Exists(ruta)) archivos.Add(new KeyValuePair<string, string>(ruta, lista));
                }
                foreach (string carpeta in new[] { CarpetaGenericos, CarpetaPersonalizados })
                {
                    if (!Directory.Exists(carpeta)) continue;
                    string nombreCarpeta = Path.GetFileName(carpeta);
                    foreach (string png in Directory.GetFiles(carpeta, "*.png"))
                        archivos.Add(new KeyValuePair<string, string>(png, nombreCarpeta + "/" + Path.GetFileName(png)));
                }
                rutaZip = Path.Combine(temporal, "AccesoQR_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".zip");
            }
            catch (Exception e) { FallaAdmin("No se pudo preparar el archivo", e); }

            // 2) Armar el zip de a poco (para que se vea el avance)
            if (rutaZip != null)
            {
                FileStream salida = null;
                ZipArchive zip = null;
                bool ok = true;
                try
                {
                    salida = new FileStream(rutaZip, FileMode.Create);
                    zip = new ZipArchive(salida, ZipArchiveMode.Create);
                }
                catch (Exception e) { FallaAdmin("No se pudo crear el zip", e); ok = false; }

                for (int i = 0; ok && i < archivos.Count; i++)
                {
                    try
                    {
                        // Los PNG ya vienen comprimidos: "Fastest" para no perder tiempo
                        ZipArchiveEntry entrada = zip.CreateEntry(archivos[i].Value, System.IO.Compression.CompressionLevel.Fastest);
                        using (Stream destino = entrada.Open())
                        using (FileStream origen = File.OpenRead(archivos[i].Key))
                            origen.CopyTo(destino);
                    }
                    catch (Exception e) { FallaAdmin("Error agregando " + archivos[i].Value, e); ok = false; }

                    if (ok && i % 40 == 0)
                    {
                        admin.Info("Armando el archivo: " + (i + 1) + " / " + archivos.Count);
                        yield return null;
                    }
                }

                try { if (zip != null) zip.Dispose(); if (salida != null) salida.Dispose(); } catch (Exception) { }

                if (ok)
                {
                    long kb = new FileInfo(rutaZip).Length / 1024;
                    admin.Info("Listo: " + Path.GetFileName(rutaZip) + " (" + kb + " KB, " + archivos.Count + " archivos).\n" +
                               "Elegí Drive, WhatsApp, Gmail... en el menú de compartir.");
                    Compartir(rutaZip, "application/zip", "Control de acceso - QR y base");
                }
            }

            trabajando = false;
            admin.Bloquear(false);
        }

        /// <summary>Abre el menú "Compartir" de Android con ese archivo (en la PC abre la carpeta).</summary>
        void Compartir(string ruta, string tipo, string titulo)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            new NativeShare().AddFile(ruta, tipo).SetSubject(titulo).SetTitle(titulo).Share();
#else
            Application.OpenURL("file:///" + Path.GetDirectoryName(ruta).Replace('\\', '/'));
#endif
        }

        void ReiniciarIngresos()
        {
            if (db == null) return;
            try
            {
                db.ReiniciarIngresos();
                ultimoCodigo = "";
                ui.MostrarEspera();
                admin.Info("Listo: todos los QR quedaron libres (como si nadie hubiera entrado). Contadores y ajustes manuales en 0.");
                RefrescarPantalla();
            }
            catch (Exception e) { FallaAdmin("No se pudo reiniciar", e); }
        }

        /// <summary>Borra todo (con copia de seguridad de la base antes) y las imágenes generadas.</summary>
        void ResetearTodo()
        {
            if (db == null) return;
            try
            {
                string carpetaCopias = Path.Combine(CarpetaDatos, "copias");
                Directory.CreateDirectory(carpetaCopias);
                string copia = Path.Combine(carpetaCopias, "acceso_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");

                db.ResetearTodo(copia);

                // Las imágenes y listas viejas ya no sirven: se borran para no confundirlas
                if (Directory.Exists(CarpetaGenericos)) Directory.Delete(CarpetaGenericos, true);
                if (Directory.Exists(CarpetaPersonalizados)) Directory.Delete(CarpetaPersonalizados, true);
                foreach (string f in new[] { "codigos_genericos.csv", "codigos_personalizados.csv" })
                {
                    string ruta = Path.Combine(CarpetaDatos, f);
                    if (File.Exists(ruta)) File.Delete(ruta);
                }

                ultimoCodigo = "";
                ui.MostrarEspera();
                admin.Info("TODO borrado. Copia de seguridad: copias/" + Path.GetFileName(copia) +
                           "\n(invitados.csv y los ingresos exportados no se tocaron).");
                RefrescarPantalla();
            }
            catch (Exception e) { FallaAdmin("No se pudo resetear", e); }
        }

        void FallaAdmin(string titulo, Exception e)
        {
            Debug.LogException(e);
            admin.Info("<color=#F87171>" + titulo + ":\n" + Textos.Seguro(e.Message) + "</color>");
        }

        // =====================================================================
        //  SONIDOS (se fabrican por código, no hace falta importar audios)
        // =====================================================================

        void Sonar(AudioClip clip)
        {
            if (Configuracion.Sonido && clip != null) parlante.PlayOneShot(clip);
        }

        /// <summary>Encadena tonos (Hz). Un 0 es un silencio.</summary>
        static AudioClip CrearSonido(string nombre, float[] frecuencias, float duracionCadaUno)
        {
            const int muestrasPorSeg = 44100;
            int porTono = (int)(muestrasPorSeg * duracionCadaUno);
            var datos = new float[porTono * frecuencias.Length];
            int fundido = muestrasPorSeg / 200; // 5 ms de entrada/salida para que no haga "clic"

            for (int k = 0; k < frecuencias.Length; k++)
            {
                for (int i = 0; i < porTono; i++)
                {
                    float envolvente = Mathf.Min(1f, Mathf.Min(i, porTono - i) / (float)fundido);
                    float t = i / (float)muestrasPorSeg;
                    datos[k * porTono + i] = Mathf.Sin(2f * Mathf.PI * frecuencias[k] * t) * 0.5f * envolvente;
                }
            }
            var clip = AudioClip.Create(nombre, datos.Length, 1, muestrasPorSeg, false);
            clip.SetData(datos, 0);
            return clip;
        }

        void OnDestroy()
        {
            if (db != null) db.Dispose();
        }
    }
}

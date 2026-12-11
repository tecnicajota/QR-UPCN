using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace AccesoQR
{
    /// <summary>
    /// MODO MANUAL. Mientras está abierto, escanear un QR NO lo quema: abre su ficha.
    ///
    /// Zonas:
    ///   CÁMARA   -> para mostrar un QR y abrir su ficha
    ///   AJUSTES  -> sumar o restar 1 a los contadores (gente que entró sin QR, correcciones)
    ///   LISTA    -> pestañas INVITADOS (todos los personalizados, por apellido) e INGRESOS (los que entraron),
    ///               buscador, páginas y "+ NUEVO INVITADO"
    ///   FICHA    -> datos del elegido: guardar cambios, marcar/quitar ingreso, ver su QR, eliminar
    /// </summary>
    public class PanelManual : MonoBehaviour
    {
        // Lo conecta ControlAcceso
        [HideInInspector] public AccesoDB db;
        [HideInInspector] public string carpetaPersonalizados;
        [HideInInspector] public int tamanioPng = 600;
        public Action AlCambiarDatos; // para que la pantalla principal actualice contadores y lista
        public Action AlCerrar;

        public bool Abierto { get; private set; }
        public bool VisorAbierto { get { return visor != null && visor.activeSelf; } }

        // Para que EscanerCamara dibuje la cámara también acá
        public RectTransform MarcoCamara { get; private set; }
        public RawImage VistaCamara { get; private set; }

        const int FILAS = 8;
        static readonly string[] NombresCampos = { "Nombre", "Apellido", "DNI", "Empresa", "Extra" };

        enum QueLista { Invitados, Ingresos, Busqueda }

        Canvas canvas;
        bool vertical;

        // Lista
        InputField campoBusqueda;
        Text tituloLista, textoPagina;
        Button btnInvitados, btnIngresos, btnAnterior, btnSiguiente;
        readonly Button[] botonesFila = new Button[FILAS];
        readonly Text[] textosFila = new Text[FILAS];
        QueLista modo = QueLista.Invitados;
        List<Codigo> lista = new List<Codigo>();
        int pagina;

        // Ficha
        Text encabezado, mensaje, txtGuardar, txtIngreso, txtEliminar;
        Button btnGuardar, btnIngreso, btnVerQR, btnEliminar;
        readonly InputField[] campos = new InputField[5];
        Codigo seleccionado;
        bool creandoNuevo, confirmandoEliminar;

        // Ajustes
        Text txtAjusteGen, txtAjustePer, txtTotalGen, txtTotalPer;

        // Visor de QR
        GameObject visor;
        RawImage imagenQR;
        Text textoVisor;
        Texture2D texturaQR;

        // =====================================================================
        //  ABRIR / CERRAR
        // =====================================================================

        public void Abrir()
        {
            Abierto = true;
            canvas.gameObject.SetActive(true);
            seleccionado = null;
            creandoNuevo = false;
            campoBusqueda.text = "";
            Mensaje("");
            CerrarVisor();
            CambiarLista(QueLista.Invitados);
            PintarFicha(true);
            PintarAjustes();
        }

        public void Cerrar()
        {
            Abierto = false;
            CerrarVisor();
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        /// <summary>Lo llama ControlAcceso cuando se escanea un QR con el modo manual abierto.</summary>
        public void SeleccionarPorCodigo(string codigo)
        {
            if (VisorAbierto) CerrarVisor();
            Codigo c = db.BuscarCodigo(codigo);
            if (c == null)
            {
                Mensaje("<color=#F87171>Ese QR no está en la base (" + Textos.Seguro(codigo) + ")</color>");
                return;
            }
            Seleccionar(c);
            Mensaje("Escaneado: " + c.Etiqueta);
        }

        // =====================================================================
        //  CONSTRUCCIÓN
        // =====================================================================

        public void Reconstruir(bool esVertical)
        {
            vertical = esVertical;
            bool estabaAbierto = Abierto;

            // Guardar lo que estaba escrito para no perderlo al girar la tablet
            string busqueda = campoBusqueda != null ? campoBusqueda.text : "";
            var escritos = new string[campos.Length];
            for (int i = 0; i < campos.Length; i++) escritos[i] = campos[i] != null ? campos[i].text : "";

            if (canvas != null) Destroy(canvas.gameObject);
            canvas = UIKit.CrearCanvas("Modo manual", transform, 20, esVertical);
            Transform raiz = canvas.transform;
            UIKit.Caja("Fondo", raiz, 0, 0, 1, 1, Colores.Fondo);

            // ---- Zonas según la orientación ----
            Zona zCab, zCam, zAj, zLista, zFicha;
            if (esVertical)
            {
                zCab   = new Zona(0.02f, 0.955f, 0.98f, 0.995f);
                zCam   = new Zona(0.02f, 0.70f, 0.49f, 0.95f);
                zAj    = new Zona(0.51f, 0.70f, 0.98f, 0.95f);
                zLista = new Zona(0.02f, 0.365f, 0.98f, 0.695f);
                zFicha = new Zona(0.02f, 0.01f, 0.98f, 0.36f);
            }
            else
            {
                zCab   = new Zona(0.01f, 0.925f, 0.99f, 0.995f);
                zCam   = new Zona(0.01f, 0.40f, 0.30f, 0.915f);
                zAj    = new Zona(0.01f, 0.01f, 0.30f, 0.39f);
                zLista = new Zona(0.31f, 0.01f, 0.64f, 0.915f);
                zFicha = new Zona(0.65f, 0.01f, 0.99f, 0.915f);
            }

            // ---- Cabecera ----
            var cab = UIKit.Caja("Cabecera", raiz, zCab);
            UIKit.Texto(cab, "MODO MANUAL", 34, TextAnchor.MiddleLeft, Colores.Total, FontStyle.Bold, 0, 0, 0.3f, 1);
            UIKit.Texto(cab, "Acá escanear NO quema el QR: abre su ficha", 22, TextAnchor.MiddleLeft,
                        Colores.TextoSuave, FontStyle.Normal, 0.3f, 0, 0.8f, 1);
            UIKit.Boton(cab, "CERRAR", 0.82f, 0.05f, 1, 0.95f, () => { if (AlCerrar != null) AlCerrar(); }, 28, Colores.BotonActivo);

            // ---- Cámara ----
            var cam = UIKit.Caja("Zona cámara", raiz, zCam, Colores.Panel);
            RawImage vista;
            MarcoCamara = UIKit.MarcoCamara(cam, new Zona(0.02f, 0.12f, 0.98f, 0.98f), Color.black, out vista);
            VistaCamara = vista;
            UIKit.Texto(cam, "Mostrá un QR para abrir su ficha", 22, TextAnchor.MiddleCenter, Colores.TextoSuave, FontStyle.Normal, 0, 0, 1, 0.12f);

            // ---- Ajustes ----
            var aj = UIKit.Caja("Ajustes", raiz, zAj, Colores.Panel);
            UIKit.Texto(aj, "SUMAR / RESTAR A MANO\n<size=18><color=#8B95A5>gente sin QR o correcciones</color></size>", 22,
                        TextAnchor.MiddleLeft, Color.white, FontStyle.Bold, 0, 0.75f, 1, 1);
            FilaAjuste(aj, TipoQR.Generico, "GENERALES", 0.38f, 0.74f, out txtTotalGen, out txtAjusteGen);
            FilaAjuste(aj, TipoQR.Personalizado, "PERSONALIZADOS", 0.02f, 0.37f, out txtTotalPer, out txtAjustePer);

            // ---- Lista ----
            var lis = UIKit.Caja("Lista", raiz, zLista, Colores.Panel);
            campoBusqueda = UIKit.Campo(lis, "Buscar: nombre, DNI, empresa, número...", 24, 0.02f, 0.895f, 0.72f, 0.98f);
            campoBusqueda.text = busqueda;
            UIKit.Boton(lis, "BUSCAR", 0.74f, 0.895f, 0.98f, 0.98f, Buscar, 24, Colores.Destacado);
            btnInvitados = UIKit.Boton(lis, "INVITADOS", 0.02f, 0.815f, 0.49f, 0.885f, () => CambiarLista(QueLista.Invitados), 24);
            btnIngresos  = UIKit.Boton(lis, "INGRESOS", 0.51f, 0.815f, 0.98f, 0.885f, () => CambiarLista(QueLista.Ingresos), 24);
            tituloLista = UIKit.Texto(lis, "", 20, TextAnchor.MiddleLeft, Colores.TextoSuave, FontStyle.Bold, 0.02f, 0.765f, 0.98f, 0.815f);

            float arriba = 0.76f, abajo = 0.17f, esp = 0.006f;
            float altoFila = (arriba - abajo - esp * (FILAS - 1)) / FILAS;
            for (int i = 0; i < FILAS; i++)
            {
                float y1 = arriba - i * (altoFila + esp);
                int indice = i;
                Text t;
                botonesFila[i] = UIKit.Boton(lis, "", 0.02f, y1 - altoFila, 0.98f, y1, () => TocarFila(indice), out t, 21);
                t.alignment = TextAnchor.MiddleLeft;
                t.fontStyle = FontStyle.Normal;
                textosFila[i] = t;
            }
            btnAnterior  = UIKit.Boton(lis, "ANTERIOR", 0.02f, 0.095f, 0.3f, 0.16f, () => CambiarPagina(-1), 20);
            textoPagina  = UIKit.Texto(lis, "", 20, TextAnchor.MiddleCenter, Colores.TextoSuave, FontStyle.Normal, 0.3f, 0.095f, 0.7f, 0.16f);
            btnSiguiente = UIKit.Boton(lis, "SIGUIENTE", 0.7f, 0.095f, 0.98f, 0.16f, () => CambiarPagina(+1), 20);
            UIKit.Boton(lis, "+ NUEVO INVITADO", 0.02f, 0.015f, 0.98f, 0.085f, NuevoInvitado, 24, Colores.Valido);

            // ---- Ficha ----
            var ficha = UIKit.Caja("Ficha", raiz, zFicha, Colores.Panel);
            encabezado = UIKit.Texto(UIKit.Caja("Encabezado", ficha, 0.02f, 0.82f, 0.98f, 0.98f, Colores.Campo), "", 22,
                                     TextAnchor.MiddleLeft, Color.white);
            float yCampo = 0.80f, altoCampo = 0.092f;
            for (int i = 0; i < campos.Length; i++)
            {
                float y1 = yCampo - i * (altoCampo + 0.012f);
                UIKit.Texto(ficha, NombresCampos[i], 21, TextAnchor.MiddleRight, Colores.TextoSuave, FontStyle.Bold, 0.0f, y1 - altoCampo, 0.25f, y1);
                campos[i] = UIKit.Campo(ficha, NombresCampos[i] == "Extra" ? "Mesa, cargo, notas..." : NombresCampos[i], 24, 0.26f, y1 - altoCampo, 0.98f, y1);
                campos[i].text = escritos[i];
            }
            btnGuardar  = UIKit.Boton(ficha, "", 0.02f, 0.165f, 0.49f, 0.25f, GuardarDatos, out txtGuardar, 22, Colores.Destacado);
            btnVerQR    = UIKit.Boton(ficha, "VER QR", 0.51f, 0.165f, 0.98f, 0.25f, VerQR, 22);
            btnIngreso  = UIKit.Boton(ficha, "", 0.02f, 0.07f, 0.49f, 0.155f, CambiarIngreso, out txtIngreso, 22);
            btnEliminar = UIKit.Boton(ficha, "", 0.51f, 0.07f, 0.98f, 0.155f, TocarEliminar, out txtEliminar, 22, Colores.Peligro);
            mensaje = UIKit.Texto(ficha, "", 20, TextAnchor.MiddleLeft, Color.white, FontStyle.Normal, 0.02f, 0, 0.98f, 0.068f);

            ConstruirVisor(raiz);

            canvas.gameObject.SetActive(estabaAbierto);
            if (estabaAbierto)
            {
                CargarLista();
                PintarFicha(false);
                PintarAjustes();
            }
        }

        void FilaAjuste(Transform padre, TipoQR tipo, string titulo, float y0, float y1, out Text total, out Text ajuste)
        {
            var fila = UIKit.Caja("Ajuste " + titulo, padre, 0, y0, 1, y1);
            total = UIKit.Texto(fila, titulo, 20, TextAnchor.MiddleLeft, Color.white, FontStyle.Bold, 0, 0.55f, 1, 1);
            UIKit.Boton(fila, "-1", 0.03f, 0.04f, 0.33f, 0.55f, () => Ajustar(tipo, -1), 30, Colores.Peligro);
            ajuste = UIKit.Texto(fila, "0", 30, TextAnchor.MiddleCenter, Colores.Total, FontStyle.Bold, 0.33f, 0.04f, 0.67f, 0.55f);
            UIKit.Boton(fila, "+1", 0.67f, 0.04f, 0.97f, 0.55f, () => Ajustar(tipo, +1), 30, Colores.Valido);
        }

        void ConstruirVisor(Transform raiz)
        {
            visor = UIKit.Caja("Visor QR", raiz, 0, 0, 1, 1, new Color(0, 0, 0, 0.92f)).gameObject;
            // Zona donde va el QR; adentro, un cuadrado blanco que se ajusta para ser siempre cuadrado
            var zonaQR = vertical ? UIKit.Caja("Zona QR", visor.transform, 0.1f, 0.38f, 0.9f, 0.8f)
                                  : UIKit.Caja("Zona QR", visor.transform, 0.25f, 0.25f, 0.75f, 0.93f);
            var cuadro = UIKit.Caja("Blanco", zonaQR, 0, 0, 1, 1, Color.white);
            var fit = cuadro.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = 1;
            imagenQR = UIKit.Caja("QR", cuadro, 0.04f, 0.04f, 0.96f, 0.96f).gameObject.AddComponent<RawImage>();
            textoVisor = vertical
                ? UIKit.Texto(visor.transform, "", 32, TextAnchor.UpperCenter, Color.white, FontStyle.Normal, 0.05f, 0.18f, 0.95f, 0.37f)
                : UIKit.Texto(visor.transform, "", 30, TextAnchor.UpperCenter, Color.white, FontStyle.Normal, 0.2f, 0.11f, 0.8f, 0.24f);
            UIKit.Boton(visor.transform, "CERRAR", vertical ? 0.3f : 0.4f, 0.03f, vertical ? 0.7f : 0.6f, 0.1f, CerrarVisor, 30, Colores.BotonActivo);
            visor.SetActive(false);
        }

        // =====================================================================
        //  LISTA
        // =====================================================================

        void CambiarLista(QueLista nueva)
        {
            modo = nueva;
            pagina = 0;
            if (nueva != QueLista.Busqueda && campoBusqueda != null) campoBusqueda.text = "";
            CargarLista();
        }

        void Buscar()
        {
            if (campoBusqueda.text.Trim().Length == 0) { CambiarLista(QueLista.Invitados); return; }
            modo = QueLista.Busqueda;
            pagina = 0;
            CargarLista();
        }

        /// <summary>Vuelve a leer la lista de la base según la pestaña (o la búsqueda) actual.</summary>
        void CargarLista()
        {
            if (db == null) return;
            try
            {
                if (modo == QueLista.Invitados) lista = db.ListarInvitados();
                else if (modo == QueLista.Ingresos) lista = db.UltimosIngresos(100000, false);
                else lista = db.Buscar(campoBusqueda.text.Trim(), 300);
            }
            catch (Exception e) { lista = new List<Codigo>(); Error(e); }
            int paginas = Mathf.Max(1, (lista.Count + FILAS - 1) / FILAS);
            if (pagina >= paginas) pagina = paginas - 1;
            PintarLista();
        }

        void CambiarPagina(int cuanto)
        {
            pagina = Mathf.Max(0, pagina + cuanto);
            CargarLista(); // si se pasa del final, CargarLista la corrige
        }

        void PintarLista()
        {
            btnInvitados.GetComponent<Image>().color = modo == QueLista.Invitados ? Colores.BotonActivo : Colores.Boton;
            btnIngresos.GetComponent<Image>().color  = modo == QueLista.Ingresos ? Colores.BotonActivo : Colores.Boton;

            if (modo == QueLista.Invitados)
                tituloLista.text = lista.Count == 0
                    ? "No hay invitados personalizados. Importalos desde ADMIN o tocá + NUEVO INVITADO."
                    : lista.Count + " invitados (por apellido)";
            else if (modo == QueLista.Ingresos)
                tituloLista.text = lista.Count == 0 ? "Todavía no ingresó nadie." : lista.Count + " ingresos (el último primero)";
            else
                tituloLista.text = lista.Count == 0 ? "No se encontró nada para \"" + Textos.Seguro(campoBusqueda.text.Trim()) + "\""
                                                    : lista.Count + " resultados";

            int desde = pagina * FILAS;
            for (int i = 0; i < FILAS; i++)
            {
                int k = desde + i;
                bool hay = k < lista.Count;
                botonesFila[i].gameObject.SetActive(hay);
                if (!hay) continue;
                Codigo c = lista[k];
                string texto = "<b>" + (c.Tipo == TipoQR.Personalizado ? "<color=#60A5FA>" : "<color=#4ADE80>") + c.Etiqueta + "</color></b>  ";
                if (c.Invitado != null)
                {
                    // Apellido primero, como en una planilla
                    string nombre = c.Invitado.Apellido.Length > 0 ? c.Invitado.Apellido + ", " + c.Invitado.Nombre : c.Invitado.Nombre;
                    texto += Textos.Seguro(nombre);
                    if (c.Invitado.Empresa.Length > 0) texto += " <color=#8B95A5>· " + Textos.Seguro(c.Invitado.Empresa) + "</color>";
                }
                texto += c.Usado ? "  <color=#4ADE80>ENTRÓ " + HoraMinutos(c.FechaUso) + "</color>"
                                 : "  <color=#8B95A5>no entró</color>";
                textosFila[i].text = texto;
                bool elegido = seleccionado != null && seleccionado.Texto == c.Texto;
                botonesFila[i].GetComponent<Image>().color = elegido ? Colores.Destacado : Colores.Boton;
            }

            int paginas = Mathf.Max(1, (lista.Count + FILAS - 1) / FILAS);
            textoPagina.text = "Página " + (pagina + 1) + " de " + paginas;
            btnAnterior.interactable = pagina > 0;
            btnSiguiente.interactable = pagina < paginas - 1;
        }

        void TocarFila(int i)
        {
            int k = pagina * FILAS + i;
            if (k < lista.Count) Seleccionar(lista[k]);
        }

        // =====================================================================
        //  FICHA
        // =====================================================================

        void Seleccionar(Codigo c)
        {
            seleccionado = c;
            creandoNuevo = false;
            confirmandoEliminar = false;
            Mensaje("");
            PintarFicha(true);
            PintarLista();
        }

        void NuevoInvitado()
        {
            seleccionado = null;
            creandoNuevo = true;
            confirmandoEliminar = false;
            Mensaje("Completá los datos y tocá CREAR INVITADO.");
            PintarFicha(true);
            PintarLista();
        }

        /// <summary>Dibuja la ficha. "cargarCampos" = pisar los campos con los datos de la base.</summary>
        void PintarFicha(bool cargarCampos)
        {
            bool hay = seleccionado != null;
            bool esPersonalizado = hay && seleccionado.Tipo == TipoQR.Personalizado;
            bool editable = creandoNuevo || esPersonalizado;

            if (creandoNuevo)
                encabezado.text = "<b>NUEVO INVITADO</b>\n<size=18>Se le crea un QR personalizado nuevo</size>";
            else if (!hay)
                encabezado.text = "<color=#8B95A5>Elegí a alguien de la lista o mostrá su QR a la cámara</color>";
            else
            {
                string estado = seleccionado.Usado
                    ? "<color=#4ADE80>ENTRÓ " + InterfazAcceso.HoraLegible(seleccionado.FechaUso) + (seleccionado.Manual ? " (a mano)" : " (por QR)") + "</color>"
                    : "<color=#FACC15>TODAVÍA NO ENTRÓ</color>";
                encabezado.text = "<b>" + seleccionado.Etiqueta + "</b>  <size=18><color=#8B95A5>" + seleccionado.Texto + "</color></size>\n" + estado +
                                  (esPersonalizado ? "" : "\n<size=18><color=#8B95A5>Los QR genéricos no tienen datos de persona</color></size>");
            }

            if (cargarCampos)
            {
                Invitado i = (hay && seleccionado.Invitado != null) ? seleccionado.Invitado : new Invitado();
                string[] valores = { i.Nombre, i.Apellido, i.Dni, i.Empresa, i.Extra };
                for (int k = 0; k < campos.Length; k++) campos[k].text = valores[k];
            }
            foreach (var campo in campos) campo.interactable = editable;

            btnGuardar.interactable = editable;
            txtGuardar.text = creandoNuevo ? "CREAR INVITADO" : "GUARDAR CAMBIOS";

            btnIngreso.interactable = hay && !creandoNuevo;
            bool usado = hay && seleccionado.Usado;
            txtIngreso.text = usado ? "QUITAR INGRESO" : "MARCAR INGRESO";
            btnIngreso.GetComponent<Image>().color = usado ? Colores.YaUsado : Colores.Valido;

            btnVerQR.interactable = hay && !creandoNuevo;

            btnEliminar.interactable = esPersonalizado;
            txtEliminar.text = confirmandoEliminar ? "¿SEGURO? Tocá otra vez" : "ELIMINAR INVITADO";
        }

        Invitado LeerCampos()
        {
            return new Invitado
            {
                Nombre = campos[0].text.Trim(), Apellido = campos[1].text.Trim(), Dni = campos[2].text.Trim(),
                Empresa = campos[3].text.Trim(), Extra = campos[4].text.Trim()
            };
        }

        void GuardarDatos()
        {
            try
            {
                if (creandoNuevo)
                {
                    Codigo nuevo = db.CrearInvitadoManual(LeerCampos());
                    string ruta = GuardarPng(nuevo);
                    creandoNuevo = false;
                    Recargar(nuevo.Texto);
                    Mensaje("<color=#4ADE80>Creado " + nuevo.Etiqueta + ". QR guardado: " + Path.GetFileName(ruta) + "</color>");
                    VerQR(); // para sacarle foto o mostrárselo a la persona
                }
                else if (seleccionado != null)
                {
                    string archivoViejo = seleccionado.NombreArchivo;
                    db.EditarInvitado(seleccionado.Texto, LeerCampos());
                    Recargar(seleccionado.Texto);
                    // Si cambió el nombre, el PNG cambia de nombre (el QR adentro es el mismo)
                    if (seleccionado.NombreArchivo != archivoViejo)
                    {
                        string viejo = Path.Combine(carpetaPersonalizados, archivoViejo);
                        if (File.Exists(viejo)) { File.Delete(viejo); GuardarPng(seleccionado); }
                    }
                    Mensaje("<color=#4ADE80>Cambios guardados.</color>");
                }
                Avisar();
            }
            catch (Exception e) { Error(e); }
        }

        void CambiarIngreso()
        {
            if (seleccionado == null) return;
            try
            {
                bool marcar = !seleccionado.Usado;
                db.MarcarUsado(seleccionado.Texto, marcar);
                Recargar(seleccionado.Texto);
                Mensaje(marcar ? "<color=#4ADE80>Ingreso marcado a mano.</color>"
                               : "<color=#FACC15>Ingreso quitado: este QR se puede volver a usar.</color>");
                Avisar();
            }
            catch (Exception e) { Error(e); }
        }

        /// <summary>Pide dos toques. Borra al invitado y su QR (deja de servir).</summary>
        void TocarEliminar()
        {
            if (seleccionado == null || seleccionado.Tipo != TipoQR.Personalizado) return;
            if (!confirmandoEliminar)
            {
                confirmandoEliminar = true;
                Mensaje("<color=#F87171>Se borra a " + Textos.Seguro(seleccionado.Invitado.NombreCompleto) +
                        " y su QR deja de servir" + (seleccionado.Usado ? " (también se descuenta su ingreso)" : "") + ".</color>");
                PintarFicha(false);
                return;
            }
            try
            {
                string nombre = seleccionado.Invitado.NombreCompleto;
                string png = Path.Combine(carpetaPersonalizados, seleccionado.NombreArchivo);
                db.EliminarInvitado(seleccionado.Texto);
                if (File.Exists(png)) File.Delete(png);
                seleccionado = null;
                confirmandoEliminar = false;
                CargarLista();
                PintarFicha(true);
                Mensaje("<color=#FACC15>Eliminado: " + Textos.Seguro(nombre) + "</color>");
                Avisar();
            }
            catch (Exception e) { Error(e); }
        }

        /// <summary>Vuelve a leer el código de la base y actualiza ficha y lista.</summary>
        void Recargar(string codigo)
        {
            seleccionado = db.BuscarCodigo(codigo);
            confirmandoEliminar = false;
            CargarLista();
            // Si es nuevo, ir a la página donde quedó
            int k = lista.FindIndex(c => c.Texto == codigo);
            if (k >= 0) { pagina = k / FILAS; PintarLista(); }
            PintarFicha(true);
        }

        string GuardarPng(Codigo c)
        {
            Directory.CreateDirectory(carpetaPersonalizados);
            string ruta = Path.Combine(carpetaPersonalizados, c.NombreArchivo);
            QRImagen.GuardarPng(c.Texto, ruta, tamanioPng);
            return ruta;
        }

        // =====================================================================
        //  VISOR DE QR
        // =====================================================================

        void VerQR()
        {
            if (seleccionado == null) return;
            if (texturaQR != null) Destroy(texturaQR);
            texturaQR = QRImagen.CrearTextura(seleccionado.Texto, 512);
            imagenQR.texture = texturaQR;
            string quien = seleccionado.Invitado != null ? "<b>" + Textos.Seguro(seleccionado.Invitado.NombreCompleto) + "</b>\n" : "";
            textoVisor.text = quien + seleccionado.Etiqueta + "  ·  " + seleccionado.Texto;
            visor.SetActive(true);
        }

        public void CerrarVisor()
        {
            if (visor != null) visor.SetActive(false);
            if (texturaQR != null) { Destroy(texturaQR); texturaQR = null; }
        }

        // =====================================================================
        //  AJUSTES
        // =====================================================================

        void Ajustar(TipoQR tipo, int cantidad)
        {
            try
            {
                db.Ajustar(tipo, cantidad, "modo manual");
                Avisar();
            }
            catch (Exception e) { Error(e); }
        }

        void PintarAjustes()
        {
            if (db == null) return;
            Contadores c = db.LeerContadores();
            txtTotalGen.text = "GENERALES  <color=#8B95A5>total " + c.Genericos + "</color>";
            txtTotalPer.text = "PERSONALIZADOS  <color=#8B95A5>total " + c.Personalizados + "</color>";
            txtAjusteGen.text = ConSigno(c.AjusteGenericos);
            txtAjustePer.text = ConSigno(c.AjustePersonalizados);
        }

        // =====================================================================
        //  Ayudantes
        // =====================================================================

        void Avisar()
        {
            PintarAjustes();
            if (AlCambiarDatos != null) AlCambiarDatos();
        }

        void Mensaje(string texto) { if (mensaje != null) mensaje.text = texto; }

        void Error(Exception e)
        {
            Debug.LogException(e);
            Mensaje("<color=#F87171>" + Textos.Seguro(e.Message) + "</color>");
        }

        static string HoraMinutos(string fecha)
        {
            string h = InterfazAcceso.HoraCorta(fecha);
            return h.Length >= 5 ? h.Substring(0, 5) : h;
        }

        static string ConSigno(int n) { return n > 0 ? "+" + n : n.ToString(); }
    }
}

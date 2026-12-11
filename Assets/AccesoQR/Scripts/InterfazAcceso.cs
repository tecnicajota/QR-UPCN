using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace AccesoQR
{
    /// <summary>
    /// La pantalla principal. Se arma sola por código.
    ///
    /// Siempre muestra: contadores, cámara (grande, al centro), cartel del último resultado (abajo),
    /// estado y lista de ingresos.
    /// Tiene 2 disposiciones (ver "DISPOSICIONES"): horizontal y vertical. Si la tablet gira,
    /// se vuelve a armar con Reconstruir().
    ///
    /// Modo "resultado en pantalla completa" (ADMIN > Resultado): además, cada vez que se escanea
    /// un QR aparece un POPUP que tapa toda la pantalla con el resultado. Se cierra con la X de arriba
    /// y recién ahí se puede escanear el siguiente (ControlAcceso ignora los QR con el popup abierto).
    /// No se cierra solo: no hay timers.
    /// </summary>
    public class InterfazAcceso : MonoBehaviour
    {
        // ----------------------- ACCIONES (las conecta ControlAcceso) -----------------------
        public Action AlTocarAdmin;
        public Action<bool> AlCambiarLista; // true = solo personalizados

        // Para que EscanerCamara sepa dónde dibujar la vista previa
        public RectTransform MarcoCamara { get; private set; }
        public RawImage VistaCamara { get; private set; }

        public bool Vertical { get; private set; }
        public bool ModoPopup { get; private set; }
        public bool PopupAbierto { get { return popup != null && popup.activeSelf; } }

        // Cámara en pantalla completa (botón AMPLIAR del cuadro de la cámara)
        public RectTransform MarcoCamaraGrande { get; private set; }
        public RawImage VistaCamaraGrande { get; private set; }
        public bool CamaraGrandeAbierta { get { return camaraGrande != null && camaraGrande.activeSelf; } }
        GameObject camaraGrande;
        Image barraGrande;
        Text textoBarraGrande;

        // ----------------------- DISPOSICIONES -----------------------
        class Disposicion
        {
            public Zona titulo, admin, cont1, cont2, cont3, resultado, camara, estado, lista;
            public int tamEstado, tamDetalle, tamNumero;
            // Popup de pantalla completa
            public Zona popCerrar, popTotal;
            public int popEstado, popDetalle;
        }

        static Disposicion Elegir(bool vertical)
        {
            if (vertical) return new Disposicion
            {
                titulo = new Zona(0.02f, 0.955f, 0.75f, 0.995f),
                admin = new Zona(0.80f, 0.958f, 0.98f, 0.99f),
                cont1 = new Zona(0.02f, 0.865f, 0.32f, 0.948f),
                cont2 = new Zona(0.35f, 0.865f, 0.65f, 0.948f),
                cont3 = new Zona(0.68f, 0.865f, 0.98f, 0.948f),
                camara = new Zona(0.02f, 0.505f, 0.98f, 0.855f),      // la cámara, grande
                resultado = new Zona(0.02f, 0.305f, 0.6f, 0.495f),    // el cartel, abajo de la cámara
                estado = new Zona(0.61f, 0.305f, 0.98f, 0.495f),
                lista = new Zona(0.02f, 0.01f, 0.98f, 0.295f),
                tamEstado = 60, tamDetalle = 24, tamNumero = 58,
                popCerrar = new Zona(0.82f, 0.935f, 0.98f, 0.99f),
                popTotal = new Zona(0.02f, 0.94f, 0.7f, 0.99f),
                popEstado = 170, popDetalle = 56
            };
            return new Disposicion // horizontal
            {
                titulo = new Zona(0.02f, 0.93f, 0.6f, 0.99f),
                admin = new Zona(0.90f, 0.935f, 0.98f, 0.985f),
                cont1 = new Zona(0.02f, 0.78f, 0.32f, 0.92f),
                cont2 = new Zona(0.34f, 0.78f, 0.64f, 0.92f),
                cont3 = new Zona(0.66f, 0.78f, 0.98f, 0.92f),
                camara = new Zona(0.02f, 0.25f, 0.62f, 0.76f),        // la cámara, grande
                resultado = new Zona(0.02f, 0.02f, 0.43f, 0.23f),     // el cartel, abajo de la cámara
                estado = new Zona(0.44f, 0.02f, 0.62f, 0.23f),
                lista = new Zona(0.64f, 0.02f, 0.98f, 0.76f),
                tamEstado = 64, tamDetalle = 24, tamNumero = 72,
                popCerrar = new Zona(0.905f, 0.89f, 0.985f, 0.985f),
                popTotal = new Zona(0.015f, 0.92f, 0.5f, 0.99f),
                popEstado = 230, popDetalle = 64
            };
        }

        // ----------------------- Piezas de la pantalla -----------------------
        Canvas canvas;
        Disposicion d;
        Image panelResultado, flash;
        Text textoEstado, textoDetalle;
        Text numGenericos, numPersonalizados, numTotal;
        Text textoCamara, textoRechazados, textoLista;
        Button btnTodos, btnPersonalizados;
        Coroutine animacion;

        // Popup
        GameObject popup;
        Image fondoPopup;
        Text popEstado, popDetalle, popTotal;

        // Lo último que se mostró (para volver a mostrarlo si se reconstruye la pantalla)
        ResultadoEscaneo ultimoResultado;
        string errorTitulo, errorDetalle;
        Contadores ultimosContadores;
        List<Codigo> ultimaLista;
        bool ultimaListaSoloPers;
        string ultimaCamara = "";

        // =====================================================================
        //  CONSTRUCCIÓN
        // =====================================================================

        public void Reconstruir(bool vertical, bool modoPopup)
        {
            bool popupEstabaAbierto = PopupAbierto && modoPopup;
            bool camaraGrandeEstabaAbierta = CamaraGrandeAbierta;
            Vertical = vertical;
            ModoPopup = modoPopup;
            if (animacion != null) { StopCoroutine(animacion); animacion = null; }
            if (canvas != null) Destroy(canvas.gameObject);

            d = Elegir(vertical);
            canvas = UIKit.CrearCanvas("Pantalla principal", transform, 0, vertical);
            Transform raiz = canvas.transform;

            UIKit.Caja("Fondo", raiz, 0, 0, 1, 1, Colores.Fondo);

            // ---- Título y botón ADMIN ----
            UIKit.Texto(UIKit.Caja("Título", raiz, d.titulo), "CONTROL DE ACCESO", 34, TextAnchor.MiddleLeft, Colores.TextoSuave, FontStyle.Bold);
            UIKit.Boton(UIKit.Caja("Zona admin", raiz, d.admin), "ADMIN", 0, 0, 1, 1,
                        () => { if (AlTocarAdmin != null) AlTocarAdmin(); }, 24, Colores.Panel);

            // ---- Contadores ----
            numGenericos      = Contador(raiz, "GENERALES", d.cont1, Colores.Generico);
            numPersonalizados = Contador(raiz, "PERSONALIZADOS", d.cont2, Colores.Personal);
            numTotal          = Contador(raiz, "TOTAL INGRESOS", d.cont3, Colores.Total);

            // ---- Resultado (cartel, abajo de la cámara) ----
            panelResultado = UIKit.Caja("Resultado", raiz, d.resultado, Colores.Espera).GetComponent<Image>();
            textoEstado  = UIKit.Texto(panelResultado.transform, "", d.tamEstado, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold, 0, 0.6f, 1, 1);
            textoDetalle = UIKit.Texto(panelResultado.transform, "", d.tamDetalle, TextAnchor.UpperCenter, Color.white, FontStyle.Normal, 0.02f, 0, 0.98f, 0.62f);

            // ---- Cámara ----
            RawImage vista;
            MarcoCamara = UIKit.MarcoCamara(raiz, d.camara, Color.black, out vista);
            VistaCamara = vista;
            // Botón para verla en pantalla completa (va adentro del cuadro, abajo a la derecha)
            UIKit.Boton(MarcoCamara, "AMPLIAR", vertical ? 0.74f : 0.8f, 0.03f, 0.98f, vertical ? 0.14f : 0.13f,
                        AbrirCamaraGrande, 22, new Color(0, 0, 0, 0.6f));

            // ---- Estado de lectores ----
            var estado = UIKit.Caja("Estado", raiz, d.estado, Colores.Panel);
            textoCamara = UIKit.Texto(estado, "", 20, TextAnchor.UpperLeft, Colores.TextoSuave, FontStyle.Normal, 0, 0.6f, 1, 1);
            UIKit.Texto(estado, "Lector USB: listo", 20, TextAnchor.MiddleLeft, Colores.TextoSuave, FontStyle.Normal, 0, 0.4f, 1, 0.6f);
            textoRechazados = UIKit.Texto(estado, "", 20, TextAnchor.LowerLeft, Colores.TextoSuave, FontStyle.Normal, 0, 0, 1, 0.42f);

            // ---- Lista de ingresos ----
            var lista = UIKit.Caja("Lista", raiz, d.lista, Colores.Panel);
            float yTab = vertical ? 0.84f : 0.9f;
            btnTodos = UIKit.Boton(lista, "TODOS", 0.03f, yTab, 0.49f, 0.98f, () => { if (AlCambiarLista != null) AlCambiarLista(false); }, 26);
            btnPersonalizados = UIKit.Boton(lista, "PERSONALIZADOS", 0.51f, yTab, 0.97f, 0.98f, () => { if (AlCambiarLista != null) AlCambiarLista(true); }, 26);
            textoLista = UIKit.Texto(lista, "", 26, TextAnchor.UpperLeft, Color.white, FontStyle.Normal, 0.02f, 0.01f, 0.98f, yTab - 0.02f);

            // ---- Popup de pantalla completa (arriba de todo, oculto hasta que se escanea) ----
            ConstruirCamaraGrande(raiz);
            ConstruirPopup(raiz);

            // ---- Destello de color (arriba de todo, no bloquea toques) ----
            flash = UIKit.Caja("Destello", raiz, 0, 0, 1, 1, Color.clear).GetComponent<Image>();
            flash.raycastTarget = false;

            // ---- Volver a mostrar lo que había ----
            if (errorTitulo != null) MostrarError(errorTitulo, errorDetalle);
            else if (ultimoResultado != null) PintarResultado(ultimoResultado, false, popupEstabaAbierto);
            else MostrarEspera();
            if (ultimosContadores != null) MostrarContadores(ultimosContadores);
            if (ultimaLista != null) MostrarLista(ultimaLista, ultimaListaSoloPers);
            MostrarEstadoCamara(ultimaCamara);
            if (camaraGrandeEstabaAbierta) AbrirCamaraGrande();
        }

        void ConstruirPopup(Transform raiz)
        {
            // El fondo del popup es el que se pinta de verde / naranja / rojo.
            // Al tener una Image, también bloquea los toques a lo que hay atrás.
            fondoPopup = UIKit.Caja("Popup resultado", raiz, 0, 0, 1, 1, Colores.Espera).GetComponent<Image>();
            popup = fondoPopup.gameObject;
            Transform p = popup.transform;

            popEstado  = UIKit.Texto(p, "", d.popEstado, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold, 0, 0.45f, 1, 0.9f);
            popDetalle = UIKit.Texto(p, "", d.popDetalle, TextAnchor.UpperCenter, Color.white, FontStyle.Normal, 0.03f, 0.08f, 0.97f, 0.47f);
            popTotal   = UIKit.Texto(UIKit.Caja("Total", p, d.popTotal), "", 34, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.75f), FontStyle.Bold);

            UIKit.Texto(p, "Tocá la X para escanear el próximo", 30, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.6f),
                        FontStyle.Normal, 0, 0.01f, 1, 0.07f);

            // La X para cerrar
            Text x;
            UIKit.Boton(UIKit.Caja("Zona X", p, d.popCerrar), "X", 0, 0, 1, 1, CerrarPopup, out x, 64, new Color(0, 0, 0, 0.3f));
            x.color = Color.white;

            popup.SetActive(false);
        }

        Text Contador(Transform raiz, string titulo, Zona z, Color color)
        {
            var caja = UIKit.Caja("Contador " + titulo, raiz, z, Colores.Panel);
            UIKit.Texto(caja, titulo, Vertical ? 24 : 26, TextAnchor.MiddleCenter, Colores.TextoSuave, FontStyle.Bold, 0, 0.66f, 1, 1);
            return UIKit.Texto(caja, "0", d.tamNumero, TextAnchor.MiddleCenter, color, FontStyle.Bold, 0, 0, 1, 0.72f);
        }

        // =====================================================================
        //  POPUP
        // =====================================================================

        // =====================================================================
        //  CÁMARA EN PANTALLA COMPLETA
        // =====================================================================

        void ConstruirCamaraGrande(Transform raiz)
        {
            // Fondo negro que tapa todo (y bloquea los toques a lo de atrás)
            camaraGrande = UIKit.Caja("Cámara grande", raiz, 0, 0, 1, 1, Color.black).gameObject;
            Transform p = camaraGrande.transform;

            RawImage vista;
            MarcoCamaraGrande = UIKit.MarcoCamara(p, new Zona(0, 0.13f, 1, 1), Color.black, out vista);
            VistaCamaraGrande = vista;

            // Barra de abajo con el último resultado (se pinta de verde / naranja / rojo)
            barraGrande = UIKit.Caja("Barra resultado", p, 0, 0, 1, 0.13f, Colores.Espera).GetComponent<Image>();
            textoBarraGrande = UIKit.Texto(barraGrande.transform, "", Vertical ? 46 : 44, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold);

            UIKit.Texto(p, "Pellizcá con dos dedos para hacer zoom", 24, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.6f),
                        FontStyle.Normal, 0.02f, 0.93f, 0.7f, 0.99f);
            Text x;
            UIKit.Boton(p, "X", Vertical ? 0.84f : 0.92f, Vertical ? 0.94f : 0.9f, 0.99f, 0.99f, CerrarCamaraGrande, out x, 56, new Color(0, 0, 0, 0.6f));

            camaraGrande.SetActive(false);
        }

        public void AbrirCamaraGrande()
        {
            PintarBarraGrande();
            camaraGrande.SetActive(true);
        }

        public void CerrarCamaraGrande()
        {
            if (camaraGrande != null) camaraGrande.SetActive(false);
        }

        /// <summary>Una línea con el último resultado, para la barra de la cámara grande.</summary>
        void PintarBarraGrande()
        {
            if (barraGrande == null) return;
            ResultadoEscaneo r = ultimoResultado;
            if (r == null)
            {
                barraGrande.color = Colores.Espera;
                textoBarraGrande.text = "<color=#8B95A5>ESPERANDO QR</color>";
                return;
            }
            string estado; Color color;
            TextosResultado(r, 1, out estado, out color);
            barraGrande.color = color;
            string quien = "";
            if (r.Codigo != null)
                quien = r.Codigo.Invitado != null ? Textos.Seguro(r.Codigo.Invitado.NombreCompleto) : "Entrada general #" + r.Codigo.Numero.ToString("0000");
            if (r.Estado == Estado.YaUsado) quien += "  ·  ingresó " + HoraLegible(r.Codigo.FechaUso);
            textoBarraGrande.text = estado + (quien.Length > 0 ? "<size=" + (Vertical ? 32 : 32) + ">   " + quien + "</size>" : "");
        }

        // =====================================================================
        //  POPUP
        // =====================================================================

        public void CerrarPopup()
        {
            if (popup != null) popup.SetActive(false);
        }

        // =====================================================================
        //  MOSTRAR COSAS
        // =====================================================================

        public void MostrarEspera()
        {
            ultimoResultado = null;
            errorTitulo = null;
            panelResultado.color = Colores.Espera;
            textoEstado.text = "ESPERANDO QR";
            textoEstado.color = Colores.TextoSuave;
            textoDetalle.text = "Mostrá el QR a la cámara";
            textoDetalle.color = Colores.TextoSuave;
            PintarBarraGrande();
            CerrarPopup();
        }

        public void MostrarResultado(ResultadoEscaneo r)
        {
            ultimoResultado = r;
            errorTitulo = null;
            PintarResultado(r, true, ModoPopup);
        }

        /// <summary>Pinta el resultado en el cartel y, si corresponde, en el popup.</summary>
        void PintarResultado(ResultadoEscaneo r, bool conEfecto, bool enPopup)
        {
            Color color;
            string estado;
            float escala = d.tamDetalle / 44f;
            string detalle = TextosResultado(r, escala, out estado, out color);

            panelResultado.color = color;
            textoEstado.text = estado;
            textoEstado.color = Color.white;
            textoDetalle.text = detalle;
            textoDetalle.color = Color.white;
            PintarBarraGrande();

            if (enPopup)
            {
                fondoPopup.color = color;
                popEstado.text = estado;
                popDetalle.text = TextosResultado(r, d.popDetalle / 44f, out estado, out color); // más grande
                popup.SetActive(true);
            }

            if (conEfecto)
            {
                if (animacion != null) StopCoroutine(animacion);
                bool error = r.Estado != Estado.Valido;
                // En el panel: destello del color del resultado. Sobre el popup (que ya es de color): destello blanco.
                animacion = enPopup ? StartCoroutine(Efecto(new Color(1, 1, 1, 0.35f), error, popEstado.rectTransform, popDetalle.rectTransform))
                                    : StartCoroutine(Efecto(new Color(color.r, color.g, color.b, 0.55f), error, textoEstado.rectTransform, panelResultado.rectTransform));
            }
        }

        /// <summary>Arma los textos según el resultado. "escala" agranda todo en proporción (para el popup).</summary>
        static string TextosResultado(ResultadoEscaneo r, float escala, out string estado, out Color color)
        {
            Codigo c = r.Codigo;
            switch (r.Estado)
            {
                case Estado.Valido:
                    color = Colores.Valido;
                    estado = "VÁLIDO";
                    return c.Tipo == TipoQR.Personalizado
                        ? DatosPersona(c, escala) + "\n" + Tam("Invitación personalizada #" + c.Numero.ToString("0000"), 32, escala)
                        : "\nEntrada general #" + c.Numero.ToString("0000");

                case Estado.YaUsado:
                    color = Colores.YaUsado;
                    estado = "YA USADO";
                    string cuando = "Este QR ya ingresó " + HoraLegible(c.FechaUso);
                    return c.Tipo == TipoQR.Personalizado
                        ? DatosPersona(c, escala) + "\n" + Tam(cuando, 34, escala)
                        : "\n" + cuando + "\n" + Tam("Entrada general #" + c.Numero.ToString("0000"), 32, escala);

                default:
                    color = Colores.Invalido;
                    estado = "NO VÁLIDO";
                    string leido = r.Leido.Length > 24 ? r.Leido.Substring(0, 24) + "..." : r.Leido;
                    return "\nEste código no está registrado\n" + Tam(leido.Length > 0 ? leido : "(vacío)", 30, escala);
            }
        }

        public void MostrarError(string titulo, string detalle)
        {
            errorTitulo = titulo ?? "";
            errorDetalle = detalle ?? "";
            float escala = d.tamDetalle / 44f;
            panelResultado.color = Colores.Invalido;
            textoEstado.text = "ERROR";
            textoEstado.color = Color.white;
            textoDetalle.color = Color.white;
            textoDetalle.text = Tam(Textos.Seguro(errorTitulo), 40, escala) + "\n" + Tam(Textos.Seguro(errorDetalle), 26, escala);
            CerrarPopup();
        }

        public void MostrarContadores(Contadores c)
        {
            ultimosContadores = c;
            string gris = "<color=#8B95A5>";
            int chico = Vertical ? 30 : 40;
            numGenericos.text = c.Genericos + "<size=" + chico + ">" + gris + " / " + c.GenericosCreados + "</color></size>";
            numPersonalizados.text = c.Personalizados + "<size=" + chico + ">" + gris + " / " + c.PersonalizadosCreados + "</color></size>";
            numTotal.text = c.TotalIngresos.ToString();
            popTotal.text = "INGRESOS: " + c.TotalIngresos;

            string texto = "Rechazados: " + c.Rechazados;
            if (c.AjusteGenericos != 0 || c.AjustePersonalizados != 0)
                texto += "\nAjustes: gen " + ConSigno(c.AjusteGenericos) + ", pers " + ConSigno(c.AjustePersonalizados);
            textoRechazados.text = texto;
        }

        public void MostrarLista(List<Codigo> ingresos, bool soloPersonalizados)
        {
            ultimaLista = ingresos;
            ultimaListaSoloPers = soloPersonalizados;

            btnTodos.GetComponent<Image>().color          = soloPersonalizados ? Colores.Boton : Colores.BotonActivo;
            btnPersonalizados.GetComponent<Image>().color = soloPersonalizados ? Colores.BotonActivo : Colores.Boton;

            if (ingresos.Count == 0)
            {
                textoLista.text = "<color=#8B95A5>Todavía no ingresó nadie" + (soloPersonalizados ? " con QR personalizado" : "") + ".</color>";
                return;
            }

            var sb = new StringBuilder();
            foreach (var c in ingresos)
            {
                sb.Append("<color=#8B95A5>").Append(HoraCorta(c.FechaUso)).Append("</color>  ");
                if (c.Tipo == TipoQR.Personalizado)
                {
                    sb.Append("<color=#60A5FA>PER</color> ").Append(Textos.Seguro(c.Invitado.NombreCompleto));
                    if (c.Invitado.Empresa.Length > 0)
                        sb.Append(" <color=#8B95A5>· ").Append(Textos.Seguro(c.Invitado.Empresa)).Append("</color>");
                }
                else
                {
                    sb.Append("<color=#4ADE80>GEN</color> #").Append(c.Numero.ToString("0000"));
                }
                if (c.Manual) sb.Append(" <color=#FACC15>(manual)</color>");
                sb.Append('\n');
            }
            textoLista.text = sb.ToString();
        }

        public void MostrarEstadoCamara(string descripcion)
        {
            ultimaCamara = descripcion ?? "";
            if (textoCamara != null) textoCamara.text = ultimaCamara;
        }

        // =====================================================================
        //  EFECTO VISUAL
        // =====================================================================

        /// <summary>
        /// Destello de color en toda la pantalla + el cartel "late". Si es un error, además tiembla.
        /// Dura menos de un segundo; después el resultado QUEDA fijo hasta el próximo QR.
        /// </summary>
        IEnumerator Efecto(Color destello, bool temblar, RectTransform cartel, RectTransform queTiembla)
        {
            const float duracion = 0.6f;
            float t = 0;

            while (t < duracion)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / duracion);

                flash.color = new Color(destello.r, destello.g, destello.b, destello.a * (1 - k));            // destello que se apaga
                float latido = 1f - Mathf.Clamp01(t / 0.3f);
                cartel.localScale = Vector3.one * (1f + 0.25f * latido * latido);                            // agrandado que vuelve
                if (temblar) queTiembla.anchoredPosition = new Vector2(Mathf.Sin(t * 60f) * 20f * (1 - k), 0); // temblor

                yield return null;
            }

            flash.color = Color.clear;
            cartel.localScale = Vector3.one;
            queTiembla.anchoredPosition = Vector2.zero;
            animacion = null;
        }

        // =====================================================================
        //  TEXTOS
        // =====================================================================

        /// <summary>Tamaño de letra relativo: en el popup todo se agranda en proporción.</summary>
        static string Tam(string texto, int tamanioBase, float escala)
        {
            return "<size=" + Mathf.RoundToInt(tamanioBase * escala) + ">" + texto + "</size>";
        }

        static string DatosPersona(Codigo c, float escala)
        {
            var i = c.Invitado;
            var sb = new StringBuilder();
            sb.Append(Tam("<b>" + Textos.Seguro(i.NombreCompleto) + "</b>", 64, escala));
            string linea = "";
            if (i.Empresa.Length > 0) linea += Textos.Seguro(i.Empresa);
            if (i.Dni.Length > 0) linea += (linea.Length > 0 ? "  ·  " : "") + "DNI " + Textos.Seguro(i.Dni);
            if (linea.Length > 0) sb.Append("\n").Append(linea);
            if (i.Extra.Length > 0) sb.Append("\n").Append(Tam(Textos.Seguro(i.Extra), 32, escala));
            return sb.ToString();
        }

        static string ConSigno(int n) { return n > 0 ? "+" + n : n.ToString(); }

        /// <summary>"2026-12-20 21:15:03.120" -> "21:15:03"</summary>
        public static string HoraCorta(string fecha)
        {
            return (fecha != null && fecha.Length >= 19) ? fecha.Substring(11, 8) : (fecha ?? "");
        }

        /// <summary>"a las 21:15:03" si fue hoy, o "el 19/12 a las 21:15" si fue otro día.</summary>
        public static string HoraLegible(string fecha)
        {
            if (fecha == null || fecha.Length < 19) return "";
            string hoy = DateTime.Now.ToString("yyyy-MM-dd");
            if (fecha.StartsWith(hoy)) return "a las " + fecha.Substring(11, 8);
            return "el " + fecha.Substring(8, 2) + "/" + fecha.Substring(5, 2) + " a las " + fecha.Substring(11, 5);
        }
    }
}

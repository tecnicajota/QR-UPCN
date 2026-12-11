using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AccesoQR
{
    /// <summary>
    /// Una zona de la pantalla en fracciones: (0,0) abajo a la izquierda, (1,1) arriba a la derecha.
    /// Ej: new Zona(0.02f, 0.25f, 0.62f, 0.76f) = del 2% al 62% del ancho, del 25% al 76% del alto.
    /// </summary>
    public struct Zona
    {
        public float x0, y0, x1, y1;
        public bool visible;
        public Zona(float x0, float y0, float x1, float y1) { this.x0 = x0; this.y0 = y0; this.x1 = x1; this.y1 = y1; visible = true; }
        public static readonly Zona Nada = new Zona(); // visible = false: no se dibuja
    }

    /// <summary>Todos los colores de la app, en un solo lugar. Cambialos acá.</summary>
    public static class Colores
    {
        public static readonly Color Fondo      = Hex("0E1116");
        public static readonly Color Panel      = Hex("1A1F27");
        public static readonly Color Boton      = Hex("2A313C");
        public static readonly Color BotonActivo = Hex("3B4554");
        public static readonly Color Campo      = Hex("0E1116");
        public static readonly Color TextoSuave = Hex("8B95A5");
        public static readonly Color Espera     = Hex("232934");
        public static readonly Color Valido     = Hex("16A34A"); // verde
        public static readonly Color YaUsado    = Hex("D97706"); // naranja
        public static readonly Color Invalido   = Hex("DC2626"); // rojo
        public static readonly Color Generico   = Hex("4ADE80");
        public static readonly Color Personal   = Hex("60A5FA"); // celeste
        public static readonly Color Total      = Hex("FACC15"); // amarillo
        public static readonly Color Peligro    = Hex("7F1D1D"); // botones que borran
        public static readonly Color Destacado  = Hex("1E40AF"); // botones importantes

        /// <summary>"16A34A" -> Color. (Hecho a mano, sin APIs de Unity, así se puede usar acá arriba.)</summary>
        public static Color Hex(string hex)
        {
            int v = Convert.ToInt32(hex, 16);
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
        }
    }

    /// <summary>
    /// Herramientas para armar la interfaz por código. Las usan todas las pantallas
    /// (principal, admin, manual, teclado numérico).
    /// </summary>
    public static class UIKit
    {
        static Font fuente;
        public static Font Fuente
        {
            get
            {
                if (fuente != null) return fuente;
                // Unity 2022.2+ trae "LegacyRuntime.ttf"; las versiones anteriores, "Arial.ttf".
                foreach (string nombre in new[] { "LegacyRuntime.ttf", "Arial.ttf" })
                {
                    try { fuente = Resources.GetBuiltinResource<Font>(nombre); } catch (Exception) { }
                    if (fuente != null) break;
                }
                return fuente;
            }
        }

        /// <summary>
        /// Crea un Canvas que se escala solo. "orden" decide qué va arriba de qué
        /// (pantalla principal 0, paneles 20, teclado numérico 40).
        /// </summary>
        public static Canvas CrearCanvas(string nombre, Transform padre, int orden, bool vertical)
        {
            AsegurarEventSystem();
            var go = new GameObject(nombre, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(padre, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = orden;
            var escalador = go.GetComponent<CanvasScaler>();
            escalador.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            escalador.referenceResolution = vertical ? new Vector2(1080, 1920) : new Vector2(1920, 1080);
            escalador.matchWidthOrHeight = 0.5f;
            return canvas;
        }

        /// <summary>Rectángulo ubicado por fracciones del padre. Si le pasás color, le pone fondo.</summary>
        public static RectTransform Caja(string nombre, Transform padre, float x0, float y0, float x1, float y1, Color? color = null)
        {
            var go = new GameObject(nombre, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(padre, false);
            rt.anchorMin = new Vector2(x0, y0);
            rt.anchorMax = new Vector2(x1, y1);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            if (color.HasValue) go.AddComponent<Image>().color = color.Value;
            return rt;
        }

        public static RectTransform Caja(string nombre, Transform padre, Zona z, Color? color = null)
        {
            return Caja(nombre, padre, z.x0, z.y0, z.x1, z.y1, color);
        }

        public static Text Texto(Transform padre, string contenido, int tamanio, TextAnchor alineacion, Color color,
                                 FontStyle estilo = FontStyle.Normal, float x0 = 0, float y0 = 0, float x1 = 1, float y1 = 1)
        {
            var rt = Caja("Texto", padre, x0, y0, x1, y1);
            rt.offsetMin = new Vector2(14, 6);   // margen interno
            rt.offsetMax = new Vector2(-14, -6);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Fuente;
            t.text = contenido;
            t.fontSize = tamanio;
            t.alignment = alineacion;
            t.color = color;
            t.fontStyle = estilo;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }

        public static Button Boton(Transform padre, string etiqueta, float x0, float y0, float x1, float y1,
                                   Action alTocar, out Text texto, int tamanio = 30, Color? color = null)
        {
            var rt = Caja("Botón " + etiqueta, padre, x0, y0, x1, y1, color ?? Colores.Boton);
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = rt.GetComponent<Image>();
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            texto = Texto(rt, etiqueta, tamanio, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold);
            b.onClick.AddListener(() =>
            {
                // IMPORTANTE: soltamos el foco del botón. Si no, el Enter que manda
                // la pistola lectora al final de cada QR "apretaría" este botón otra vez.
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                if (alTocar != null) alTocar();
            });
            return b;
        }

        public static Button Boton(Transform padre, string etiqueta, float x0, float y0, float x1, float y1,
                                   Action alTocar, int tamanio = 30, Color? color = null)
        {
            Text t;
            return Boton(padre, etiqueta, x0, y0, x1, y1, alTocar, out t, tamanio, color);
        }

        /// <summary>Campo de texto (en la tablet abre el teclado de Android solo).</summary>
        public static InputField Campo(Transform padre, string pista, int tamanio, float x0, float y0, float x1, float y1)
        {
            var rt = Caja("Campo " + pista, padre, x0, y0, x1, y1, Colores.Campo);
            var campo = rt.gameObject.AddComponent<InputField>();
            campo.targetGraphic = rt.GetComponent<Image>();
            campo.navigation = new Navigation { mode = Navigation.Mode.None };

            Text texto = Texto(rt, "", tamanio, TextAnchor.MiddleLeft, Color.white);
            texto.supportRichText = false; // lo que escribe la persona se muestra tal cual
            Text placeholder = Texto(rt, pista, tamanio, TextAnchor.MiddleLeft, Colores.TextoSuave, FontStyle.Italic);

            campo.textComponent = texto;
            campo.placeholder = placeholder;
            campo.lineType = InputField.LineType.SingleLine;
            campo.characterLimit = 120;
            return campo;
        }

        /// <summary>
        /// Recuadro con la vista de la cámara adentro (EscanerCamara la acomoda: rotación, tamaño, espejo).
        /// </summary>
        public static RectTransform MarcoCamara(Transform padre, Zona z, Color fondo, out RawImage vista)
        {
            var marco = Caja("Cámara", padre, z, fondo);
            marco.gameObject.AddComponent<RectMask2D>(); // recorta lo que se salga del cuadro (para el zoom)
            // "Espejo" es un contenedor que EscanerCamara da vuelta para la cámara frontal (efecto selfie)
            var espejo = Caja("Espejo", marco, 0, 0, 1, 1);
            var goVista = new GameObject("Vista", typeof(RectTransform));
            var rtVista = goVista.GetComponent<RectTransform>();
            rtVista.SetParent(espejo, false);
            rtVista.anchorMin = rtVista.anchorMax = new Vector2(0.5f, 0.5f); // centrada; el tamaño lo pone EscanerCamara
            vista = goVista.AddComponent<RawImage>();
            vista.raycastTarget = false;
            vista.enabled = false;
            return marco;
        }

        /// <summary>¿Hay un campo de texto con el cursor adentro? (así la pistola no "escanea" lo que se tipea)</summary>
        public static bool HayCampoDeTextoActivo()
        {
            var es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            var campo = es.currentSelectedGameObject.GetComponent<InputField>();
            return campo != null && campo.isFocused;
        }

        public static void AsegurarEventSystem()
        {
            if (EventSystem.current != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        /// <summary>Botón "atrás" de Android (o Escape en la PC).</summary>
        public static bool AtrasPresionado()
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var k = UnityEngine.InputSystem.Keyboard.current;
            return k != null && k.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }

    /// <summary>
    /// Ajustes que se guardan en el equipo (PlayerPrefs) y sobreviven a cerrar la app.
    /// Se cambian desde el panel ADMIN.
    /// </summary>
    public static class Configuracion
    {
        public static int CantidadGenericos
        {
            get { return PlayerPrefs.GetInt("AQR_cantidad", 1500); }
            set { PlayerPrefs.SetInt("AQR_cantidad", value); PlayerPrefs.Save(); }
        }

        /// <summary>true = el resultado ocupa toda la pantalla.</summary>
        public static bool PantallaCompleta
        {
            get { return PlayerPrefs.GetInt("AQR_completa", 0) == 1; }
            set { PlayerPrefs.SetInt("AQR_completa", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static bool Sonido
        {
            get { return PlayerPrefs.GetInt("AQR_sonido", 1) == 1; }
            set { PlayerPrefs.SetInt("AQR_sonido", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>PIN para abrir ADMIN. Vacío = sin PIN. De fábrica: 1234.</summary>
        public static string Pin
        {
            get { return PlayerPrefs.GetString("AQR_pin", "1234"); }
            set { PlayerPrefs.SetString("AQR_pin", value ?? ""); PlayerPrefs.Save(); }
        }

        /// <summary>Zoom de la vista de la cámara (1 = se ve la imagen entera). Se cambia pellizcando.</summary>
        public static float ZoomCamara
        {
            get { return PlayerPrefs.GetFloat("AQR_zoom", 1f); }
            set { PlayerPrefs.SetFloat("AQR_zoom", value); PlayerPrefs.Save(); }
        }

        /// <summary>-2 = automática (frontal si hay), -1 = apagada, 0, 1, 2... = esa cámara.</summary>
        public static int Camara
        {
            get { return PlayerPrefs.GetInt("AQR_camara", -2); }
            set { PlayerPrefs.SetInt("AQR_camara", value); PlayerPrefs.Save(); }
        }
    }
}

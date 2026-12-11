using System;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace AccesoQR
{
    /// <summary>
    /// Lector de QR con la cámara (de la tablet o una webcam).
    ///
    /// Cada "intervalo" segundos copia una foto de la cámara y la manda a
    /// decodificar en un HILO APARTE (así la pantalla no se traba mientras ZXing
    /// busca el QR). Cuando encuentra uno, avisa por el evento CodigoLeido.
    ///
    /// En Android: pide el permiso de cámara, y por defecto usa la cámara FRONTAL
    /// (la tablet mira a la gente, que ve el resultado mientras muestra su QR).
    ///
    /// Va a leer el mismo QR muchas veces por segundo mientras esté frente a la
    /// cámara: ControlAcceso se encarga de ignorar las repeticiones.
    /// </summary>
    public class EscanerCamara : MonoBehaviour
    {
        public event Action<string> CodigoLeido;

        [Tooltip("Cada cuántos segundos se analiza una foto de la cámara.")]
        public float intervalo = 0.15f;

        [Tooltip("Resolución que se le pide a la cámara (si no la tiene, usa la más parecida).")]
        public int anchoPedido = 1280, altoPedido = 720;

        // Dónde se dibuja la cámara (puede haber varias vistas: la normal y la del popup).
        // ControlAcceso las vuelve a cargar cada vez que se arma la pantalla.
        readonly System.Collections.Generic.List<RectTransform> marcos = new System.Collections.Generic.List<RectTransform>();
        readonly System.Collections.Generic.List<RawImage> vistas = new System.Collections.Generic.List<RawImage>();

        public void LimpiarVistas() { marcos.Clear(); vistas.Clear(); }

        // ---- Zoom ----
        // 1 = la imagen entera entra en el cuadro (puede quedar con bandas negras).
        // Más de 1 = la imagen se agranda y el cuadro recorta lo que sobra (RectMask2D).
        // Se cambia pellizcando con dos dedos sobre cualquier vista de la cámara
        // (en el Editor, con la ruedita del mouse). Es solo visual: el QR se sigue
        // leyendo de la imagen completa de la cámara.
        [Tooltip("Zoom máximo al pellizcar.")]
        public float zoomMaximo = 5f;
        public float Zoom { get; private set; }
        float distanciaAnterior;
        public void AgregarVista(RectTransform marco, RawImage vista) { marcos.Add(marco); vistas.Add(vista); }

        WebCamTexture cam;
        int indiceActual = -1;    // -1 = apagada
        volatile bool esperandoPermiso, permisoRecienConcedido;
        int eleccionPendiente;
        string problema = "";     // ej: "Permiso de cámara denegado"
        Color32[] foto;
        byte[] gris;
        readonly QRLector lector = new QRLector();

        // Comunicación con el hilo de fondo
        volatile bool decodificando;
        string resultadoPendiente;
        readonly object candado = new object();
        float proximaFoto;

        public int IndiceActual { get { return indiceActual; } }

        public string Descripcion
        {
            get
            {
                if (problema.Length > 0) return problema;
                if (esperandoPermiso) return "Esperando permiso de cámara...";
                if (WebCamTexture.devices.Length == 0) return "No se detectó ninguna cámara";
                if (cam == null || !cam.isPlaying) return "Cámara apagada";
                string res = cam.width > 16 ? " (" + cam.width + "x" + cam.height + ")" : " (iniciando...)";
                return "Cámara: " + NombreCamara(indiceActual) + res;
            }
        }

        /// <summary>"Frontal", "Trasera" o el nombre de la webcam.</summary>
        public static string NombreCamara(int indice)
        {
            var d = WebCamTexture.devices;
            if (indice < 0 || indice >= d.Length) return "apagada";
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            return (d[indice].isFrontFacing ? "Frontal" : "Trasera") + (d.Length > 2 ? " " + (indice + 1) : "");
#else
            return d[indice].name;
#endif
        }

        /// <summary>
        /// Enciende la cámara elegida en la configuración:
        /// -2 = automática (la frontal si hay), -1 = apagada, 0, 1... = esa cámara.
        /// </summary>
        public void Encender(int eleccion)
        {
            Apagar();
            problema = "";

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                esperandoPermiso = true;
                var respuestas = new PermissionCallbacks();
                // Estas respuestas pueden llegar desde otro hilo de Android: solo anotamos,
                // y Update() enciende la cámara en el hilo principal.
                eleccionPendiente = eleccion;
                respuestas.PermissionGranted += _ => { permisoRecienConcedido = true; };
                respuestas.PermissionDenied += _ => { esperandoPermiso = false; problema = "Permiso de cámara denegado (activalo en Ajustes de Android)"; };
                respuestas.PermissionDeniedAndDontAskAgain += _ => { esperandoPermiso = false; problema = "Permiso de cámara denegado (activalo en Ajustes de Android)"; };
                Permission.RequestUserPermission(Permission.Camera, respuestas);
                return;
            }
#endif
            var dispositivos = WebCamTexture.devices;
            int indice = eleccion;
            if (eleccion == -2) // automática: la frontal, y si no hay, la primera
            {
                indice = dispositivos.Length > 0 ? 0 : -1;
                for (int i = 0; i < dispositivos.Length; i++)
                    if (dispositivos[i].isFrontFacing) { indice = i; break; }
            }
            if (indice < 0 || indice >= dispositivos.Length) { indiceActual = -1; return; }

            indiceActual = indice;
            cam = new WebCamTexture(dispositivos[indice].name, anchoPedido, altoPedido, 30);
            cam.Play();
        }

        /// <summary>Pasa a la cámara siguiente; después de la última, apaga; apagada -> la primera.</summary>
        public int Siguiente()
        {
            int n = WebCamTexture.devices.Length;
            int proxima = indiceActual + 1;
            if (proxima >= n) proxima = -1;
            Encender(proxima);
            return proxima;
        }

        public void Apagar()
        {
            if (cam != null)
            {
                cam.Stop();
                Destroy(cam);
                cam = null;
            }
            indiceActual = -1;
        }

        void Awake() { Zoom = Mathf.Clamp(Configuracion.ZoomCamara, 1f, zoomMaximo); }

        void Update()
        {
            ProcesarZoom();

            if (permisoRecienConcedido)
            {
                permisoRecienConcedido = false;
                esperandoPermiso = false;
                Encender(eleccionPendiente);
            }

            // 1) ¿El hilo de fondo encontró algo? Avisamos desde el hilo principal
            //    (Unity no deja tocar la pantalla desde otros hilos).
            string encontrado;
            lock (candado)
            {
                encontrado = resultadoPendiente;
                resultadoPendiente = null;
            }
            if (encontrado != null && CodigoLeido != null) CodigoLeido(encontrado);

            bool hayImagen = cam != null && cam.isPlaying && cam.width > 16; // > 16: la cámara ya arrancó
            for (int i = 0; i < vistas.Count; i++)
            {
                if (vistas[i] == null) continue;
                vistas[i].enabled = hayImagen;
                if (hayImagen) { vistas[i].texture = cam; AcomodarVista(marcos[i], vistas[i]); }
            }
            if (!hayImagen) return;

            // 2) ¿Toca analizar otra foto?
            if (decodificando || Time.unscaledTime < proximaFoto || !cam.didUpdateThisFrame) return;
            proximaFoto = Time.unscaledTime + intervalo;

            int w = cam.width, h = cam.height;
            if (foto == null || foto.Length != w * h)
            {
                foto = new Color32[w * h];
                gris = new byte[w * h];
            }
            cam.GetPixels32(foto); // esto sí tiene que ser en el hilo principal

            decodificando = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    AGris(foto, gris, w, h);
                    string texto = lector.Leer(gris, w, h); // el QR se lee aunque la imagen esté girada o espejada
                    if (texto != null) lock (candado) resultadoPendiente = texto;
                }
                catch (Exception) { /* una foto que falla no importa, viene otra */ }
                finally { decodificando = false; }
            });
        }

        /// <summary>
        /// Pasa la foto a escala de grises (lo único que necesita ZXing) y la da vuelta:
        /// GetPixels32 entrega la fila de ABAJO primero y ZXing espera la de ARRIBA primero.
        /// </summary>
        static void AGris(Color32[] px, byte[] destino, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                int desde = y * w;
                int hasta = (h - 1 - y) * w;
                for (int x = 0; x < w; x++)
                {
                    Color32 c = px[desde + x];
                    destino[hasta + x] = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8); // brillo percibido
                }
            }
        }

        /// <summary>
        /// En tablets la cámara entrega la imagen girada (90° o 270°). Acá la enderezamos,
        /// la achicamos para que entre en el marco sin deformarse, y si es la frontal
        /// la espejamos (como una selfie, que es lo que la gente espera ver).
        /// </summary>
        void AcomodarVista(RectTransform marco, RawImage vista)
        {
            if (marco == null || !marco.gameObject.activeInHierarchy) return;
            int angulo = cam.videoRotationAngle;
            bool girada = angulo == 90 || angulo == 270;
            float anchoVisible = girada ? cam.height : cam.width;
            float altoVisible = girada ? cam.width : cam.height;

            Rect caja = marco.rect;
            float escala = Mathf.Min(caja.width / anchoVisible, caja.height / altoVisible) * Zoom;

            RectTransform rt = vista.rectTransform;
            rt.sizeDelta = new Vector2(cam.width * escala, cam.height * escala);
            rt.localEulerAngles = new Vector3(0, 0, -angulo);
            vista.uvRect = cam.videoVerticallyMirrored ? new Rect(0, 1, 1, -1) : new Rect(0, 0, 1, 1);

            bool frontal = indiceActual >= 0 && indiceActual < WebCamTexture.devices.Length && WebCamTexture.devices[indiceActual].isFrontFacing;
            Transform espejo = rt.parent;
            if (espejo != null) espejo.localScale = new Vector3(frontal ? -1 : 1, 1, 1);
        }

        // =====================================================================
        //  ZOOM CON DOS DEDOS
        // =====================================================================

        void ProcesarZoom()
        {
            Vector2 a, b;
            if (DosDedos(out a, out b) && (TocaUnaVista(a) || TocaUnaVista(b)))
            {
                float distancia = Vector2.Distance(a, b);
                if (distanciaAnterior > 0)
                    Zoom = Mathf.Clamp(Zoom * distancia / distanciaAnterior, 1f, zoomMaximo); // abrir los dedos = más zoom
                distanciaAnterior = distancia;
                return;
            }
            if (distanciaAnterior > 0) Configuracion.ZoomCamara = Zoom; // soltó los dedos: se guarda
            distanciaAnterior = 0;

            // En la PC: ruedita del mouse sobre la cámara
            Vector2 mouse; float rueda;
            if (Ruedita(out mouse, out rueda) && rueda != 0 && TocaUnaVista(mouse))
            {
                Zoom = Mathf.Clamp(Zoom * (rueda > 0 ? 1.1f : 1 / 1.1f), 1f, zoomMaximo);
                Configuracion.ZoomCamara = Zoom;
            }
        }

        /// <summary>¿Ese punto de la pantalla cae sobre alguna vista de la cámara que se esté viendo?</summary>
        bool TocaUnaVista(Vector2 puntoPantalla)
        {
            foreach (var m in marcos)
                if (m != null && m.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(m, puntoPantalla, null))
                    return true;
            return false;
        }

        static bool DosDedos(out Vector2 a, out Vector2 b)
        {
            a = b = Vector2.zero;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var pantalla = UnityEngine.InputSystem.Touchscreen.current;
            if (pantalla == null) return false;
            int n = 0;
            foreach (var toque in pantalla.touches)
            {
                if (!toque.press.isPressed) continue;
                if (n == 0) a = toque.position.ReadValue(); else b = toque.position.ReadValue();
                if (++n == 2) return true;
            }
            return false;
#else
            if (Input.touchCount != 2) return false;
            a = Input.GetTouch(0).position;
            b = Input.GetTouch(1).position;
            return true;
#endif
        }

        static bool Ruedita(out Vector2 posicion, out float rueda)
        {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var mouse = UnityEngine.InputSystem.Mouse.current;
            posicion = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
            rueda = mouse != null ? mouse.scroll.ReadValue().y : 0;
            return mouse != null;
#else
            posicion = Input.mousePosition;
            rueda = Input.mouseScrollDelta.y;
            return true;
#endif
        }

        void OnDestroy() { Apagar(); }
    }
}

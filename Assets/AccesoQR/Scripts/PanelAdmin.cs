using System;
using UnityEngine;
using UnityEngine.UI;

namespace AccesoQR
{
    /// <summary>
    /// Panel ADMIN (se abre con PIN). Mientras está abierto, la lectura de QR queda en pausa.
    ///
    /// Columna CÓDIGOS:  cantidad de genéricos, generar, importar invitados, exportar, COMPARTIR, MODO MANUAL
    /// Columna EQUIPO:   resultado en panel/pantalla completa, cámara, sonido, PIN, liberar todos los QR, RESETEAR TODO, cargar base
    ///
    /// Este script solo dibuja y avisa qué se tocó; lo que pasa de verdad lo hace ControlAcceso.
    /// </summary>
    public class PanelAdmin : MonoBehaviour
    {
        // Acciones (las conecta ControlAcceso)
        public Action AlCambiarCantidad, AlGenerarGenericos, AlImportarInvitados, AlExportarIngresos, AlCompartir, AlAbrirManual,
                      AlCambiarPantalla, AlCambiarCamara, AlCambiarSonido, AlCambiarPin,
                      AlReiniciarIngresos, AlResetearTodo, AlCargarBase, AlCerrar;

        public bool Abierto { get; private set; }

        Canvas canvas;
        Text textoInfo, txtCantidad, txtPantalla, txtCamara, txtSonido, txtPin, txtReiniciar, txtResetear;
        Button[] botonesDeAccion = new Button[0];
        bool confirmandoReinicio, confirmandoReseteo;
        string ultimaInfo = "";

        // Textos de los botones que cambian (los pone ControlAcceso con MostrarEstado)
        int cantidad; bool completa, sonido, conPin; string camara = "";

        public void Reconstruir(bool vertical)
        {
            bool estabaAbierto = Abierto;
            if (canvas != null) Destroy(canvas.gameObject);
            canvas = UIKit.CrearCanvas("Panel admin", transform, 20, vertical);
            Transform raiz = canvas.transform;

            UIKit.Caja("Oscuro", raiz, 0, 0, 1, 1, new Color(0, 0, 0, 0.9f));
            var caja = vertical ? UIKit.Caja("Caja", raiz, 0.03f, 0.03f, 0.97f, 0.97f, Colores.Panel)
                                : UIKit.Caja("Caja", raiz, 0.08f, 0.04f, 0.92f, 0.96f, Colores.Panel);
            int letra = vertical ? 26 : 28;

            UIKit.Texto(caja, "ADMINISTRACIÓN", 40, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold, 0, 0.925f, 1, 0.99f);
            UIKit.Texto(caja, "La lectura de QR está en pausa mientras este panel está abierto", 22, TextAnchor.MiddleCenter,
                        Colores.TextoSuave, FontStyle.Normal, 0, 0.885f, 1, 0.93f);

            // Dos columnas de botones
            float arriba = 0.86f, alto = vertical ? 0.078f : 0.068f, espacio = 0.013f;
            float izq0 = 0.04f, izq1 = 0.485f, der0 = 0.515f, der1 = 0.96f;

            UIKit.Texto(caja, "CÓDIGOS", 24, TextAnchor.MiddleLeft, Colores.TextoSuave, FontStyle.Bold, izq0, arriba - 0.04f, izq1, arriba);
            UIKit.Texto(caja, "PANTALLA Y EQUIPO", 24, TextAnchor.MiddleLeft, Colores.TextoSuave, FontStyle.Bold, der0, arriba - 0.04f, der1, arriba);
            float y = arriba - 0.045f;

            float yi = y;
            var bCantidad  = UIKit.Boton(caja, "", izq0, yi - alto, izq1, yi, () => Llamar(AlCambiarCantidad), out txtCantidad, letra); yi -= alto + espacio;
            var bGenerar   = UIKit.Boton(caja, "Generar QR genéricos", izq0, yi - alto, izq1, yi, () => Llamar(AlGenerarGenericos), letra); yi -= alto + espacio;
            var bImportar  = UIKit.Boton(caja, "Importar invitados (CSV)", izq0, yi - alto, izq1, yi, () => Llamar(AlImportarInvitados), letra); yi -= alto + espacio;
            var bExportar  = UIKit.Boton(caja, "Exportar lista de ingresos", izq0, yi - alto, izq1, yi, () => Llamar(AlExportarIngresos), letra); yi -= alto + espacio;
            var bCompartir = UIKit.Boton(caja, "COMPARTIR (Drive, WhatsApp...)", izq0, yi - alto, izq1, yi, () => Llamar(AlCompartir), letra - 2, Colores.Valido); yi -= alto + espacio;
            var bManual    = UIKit.Boton(caja, "MODO MANUAL", izq0, yi - alto, izq1, yi, () => Llamar(AlAbrirManual), letra, Colores.Destacado); yi -= alto + espacio;

            float yd = y;
            UIKit.Boton(caja, "", der0, yd - alto, der1, yd, () => Llamar(AlCambiarPantalla), out txtPantalla, letra); yd -= alto + espacio;
            UIKit.Boton(caja, "", der0, yd - alto, der1, yd, () => Llamar(AlCambiarCamara), out txtCamara, letra); yd -= alto + espacio;
            UIKit.Boton(caja, "", der0, yd - alto, der1, yd, () => Llamar(AlCambiarSonido), out txtSonido, letra); yd -= alto + espacio;
            UIKit.Boton(caja, "", der0, yd - alto, der1, yd, () => Llamar(AlCambiarPin), out txtPin, letra); yd -= alto + espacio;
            var bReiniciar = UIKit.Boton(caja, "", der0, yd - alto, der1, yd, TocarReiniciar, out txtReiniciar, letra - 2); yd -= alto + espacio;
            var bResetear  = UIKit.Boton(caja, "", der0, yd - alto, der1, yd, TocarResetear, out txtResetear, letra - 2, Colores.Peligro); yd -= alto + espacio;
            var bCargar    = UIKit.Boton(caja, "Cargar base (acceso.db)", der0, yd - alto, der1, yd, () => Llamar(AlCargarBase), letra - 2); yd -= alto + espacio;

            botonesDeAccion = new[] { bCantidad, bGenerar, bImportar, bExportar, bCompartir, bManual, bReiniciar, bResetear, bCargar };

            float yInfo = Mathf.Min(yi, yd);
            textoInfo = UIKit.Texto(caja, "", 22, TextAnchor.UpperLeft, Colores.TextoSuave, FontStyle.Normal, izq0, 0.12f, der1, yInfo - 0.005f);
            UIKit.Boton(caja, "CERRAR", izq0, 0.025f, der1, 0.105f, () => Llamar(AlCerrar), 32, Colores.BotonActivo);

            ResetearConfirmaciones();
            PintarEstado();
            textoInfo.text = ultimaInfo;
            canvas.gameObject.SetActive(estabaAbierto);
        }

        public void Abrir()
        {
            Abierto = true;
            ResetearConfirmaciones();
            canvas.gameObject.SetActive(true);
        }

        public void Cerrar()
        {
            Abierto = false;
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        /// <summary>Actualiza los textos de los botones que muestran un valor.</summary>
        public void MostrarEstado(int cantidadGenericos, bool pantallaCompleta, string nombreCamara, bool sonidoActivo, bool hayPin)
        {
            cantidad = cantidadGenericos; completa = pantallaCompleta; camara = nombreCamara; sonido = sonidoActivo; conPin = hayPin;
            PintarEstado();
        }

        void PintarEstado()
        {
            if (txtCantidad == null) return;
            txtCantidad.text = "Cantidad de genéricos: " + cantidad;
            txtPantalla.text = "Resultado: " + (completa ? "PANTALLA COMPLETA" : "EN EL PANEL");
            txtCamara.text = "Cámara: " + camara;
            txtSonido.text = "Sonido: " + (sonido ? "SÍ" : "NO");
            txtPin.text = conPin ? "Cambiar PIN" : "Poner PIN (ahora no tiene)";
        }

        /// <summary>Mensajes, avances y errores (abajo del panel).</summary>
        public void Info(string mensaje)
        {
            ultimaInfo = mensaje ?? "";
            if (textoInfo != null) textoInfo.text = ultimaInfo;
        }

        /// <summary>Mientras se generan QRs se desactivan los botones de acción.</summary>
        public void Bloquear(bool bloquear)
        {
            foreach (var b in botonesDeAccion) b.interactable = !bloquear;
        }

        // ----- Botones peligrosos: piden dos toques -----

        void TocarReiniciar()
        {
            if (!confirmandoReinicio)
            {
                ResetearConfirmaciones();
                confirmandoReinicio = true;
                txtReiniciar.text = "¿SEGURO? Tocá otra vez";
                Info("<color=#FACC15>LIBERAR TODOS LOS QR: todos los QR usados se pueden volver a usar, como si nadie hubiera entrado. " +
                     "Los contadores y los ajustes manuales vuelven a 0. NO borra ningún código: los QR impresos siguen sirviendo.</color>");
                return;
            }
            ResetearConfirmaciones();
            Llamar(AlReiniciarIngresos);
        }

        void TocarResetear()
        {
            if (!confirmandoReseteo)
            {
                ResetearConfirmaciones();
                confirmandoReseteo = true;
                txtResetear.text = "¿BORRAR TODO? Tocá otra vez";
                Info("<color=#F87171>RESETEAR TODO borra TODOS los códigos generados (genéricos y personalizados), los invitados, " +
                     "los ingresos y las imágenes QR. Los QR que ya imprimiste DEJAN DE SERVIR. Se guarda una copia de la base en 'copias'.</color>");
                return;
            }
            ResetearConfirmaciones();
            Llamar(AlResetearTodo);
        }

        void ResetearConfirmaciones()
        {
            confirmandoReinicio = confirmandoReseteo = false;
            if (txtReiniciar != null) txtReiniciar.text = "Liberar todos los QR (nadie entró)";
            if (txtResetear != null) txtResetear.text = "RESETEAR TODO";
        }

        static void Llamar(Action a) { if (a != null) a(); }
    }
}

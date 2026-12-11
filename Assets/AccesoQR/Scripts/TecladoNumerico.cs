using System;
using UnityEngine;
using UnityEngine.UI;

namespace AccesoQR
{
    /// <summary>
    /// Teclado numérico grande en pantalla (para el PIN y para cantidades).
    /// Se usa así:
    ///   teclado.Pedir("Cantidad de genéricos", "1500", false, 5, valor => {
    ///       if (valor == "") return "Poné un número";   // devolver un texto = error, el teclado sigue abierto
    ///       ...usar valor...
    ///       return null;                                // devolver null = todo bien, se cierra
    ///   });
    /// </summary>
    public class TecladoNumerico : MonoBehaviour
    {
        public bool Abierto { get; private set; }

        Canvas canvas;
        bool vertical;
        Text titulo, visor, error;
        string valor = "";
        string tituloActual = "";
        bool oculto;
        int maximo;
        Func<string, string> alAceptar;

        public void Pedir(string tituloTexto, string valorInicial, bool ocultarDigitos, int maxDigitos, Func<string, string> alAceptarValor)
        {
            if (canvas == null) Construir(vertical);
            tituloActual = tituloTexto;
            valor = valorInicial ?? "";
            oculto = ocultarDigitos;
            maximo = maxDigitos;
            alAceptar = alAceptarValor;
            titulo.text = tituloTexto;
            error.text = "";
            Refrescar();
            canvas.gameObject.SetActive(true);
            Abierto = true;
        }

        public void Cerrar()
        {
            Abierto = false;
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        public void Reconstruir(bool esVertical)
        {
            vertical = esVertical;
            if (canvas == null) return; // se arma la primera vez que se use
            bool estabaAbierto = Abierto;
            Construir(esVertical);
            if (estabaAbierto) { titulo.text = tituloActual; Refrescar(); }
            else canvas.gameObject.SetActive(false);
        }

        void Construir(bool esVertical)
        {
            vertical = esVertical;
            if (canvas != null) Destroy(canvas.gameObject);
            canvas = UIKit.CrearCanvas("Teclado numérico", transform, 40, esVertical);
            Transform raiz = canvas.transform;

            UIKit.Caja("Oscuro", raiz, 0, 0, 1, 1, new Color(0, 0, 0, 0.85f)); // tapa (y bloquea) lo de atrás
            var caja = esVertical ? UIKit.Caja("Caja", raiz, 0.08f, 0.18f, 0.92f, 0.82f, Colores.Panel)
                                  : UIKit.Caja("Caja", raiz, 0.3f, 0.05f, 0.7f, 0.95f, Colores.Panel);

            titulo = UIKit.Texto(caja, "", 34, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold, 0, 0.885f, 1, 0.99f);
            var fondoVisor = UIKit.Caja("Visor", caja, 0.06f, 0.765f, 0.94f, 0.875f, Colores.Campo);
            visor = UIKit.Texto(fondoVisor, "", 60, TextAnchor.MiddleCenter, Color.white, FontStyle.Bold);
            error = UIKit.Texto(caja, "", 26, TextAnchor.MiddleCenter, Colores.Invalido, FontStyle.Bold, 0, 0.71f, 1, 0.765f);

            // Grilla de 4 filas x 3 columnas
            string[] teclas = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "BORRAR", "0", "OK" };
            float arriba = 0.70f, abajo = 0.15f, espacio = 0.015f;
            float altoFila = (arriba - abajo - espacio * 3) / 4f;
            for (int i = 0; i < teclas.Length; i++)
            {
                int fila = i / 3, col = i % 3;
                float y1 = arriba - fila * (altoFila + espacio);
                float x0 = 0.06f + col * 0.3f;
                string tecla = teclas[i];
                Color? color = tecla == "OK" ? Colores.Valido : (Color?)null;
                UIKit.Boton(caja, tecla, x0, y1 - altoFila, x0 + 0.28f, y1, () => Tocar(tecla), tecla.Length > 1 ? 30 : 52, color);
            }
            UIKit.Boton(caja, "CANCELAR", 0.06f, 0.03f, 0.94f, 0.12f, Cerrar, 30, Colores.BotonActivo);
        }

        void Tocar(string tecla)
        {
            error.text = "";
            if (tecla == "BORRAR") { if (valor.Length > 0) valor = valor.Substring(0, valor.Length - 1); }
            else if (tecla == "OK")
            {
                string problema = alAceptar != null ? alAceptar(valor) : null;
                if (problema == null) { Cerrar(); return; }
                error.text = problema;
                if (oculto) valor = ""; // PIN incorrecto: se borra para volver a escribirlo
            }
            else if (valor.Length < maximo) valor += tecla;
            Refrescar();
        }

        void Refrescar()
        {
            if (valor.Length == 0) visor.text = "<color=#8B95A5>—</color>";
            else visor.text = oculto ? new string('*', valor.Length) : valor;
        }
    }
}

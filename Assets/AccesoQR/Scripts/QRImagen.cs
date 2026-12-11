using System.IO;
using UnityEngine;
using ZXing.Common;

namespace AccesoQR
{
    /// <summary>Convierte un código en una imagen PNG de QR.</summary>
    public static class QRImagen
    {
        static readonly Color32 Negro = new Color32(0, 0, 0, 255);
        static readonly Color32 Blanco = new Color32(255, 255, 255, 255);

        public static Texture2D CrearTextura(string texto, int tamanioPx)
        {
            BitMatrix m = QREscritor.Matriz(texto, tamanioPx);
            int ancho = m.Width, alto = m.Height;
            var pixeles = new Color32[ancho * alto];

            for (int y = 0; y < alto; y++)
            {
                // OJO: en ZXing la fila 0 es la de ARRIBA, pero en una textura de
                // Unity la fila 0 es la de ABAJO. Por eso damos vuelta las filas;
                // si no, el QR queda espejado.
                int filaUnity = alto - 1 - y;
                for (int x = 0; x < ancho; x++)
                    pixeles[filaUnity * ancho + x] = m[x, y] ? Negro : Blanco;
            }

            var tex = new Texture2D(ancho, alto, TextureFormat.RGB24, false);
            tex.filterMode = FilterMode.Point; // bordes nítidos si lo mostrás en pantalla
            tex.SetPixels32(pixeles);
            tex.Apply();
            return tex;
        }

        public static void GuardarPng(string texto, string ruta, int tamanioPx)
        {
            Texture2D tex = CrearTextura(texto, tamanioPx);
            File.WriteAllBytes(ruta, tex.EncodeToPNG());
            Object.Destroy(tex); // liberar memoria: vamos a crear 2000 de estas
        }
    }
}

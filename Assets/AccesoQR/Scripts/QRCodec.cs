using System;
using System.Collections.Generic;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace AccesoQR
{
    /// <summary>
    /// Crear y leer QR con la librería ZXing (Plugins/zxing.dll).
    /// No usa nada de Unity: trabaja con matrices de sí/no (crear) y con
    /// imágenes en escala de grises (leer).
    /// </summary>
    public static class QREscritor
    {
        /// <summary>
        /// Devuelve la "matriz" del QR: matriz[x, y] = true si ese píxel es negro.
        /// y = 0 es la fila de ARRIBA.
        /// </summary>
        public static BitMatrix Matriz(string texto, int tamanioPx)
        {
            var opciones = new Dictionary<EncodeHintType, object>
            {
                // Corrección de errores M: aguanta ~15% del QR sucio, doblado o mal impreso.
                { EncodeHintType.ERROR_CORRECTION, ErrorCorrectionLevel.M },
                // Borde blanco alrededor (en "módulos", los cuadraditos del QR). 2 alcanza y no desperdicia papel.
                { EncodeHintType.MARGIN, 2 }
            };
            return new QRCodeWriter().encode(texto, BarcodeFormat.QR_CODE, tamanioPx, tamanioPx, opciones);
        }
    }

    /// <summary>
    /// Lee un QR de una imagen en escala de grises (1 byte por píxel, fila de arriba primero).
    /// Se usa desde un hilo aparte (no traba la pantalla): cada hilo tiene que tener su propio QRLector.
    /// </summary>
    public class QRLector
    {
        readonly QRCodeReader lector = new QRCodeReader();
        readonly Dictionary<DecodeHintType, object> pistas = new Dictionary<DecodeHintType, object>
        {
            { DecodeHintType.TRY_HARDER, true } // busca con más ganas (QR chico, inclinado, poca luz)
        };

        /// <summary>Devuelve el texto del QR, o null si en la imagen no hay ninguno.</summary>
        public string Leer(byte[] gris, int ancho, int alto)
        {
            var fuente = new RGBLuminanceSource(gris, ancho, alto, RGBLuminanceSource.BitmapFormat.Gray8);
            var imagen = new BinaryBitmap(new HybridBinarizer(fuente)); // HybridBinarizer: se banca luz despareja
            try
            {
                Result r = lector.decode(imagen, pistas);
                return r != null ? r.Text : null;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                lector.reset();
            }
        }
    }
}

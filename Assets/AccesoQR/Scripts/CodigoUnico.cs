using System.Security.Cryptography;
using System.Text;

namespace AccesoQR
{
    /// <summary>
    /// Fabrica los códigos que van adentro de cada QR.
    ///
    /// Formato: una letra de tipo + 10 caracteres al azar.
    ///   G7KQ2M9XH4T  -> genérico
    ///   P3WZ8RB2KMA  -> personalizado
    ///
    /// Son al azar (y no 0001, 0002...) para que nadie pueda inventar un QR
    /// válido adivinando el número que sigue.
    /// </summary>
    public static class CodigoUnico
    {
        // Letras y números permitidos. Sacamos 0/O, 1/I/L para que no se confundan
        // si alguna vez hay que tipear un código a mano.
        // Sin guiones ni símbolos a propósito: las pistolas lectoras USB "tipean"
        // como un teclado, y si el teclado de la PC está en español y la pistola
        // en inglés, un "-" puede llegar como "'" o "?". Letras y números llegan bien siempre.
        public const string Alfabeto = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

        public const int Largo = 10; // caracteres al azar (sin contar la letra de tipo)

        static readonly RandomNumberGenerator azar = RandomNumberGenerator.Create();

        /// <summary>Crea un código nuevo. prefijo = 'G' o 'P'.</summary>
        public static string Nuevo(char prefijo)
        {
            var sb = new StringBuilder(Largo + 1);
            sb.Append(prefijo);

            // Para que todas las letras salgan con la misma probabilidad descartamos
            // los bytes "que sobran" (256 no es múltiplo de 31).
            int limite = 256 - (256 % Alfabeto.Length);
            var unByte = new byte[1];

            while (sb.Length < Largo + 1)
            {
                azar.GetBytes(unByte);
                if (unByte[0] >= limite) continue;
                sb.Append(Alfabeto[unByte[0] % Alfabeto.Length]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Limpia lo que llega del lector antes de buscarlo en la base:
        /// pasa a mayúsculas (por si quedó el Bloq Mayús) y deja solo letras y números
        /// (saca espacios, Enter, basura del lector, etc.).
        /// </summary>
        public static string Normalizar(string crudo)
        {
            if (string.IsNullOrEmpty(crudo)) return "";
            var sb = new StringBuilder(crudo.Length);
            foreach (char c in crudo.ToUpperInvariant())
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                    sb.Append(c);
            }
            return sb.ToString();
        }
    }
}

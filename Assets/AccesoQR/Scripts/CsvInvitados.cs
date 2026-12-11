using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AccesoQR
{
    /// <summary>
    /// Lee el archivo invitados.csv (exportado de Excel, Google Sheets, etc).
    ///
    /// - Acepta separador ; o , o tabulación (lo detecta solo).
    /// - Acepta UTF-8 o el formato viejo de Excel (las tildes salen bien igual).
    /// - La primera fila tiene que ser de títulos. Reconoce columnas como
    ///   "Nombre", "Apellido", "DNI", "Empresa" (y variantes: "Documento", "Compañía"...).
    /// - Cualquier otra columna (Mesa, Cargo, Sector...) se guarda en "extra" y
    ///   se muestra en pantalla al escanear.
    /// </summary>
    public static class CsvInvitados
    {
        public static List<Invitado> Leer(string ruta)
        {
            byte[] bytes = File.ReadAllBytes(ruta);
            // Un .xlsx empieza con "PK" (es un zip) y un .xls viejo con D0 CF: no son CSV
            if (bytes.Length > 4 && ((bytes[0] == 'P' && bytes[1] == 'K') || (bytes[0] == 0xD0 && bytes[1] == 0xCF)))
                throw new Exception("Ese archivo es de Excel (.xlsx/.xls), no CSV. En Excel: Guardar como > CSV UTF-8. " +
                                    "En Google Sheets: Archivo > Descargar > CSV.");
            string texto = Decodificar(bytes);
            List<string[]> filas = Parsear(texto, DetectarSeparador(texto));
            if (filas.Count < 2) throw new Exception("El CSV no tiene invitados (necesita una fila de títulos y al menos una persona).");

            string[] titulos = filas[0];
            int iNombre = -1, iApellido = -1, iDni = -1, iEmpresa = -1;
            var iExtras = new List<int>();

            for (int i = 0; i < titulos.Length; i++)
            {
                switch (QueColumnaEs(titulos[i]))
                {
                    case "nombre":   if (iNombre < 0) iNombre = i; else iExtras.Add(i); break;
                    case "apellido": if (iApellido < 0) iApellido = i; else iExtras.Add(i); break;
                    case "dni":      if (iDni < 0) iDni = i; else iExtras.Add(i); break;
                    case "empresa":  if (iEmpresa < 0) iEmpresa = i; else iExtras.Add(i); break;
                    default: if (titulos[i].Trim().Length > 0) iExtras.Add(i); break;
                }
            }

            if (iNombre < 0 && iApellido < 0)
                throw new Exception("No encontré una columna 'Nombre' ni 'Apellido'. Columnas del archivo: " + string.Join(", ", titulos));

            var lista = new List<Invitado>();
            for (int f = 1; f < filas.Count; f++)
            {
                string[] fila = filas[f];
                var inv = new Invitado
                {
                    Nombre = Celda(fila, iNombre),
                    Apellido = Celda(fila, iApellido),
                    Dni = Celda(fila, iDni),
                    Empresa = Celda(fila, iEmpresa)
                };

                var extras = new List<string>();
                foreach (int i in iExtras)
                {
                    string v = Celda(fila, i);
                    if (v.Length > 0) extras.Add(titulos[i].Trim() + ": " + v);
                }
                inv.Extra = string.Join(" | ", extras.ToArray());

                if (inv.NombreCompleto.Length == 0 && inv.Dni.Length == 0) continue; // fila vacía
                lista.Add(inv);
            }
            return lista;
        }

        /// <summary>Traduce el título de una columna a uno de los campos que conocemos.</summary>
        static string QueColumnaEs(string titulo)
        {
            string t = Textos.Clave(titulo); // "Nº de Documento" -> "nºdedocumento" -> "ndedocumento"
            switch (t)
            {
                case "nombre": case "nombres": case "name": case "firstname": case "primernombre":
                case "nombreyapellido": case "nombrecompleto": case "apellidoynombre": case "fullname":
                    return "nombre";
                case "apellido": case "apellidos": case "lastname": case "surname":
                    return "apellido";
                case "dni": case "documento": case "doc": case "nrodoc": case "nrodocumento": case "nrodedocumento":
                case "numerodocumento": case "numerodedocumento": case "ndocumento": case "ndedocumento":
                case "pasaporte": case "cuit": case "cuil":
                    return "dni";
                case "empresa": case "compania": case "company": case "organizacion": case "institucion":
                case "razonsocial": case "marca":
                    return "empresa";
                default:
                    return "";
            }
        }

        static string Celda(string[] fila, int i)
        {
            return (i >= 0 && i < fila.Length) ? fila[i].Trim() : "";
        }

        /// <summary>Prueba UTF-8; si el archivo no es UTF-8 válido, lo lee como el formato viejo de Excel (Latin-1).</summary>
        static string Decodificar(byte[] bytes)
        {
            string texto;
            try
            {
                texto = new UTF8Encoding(false, true).GetString(bytes); // "true" = que falle si no es UTF-8
            }
            catch (DecoderFallbackException)
            {
                var chars = new char[bytes.Length];
                for (int i = 0; i < bytes.Length; i++) chars[i] = (char)bytes[i]; // Latin-1: cada byte es una letra
                texto = new string(chars);
            }
            return texto.TrimStart('﻿'); // saca la marca BOM si la hay
        }

        /// <summary>Mira la primera línea y elige el separador que más aparece.</summary>
        static char DetectarSeparador(string texto)
        {
            int fin = texto.IndexOf('\n');
            string primera = fin >= 0 ? texto.Substring(0, fin) : texto;
            char mejor = ',';
            int maximo = 0;
            foreach (char sep in new[] { ';', ',', '\t' })
            {
                int n = 0;
                foreach (char c in primera) if (c == sep) n++;
                if (n > maximo) { maximo = n; mejor = sep; }
            }
            return mejor;
        }

        /// <summary>
        /// Parte el texto en filas y celdas respetando comillas:
        ///   "Pérez, Juan";Acme   -> [Pérez, Juan] [Acme]
        ///   "Dijo ""hola"""      -> [Dijo "hola"]
        /// </summary>
        public static List<string[]> Parsear(string texto, char separador)
        {
            var filas = new List<string[]>();
            var fila = new List<string>();
            var celda = new StringBuilder();
            bool entreComillas = false;

            for (int i = 0; i < texto.Length; i++)
            {
                char c = texto[i];
                if (entreComillas)
                {
                    if (c == '"')
                    {
                        if (i + 1 < texto.Length && texto[i + 1] == '"') { celda.Append('"'); i++; }
                        else entreComillas = false;
                    }
                    else celda.Append(c);
                }
                else if (c == '"') entreComillas = true;
                else if (c == separador) { fila.Add(celda.ToString()); celda.Length = 0; }
                else if (c == '\r') { /* se ignora, el \n cierra la fila */ }
                else if (c == '\n')
                {
                    fila.Add(celda.ToString()); celda.Length = 0;
                    filas.Add(fila.ToArray()); fila.Clear();
                }
                else celda.Append(c);
            }
            if (celda.Length > 0 || fila.Count > 0) { fila.Add(celda.ToString()); filas.Add(fila.ToArray()); }
            return filas;
        }
    }

    /// <summary>Utilidades de texto compartidas.</summary>
    public static class Textos
    {
        public static string SinAcentos(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case 'á': case 'à': case 'ä': case 'â': sb.Append('a'); break;
                    case 'é': case 'è': case 'ë': case 'ê': sb.Append('e'); break;
                    case 'í': case 'ì': case 'ï': case 'î': sb.Append('i'); break;
                    case 'ó': case 'ò': case 'ö': case 'ô': sb.Append('o'); break;
                    case 'ú': case 'ù': case 'ü': case 'û': sb.Append('u'); break;
                    case 'Á': case 'À': case 'Ä': case 'Â': sb.Append('A'); break;
                    case 'É': case 'È': case 'Ë': case 'Ê': sb.Append('E'); break;
                    case 'Í': case 'Ì': case 'Ï': case 'Î': sb.Append('I'); break;
                    case 'Ó': case 'Ò': case 'Ö': case 'Ô': sb.Append('O'); break;
                    case 'Ú': case 'Ù': case 'Ü': case 'Û': sb.Append('U'); break;
                    case 'ñ': sb.Append('n'); break;
                    case 'Ñ': sb.Append('N'); break;
                    case 'ç': sb.Append('c'); break;
                    case 'Ç': sb.Append('C'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>"Nº de Documento" -> "ndedocumento": minúsculas, sin tildes, solo letras y números.</summary>
        public static string Clave(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in SinAcentos(s).ToLowerInvariant())
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>"José Pérez-Núñez" -> "jose perez nunez": minúsculas, sin tildes, palabras separadas por un espacio.</summary>
        public static string Buscable(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in SinAcentos(s ?? "").ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
            }
            return sb.ToString().Trim();
        }

        /// <summary>Evita que un nombre con "&lt;" rompa el texto enriquecido de Unity.</summary>
        public static string Seguro(string s)
        {
            return string.IsNullOrEmpty(s) ? "" : s.Replace("<", "‹").Replace(">", "›");
        }
    }
}

using System;
using System.Text;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace AccesoQR
{
    /// <summary>
    /// Lector de QR tipo "pistola" USB.
    ///
    /// Esas pistolas se conectan como si fueran un TECLADO: cuando leen un QR,
    /// "tipean" el texto muy rápido y al final apretan Enter. Este script junta
    /// las letras que llegan y, cuando llega el Enter, avisa el código completo.
    ///
    /// También sirve para tipear un código a mano con el teclado + Enter
    /// (si un QR está muy dañado). Backspace borra.
    ///
    /// Funciona con el Input Manager viejo y con el Input System nuevo.
    /// </summary>
    public class EscanerTeclado : MonoBehaviour
    {
        /// <summary>Se dispara con el texto leído cada vez que llega un Enter.</summary>
        public event Action<string> CodigoLeido;

        [Tooltip("Si pasan más de estos segundos entre una letra y la siguiente, se empieza un código nuevo (descarta teclas sueltas).")]
        public float pausaMaxima = 2f;

        readonly StringBuilder buffer = new StringBuilder();
        float momentoUltimaLetra;

#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        // ---- Input System nuevo ----
        void OnEnable()
        {
            if (Keyboard.current != null) Keyboard.current.onTextInput += RecibirCaracter;
        }

        void OnDisable()
        {
            if (Keyboard.current != null) Keyboard.current.onTextInput -= RecibirCaracter;
        }

        void Update()
        {
            // Algunas versiones no mandan el Enter como texto: lo miramos como tecla también.
            var k = Keyboard.current;
            if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame))
                Terminar();
        }
#else
        // ---- Input Manager viejo ----
        void Update()
        {
            foreach (char c in Input.inputString) RecibirCaracter(c);
        }
#endif

        void RecibirCaracter(char c)
        {
            // Si hay un campo de texto activo (modo manual), lo tipeado es para ese campo, no un QR.
            if (UIKit.HayCampoDeTextoActivo()) { buffer.Length = 0; return; }

            // Enter (o Tab, que algunas pistolas usan) = fin del código
            if (c == '\n' || c == '\r' || c == '\t') { Terminar(); return; }

            if (c == '\b') // Backspace (para cuando se tipea a mano)
            {
                if (buffer.Length > 0) buffer.Length--;
                return;
            }
            if (char.IsControl(c)) return;

            if (Time.unscaledTime - momentoUltimaLetra > pausaMaxima) buffer.Length = 0;
            momentoUltimaLetra = Time.unscaledTime;
            buffer.Append(c);
        }

        void Terminar()
        {
            if (buffer.Length == 0 || UIKit.HayCampoDeTextoActivo()) { buffer.Length = 0; return; }
            string texto = buffer.ToString();
            buffer.Length = 0;
            if (CodigoLeido != null) CodigoLeido(texto);
        }
    }
}

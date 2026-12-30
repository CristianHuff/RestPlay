using System;
using System.Collections.Generic;

namespace RestPlay.Services
{
    public enum InputModality
    {
        MouseOrKeyboard,
        Gamepad,
        Touch
    }

    public enum VirtualKeyKind
    {
        Char,
        Shift,
        Symbols,
        Backspace,
        Space,
        Clear,
        Paste,
        Cancel,
        Done
    }

    public sealed class VirtualKeyDef
    {
        public VirtualKeyKind Kind { get; init; }
        public string Label { get; init; } = string.Empty;
        public string Value { get; init; } = string.Empty;
        public double Weight { get; init; } = 1.0;
        public bool IsAccent { get; init; }
        public bool IsActiveToggle { get; init; }
    }

    public static class VirtualKeyboardModel
    {
        public static bool ShouldAutoOpenOnPointerTap(
            bool isGenuineTouch,
            bool isStreamingJumpWithoutMouseTrail,
            bool hasConsoleProfileOrController,
            long msSinceLastContinuousMouseMove)
        {
            if (isGenuineTouch)
                return true;

            if (isStreamingJumpWithoutMouseTrail &&
                hasConsoleProfileOrController &&
                msSinceLastContinuousMouseMove > 350)
            {
                return true;
            }

            return false;
        }

        public static (string Text, int CaretIndex) ApplyChar(string current, int caret, string ch)
        {
            string safe = current ?? string.Empty;
            int idx = Math.Clamp(caret, 0, safe.Length);
            string insert = ch ?? string.Empty;
            return (safe.Insert(idx, insert), idx + insert.Length);
        }

        public static (string Text, int CaretIndex) ApplyBackspace(string current, int caret)
        {
            string safe = current ?? string.Empty;
            int idx = Math.Clamp(caret, 0, safe.Length);
            if (idx == 0)
                return (safe, 0);
            return (safe.Remove(idx - 1, 1), idx - 1);
        }

        public static int MoveCaret(string current, int caret, int delta)
        {
            string safe = current ?? string.Empty;
            return Math.Clamp(caret + delta, 0, safe.Length);
        }

        public static List<List<VirtualKeyDef>> BuildRows(
            bool isNumeric,
            bool isShift,
            bool isSymbols,
            bool isPortuguese)
        {
            if (isNumeric)
                return BuildNumericRows(isPortuguese);

            var rows = new List<List<VirtualKeyDef>>(5);

            if (isSymbols)
            {
                rows.Add(CharRow(new[] { "á", "à", "â", "ã", "é", "ê", "í", "ó", "ô", "õ", "ú", "ç" }, isShift, addBackspace: true));
                rows.Add(CharRow(new[] { "[", "]", "{", "}", "<", ">", "|", "^", "`", "=", "%", "$" }, isShift: false));
                rows.Add(CharRow(new[] { "!", "\"", "'", ";", ":", "\\", "/", "?", "~", "*", "(", ")" }, isShift: false));

                var row3Sym = new List<VirtualKeyDef>
                {
                    new VirtualKeyDef { Kind = VirtualKeyKind.Shift, Label = "⇧", Weight = 1.45, IsActiveToggle = isShift }
                };
                row3Sym.AddRange(CharRow(new[] { "@", "#", "&", "_", "-", "+", ".", ",", "°", "ª", "º" }, isShift: false));
                rows.Add(row3Sym);
            }
            else if (isShift)
            {
                rows.Add(CharRow(new[] { "!", "@", "#", "$", "%", "^", "&", "*", "(", ")", "_", "+" }, isShift: false, addBackspace: true));
                rows.Add(CharRow(new[] { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "\\", "=" }, isShift: false));
                rows.Add(CharRow(new[] { "A", "S", "D", "F", "G", "H", "J", "K", "L", "\"", "'", ";" }, isShift: false));

                var row3Up = new List<VirtualKeyDef>
                {
                    new VirtualKeyDef { Kind = VirtualKeyKind.Shift, Label = "⇧", Weight = 1.45, IsActiveToggle = true }
                };
                row3Up.AddRange(CharRow(new[] { "Z", "X", "C", "V", "B", "N", "M", "~", ":", "/", "?" }, isShift: false));
                rows.Add(row3Up);
            }
            else
            {
                rows.Add(CharRow(new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "_" }, isShift: false, addBackspace: true));
                rows.Add(CharRow(new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p", "/", ":" }, isShift: false));
                rows.Add(CharRow(new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "@", ".", "?" }, isShift: false));

                var row3Low = new List<VirtualKeyDef>
                {
                    new VirtualKeyDef { Kind = VirtualKeyKind.Shift, Label = "⇧", Weight = 1.45, IsActiveToggle = false }
                };
                row3Low.AddRange(CharRow(new[] { "z", "x", "c", "v", "b", "n", "m", ",", "+", "#", "&" }, isShift: false));
                rows.Add(row3Low);
            }

            rows.Add(new List<VirtualKeyDef>
            {
                new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Symbols,
                    Label = isSymbols ? "ABC" : "?!#",
                    Weight = 1.35,
                    IsActiveToggle = isSymbols
                },
                new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Paste,
                    Label = isPortuguese ? "Colar" : "Paste",
                    Weight = 1.35
                },
                new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Space,
                    Label = isPortuguese ? "␣ Espaço" : "␣ Space",
                    Weight = 4.2
                },
                new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Clear,
                    Label = isPortuguese ? "Limpar" : "Clear",
                    Weight = 1.4
                },
                new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Cancel,
                    Label = isPortuguese ? "Cancelar" : "Cancel",
                    Weight = 1.6
                },
                new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Done,
                    Label = isPortuguese ? "✓ Concluir" : "✓ Done",
                    Weight = 2.0,
                    IsAccent = true
                }
            });

            return rows;
        }

        private static List<List<VirtualKeyDef>> BuildNumericRows(bool isPortuguese)
        {
            return new List<List<VirtualKeyDef>>
            {
                CharRow(new[] { "7", "8", "9" }, isShift: false),
                CharRow(new[] { "4", "5", "6" }, isShift: false),
                CharRow(new[] { "1", "2", "3" }, isShift: false),
                new List<VirtualKeyDef>
                {
                    new VirtualKeyDef { Kind = VirtualKeyKind.Char, Label = "0", Value = "0", Weight = 1.0 },
                    new VirtualKeyDef { Kind = VirtualKeyKind.Char, Label = ".", Value = ".", Weight = 1.0 },
                    new VirtualKeyDef { Kind = VirtualKeyKind.Char, Label = ",", Value = ",", Weight = 1.0 },
                    new VirtualKeyDef { Kind = VirtualKeyKind.Backspace, Label = "⌫", Weight = 1.15 }
                },
                new List<VirtualKeyDef>
                {
                    new VirtualKeyDef { Kind = VirtualKeyKind.Clear, Label = isPortuguese ? "Limpar" : "Clear", Weight = 1.1 },
                    new VirtualKeyDef { Kind = VirtualKeyKind.Cancel, Label = isPortuguese ? "Cancelar" : "Cancel", Weight = 1.2 },
                    new VirtualKeyDef { Kind = VirtualKeyKind.Done, Label = isPortuguese ? "✓ OK" : "✓ OK", Weight = 1.5, IsAccent = true }
                }
            };
        }

        private static List<VirtualKeyDef> CharRow(string[] chars, bool isShift, bool addBackspace = false)
        {
            var row = new List<VirtualKeyDef>(chars.Length + (addBackspace ? 1 : 0));
            foreach (string raw in chars)
            {
                string val = isShift ? raw.ToUpperInvariant() : raw;
                row.Add(new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Char,
                    Label = val,
                    Value = val,
                    Weight = 1.0
                });
            }

            if (addBackspace)
            {
                row.Add(new VirtualKeyDef
                {
                    Kind = VirtualKeyKind.Backspace,
                    Label = "⌫",
                    Weight = 1.45
                });
            }

            return row;
        }
    }
}

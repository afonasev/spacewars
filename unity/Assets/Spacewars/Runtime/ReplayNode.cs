using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

namespace Spacewars.Runtime
{
    internal sealed class Node
    {
        internal enum Kind : byte { Object = 2, Array, Null, True, False, Integer, Float, Number, String, Blob }
        internal Kind Type;
        internal string[] Names;
        internal Node[] Children;
        internal string Raw;
        internal long Integer;
        internal ulong Bits;
        internal ulong? PastBits;
        internal byte FloatStyle;
        internal byte[] Bytes;
        private ulong digest;
        internal ulong Digest
        {
            get
            {
                if (digest != 0) return digest;
                ulong hash = (ulong)Type + 1;
                if (Children != null)
                {
                    if (Names != null)
                        foreach (string name in Names) hash = Mix(hash, unchecked((uint)StringComparer.Ordinal.GetHashCode(name)));
                    foreach (var child in Children) hash = Mix(hash, child.Digest);
                }
                else if (Bytes != null)
                    foreach (byte value in Bytes) hash = Mix(hash, value);
                else if (Raw != null) hash = Mix(hash, unchecked((uint)StringComparer.Ordinal.GetHashCode(Raw)));
                else hash = Mix(Mix(hash, Bits ^ unchecked((ulong)Integer)), FloatStyle);
                return digest = hash == 0 ? 1 : hash;
            }
        }

        private static ulong Mix(ulong a, ulong b) => unchecked((a ^ b) * 1099511628211UL);

        internal static bool Same(Node a, Node b)
        {
            if (a == b) return true;
            if (a == null || b == null || a.Type != b.Type || a.Digest != b.Digest) return false;
            if (a.Type == Kind.Object && !a.Names.AsSpan().SequenceEqual(b.Names)) return false;
            if (a.Children != null)
            {
                if (a.Children.Length != b.Children.Length) return false;
                for (int i = 0; i < a.Children.Length; i++)
                    if (!Same(a.Children[i], b.Children[i])) return false;
                return true;
            }
            return a.Integer == b.Integer && a.Bits == b.Bits && a.FloatStyle == b.FloatStyle && a.Raw == b.Raw && a.Bytes.AsSpan().SequenceEqual(b.Bytes);
        }

        internal Node Find(string name)
        {
            if (Names == null) return null;
            int index = Array.IndexOf(Names, name);
            return index < 0 ? null : Children[index];
        }

        internal Node WithBlob(string name, byte[] bytes) =>
            WithField(name, new Node { Type = Kind.Blob, Bytes = bytes });

        internal Node WithField(string name, Node value)
        {
            int index = Array.IndexOf(Names, name);
            if (index < 0 || Children[index].Type != value.Type)
                throw new InvalidDataException($"Missing replay field {name}.");
            var copy = (Node[])Children.Clone();
            copy[index] = value;
            return new Node { Type = Kind.Object, Names = Names, Children = copy };
        }

        internal double NumberValue() => Type switch
        {
            Kind.Integer => Integer,
            Kind.Float => ReplayNumbers.ToDouble(Bits),
            Kind.Number => double.Parse(Raw, CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException("A replay field is not numeric.")
        };

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static Node Parse(byte[] bytes)
        {
            var parser = new Parser(Utf8.GetString(bytes));
            var node = parser.Read(null, 0);
            if (!parser.AtEnd) throw new InvalidDataException("Trailing replay JSON.");
            return node;
        }

        // The input is the game's compact, already-serialized frame. Retain the
        // original number/string lexemes so the binary codec can reproduce them.
        private sealed class Parser
        {
            private readonly string json;
            private int cursor;

            internal Parser(string json) => this.json = json;
            internal bool AtEnd => cursor == json.Length;

            internal Node Read(string field, int depth)
            {
                if (depth > 40 || AtEnd) throw new InvalidDataException("Invalid replay JSON nesting.");
                char token = json[cursor];
                if (token == '{' || token == '[')
                {
                    bool isObject = token == '{';
                    char end = isObject ? '}' : ']';
                    var names = isObject ? new List<string>() : null;
                    var children = new List<Node>();
                    cursor++;
                    if (!Consume(end))
                    {
                        do
                        {
                            string name = field;
                            if (isObject)
                            {
                                name = ReadString();
                                names.Add(name);
                                if (!Consume(':')) throw new InvalidDataException("Invalid replay JSON property.");
                            }
                            children.Add(Read(name, depth + 1));
                        }
                        while (Consume(','));
                        if (!Consume(end)) throw new InvalidDataException("Unclosed replay JSON container.");
                    }
                    return new Node { Type = isObject ? Kind.Object : Kind.Array, Names = names?.ToArray(), Children = children.ToArray() };
                }
                if (token == '"')
                {
                    string value = ReadString();
                    if (field is "Coverage" or "GroundTrailRows" or "GroundTrailVisibility" or "BattleMarks" or "BattleMarkVisibility" or "Discovery")
                    {
                        byte[] blob = Convert.FromBase64String(value);
                        if (Convert.ToBase64String(blob) == value) return new Node { Type = Kind.Blob, Bytes = blob };
                    }
                    return new Node { Type = Kind.String, Raw = value };
                }

                int start = cursor;
                while (!AtEnd && json[cursor] != ',' && json[cursor] != ']' && json[cursor] != '}') cursor++;
                string raw = json.Substring(start, cursor - start);
                switch (raw)
                {
                    case "null": return new Node { Type = Kind.Null };
                    case "true": return new Node { Type = Kind.True };
                    case "false": return new Node { Type = Kind.False };
                    default:
                        return ParseNumber(raw);
                }
            }

            private bool Consume(char token)
            {
                if (AtEnd || json[cursor] != token) return false;
                cursor++;
                return true;
            }

            private string ReadString()
            {
                if (!Consume('"')) throw new InvalidDataException("Invalid replay JSON string.");
                int start = cursor;
                while (!AtEnd)
                {
                    char character = json[cursor++];
                    if (character == '"') return json.Substring(start, cursor - start - 1);
                    if (character == '\\' && !AtEnd) cursor++;
                }
                throw new InvalidDataException("Unclosed replay JSON string.");
            }
        }

        internal static Node ParseNumber(string raw)
        {
            if (long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer) &&
                raw == integer.ToString(CultureInfo.InvariantCulture))
                return new Node { Type = Kind.Integer, Integer = integer };
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                throw new InvalidDataException("Invalid replay JSON number.");
            for (byte style = 0; style < FloatFormats.Length; style++)
                if (raw == ExactFloat(value, style))
                    return new Node { Type = Kind.Float, Bits = ReplayNumbers.ToBits(value), FloatStyle = style };
            return new Node { Type = Kind.Number, Raw = raw };
        }

        private static readonly char[] FloatSeparators = { '.', 'E', 'e' };
        private static readonly string[] FloatFormats = { "R", "G17", "G15", "G16" };

        private static string ExactFloat(double value, int style)
        {
            string number = value.ToString(FloatFormats[style], CultureInfo.InvariantCulture);
            return number.IndexOfAny(FloatSeparators) < 0 ? number + ".0" : number;
        }

        internal byte[] ToJson(int maximumChars = 32 * 1024 * 1024)
        {
            var text = new StringBuilder();
            Print(text, 0, maximumChars);
            return Encoding.UTF8.GetBytes(text.ToString());
        }

        private void Print(StringBuilder text, int depth, int maximumChars)
        {
            if (depth > 40 || text.Length > maximumChars)
                throw new InvalidDataException("Replay JSON exceeds its size limit.");
            switch (Type)
            {
                case Kind.Object:
                case Kind.Array:
                    text.Append(Type == Kind.Object ? '{' : '[');
                    for (int i = 0; i < Children.Length; i++)
                    {
                        if (i != 0) text.Append(',');
                        if (Type == Kind.Object) text.Append('"').Append(Names[i]).Append("\":");
                        Children[i].Print(text, depth + 1, maximumChars);
                    }
                    text.Append(Type == Kind.Object ? '}' : ']');
                    break;
                case Kind.Integer: text.Append(Integer.ToString(CultureInfo.InvariantCulture)); break;
                case Kind.Float: text.Append(ExactFloat(ReplayNumbers.ToDouble(Bits), FloatStyle)); break;
                case Kind.Number: text.Append(Raw); break;
                case Kind.String: text.Append('"').Append(Raw).Append('"'); break;
                case Kind.Blob: text.Append('"').Append(Convert.ToBase64String(Bytes)).Append('"'); break;
                case Kind.True: text.Append("true"); break;
                case Kind.False: text.Append("false"); break;
                case Kind.Null: text.Append("null"); break;
            }
            if (text.Length > maximumChars) throw new InvalidDataException("Replay JSON exceeds its size limit.");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;

namespace Spacewars.Runtime
{
    // MatchReplayTimeline encodes a tree of JSON values. Write the typed snapshot
    // directly into that tree, preserving the existing field names and wire format.
    internal sealed class ReplayNodeWriter : JsonWriter
    {
        private sealed class Container
        {
            internal readonly List<Node> Values = new();
            internal readonly List<string> Names;
            internal readonly string Field;
            internal Container(bool obj, string field) { Names = obj ? new List<string>() : null; Field = field; }
            internal string ValueField => Names == null ? Field : Names[Names.Count - 1];
        }

        private readonly Stack<Container> parents = new();
        private Node root;
        private long maximumJsonBytes;
        private bool supported = true;
        private static readonly Node Null = new() { Type = Node.Kind.Null };
        private static readonly Node True = new() { Type = Node.Kind.True };
        private static readonly Node False = new() { Type = Node.Kind.False };
        private static readonly Node[] SmallIntegers = SmallIntegerNodes();

        private static Node[] SmallIntegerNodes()
        {
            var values = new Node[256];
            for (int i = 0; i < values.Length; i++) values[i] = new Node { Type = Node.Kind.Integer, Integer = i };
            return values;
        }

        internal static bool TryProject(MatchReplayTimeline.MatchReplayFrame value, int maximumBytes, out Node node)
        {
            using var writer = new ReplayNodeWriter();
            LanJson.Serializer().Serialize(writer, value);
            node = writer.root;
            // Close to the limit, use the original exact UTF-8 byte-count and
            // validation path. The estimate includes delimiters and escaped text.
            return writer.supported && node != null && writer.maximumJsonBytes <= maximumBytes;
        }

        private string Field => parents.Count == 0 ? null : parents.Peek().ValueField;
        private void Add(Node value, long bytes)
        {
            if (parents.Count > 40) supported = false;
            maximumJsonBytes += bytes + 1;
            if (parents.Count != 0) parents.Peek().Values.Add(value);
            else root = value;
        }

        private void Begin(bool obj)
        {
            parents.Push(new Container(obj, Field));
        }

        private void End()
        {
            var parent = parents.Pop();
            Add(new Node { Type = parent.Names == null ? Node.Kind.Array : Node.Kind.Object,
                Names = parent.Names?.ToArray(), Children = parent.Values.ToArray() }, 2);
        }

        public override void Flush() { }
        public override void WriteStartObject() { base.WriteStartObject(); Begin(true); }
        public override void WriteStartArray() { base.WriteStartArray(); Begin(false); }
        public override void WriteEndObject() { base.WriteEndObject(); End(); }
        public override void WriteEndArray() { base.WriteEndArray(); End(); }

        public override void WritePropertyName(string name)
        {
            base.WritePropertyName(name);
            string escaped = Escape(name);
            parents.Peek().Names.Add(escaped);
            maximumJsonBytes += 3 + Encoding.UTF8.GetByteCount(escaped);
        }
        public override void WritePropertyName(string name, bool escape) => WritePropertyName(name);

        // Most identifiers are unescaped ASCII. Preserve Json.NET's exact
        // escape sequence for user strings, control characters and Unicode.
        private static string Escape(string value)
        {
            foreach (char c in value)
                if (c < ' ' || c >= 127 || c == '"' || c == '\\') {
                    string quoted = JsonConvert.ToString(value);
                    return quoted.Substring(1, quoted.Length - 2);
                }
            return value;
        }

        public override void WriteNull() { base.WriteNull(); Add(Null, 4); }
        public override void WriteValue(bool value) { base.WriteValue(value); Add(value ? True : False, 5); }
        private void Integer(long value) => Add((ulong)value < 256 ? SmallIntegers[(int)value] :
            new Node { Type = Node.Kind.Integer, Integer = value }, 20);
        public override void WriteValue(int value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(long value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(uint value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(short value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(ushort value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(byte value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(sbyte value) { base.WriteValue(value); Integer(value); }
        public override void WriteValue(ulong value)
        {
            base.WriteValue(value);
            if (value <= long.MaxValue) Integer((long)value); else supported = false;
        }
        public override void WriteValue(double value)
        {
            base.WriteValue(value);
            if (double.IsNaN(value) || double.IsInfinity(value)) { supported = false; return; }
            Add(new Node { Type = Node.Kind.Float, Bits = ReplayNumbers.ToBits(value) }, 32);
        }
        public override void WriteValue(float value)
        {
            base.WriteValue(value);
            // Json.NET formats Float32 before promoting it to a replay number.
            if (float.IsNaN(value) || float.IsInfinity(value)) { supported = false; return; }
            Add(Node.ParseNumber(JsonConvert.ToString(value)), 32);
        }
        public override void WriteValue(string value)
        {
            if (value == null) { WriteNull(); return; }
            base.WriteValue(value);
            string escaped = Escape(value);
            Add(new Node { Type = Node.Kind.String, Raw = escaped }, 2L + Encoding.UTF8.GetByteCount(escaped));
        }
        public override void WriteValue(byte[] bytes)
        {
            if (bytes == null) { WriteNull(); return; }
            base.WriteValue(bytes);
            if (Field is "Coverage" or "GroundTrailRows" or "GroundTrailVisibility" or "BattleMarks" or "BattleMarkVisibility" or "Discovery")
                Add(new Node { Type = Node.Kind.Blob, Bytes = bytes }, 2L + 4L * ((bytes.Length + 2L) / 3));
            else
                Add(new Node { Type = Node.Kind.String, Raw = Convert.ToBase64String(bytes) }, 2L + 4L * ((bytes.Length + 2L) / 3));
        }

        // Extend the fast path only for shapes emitted by the replay schema.
        public override void WriteValue(decimal value) { base.WriteValue(value); supported = false; }
        public override void WriteValue(char value) { base.WriteValue(value); supported = false; }
        public override void WriteValue(DateTime value) { base.WriteValue(value); supported = false; }
        public override void WriteValue(DateTimeOffset value) { base.WriteValue(value); supported = false; }
        public override void WriteValue(Guid value) { base.WriteValue(value); supported = false; }
        public override void WriteValue(TimeSpan value) { base.WriteValue(value); supported = false; }
        public override void WriteValue(Uri value) { base.WriteValue(value); supported = false; }
        public override void WriteRawValue(string json) { base.WriteRawValue(json); supported = false; }
        public override void WriteUndefined() { base.WriteUndefined(); supported = false; }
    }
}

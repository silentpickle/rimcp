#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace RiMCP.Bridge
{
    // What the router itself needs of a request's JSON body, read in one pass: its top-level keys and the fields every
    // command may carry. The handler reads its own fields from the same text.
    internal sealed class RequestEnvelope
    {
        public const string ExpectedLoadIdKey = "expectedLoadId";
        public const string RequestIdKey = "requestId";
        private const string PreviewKey = "preview";
        private const string TypeAttribute = "type";
        // Where the JSON reader keeps a key that is no XML name.
        private const string KeyAttribute = "item";

        private readonly HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);

        // Why the body can't be read, or null. The other fields then hold what came before the fault.
        public string? Error { get; private set; }
        public string? ExpectedLoadId { get; private set; }
        public string? RequestId { get; private set; }
        public bool Preview { get; private set; }

        public IEnumerable<string> Keys
        {
            get { return keys; }
        }

        private RequestEnvelope()
        {
        }

        public static RequestEnvelope Read(string? body)
        {
            RequestEnvelope envelope = new RequestEnvelope();
            if (string.IsNullOrWhiteSpace(body))
            {
                return envelope;
            }
            // The reader runs past its own bounds on some broken arrays.
            try
            {
                using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(body), XmlDictionaryReaderQuotas.Max))
                {
                    envelope.Error = envelope.ReadBody(reader);
                }
            }
            catch (Exception ex) when (ex is XmlException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is IndexOutOfRangeException)
            {
                envelope.Error = ex.Message;
            }
            // A body that can't be read is never taken for a preview, so it stays on a change's path.
            envelope.Preview &= envelope.Error == null;
            return envelope;
        }

        private string? ReadBody(XmlDictionaryReader reader)
        {
            reader.MoveToContent();
            string? type = reader.GetAttribute(TypeAttribute);
            if (type == "null")
            {
                return null;
            }
            if (type != "object")
            {
                return "expected an object.";
            }
            reader.ReadStartElement();
            while (reader.NodeType == XmlNodeType.Element)
            {
                string? refusal = ReadField(reader);
                if (refusal != null)
                {
                    return refusal;
                }
            }
            reader.ReadEndElement();
            return null;
        }

        private string? ReadField(XmlDictionaryReader reader)
        {
            string key = reader.GetAttribute(KeyAttribute) ?? reader.LocalName;
            bool first = keys.Add(key);
            switch (key)
            {
                case PreviewKey:
                    // Given twice it is no preview; the handler refuses it.
                    Preview = ReadFlag(reader) && first;
                    return null;
                case ExpectedLoadIdKey:
                    ExpectedLoadId = ReadText(reader);
                    return first ? null : Repeated(key);
                case RequestIdKey:
                    RequestId = ReadText(reader);
                    return first ? null : Repeated(key);
                default:
                    reader.Skip();
                    return null;
            }
        }

        private static string Repeated(string key)
        {
            return "'" + key + "' is given twice.";
        }

        private static string? ReadText(XmlDictionaryReader reader)
        {
            bool isNull = reader.GetAttribute(TypeAttribute) == "null";
            string text = reader.ReadElementContentAsString();
            return isNull ? null : text;
        }

        // As the serializer reads a flag; anything else is no preview, and the handler refuses it.
        private static bool ReadFlag(XmlDictionaryReader reader)
        {
            string? type = reader.GetAttribute(TypeAttribute);
            if (type == "object" || type == "array")
            {
                reader.Skip();
                return false;
            }
            string text = reader.ReadElementContentAsString().Trim();
            return text == "true" || text == "1";
        }
    }
}

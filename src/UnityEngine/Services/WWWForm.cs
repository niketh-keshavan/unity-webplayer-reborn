// UnityEngine shim: WWWForm (documented Unity API semantics).
// Fields only -> application/x-www-form-urlencoded (percent-encoded, space as %20).
// Any binary part -> multipart/form-data with a generated boundary (text fields included).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UnityEngine
{
    public class WWWForm
    {
        private sealed class Field
        {
            public string Name;
            public string Value;
            public Encoding Enc;
        }

        private sealed class Binary
        {
            public string Name;
            public byte[] Content;
            public string FileName;
            public string MimeType;
        }

        private readonly List<Field> _fields = new List<Field>();
        private readonly List<Binary> _binaries = new List<Binary>();
        private readonly string _boundary;

        public WWWForm()
        {
            _boundary = "UWP" + Guid.NewGuid().ToString("N");
        }

        public void AddField(string field, string value)
        {
            AddField(field, value, Encoding.UTF8);
        }

        public void AddField(string field, string value, Encoding e)
        {
            if (field == null) throw new ArgumentNullException("field");
            _fields.Add(new Field { Name = field, Value = value ?? string.Empty, Enc = e ?? Encoding.UTF8 });
        }

        public void AddField(string field, int value)
        {
            AddField(field, value.ToString(CultureInfo.InvariantCulture), Encoding.UTF8);
        }

        public void AddBinaryData(string field, byte[] contents)
        {
            AddBinaryData(field, contents, null, null);
        }

        public void AddBinaryData(string field, byte[] contents, string fileName)
        {
            AddBinaryData(field, contents, fileName, null);
        }

        public void AddBinaryData(string field, byte[] contents, string fileName, string mimeType)
        {
            if (field == null) throw new ArgumentNullException("field");
            _binaries.Add(new Binary
            {
                Name = field,
                Content = contents ?? new byte[0],
                FileName = fileName,
                MimeType = string.IsNullOrEmpty(mimeType) ? "application/octet-stream" : mimeType
            });
        }

        /// <summary>Encoded request body.</summary>
        public byte[] data
        {
            get
            {
                return _binaries.Count == 0 ? BuildUrlEncoded() : BuildMultipart();
            }
        }

        /// <summary>Request headers the body requires (Content-Type).</summary>
        public Dictionary<string, string> headers
        {
            get
            {
                Dictionary<string, string> h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                h["Content-Type"] = _binaries.Count == 0
                    ? "application/x-www-form-urlencoded"
                    : "multipart/form-data; boundary=" + _boundary;
                return h;
            }
        }

        internal static string PercentEncode(string s, Encoding e)
        {
            byte[] bytes = e.GetBytes(s);
            StringBuilder sb = new StringBuilder(bytes.Length);
            foreach (byte b in bytes)
            {
                char c = (char)b;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
                    c == '-' || c == '_' || c == '.' || c == '~')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('%');
                    sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        }

        private byte[] BuildUrlEncoded()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Field f in _fields)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(PercentEncode(f.Name, f.Enc));
                sb.Append('=');
                sb.Append(PercentEncode(f.Value, f.Enc));
            }
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private byte[] BuildMultipart()
        {
            List<byte> outBytes = new List<byte>();
            string dash = "--" + _boundary + "\r\n";
            foreach (Field f in _fields)
            {
                Append(outBytes, dash);
                Append(outBytes, "Content-Disposition: form-data; name=\"" + f.Name + "\"\r\n\r\n");
                outBytes.AddRange(f.Enc.GetBytes(f.Value));
                Append(outBytes, "\r\n");
            }
            foreach (Binary b in _binaries)
            {
                Append(outBytes, dash);
                string disp = "Content-Disposition: form-data; name=\"" + b.Name + "\"";
                if (b.FileName != null) disp += "; filename=\"" + b.FileName + "\"";
                Append(outBytes, disp + "\r\n");
                Append(outBytes, "Content-Type: " + b.MimeType + "\r\n\r\n");
                outBytes.AddRange(b.Content);
                Append(outBytes, "\r\n");
            }
            Append(outBytes, "--" + _boundary + "--\r\n");
            return outBytes.ToArray();
        }

        private static void Append(List<byte> target, string s)
        {
            target.AddRange(Encoding.UTF8.GetBytes(s));
        }
    }
}

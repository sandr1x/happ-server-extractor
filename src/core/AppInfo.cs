using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HappServerExtractorCore
{
    public static class AppInfo
    {
        public const string Version = "2.3.2";
        public const string AppName = "Happ Server Extractor";
    }

    public class CoreCallException : InvalidOperationException
    {
        public readonly string MessageRu;
        public readonly string MessageEn;

        public CoreCallException(string ru, string en)
            : base(!string.IsNullOrEmpty(ru) ? ru : (en ?? ""))
        {
            MessageRu = !string.IsNullOrEmpty(ru) ? ru : (en ?? "");
            MessageEn = !string.IsNullOrEmpty(en) ? en : (ru ?? "");
        }
    }

    public static class CoreError
    {
        private const string RuKey = "HappCoreError_Ru";
        private const string EnKey = "HappCoreError_En";

        public static T Attach<T>(T ex, string ru, string en) where T : Exception
        {
            if (ex != null)
            {
                ex.Data[RuKey] = ru ?? "";
                ex.Data[EnKey] = en ?? "";
            }
            return ex;
        }

        public static InvalidOperationException InvalidOp(string ru, string en)
        {
            return Attach(new InvalidOperationException(ru ?? ""), ru, en);
        }

        public static string GetRu(Exception ex)
        {
            if (ex == null)
                return "";
            CoreCallException cce = ex as CoreCallException;
            if (cce != null)
                return cce.MessageRu ?? "";
            if (ex.Data != null && ex.Data.Contains(RuKey))
            {
                string val = ex.Data[RuKey] as string;
                if (!string.IsNullOrEmpty(val))
                    return val;
            }
            return ex.Message ?? "";
        }

        public static string GetEn(Exception ex)
        {
            if (ex == null)
                return "";
            CoreCallException cce = ex as CoreCallException;
            if (cce != null)
                return cce.MessageEn ?? "";
            if (ex.Data != null && ex.Data.Contains(EnKey))
            {
                string val = ex.Data[EnKey] as string;
                if (!string.IsNullOrEmpty(val))
                    return val;
            }
            return ex.Message ?? "";
        }
    }

    public static class AppLogger
    {
        private static readonly object _sync = new object();
        private static string _logsDir = null;
        private static bool _enabled = false;

        public static void Configure(string logsDir, bool enableFileLogging)
        {
            lock (_sync)
            {
                _logsDir = logsDir;
                _enabled = enableFileLogging;
            }
        }

        public static void Info(string component, string message)
        {
            Write("INFO", component, message);
        }

        public static void Warning(string component, string message)
        {
            Write("WARNING", component, message);
        }

        public static void Error(string component, string message)
        {
            Write("ERROR", component, message);
        }

        public static void Debug(string component, string message)
        {
            // Keep extractor.log clean like Python INFO level
        }

        private static void Write(string level, string component, string message)
        {
            lock (_sync)
            {
                if (!_enabled || string.IsNullOrEmpty(_logsDir))
                    return;
                try
                {
                    if (!Directory.Exists(_logsDir))
                        Directory.CreateDirectory(_logsDir);
                    string logFile = Path.Combine(_logsDir, "extractor.log");
                    string line = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} [{1}] HappExtractor.{2}: {3}",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss,fff", CultureInfo.InvariantCulture),
                        level,
                        component,
                        message ?? "");
                    using (StreamWriter sw = new StreamWriter(logFile, true, new UTF8Encoding(false)))
                    {
                        sw.WriteLine(line);
                    }
                }
                catch { }
            }
        }

        public static int CleanLogs(string logsDir)
        {
            lock (_sync)
            {
                int count = 0;
                if (!string.IsNullOrEmpty(logsDir) && Directory.Exists(logsDir))
                {
                    string[] files;
                    try
                    {
                        files = Directory.GetFiles(logsDir);
                    }
                    catch
                    {
                        return 0;
                    }
                    for (int i = 0; i < files.Length; i++)
                    {
                        try
                        {
                            File.Delete(files[i]);
                            count++;
                        }
                        catch { }
                    }
                }
                return count;
            }
        }
    }

    public static class JsonUtil
    {
        private const int MaxDepth = 96;

        public static object Parse(string json)
        {
            if (json == null)
                throw new FormatException("JSON string is null.");
            Parser p = new Parser(json);
            object val = p.ParseValue(0);
            p.SkipWhitespace();
            if (!p.IsEnd)
                throw new FormatException("Unexpected trailing characters in JSON.");
            return val;
        }

        public static Dictionary<string, object> ParseDict(string json)
        {
            object obj = Parse(json);
            Dictionary<string, object> d = obj as Dictionary<string, object>;
            if (d == null)
                throw new FormatException("Expected JSON object.");
            return d;
        }

        public static string Stringify(object value, bool indent)
        {
            StringBuilder sb = new StringBuilder(256);
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value, bool indent, int depth)
        {
            if (depth > MaxDepth)
            {
                sb.Append("null");
                return;
            }
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            string s = value as string;
            if (s != null)
            {
                WriteString(sb, s);
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            if (value is int)
            {
                sb.Append(((int)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long)
            {
                sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is uint)
            {
                sb.Append(((uint)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is ulong)
            {
                sb.Append(((ulong)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is short)
            {
                sb.Append(((short)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is byte)
            {
                sb.Append(((byte)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                double dv = (double)value;
                if (double.IsNaN(dv) || double.IsInfinity(dv))
                {
                    sb.Append("null");
                }
                else
                {
                    string numStr = dv.ToString("R", CultureInfo.InvariantCulture);
                    if (numStr.IndexOf('.') == -1 && numStr.IndexOf('e') == -1 && numStr.IndexOf('E') == -1)
                        numStr = numStr + ".0";
                    sb.Append(numStr);
                }
                return;
            }
            if (value is float)
            {
                float fv = (float)value;
                if (float.IsNaN(fv) || float.IsInfinity(fv))
                    sb.Append("null");
                else
                    sb.Append(fv.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is decimal)
            {
                sb.Append(((decimal)value).ToString(CultureInfo.InvariantCulture));
                return;
            }

            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                WriteDictionary(sb, dict, indent, depth);
                return;
            }

            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                WriteArray(sb, enumerable, indent, depth);
                return;
            }

            WriteString(sb, value.ToString());
        }

        private static void WriteDictionary(StringBuilder sb, IDictionary dict, bool indent, int depth)
        {
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry entry in dict)
            {
                if (!first)
                    sb.Append(',');
                first = false;
                if (indent)
                {
                    sb.Append('\n');
                    AppendIndent(sb, depth + 1);
                }
                WriteString(sb, entry.Key != null ? entry.Key.ToString() : "");
                sb.Append(indent ? ": " : ":");
                WriteValue(sb, entry.Value, indent, depth + 1);
            }
            if (!first && indent)
            {
                sb.Append('\n');
                AppendIndent(sb, depth);
            }
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable items, bool indent, int depth)
        {
            sb.Append('[');
            bool first = true;
            foreach (object item in items)
            {
                if (!first)
                    sb.Append(',');
                first = false;
                if (indent)
                {
                    sb.Append('\n');
                    AppendIndent(sb, depth + 1);
                }
                WriteValue(sb, item, indent, depth + 1);
            }
            if (!first && indent)
            {
                sb.Append('\n');
                AppendIndent(sb, depth);
            }
            sb.Append(']');
        }

        private static void AppendIndent(StringBuilder sb, int depth)
        {
            for (int i = 0; i < depth; i++)
                sb.Append("  ");
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string _s;
            private readonly int _len;
            private int _pos;

            public Parser(string s)
            {
                _s = s;
                _len = s.Length;
                _pos = 0;
            }

            public bool IsEnd
            {
                get { return _pos >= _len; }
            }

            public void SkipWhitespace()
            {
                while (_pos < _len)
                {
                    char c = _s[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                        _pos++;
                    else
                        break;
                }
            }

            public object ParseValue(int depth)
            {
                if (depth > MaxDepth)
                    throw new FormatException("JSON nesting depth exceeded.");
                SkipWhitespace();
                if (_pos >= _len)
                    throw new FormatException("Unexpected end of JSON.");

                char c = _s[_pos];
                if (c == '{') return ParseObject(depth + 1);
                if (c == '[') return ParseArray(depth + 1);
                if (c == '"') return ParseString();
                if (c == 't') return ParseLiteral("true", true);
                if (c == 'f') return ParseLiteral("false", false);
                if (c == 'n') return ParseLiteral("null", null);
                if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();

                throw new FormatException("Unexpected character '" + c + "' at position " + _pos);
            }

            private Dictionary<string, object> ParseObject(int depth)
            {
                Dictionary<string, object> dict = new Dictionary<string, object>();
                _pos++; // '{'
                SkipWhitespace();
                if (_pos < _len && _s[_pos] == '}')
                {
                    _pos++;
                    return dict;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (_pos >= _len || _s[_pos] != '"')
                        throw new FormatException("Expected property name string in JSON object.");
                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _len || _s[_pos] != ':')
                        throw new FormatException("Expected ':' after property name.");
                    _pos++;
                    object val = ParseValue(depth);
                    dict[key] = val;
                    SkipWhitespace();
                    if (_pos >= _len)
                        throw new FormatException("Unterminated JSON object.");
                    char sep = _s[_pos];
                    if (sep == '}')
                    {
                        _pos++;
                        return dict;
                    }
                    if (sep != ',')
                        throw new FormatException("Expected ',' or '}' in JSON object.");
                    _pos++;
                }
            }

            private List<object> ParseArray(int depth)
            {
                List<object> list = new List<object>();
                _pos++; // '['
                SkipWhitespace();
                if (_pos < _len && _s[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (true)
                {
                    object val = ParseValue(depth);
                    list.Add(val);
                    SkipWhitespace();
                    if (_pos >= _len)
                        throw new FormatException("Unterminated JSON array.");
                    char sep = _s[_pos];
                    if (sep == ']')
                    {
                        _pos++;
                        return list;
                    }
                    if (sep != ',')
                        throw new FormatException("Expected ',' or ']' in JSON array.");
                    _pos++;
                }
            }

            private string ParseString()
            {
                _pos++; // '"'
                StringBuilder sb = new StringBuilder();
                while (_pos < _len)
                {
                    char c = _s[_pos++];
                    if (c == '"')
                        return sb.ToString();
                    if (c == '\\')
                    {
                        if (_pos >= _len)
                            throw new FormatException("Unterminated escape sequence.");
                        char esc = _s[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 > _len)
                                    throw new FormatException("Invalid unicode escape.");
                                int code = ParseHex4(_s, _pos);
                                _pos += 4;
                                sb.Append((char)code);
                                break;
                            default:
                                throw new FormatException("Invalid escape character '\\" + esc + "'.");
                        }
                    }
                    else if (c < 0x20)
                    {
                        throw new FormatException("Unescaped control character in JSON string.");
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private static int ParseHex4(string s, int offset)
            {
                int val = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = s[offset + i];
                    int d;
                    if (c >= '0' && c <= '9') d = c - '0';
                    else if (c >= 'a' && c <= 'f') d = 10 + (c - 'a');
                    else if (c >= 'A' && c <= 'F') d = 10 + (c - 'A');
                    else throw new FormatException("Invalid hex digit in unicode escape.");
                    val = (val << 4) | d;
                }
                return val;
            }

            private object ParseLiteral(string literal, object result)
            {
                if (_pos + literal.Length > _len)
                    throw new FormatException("Invalid literal.");
                for (int i = 0; i < literal.Length; i++)
                {
                    if (_s[_pos + i] != literal[i])
                        throw new FormatException("Invalid literal.");
                }
                _pos += literal.Length;
                return result;
            }

            private object ParseNumber()
            {
                int start = _pos;
                bool isFloat = false;

                if (_s[_pos] == '-')
                    _pos++;
                if (_pos >= _len)
                    throw new FormatException("Invalid number.");

                if (_s[_pos] == '0')
                {
                    _pos++;
                }
                else if (_s[_pos] >= '1' && _s[_pos] <= '9')
                {
                    while (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                        _pos++;
                }
                else
                {
                    throw new FormatException("Invalid number.");
                }

                if (_pos < _len && _s[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    if (_pos >= _len || _s[_pos] < '0' || _s[_pos] > '9')
                        throw new FormatException("Invalid fractional number.");
                    while (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                        _pos++;
                }

                if (_pos < _len && (_s[_pos] == 'e' || _s[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (_pos < _len && (_s[_pos] == '+' || _s[_pos] == '-'))
                        _pos++;
                    if (_pos >= _len || _s[_pos] < '0' || _s[_pos] > '9')
                        throw new FormatException("Invalid exponent in number.");
                    while (_pos < _len && _s[_pos] >= '0' && _s[_pos] <= '9')
                        _pos++;
                }

                string raw = _s.Substring(start, _pos - start);
                if (!isFloat)
                {
                    long lval;
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out lval))
                    {
                        if (lval >= int.MinValue && lval <= int.MaxValue)
                            return (int)lval;
                        return lval;
                    }
                }

                double dval;
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dval))
                    return dval;

                throw new FormatException("Invalid numeric value: " + raw);
            }
        }

        // Typed accessor helpers for Dictionary<string, object>
        public static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            if (d != null && d.ContainsKey(key))
                return d[key] as Dictionary<string, object>;
            return null;
        }

        public static IList GetList(Dictionary<string, object> d, string key)
        {
            if (d != null && d.ContainsKey(key))
                return d[key] as IList;
            return null;
        }

        public static string GetStr(Dictionary<string, object> d, string key, string fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                object v = d[key];
                if (v is bool)
                    return ((bool)v) ? "True" : "False";
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try
                {
                    return Convert.ToInt32(d[key], CultureInfo.InvariantCulture);
                }
                catch { }
            }
            return fallback;
        }

        public static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try
                {
                    return Convert.ToDouble(d[key], CultureInfo.InvariantCulture);
                }
                catch { }
            }
            return fallback;
        }

        public static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                object v = d[key];
                if (v is bool)
                    return (bool)v;
                if (v is int)
                    return ((int)v) != 0;
                if (v is long)
                    return ((long)v) != 0L;
                string s = v as string;
                if (s != null)
                {
                    string low = s.Trim().ToLowerInvariant();
                    if (low == "true" || low == "1" || low == "yes") return true;
                    if (low == "false" || low == "0" || low == "no" || low == "") return false;
                }
                try
                {
                    return Convert.ToBoolean(v, CultureInfo.InvariantCulture);
                }
                catch { }
            }
            return fallback;
        }
    }
}

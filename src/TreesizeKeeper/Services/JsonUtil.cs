using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TreesizeKeeper.Services
{
    /// <summary>Small dependency-free JSON helpers (string quoting + flat parser for settings).</summary>
    public static class JsonUtil
    {
        public static string Quote(string value)
        {
            if (value == null) return "null";
            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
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
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string QuoteArray(IEnumerable<string> values)
        {
            if (values == null) return "[]";
            var sb = new StringBuilder();
            sb.Append('[');
            bool first = true;
            foreach (string v in values)
            {
                if (!first) sb.Append(", ");
                first = false;
                sb.Append(Quote(v));
            }
            sb.Append(']');
            return sb.ToString();
        }

        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var parser = new Parser(json);
            return parser.ParseValue();
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;

            public Parser(string s)
            {
                _s = s;
                _i = 0;
            }

            private void SkipWs()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            public object ParseValue()
            {
                SkipWs();
                if (_i >= _s.Length) return null;
                char c = _s[_i];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't') { Expect("true"); return true; }
                if (c == 'f') { Expect("false"); return false; }
                if (c == 'n') { Expect("null"); return null; }
                return ParseNumber();
            }

            private void Expect(string literal)
            {
                if (_i + literal.Length > _s.Length || string.CompareOrdinal(_s, _i, literal, 0, literal.Length) != 0)
                    throw new FormatException("Invalid JSON literal at " + _i);
                _i += literal.Length;
            }

            private Dictionary<string, object> ParseObject()
            {
                var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                _i++; // {
                while (true)
                {
                    SkipWs();
                    if (_i >= _s.Length) throw new FormatException("Unterminated object");
                    if (_s[_i] == '}') { _i++; break; }
                    string key = ParseString();
                    SkipWs();
                    if (_i >= _s.Length || _s[_i] != ':') throw new FormatException("Expected ':' at " + _i);
                    _i++;
                    object val = ParseValue();
                    dict[key] = val;
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == '}') { _i++; break; }
                    throw new FormatException("Expected ',' or '}' at " + _i);
                }
                return dict;
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                _i++; // [
                while (true)
                {
                    SkipWs();
                    if (_i >= _s.Length) throw new FormatException("Unterminated array");
                    if (_s[_i] == ']') { _i++; break; }
                    list.Add(ParseValue());
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == ']') { _i++; break; }
                    throw new FormatException("Expected ',' or ']' at " + _i);
                }
                return list;
            }

            private string ParseString()
            {
                if (_s[_i] != '"') throw new FormatException("Expected string at " + _i);
                _i++;
                var sb = new StringBuilder();
                while (_i < _s.Length)
                {
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (_i >= _s.Length) throw new FormatException("Unterminated escape");
                        char e = _s[_i++];
                        switch (e)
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
                                if (_i + 4 > _s.Length) throw new FormatException("Bad unicode escape");
                                int code;
                                if (!int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                    throw new FormatException("Bad unicode escape");
                                sb.Append((char)code);
                                _i += 4;
                                break;
                            default:
                                sb.Append(e);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated string");
            }

            private object ParseNumber()
            {
                int start = _i;
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') _i++;
                    else break;
                }
                if (_i == start) throw new FormatException("Invalid JSON value at " + start);
                string token = _s.Substring(start, _i - start);
                double d;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                {
                    if (token.IndexOf('.') < 0 && token.IndexOf('e') < 0 && token.IndexOf('E') < 0)
                    {
                        long l;
                        if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
                    }
                    return d;
                }
                throw new FormatException("Invalid number: " + token);
            }
        }
    }
}

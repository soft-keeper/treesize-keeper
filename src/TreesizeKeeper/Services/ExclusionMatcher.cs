using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TreesizeKeeper.Services
{
    /// <summary>
    /// Matches exclusion rules against file/folder names and full paths.
    /// Supported forms:
    ///   node_modules          name (glob wildcards * and ? allowed)
    ///   *.tmp                 file name glob
    ///   Windows\WinSxS        relative path fragment
    ///   D:\Temp\build         rooted path prefix
    /// </summary>
    public sealed class ExclusionMatcher
    {
        private readonly List<Regex> _nameRules = new List<Regex>();
        private readonly List<Regex> _relativePathRules = new List<Regex>();
        private readonly List<Regex> _rootedPathRules = new List<Regex>();

        public ExclusionMatcher(IEnumerable<string> patterns)
        {
            if (patterns == null) return;
            foreach (string raw in patterns)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                foreach (string piece in raw.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string p = piece.Trim().Trim('"').Replace('/', '\\');
                    if (p.Length == 0 || p.StartsWith("#", StringComparison.Ordinal)) continue;
                    if (p.Length > 3) p = p.TrimEnd('\\');

                    bool rooted = Regex.IsMatch(p, @"^[A-Za-z]:\\") || p.StartsWith(@"\\", StringComparison.Ordinal);
                    bool hasSeparator = p.IndexOf('\\') >= 0;

                    if (rooted)
                    {
                        string body = GlobToRegex(p, true);
                        if (p.EndsWith("*", StringComparison.Ordinal) || p.EndsWith("?", StringComparison.Ordinal))
                            _rootedPathRules.Add(NewRegex("^" + body));
                        else
                            _rootedPathRules.Add(NewRegex("^" + body + @"(\\|$)"));
                    }
                    else if (hasSeparator)
                    {
                        string trimmed = p.TrimStart('\\');
                        _relativePathRules.Add(NewRegex(@"(^|\\)" + GlobToRegex(trimmed, false) + @"(\\|$)"));
                    }
                    else
                    {
                        _nameRules.Add(NewRegex("^" + GlobToRegex(p, false) + "$"));
                    }
                }
            }
        }

        public bool HasRules
        {
            get { return _nameRules.Count + _relativePathRules.Count + _rootedPathRules.Count > 0; }
        }

        public bool IsExcluded(string name, string fullPath)
        {
            for (int i = 0; i < _nameRules.Count; i++)
            {
                if (_nameRules[i].IsMatch(name)) return true;
            }
            if (fullPath == null) return false;
            for (int i = 0; i < _relativePathRules.Count; i++)
            {
                if (_relativePathRules[i].IsMatch(fullPath)) return true;
            }
            for (int i = 0; i < _rootedPathRules.Count; i++)
            {
                if (_rootedPathRules[i].IsMatch(fullPath)) return true;
            }
            return false;
        }

        private static Regex NewRegex(string pattern)
        {
            return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static string GlobToRegex(string glob, bool rootedGlob)
        {
            var sb = new StringBuilder(glob.Length * 2);
            for (int i = 0; i < glob.Length; i++)
            {
                char c = glob[i];
                if (c == '*')
                {
                    if (i + 1 < glob.Length && glob[i + 1] == '*')
                    {
                        sb.Append(".*");
                        i++;
                    }
                    else
                    {
                        // Within a single name a star does not cross a directory separator
                        sb.Append(rootedGlob && i == glob.Length - 1 ? ".*" : "[^\\\\]*");
                    }
                }
                else if (c == '?')
                {
                    sb.Append("[^\\\\]");
                }
                else
                {
                    sb.Append(Regex.Escape(c.ToString()));
                }
            }
            return sb.ToString();
        }
    }
}

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DGame.Tests
{
    /// <summary>
    /// 找出直接写给玩家的中文字符串常量：赋值给 .text、文案与提示接口的参数、G.R("中文")，
    /// 以及两种中转写法：=> 后面直接跟中文常量（switch 表达式的分支、表达式体成员），
    /// 把本文件里声明为 string 的变量传给 G.R（记为“G.R(变量名)”，文案要改成文本 ID）。
    /// 只做词法扫描，不解析类型；其他经变量中转的文案不在范围内。
    /// </summary>
    public static class PlayerTextScanner
    {
        private static readonly HashSet<string> s_textCalls = new HashSet<string>
            { "SetText", "ShowTipsUI", "ShowErrorTipsUI", "ShowWaitingUI", "ShowComTipsUI" };

        private struct Token
        {
            public string Text;
            public int Line;
            public bool IsString;
        }

        public static List<(int line, string text)> Find(string source)
        {
            var tokens = new List<Token>();
            int pos = 0, line = 1;
            Lex(source, ref pos, ref line, tokens, false);

            var hits = new SortedSet<int>();
            var variables = new Dictionary<int, string>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].IsString) continue;
                if (IsTextAssignment(tokens, i)) Collect(tokens, i + 1, false, hits);
                else if (IsTextCall(tokens, i))
                {
                    Collect(tokens, i + 2, true, hits);
                    if (tokens[i].Text == "R" && IsStringVariable(tokens, i + 2))
                    {
                        hits.Add(i + 2);
                        variables[i + 2] = "G.R(" + tokens[i + 2].Text + ")";
                    }
                }
                else if (tokens[i].Text == "=" && At(tokens, i + 1) == ">" && i + 2 < tokens.Count &&
                         tokens[i + 2].IsString && HasChinese(tokens[i + 2].Text))
                    hits.Add(i + 2);
            }
            return hits.Select(i => (tokens[i].Line, variables.TryGetValue(i, out string text) ? text : tokens[i].Text)).ToList();
        }

        private static bool HasChinese(string text) => text.Any(c => c >= '㐀' && c <= '鿿');

        // G.R(name) 或 G.R(name, ...)，且本文件里有 string name 的声明（参数、局部变量或字段）。
        private static bool IsStringVariable(List<Token> tokens, int i)
        {
            string name = At(tokens, i);
            string after = At(tokens, i + 1);
            if (name == null || !(char.IsLetter(name[0]) || name[0] == '_') || (after != ")" && after != ",")) return false;
            for (int j = 1; j < tokens.Count; j++)
                if (At(tokens, j) == name && At(tokens, j - 1) == "string") return true;
            return false;
        }

        private static string At(List<Token> tokens, int i) =>
            i >= 0 && i < tokens.Count && !tokens[i].IsString ? tokens[i].Text : null;

        // x.text = ... 或 x.text += ...，不含 == 比较
        private static bool IsTextAssignment(List<Token> tokens, int i)
        {
            if (tokens[i].Text != "text" || At(tokens, i - 1) != ".") return false;
            int assign = At(tokens, i + 1) == "+" ? i + 2 : i + 1;
            return At(tokens, assign) == "=" && At(tokens, assign + 1) != "=";
        }

        private static bool IsTextCall(List<Token> tokens, int i)
        {
            if (At(tokens, i + 1) != "(") return false;
            if (s_textCalls.Contains(tokens[i].Text)) return true;
            return tokens[i].Text == "R" && At(tokens, i - 1) == "." && At(tokens, i - 2) == "G";
        }

        // 调用收集到配对的右括号；赋值收集到本语句的分号。
        private static void Collect(List<Token> tokens, int start, bool isCall, SortedSet<int> hits)
        {
            int depth = isCall ? 1 : 0;
            for (int i = start; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.IsString)
                {
                    if (HasChinese(token.Text)) hits.Add(i);
                    continue;
                }
                if (token.Text == "(" || token.Text == "[" || token.Text == "{") depth++;
                else if (token.Text == ")" || token.Text == "]" || token.Text == "}")
                {
                    if (--depth <= 0 && (isCall || depth < 0)) return;
                }
                else if (token.Text == ";" && depth == 0) return;
            }
        }

        private static void Lex(string s, ref int pos, ref int line, List<Token> tokens, bool inHole)
        {
            int braces = 0;
            while (pos < s.Length)
            {
                char c = s[pos];
                char next = pos + 1 < s.Length ? s[pos + 1] : '\0';
                if (c == '\n') { line++; pos++; }
                else if (char.IsWhiteSpace(c)) pos++;
                else if (c == '/' && next == '/') { while (pos < s.Length && s[pos] != '\n') pos++; }
                else if (c == '/' && next == '*')
                {
                    for (pos += 2; pos < s.Length && !(s[pos] == '*' && pos + 1 < s.Length && s[pos + 1] == '/'); pos++)
                        if (s[pos] == '\n') line++;
                    pos += 2;
                }
                else if (c == '\'')
                {
                    for (pos++; pos < s.Length && s[pos] != '\''; pos++)
                        if (s[pos] == '\\') pos++;
                    pos++;
                }
                else if (c == '"') { pos++; LexString(s, ref pos, ref line, tokens, false, false); }
                else if (c == '@' && next == '"') { pos += 2; LexString(s, ref pos, ref line, tokens, true, false); }
                else if (c == '$' && next == '"') { pos += 2; LexString(s, ref pos, ref line, tokens, false, true); }
                else if ((c == '$' && next == '@' || c == '@' && next == '$') && pos + 2 < s.Length && s[pos + 2] == '"')
                {
                    pos += 3;
                    LexString(s, ref pos, ref line, tokens, true, true);
                }
                else if (char.IsLetter(c) || c == '_')
                {
                    int start = pos;
                    while (pos < s.Length && (char.IsLetterOrDigit(s[pos]) || s[pos] == '_')) pos++;
                    tokens.Add(new Token { Text = s.Substring(start, pos - start), Line = line });
                }
                else
                {
                    if (inHole && c == '}' && braces == 0) return;
                    if (c == '{') braces++;
                    else if (c == '}') braces--;
                    tokens.Add(new Token { Text = c.ToString(), Line = line });
                    pos++;
                }
            }
        }

        // pos 位于开引号之后。插值字符串按空洞切成多段文本，空洞内的表达式照常切词。
        private static void LexString(string s, ref int pos, ref int line, List<Token> tokens, bool verbatim, bool interpolated)
        {
            var text = new StringBuilder();
            int startLine = line;

            void Flush(List<Token> output, int atLine)
            {
                if (text.Length > 0) output.Add(new Token { Text = text.ToString(), Line = atLine, IsString = true });
                text.Clear();
            }

            while (pos < s.Length)
            {
                char c = s[pos];
                char next = pos + 1 < s.Length ? s[pos + 1] : '\0';
                if (c == '"')
                {
                    if (verbatim && next == '"') { text.Append('"'); pos += 2; continue; }
                    pos++;
                    break;
                }
                if (!verbatim && c == '\\')
                {
                    if (next == 'u' && pos + 5 < s.Length && int.TryParse(s.Substring(pos + 2, 4), NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture, out int code))
                    {
                        text.Append((char)code);
                        pos += 6;
                    }
                    else
                    {
                        text.Append(next);
                        pos += 2;
                    }
                    continue;
                }
                if (interpolated && (c == '{' || c == '}'))
                {
                    if (next == c) { text.Append(c); pos += 2; continue; }
                    if (c == '{')
                    {
                        Flush(tokens, startLine);
                        pos++;
                        Lex(s, ref pos, ref line, tokens, true);
                        pos++;
                        startLine = line;
                        continue;
                    }
                }
                if (c == '\n') line++;
                text.Append(c);
                pos++;
            }
            Flush(tokens, startLine);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using CursorlessVisualStudio.Core.Engine;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace CursorlessVisualStudio.Core
{
    /// <summary>
    /// Lightweight JavaScript lexical captures for Cursorless. Visual Studio's JavaScript editor
    /// does not expose a Roslyn syntax tree, so this scanner recognises comments, strings,
    /// delimiter groups, collection items, function forms and classes without treating delimiters
    /// inside strings or comments as syntax. It is deliberately not a complete ECMAScript parser.
    /// </summary>
    public static class JavaScriptLanguageCaptures
    {
        private sealed class Token
        {
            public string Text = "";
            public int Start;
            public int End;
            public string Kind = "";
        }

        public static LanguageCaptures Create(string text, TextDocument document)
        {
            var scopes = new List<ScopeCapture>();
            var iterations = new List<IterationCapture>();
            var tokens = new List<Token>();
            var fragments = new List<Range>();

            Range R(int start, int end) => new Range(document.PositionAt(start), document.PositionAt(end));
            void Add(string type, int start, int end, Range? domain = null, Range? leading = null,
                Range? trailing = null, Range? removal = null) =>
                scopes.Add(new ScopeCapture(type, R(start, end), domain, removal, leading, trailing));

            // Lex first, so braces and parentheses in comments and quoted strings cannot affect pairing.
            for (var i = 0; i < text.Length;)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                var start = i;
                if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '/')
                {
                    i += 2;
                    while (i < text.Length && text[i] != '\r' && text[i] != '\n') i++;
                    Add("comment", start, i);
                    fragments.Add(R(start, i));
                    tokens.Add(new Token { Text = text.Substring(start, i - start), Start = start, End = i, Kind = "comment" });
                    continue;
                }
                if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i = Math.Min(text.Length, i + 2);
                    Add("comment", start, i);
                    fragments.Add(R(start, i));
                    tokens.Add(new Token { Text = text.Substring(start, i - start), Start = start, End = i, Kind = "comment" });
                    continue;
                }
                if (text[i] == '\'' || text[i] == '"' || text[i] == '`')
                {
                    var quote = text[i++];
                    while (i < text.Length)
                    {
                        if (text[i] == '\\') { i = Math.Min(text.Length, i + 2); continue; }
                        if (text[i++] == quote) break;
                    }
                    Add("string", start, i);
                    Add("textFragment", Math.Min(start + 1, i), i > start + 1 && text[i - 1] == quote ? i - 1 : i, R(start, i));
                    tokens.Add(new Token { Text = text.Substring(start, i - start), Start = start, End = i, Kind = "string" });
                    continue;
                }
                if (char.IsLetter(text[i]) || text[i] == '_' || text[i] == '$')
                {
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '$')) i++;
                    tokens.Add(new Token { Text = text.Substring(start, i - start), Start = start, End = i, Kind = "identifier" });
                    continue;
                }
                if (char.IsDigit(text[i]))
                {
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '.' || text[i] == '_')) i++;
                    tokens.Add(new Token { Text = text.Substring(start, i - start), Start = start, End = i, Kind = "number" });
                    continue;
                }
                i++;
                tokens.Add(new Token { Text = text.Substring(start, 1), Start = start, End = i, Kind = "punctuation" });
            }

            var pairs = new Dictionary<int, int>();
            var stack = new Stack<int>();
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Kind != "punctuation") continue;
                if (token.Text == "(" || token.Text == "[" || token.Text == "{") stack.Push(i);
                else if (token.Text == ")" || token.Text == "]" || token.Text == "}")
                {
                    if (stack.Count == 0) continue;
                    var open = stack.Peek();
                    var expected = token.Text == ")" ? "(" : token.Text == "]" ? "[" : "{";
                    if (tokens[open].Text != expected) continue;
                    stack.Pop();
                    pairs[open] = i;
                }
            }

            foreach (var pair in pairs)
            {
                var open = tokens[pair.Key];
                var close = tokens[pair.Value];
                var interiorStart = open.End;
                var interiorEnd = close.Start;
                Add("interior", interiorStart, interiorEnd, R(open.Start, close.End));

                var previous = pair.Key > 0 ? tokens[pair.Key - 1].Text : "";
                var isObject = open.Text == "{" && (previous == "=" || previous == "(" || previous == "[" ||
                    previous == "," || previous == ":" || previous == "return" || previous == "of");
                var isBlock = open.Text == "{" && !isObject;
                var scope = open.Text == "[" ? "list" : open.Text == "(" ? "argumentList" : isObject ? "map" : "interior";
                if (scope != "interior") Add(scope, open.Start, close.End);
                if (isBlock) iterations.Add(new IterationCapture("statement", R(interiorStart, interiorEnd), R(open.Start, close.End)));

                if (open.Text == "(")
                {
                    var argumentStart = interiorStart;
                    var depth = 0;
                    for (var j = pair.Key + 1; j < pair.Value; j++)
                    {
                        var current = tokens[j];
                        if (current.Text == "(" || current.Text == "[" || current.Text == "{") depth++;
                        else if (current.Text == ")" || current.Text == "]" || current.Text == "}") depth--;
                        if (current.Text != "," || depth != 0) continue;
                        if (argumentStart < current.Start)
                            Add("argumentOrParameter", argumentStart, current.Start, R(open.Start, close.End));
                        argumentStart = current.End;
                    }
                    if (argumentStart < interiorEnd)
                        Add("argumentOrParameter", argumentStart, interiorEnd, R(open.Start, close.End));
                }

                if (open.Text == "{" || open.Text == "[")
                {
                    var itemStart = interiorStart;
                    var depth = 0;
                    for (var j = pair.Key + 1; j < pair.Value; j++)
                    {
                        var current = tokens[j];
                        if (current.Text == "{" || current.Text == "[" || current.Text == "(") depth++;
                        else if (current.Text == "}" || current.Text == "]" || current.Text == ")") depth--;
                        if (current.Text != "," || depth != 0) continue;
                        if (itemStart < current.Start)
                            Add("collectionItem", itemStart, current.Start, R(open.Start, close.End),
                                itemStart > interiorStart ? R(itemStart - 1, itemStart) : (Range?)null, R(current.Start, current.End));
                        itemStart = current.End;
                    }
                    if (itemStart < interiorEnd)
                        Add("collectionItem", itemStart, interiorEnd, R(open.Start, close.End),
                            itemStart > interiorStart ? R(itemStart - 1, itemStart) : (Range?)null);

                    if (isObject)
                    {
                        for (var j = pair.Key + 1; j < pair.Value; j++)
                        {
                            if (tokens[j].Text != ":" || j == pair.Key + 1) continue;
                            var key = tokens[j - 1];
                            Add("collectionKey", key.Start, key.End, R(open.Start, close.End));
                            if (j + 1 < pair.Value)
                            {
                                var valueEnd = j + 1;
                                while (valueEnd < pair.Value && tokens[valueEnd].Text != ",") valueEnd++;
                                var end = valueEnd < pair.Value ? tokens[valueEnd].Start : interiorEnd;
                                Add("value", tokens[j + 1].Start, end, R(open.Start, close.End));
                            }
                        }
                    }
                }
            }

            // Identifier, call, class and function captures. These are lexical approximations;
            // delimiter pairing above supplies the reliable structural ranges.
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Kind != "identifier") continue;
                if (i > 0 && tokens[i - 1].Text == ".") continue;
                if (i > 0 && (tokens[i - 1].Text == "const" || tokens[i - 1].Text == "let" || tokens[i - 1].Text == "var"))
                    Add("name", token.Start, token.End);
                if (i + 1 < tokens.Count && tokens[i + 1].Text == "(")
                {
                    Add("functionCallee", token.Start, token.End);
                    if (pairs.TryGetValue(i + 1, out var closeIndex))
                        Add("functionCall", token.Start, tokens[closeIndex].End);
                }
                if (token.Text == "class" && i + 1 < tokens.Count)
                {
                    var name = tokens[i + 1];
                    Add("name", name.Start, name.End);
                    var body = i + 2;
                    while (body < tokens.Count && tokens[body].Text != "{") body++;
                    if (pairs.TryGetValue(body, out var classEnd))
                    {
                        Add("class", token.Start, tokens[classEnd].End);
                        iterations.Add(new IterationCapture("statement", R(tokens[body].End, tokens[classEnd].Start)));
                    }
                }
                if (token.Text == "function")
                {
                    var nameIndex = i + 1;
                    if (nameIndex < tokens.Count && tokens[nameIndex].Text == "*") nameIndex++;
                    var isNamed = nameIndex < tokens.Count && tokens[nameIndex].Kind == "identifier";
                    var paren = isNamed ? nameIndex + 1 : nameIndex;
                    while (paren < tokens.Count && tokens[paren].Text != "(") paren++;
                    if (paren < tokens.Count && pairs.TryGetValue(paren, out var closeParen))
                    {
                        var body = closeParen + 1;
                        while (body < tokens.Count && tokens[body].Text != "{") body++;
                        if (pairs.TryGetValue(body, out var closeBody))
                        {
                            Add(isNamed ? "namedFunction" : "anonymousFunction", token.Start, tokens[closeBody].End);
                            if (isNamed) Add("name", tokens[nameIndex].Start, tokens[nameIndex].End);
                        }
                    }
                }
            }

            // Arrow functions: find the nearest parameter start and the expression/block end.
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Text != "=" || i + 1 >= tokens.Count || tokens[i + 1].Text != ">") continue;
                var startIndex = i > 0 && tokens[i - 1].Text == ")" ? pairs.FirstOrDefault(p => p.Value == i - 1).Key : Math.Max(0, i - 1);
                var bodyIndex = i + 2;
                if (bodyIndex >= tokens.Count) continue;
                var end = tokens[bodyIndex].End;
                if (pairs.TryGetValue(bodyIndex, out var pairedBody)) end = tokens[pairedBody].End;
                else
                {
                    var j = bodyIndex;
                    while (j + 1 < tokens.Count && tokens[j + 1].Text != "," && tokens[j + 1].Text != ";" && tokens[j + 1].Text != ")") j++;
                    end = tokens[j].End;
                }
                Add("anonymousFunction", tokens[startIndex].Start, end);
            }

            var supported = new[]
            {
                "statement", "name", "value", "class", "namedFunction", "interior", "string", "textFragment",
                "comment", "anonymousFunction", "functionCall", "functionCallee", "map", "list",
                "collectionKey", "collectionItem", "argumentList", "argumentOrParameter"
            };
            return new LanguageCaptures(fragments, Array.Empty<Range>(),
                codeScopes: new CodeScopes(supported, scopes, iterations));
        }
    }
}

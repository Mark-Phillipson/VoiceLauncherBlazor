using System.Collections.Generic;
using System.Linq;
using CursorlessVisualStudio.Core.Engine;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace CursorlessVisualStudio.Core
{
    /// <summary>
    /// The pair-matching captures that Cursorless's C# tree-sitter queries (queries/csharp.scm)
    /// produce, computed from a Roslyn syntax tree instead.
    /// </summary>
    public static class CSharpLanguageCaptures
    {
        private static readonly HashSet<SyntaxKind> ComparisonAndShiftOperators = new HashSet<SyntaxKind>
        {
            SyntaxKind.MinusGreaterThanToken, SyntaxKind.LessThanToken, SyntaxKind.LessThanLessThanToken,
            SyntaxKind.LessThanEqualsToken, SyntaxKind.GreaterThanToken, SyntaxKind.GreaterThanEqualsToken,
            SyntaxKind.GreaterThanGreaterThanToken,
        };

        public static LanguageCaptures Create(SyntaxTree tree, TextDocument document)
        {
            var root = tree.GetRoot();
            var fragments = new List<Range>();
            var disqualified = new List<Range>();

            foreach (var token in root.DescendantTokens(descendIntoTrivia: false))
            {
                // Strings: the text between the quotes ("...", or @"..." for verbatim strings). Like the
                // upstream queries, raw and interpolated strings are not fragments.
                if (token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.Utf8StringLiteralToken))
                {
                    var text = token.Text;
                    var closing = text.LastIndexOf('"');
                    if (text.StartsWith("@\"") && closing >= 2)
                        fragments.Add(Span(document, token.SpanStart + 2, token.SpanStart + closing));
                    else if (text.StartsWith("\"") && !text.StartsWith("\"\"\"") && closing >= 1)
                        fragments.Add(Span(document, token.SpanStart + 1, token.SpanStart + closing));
                }

                if (IsDisqualified(token)) disqualified.Add(Span(document, token.SpanStart, token.Span.End));
            }

            // Comments. Each "///" line is its own comment in tree-sitter, so split documentation comments by line.
            foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false))
            {
                if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                    fragments.Add(Span(document, trivia.Span.Start, trivia.Span.End));
                else if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                {
                    var start = document.PositionAt(trivia.FullSpan.Start);
                    var end = document.PositionAt(trivia.FullSpan.End);
                    for (var line = start.Line; line <= end.Line; line++)
                    {
                        var lineRange = document.LineRange(line);
                        var from = line == start.Line ? start : lineRange.Start;
                        var text = document.LineText(line);
                        var indent = line == start.Line ? from.Character : text.Length - text.TrimStart().Length;
                        var to = line == end.Line ? Position.Min(end, lineRange.End) : lineRange.End;
                        var commentStart = new Position(line, indent);
                        if (commentStart < to) fragments.Add(new Range(commentStart, to));
                    }
                }
            }

            return new LanguageCaptures(fragments, disqualified, codeScopes: CSharpCodeScopes.Create(tree, document));
        }

        private static bool IsDisqualified(SyntaxToken token)
        {
            switch (token.Parent)
            {
                case BinaryExpressionSyntax binary when binary.OperatorToken == token:
                case RelationalPatternSyntax pattern when pattern.OperatorToken == token:
                case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.PointerMemberAccessExpression) && access.OperatorToken == token:
                    return ComparisonAndShiftOperators.Contains(token.Kind());
                case AssignmentExpressionSyntax assignment when assignment.OperatorToken == token:
                    return token.IsKind(SyntaxKind.LessThanLessThanEqualsToken) || token.IsKind(SyntaxKind.GreaterThanGreaterThanEqualsToken);
                case LambdaExpressionSyntax lambda when lambda.ArrowToken == token:
                    return true;
                default:
                    return false;
            }
        }

        private static Range Span(TextDocument document, int start, int end) => new Range(document.PositionAt(start), document.PositionAt(end));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using CursorlessVisualStudio.Core.Engine;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using MSXML;

namespace CursorlessVisualStudio
{
    /// <summary>Inserts Talon's already-resolved community snippet using Visual Studio's native expansion engine.</summary>
    internal static class CursorlessSnippetInserter
    {
        private static readonly ConditionalWeakTable<IWpfTextView, ExpansionClient> ActiveClients =
            new ConditionalWeakTable<IWpfTextView, ExpansionClient>();
        private static readonly Guid StandardEditorCommandSet =
            new Guid("1496A755-94DE-11D0-8C3F-00C04FC2AAE2");

        public static void Insert(IWpfTextView view, SnippetInsertionRequest request)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var snapshot = view.TextBuffer.CurrentSnapshot;
            var start = snapshot.GetLineFromLineNumber(request.InsertionRange.Start.Line);
            var end = snapshot.GetLineFromLineNumber(request.InsertionRange.End.Line);
            if (request.InsertionRange.Start.Character < 0 || request.InsertionRange.Start.Character > start.Length
                || request.InsertionRange.End.Character < 0 || request.InsertionRange.End.Character > end.Length)
                throw new InvalidOperationException("The snippet insertion range is outside the document.");
            var startOffset = start.Start.Position + request.InsertionRange.Start.Character;
            var endOffset = end.Start.Position + request.InsertionRange.End.Character;
            if (endOffset < startOffset)
                throw new InvalidOperationException("The snippet insertion range is invalid.");

            view.VisualElement.Focus();
            view.Caret.MoveTo(new SnapshotPoint(snapshot, startOffset));

            var componentModel = ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel)) as IComponentModel
                ?? throw new InvalidOperationException("Visual Studio's component model is unavailable.");
            var adapters = componentModel.GetService<IVsEditorAdaptersFactoryService>()
                ?? throw new InvalidOperationException("Visual Studio's editor adapter service is unavailable.");
            var viewAdapter = adapters.GetViewAdapter(view)
                ?? throw new InvalidOperationException("The current editor view has no Visual Studio adapter.");
            if (viewAdapter.GetBuffer(out var textLines) < 0 || textLines == null)
                throw new InvalidOperationException("The current editor buffer is unavailable.");
            if (!(textLines is IVsExpansion expansion))
                throw new NotSupportedException("This Visual Studio editor does not expose native snippet expansion.");

            var xml = ToVisualStudioSnippetXml(request);
            var snippetNode = ParseSnippetXml(xml);
            var languageResult = textLines.GetLanguageServiceID(out var languageGuid);
            if (languageResult < 0) MarshalError(languageResult);

            if (ActiveClients.TryGetValue(view, out var previousClient))
                previousClient.Dispose();
            var client = new ExpansionClient(viewAdapter, view);
            if (viewAdapter.AddCommandFilter(client, out var nextTarget) < 0)
                throw new InvalidOperationException("Visual Studio could not install the snippet navigation command filter.");
            client.SetNextTarget(nextTarget);
            ActiveClients.Add(view, client);

            try
            {
                var result = expansion.InsertSpecificExpansion(
                    snippetNode,
                    new TextSpan
                    {
                        iStartLine = start.LineNumber,
                        iStartIndex = startOffset - start.Start.Position,
                        iEndLine = end.LineNumber,
                        iEndIndex = endOffset - end.Start.Position
                    },
                    client,
                    languageGuid,
                    null,
                    out var session);
                if (result < 0) MarshalError(result);
                client.SetSession(session);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private static void MarshalError(int hresult)
        {
            System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hresult);
        }

        private static IXMLDOMNode ParseSnippetXml(string xml)
        {
            var domType = Type.GetTypeFromProgID("MSXML2.DOMDocument.6.0");
            if (domType == null || Activator.CreateInstance(domType) is not IXMLDOMDocument dom)
                throw new InvalidOperationException("MSXML 6.0 is required for Visual Studio snippet insertion.");
            if (!dom.loadXML(xml))
                throw new InvalidOperationException("Visual Studio rejected the generated snippet XML.");
            return dom;
        }

        private static string ToVisualStudioSnippetXml(SnippetInsertionRequest request)
        {
            const string escapedBackslash = "\\u0001";
            const string escapedDollar = "\\u0002";
            var source = request.Body.Replace(@"\\", escapedBackslash).Replace(@"\$", escapedDollar);
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            var fieldOrder = new List<string>();
            var nextNamedField = 1;
            var maxNumericField = Regex.Matches(source, @"(?<!\\)\$\{?(\d+)")
                .Cast<Match>().Select(match => int.TryParse(match.Groups[1].Value, out var value) ? value : 0)
                .DefaultIfEmpty(0).Max();

            var expression = new Regex(
                @"(?<!\\)\$\{(?<number>\d+)(?::(?<numberDefault>[^}]*))?\}|(?<!\\)\$(?<simpleNumber>\d+)|(?<!\\)\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(?::(?<nameDefault>[^}]*))?\}|(?<!\\)\$(?<simpleName>[A-Za-z_][A-Za-z0-9_]*)",
                RegexOptions.Compiled);

            var body = expression.Replace(source, match =>
            {
                var number = match.Groups["number"].Success ? match.Groups["number"].Value
                    : match.Groups["simpleNumber"].Success ? match.Groups["simpleNumber"].Value : null;
                if (number != null)
                {
                    if (request.Substitutions.TryGetValue(number, out var replacement))
                        return replacement;
                    // Visual Studio reserves the literal $end$ marker for the final
                    // caret position. It remains dollar-delimited even when the Code
                    // element uses a custom delimiter for named literal fields.
                    if (number == "0") return "$end$";
                    var defaultValue = match.Groups["numberDefault"].Success ? match.Groups["numberDefault"].Value : string.Empty;
                    var id = "cursorlessField" + number;
                    AddField(fields, fieldOrder, id, defaultValue);
                    return "~" + id + "~";
                }

                var name = match.Groups["name"].Success ? match.Groups["name"].Value : match.Groups["simpleName"].Value;
                if (request.Substitutions.TryGetValue(name, out var substituted))
                    return substituted;
                var namedDefault = match.Groups["nameDefault"].Success ? match.Groups["nameDefault"].Value : string.Empty;
                if (!fields.ContainsKey(name))
                {
                    var id = "cursorlessField" + (maxNumericField + nextNamedField++);
                    AddField(fields, fieldOrder, id, namedDefault);
                    fields[name] = id;
                }
                return "~" + fields[name] + "~";
            });

            if (!body.Contains("$end$")) body += "$end$";
            body = body.Replace(escapedBackslash, "\\").Replace(escapedDollar, "$");
            var language = request.LanguageId == "javascript" || request.LanguageId == "javascriptreact" ? "JavaScript"
                : request.LanguageId == "typescript" || request.LanguageId == "typescriptreact" ? "TypeScript"
                : request.LanguageId == "html" ? "XML"
                : request.LanguageId == "python" ? "Python"
                : request.LanguageId == "csharp" ? "CSharp" : "text";

            var builder = new StringBuilder();
            builder.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            builder.Append("<CodeSnippets xmlns=\"http://schemas.microsoft.com/VisualStudio/2005/CodeSnippet\">");
            builder.Append("<CodeSnippet Format=\"1.0.0\"><Header><Title>Cursorless community snippet</Title></Header><Snippet>");
            if (fieldOrder.Count > 0)
            {
                builder.Append("<Declarations>");
                foreach (var id in fieldOrder.OrderBy(value => int.Parse(value.Substring("cursorlessField".Length))))
                {
                    builder.Append("<Literal><ID>").Append(SecurityElement.Escape(id))
                        .Append("</ID><Default>").Append(SecurityElement.Escape(fields[id]))
                        .Append("</Default></Literal>");
                }
                builder.Append("</Declarations>");
            }
            builder.Append("<Code Language=\"").Append(language).Append("\" Delimiter=\"~\"><![CDATA[")
                .Append(body.Replace("]]>", "]]]]><![CDATA[>"))
                .Append("]]></Code></Snippet></CodeSnippet></CodeSnippets>");
            return builder.ToString();
        }

        private static void AddField(IDictionary<string, string> fields, ICollection<string> order, string id, string defaultValue)
        {
            if (fields.ContainsKey(id)) return;
            fields[id] = defaultValue;
            order.Add(id);
        }

        private sealed class ExpansionClient : IVsExpansionClient, IOleCommandTarget
        {
            private readonly IVsTextView viewAdapter;
            private readonly IWpfTextView view;
            private IOleCommandTarget? nextTarget;
            private IVsExpansionSession? session;
            private bool disposed;
            private bool ended;

            public ExpansionClient(IVsTextView viewAdapter, IWpfTextView view)
            {
                this.viewAdapter = viewAdapter;
                this.view = view;
            }

            public void SetNextTarget(IOleCommandTarget target) => nextTarget = target;

            public void SetSession(IVsExpansionSession? value)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (ended)
                {
                    Dispose();
                    return;
                }
                session = value;
                if (session == null) Dispose();
            }

            public int EndExpansion()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                ended = true;
                session = null;
                Dispose();
                return VSConstants.S_OK;
            }

            public int FormatSpan(IVsTextLines pBuffer, TextSpan[] ts) => VSConstants.S_OK;
            public int GetExpansionFunction(IXMLDOMNode xmlFunctionNode, string bstrFieldName, out IVsExpansionFunction pFunc)
            { pFunc = null!; return VSConstants.E_NOTIMPL; }
            public int IsValidKind(IVsTextLines pBuffer, TextSpan[] ts, string bstrKind, out int pfIsValidKind)
            { pfIsValidKind = 1; return VSConstants.S_OK; }
            public int IsValidType(IVsTextLines pBuffer, TextSpan[] ts, string[] rgTypes, int iCountTypes, out int pfIsValidType)
            { pfIsValidType = 1; return VSConstants.S_OK; }
            public int OnAfterInsertion(IVsExpansionSession pSession) => VSConstants.S_OK;
            public int OnBeforeInsertion(IVsExpansionSession pSession) => VSConstants.S_OK;
            public int OnItemChosen(string pszTitle, string pszPath) => VSConstants.S_OK;
            public int PositionCaretForEditing(IVsTextLines pBuffer, TextSpan[] ts) => VSConstants.S_OK;

            public int QueryStatus(ref Guid commandGroup, uint commandCount, OLECMD[] commands, IntPtr commandText)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (session != null && commandGroup == StandardEditorCommandSet)
                {
                    for (var i = 0; i < commandCount; i++)
                    {
                        var id = (VSConstants.VSStd2KCmdID)commands[i].cmdID;
                        if (id != VSConstants.VSStd2KCmdID.TAB && id != VSConstants.VSStd2KCmdID.BACKTAB
                            && id != VSConstants.VSStd2KCmdID.RETURN && id != VSConstants.VSStd2KCmdID.CANCEL)
                            return ForwardQueryStatus(ref commandGroup, commandCount, commands, commandText);
                    }
                    for (var i = 0; i < commandCount; i++)
                        commands[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
                    return VSConstants.S_OK;
                }
                return ForwardQueryStatus(ref commandGroup, commandCount, commands, commandText);
            }

            private int ForwardQueryStatus(ref Guid commandGroup, uint commandCount, OLECMD[] commands, IntPtr commandText)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (nextTarget != null)
                    return nextTarget.QueryStatus(ref commandGroup, commandCount, commands, commandText);
                return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
            }

            public int Exec(ref Guid commandGroup, uint commandId, uint executionOptions, IntPtr input, IntPtr output)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (session != null && commandGroup == StandardEditorCommandSet)
                {
                    var id = (VSConstants.VSStd2KCmdID)commandId;
                    if (id == VSConstants.VSStd2KCmdID.TAB)
                        return session.GoToNextExpansionField(1);
                    if (id == VSConstants.VSStd2KCmdID.BACKTAB)
                        return session.GoToPreviousExpansionField();
                    if (id == VSConstants.VSStd2KCmdID.RETURN || id == VSConstants.VSStd2KCmdID.CANCEL)
                    {
                        var result = session.EndCurrentExpansion(0);
                        if (result == VSConstants.S_OK) Dispose();
                        return result;
                    }
                }
                if (nextTarget != null)
                    return nextTarget.Exec(ref commandGroup, commandId, executionOptions, input, output);
                return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
            }

            public void Dispose()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (disposed) return;
                disposed = true;
                var activeSession = session;
                session = null;
                if (activeSession != null)
                    activeSession.EndCurrentExpansion(0);
                viewAdapter.RemoveCommandFilter(this);
                ActiveClients.Remove(view);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using EngineRange = CursorlessVisualStudio.Core.Engine.Range;
using EngineSelection = CursorlessVisualStudio.Core.Engine.Selection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Threading;

namespace CursorlessVisualStudio
{
    internal sealed class HatViewManager : IDisposable
    {
        internal const double HatSpace = 8;
        private readonly IWpfTextView view;
        private readonly HatSettings settings;
        private readonly IAdornmentLayer layer;
        private readonly DispatcherTimer timer;
        private readonly JoinableTaskCollection tasks;
        private readonly JoinableTaskFactory taskFactory;
        private CancellationTokenSource? pending;
        private SyntaxTree? syntaxTree;
        private SourceText? sourceText;
        private ITextSnapshot? syntaxSnapshot;
        private TokenHatMap? map;
        private ITextSnapshot? mapSnapshot;
        private IReadOnlyList<HatTarget> previousTargets = Array.Empty<HatTarget>();
        private ITextSnapshot? previousSnapshot;
        private ITextSnapshot? translatedSnapshot;
        private IReadOnlyList<HatTarget> translatedTargets = Array.Empty<HatTarget>();
        private TokenHatMap? phraseMap;
        private ITextSnapshot? phraseSnapshot;
        private DateTime phraseSignal;
        private long revision;
        private long refreshRequestedAt;
        private bool disposed;
        private bool postLayoutRefreshQueued;
        private string? lastWarning;

        public string Status { get; private set; } = "Cursorless: waiting for editor layout.";

        public HatViewManager(IWpfTextView view, HatSettings settings)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            this.view = view;
            this.settings = settings;
            tasks = ThreadHelper.JoinableTaskContext.CreateCollection();
            taskFactory = ThreadHelper.JoinableTaskContext.CreateFactory(tasks);
            layer = view.GetAdornmentLayer(HatViewProvider.LayerName);
            timer = new DispatcherTimer(DispatcherPriority.Background, view.VisualElement.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(35)
            };
            timer.Tick += OnTick;
            view.LayoutChanged += OnLayoutChanged;
            view.TextBuffer.Changed += OnBufferChanged;
            view.TextBuffer.ContentTypeChanged += OnContentTypeChanged;
            view.Closed += OnClosed;
            view.GotAggregateFocus += OnFocus;
            view.VisualElement.IsVisibleChanged += OnVisibilityChanged;
            settings.Changed += OnSettingsChanged;
            VSColorTheme.ThemeChanged += OnThemeChanged;
            Schedule();
        }

        public void Select(HatMark mark, long expectedRevision)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || !settings.Enabled || map == null || mapSnapshot != view.TextSnapshot
                || mapSnapshot != view.TextBuffer.CurrentSnapshot || revision != expectedRevision)
                throw new InvalidOperationException("The visible hats changed. Close the dialog and try again.");
            var target = map.GetTarget(mark);
            var span = new SnapshotSpan(mapSnapshot, target.TokenSpan.Start, target.TokenSpan.Length);
            view.VisualElement.Focus();
            view.Caret.MoveTo(span.Start);
            view.Selection.Select(span, isReversed: false);
        }

        /// <summary>
        /// Runs a spoken Cursorless command. When Talon signalled the start of the phrase, the hats
        /// that were on screen at that moment are used, so a target cannot silently change while the
        /// phrase is being recognised. All edits form a single undo step.
        /// </summary>
        public void ExecuteSpoken(SpokenCommand command)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || !settings.Enabled)
                throw new InvalidOperationException("Cursorless hats are switched off in Visual Studio.");
            CapturePrePhraseMap();
            var spokenMap = map;
            var spokenSnapshot = mapSnapshot;
            if (command.UsePrePhraseSnapshot && phraseMap != null && phraseSnapshot != null)
            {
                spokenMap = phraseMap;
                spokenSnapshot = phraseSnapshot;
            }
            if (spokenMap == null || spokenSnapshot == null)
                throw new InvalidOperationException("The hats are still being redrawn. Try again.");

            var snapshot = view.TextBuffer.CurrentSnapshot;
            var useSpaces = view.Options.GetOptionValue(DefaultOptions.ConvertTabsToSpacesOptionId);
            var indentSize = view.Options.GetOptionValue(DefaultOptions.IndentSizeOptionId);
            var indentUnit = useSpaces ? new string(' ', Math.Max(1, indentSize)) : "\t";
            var document = new TextDocument(snapshot.GetText(), indentUnit);
            var broker = view.GetMultiSelectionBroker();
            var selections = broker.AllSelections.Select(selection => new EngineSelection(
                document.PositionAt(selection.AnchorPoint.TranslateTo(snapshot).Position.Position),
                document.PositionAt(selection.ActivePoint.TranslateTo(snapshot).Position.Position))).ToList();
            var hats = new SnapshotHats(spokenMap, spokenSnapshot, snapshot, document);
            var languageId = LanguageId(snapshot);
            // Pairs respect C# strings, comments, and operators. Other text files are matched as
            // plain text, which approximates Cursorless's CSS, XML, and Markdown syntax rules.
            var captures = languageId == "csharp"
                ? CSharpLanguageCaptures.Create(snapshot == syntaxSnapshot && syntaxTree != null ? syntaxTree
                    : CSharpSyntaxTree.ParseText(SourceText.From(document.Text), new CSharpParseOptions(LanguageVersion.Preview)), document)
                : languageId == "html"
                    ? HtmlLanguageCaptures.Create(document.Text, document)
                    : languageId == "javascript" || languageId == "typescript"
                        || languageId == "javascriptreact" || languageId == "typescriptreact"
                        ? JavaScriptLanguageCaptures.Create(document.Text, document)
                        : LanguageCaptures.None;
            var result = CursorlessEngine.Execute(command.Command,
                new EditorState(document, selections, languageId, captures), hats);

            if (result.ToggleLineBreakpointLines != null)
            {
                ExecuteToggleLineBreakpoints(result.ToggleLineBreakpointLines);
                return;
            }
            if (result.ToggleLineCommentRanges != null)
            {
                ExecuteToggleLineComment(result.ToggleLineCommentRanges);
                return;
            }
            if (result.ToggleBlockCommentRanges != null)
            {
                ExecuteToggleBlockComment(result.ToggleBlockCommentRanges);
                return;
            }
            if (result.SnippetInsertion != null)
            {
                CursorlessSnippetInserter.Insert(view, result.SnippetInsertion);
                return;
            }

            if (result.Edits.Count > 0)
            {
                using (var edit = view.TextBuffer.CreateEdit())
                {
                    foreach (var change in result.Edits)
                    {
                        var start = document.OffsetAt(change.Range.Start);
                        if (!edit.Replace(new Span(start, document.OffsetAt(change.Range.End) - start), change.Text))
                            throw new InvalidOperationException("The document is read-only here.");
                    }
                    snapshot = edit.Apply();
                    if (edit.Canceled) throw new InvalidOperationException("Visual Studio cancelled the edit.");
                }
                if (snapshot.GetText() != result.Document.Text)
                    throw new InvalidOperationException("The edit did not produce the expected text; check the result and undo if needed.");
            }

            var newSelections = result.Selections.Select(selection =>
            {
                var anchor = new SnapshotPoint(snapshot, result.Document.OffsetAt(selection.Anchor));
                var active = new SnapshotPoint(snapshot, result.Document.OffsetAt(selection.Active));
                return new Microsoft.VisualStudio.Text.Selection(anchor, active);
            }).ToList();
            if (newSelections.Count > 0)
            {
                view.VisualElement.Focus();
                broker.SetSelectionRange(newSelections, newSelections[0]);
                view.ViewScroller.EnsureSpanVisible(new SnapshotSpan(newSelections[0].Start.Position, newSelections[0].End.Position));
            }

            // Scrolling actions must not move the caret or change the current selection.
            if (result.ScrollPosition.HasValue)
            {
                var target = new SnapshotPoint(snapshot, result.Document.OffsetAt(result.ScrollPosition.Value));
                if (result.ScrollAlignment == "center")
                {
                    // ViewRelativePosition supports only Top and Bottom. Position the target
                    // halfway down the viewport to achieve the centre alignment.
                    view.DisplayTextLineContainingBufferPosition(target, view.ViewportHeight / 2, ViewRelativePosition.Top);
                }
                else
                {
                    var alignment = result.ScrollAlignment == "top" ? ViewRelativePosition.Top : ViewRelativePosition.Bottom;
                    view.DisplayTextLineContainingBufferPosition(target, 0, alignment);
                }
            }
        }

        /// <summary>The VS Code language id the engine uses; it decides whether "-" joins identifiers.</summary>
        private static string LanguageId(ITextSnapshot snapshot)
        {
            var contentType = snapshot.ContentType;
            if (contentType.IsOfType("CSharp")) return "csharp";
            if (contentType.IsOfType("TypeScript")) return "typescript";
            if (contentType.IsOfType("TSX")) return "typescriptreact";
            if (contentType.IsOfType("JSX")) return "javascriptreact";
            if (contentType.IsOfType("JavaScript")) return "javascript";
            if (contentType.IsOfType("HTML") || contentType.IsOfType("HTMLX") || contentType.IsOfType("HTMLProjection") || contentType.IsOfType("Razor")) return "html";
            if (contentType.IsOfType("SCSS")) return "scss";
            if (contentType.IsOfType("LESS")) return "less";
            if (contentType.IsOfType("CSS")) return "css";
            return "plaintext";
        }

        /// <summary>Toggles native Visual Studio line breakpoints on the requested target lines.</summary>
        private void ExecuteToggleLineBreakpoints(IReadOnlyList<int> lines)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = ServiceProvider.GlobalProvider.GetService(typeof(EnvDTE.DTE)) as EnvDTE.DTE
                ?? throw new InvalidOperationException("Visual Studio's automation service is unavailable.");
            var broker = view.GetMultiSelectionBroker();
            var originalSelections = broker.AllSelections.ToList();
            foreach (var lineNumber in lines.OrderByDescending(line => line))
            {
                var snapshot = view.TextBuffer.CurrentSnapshot;
                if (lineNumber < 0 || lineNumber >= snapshot.LineCount)
                    throw new InvalidOperationException("The breakpoint target line is no longer available.");
                view.VisualElement.Focus();
                view.Caret.MoveTo(snapshot.GetLineFromLineNumber(lineNumber).Start);
                dte.ExecuteCommand("Debug.ToggleBreakpoint");
            }
            if (originalSelections.Count > 0)
                broker.SetSelectionRange(originalSelections, originalSelections[0]);
        }

        /// <summary>Runs Visual Studio's language-aware line-comment command on the requested line runs.</summary>
        private void ExecuteToggleLineComment(IReadOnlyList<EngineRange> ranges)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = ServiceProvider.GlobalProvider.GetService(typeof(EnvDTE.DTE)) as EnvDTE.DTE
                ?? throw new InvalidOperationException("Visual Studio's automation service is unavailable.");
            foreach (var range in ranges.OrderByDescending(item => item.Start.Line))
            {
                var snapshot = view.TextBuffer.CurrentSnapshot;
                var firstLine = snapshot.GetLineFromLineNumber(range.Start.Line);
                var lastLine = snapshot.GetLineFromLineNumber(range.End.Line);
                var span = new SnapshotSpan(firstLine.Start, lastLine.End);
                view.VisualElement.Focus();
                view.Selection.Select(span, isReversed: false);
                dte.ExecuteCommand("Edit.ToggleLineComment");
            }
        }

        /// <summary>Runs Visual Studio's language-aware block-comment editor command on the requested text ranges.</summary>
        private void ExecuteToggleBlockComment(IReadOnlyList<EngineRange> ranges)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var componentModel = ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel)) as IComponentModel
                ?? throw new InvalidOperationException("Visual Studio's component model is unavailable.");
            var adapters = componentModel.GetService<IVsEditorAdaptersFactoryService>()
                ?? throw new InvalidOperationException("Visual Studio's editor adapter service is unavailable.");
            var viewAdapter = adapters.GetViewAdapter(view)
                ?? throw new InvalidOperationException("The current editor view has no Visual Studio adapter.");
            var commandTarget = viewAdapter as IOleCommandTarget
                ?? throw new InvalidOperationException("The current editor view cannot execute Visual Studio editor commands.");

            // EditorConstants.EditorCommandID.ToggleBlockComments (49), in the editor command set.
            var commandGroup = new Guid("160961B3-909D-4B28-9353-A1BEF587B4A6");
            foreach (var range in ranges.OrderByDescending(item => item.Start))
            {
                var snapshot = view.TextBuffer.CurrentSnapshot;
                var firstLine = snapshot.GetLineFromLineNumber(range.Start.Line);
                var lastLine = snapshot.GetLineFromLineNumber(range.End.Line);
                var start = firstLine.Start.Position + range.Start.Character;
                var end = lastLine.Start.Position + range.End.Character;
                var span = new SnapshotSpan(snapshot, start, Math.Max(0, end - start));
                view.VisualElement.Focus();
                view.Selection.Select(span, isReversed: false);
                var result = commandTarget.Exec(
                    ref commandGroup, 49, 0, IntPtr.Zero, IntPtr.Zero);
                if (result < 0) Marshal.ThrowExceptionForHR(result);
            }
        }

        /// <summary>Resolves hats from the map the user saw, translated to the current text.</summary>
        private sealed class SnapshotHats : IHatLookup
        {
            private readonly TokenHatMap map;
            private readonly ITextSnapshot mapSnapshot;
            private readonly ITextSnapshot current;
            private readonly TextDocument document;

            public SnapshotHats(TokenHatMap map, ITextSnapshot mapSnapshot, ITextSnapshot current, TextDocument document)
            {
                this.map = map;
                this.mapSnapshot = mapSnapshot;
                this.current = current;
                this.document = document;
            }

            public bool TryGetToken(string hatStyle, string character, out EngineRange token)
            {
                token = default;
                if (!map.TryGetTarget(CursorlessCommandReader.ParseMark(hatStyle, character), out var target)) return false;
                var spoken = new SnapshotSpan(mapSnapshot, target.TokenSpan.Start, target.TokenSpan.Length);
                var span = spoken.TranslateTo(current, SpanTrackingMode.EdgeExclusive);
                if (span.Length != spoken.Length || span.GetText() != spoken.GetText())
                    throw new InvalidOperationException("The target was edited while the command was being spoken.");
                token = new EngineRange(document.PositionAt(span.Start.Position), document.PositionAt(span.End.Position));
                return true;
            }
        }

        /// <summary>
        /// Keeps the hats that were visible when Talon last signalled the start of a phrase. Called
        /// before the current map is discarded and again when a command arrives.
        /// </summary>
        private void CapturePrePhraseMap()
        {
            var signal = CommandServer.PrePhraseSignal();
            if (signal == phraseSignal) return;
            phraseSignal = signal;
            phraseMap = map;
            phraseSnapshot = mapSnapshot;
        }

        public long CaptureRevision()
        {
            if (map == null) throw new InvalidOperationException("No current hat map is available. Wait for the editor to finish drawing.");
            return revision;
        }

        // The editor removes adornments from every line it re-renders, which happens repeatedly for
        // seconds after an edit as Roslyn re-colours code. Redrawing those lines at once from the
        // current hats, rather than clearing everything and waiting for a refresh, avoids flicker.
        private void OnLayoutChanged(object sender, TextViewLayoutChangedEventArgs args)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || !settings.Enabled) return;
            var targets = TargetsFor(args.NewSnapshot);
            if (targets.Count > 0)
            {
                var light = IsLightBackground();
                foreach (var line in args.NewOrReformattedLines)
                {
                    layer.RemoveAdornmentsByVisualSpan(line.Extent);
                    foreach (var target in targets)
                    {
                        if (target.CharacterPosition >= line.Start.Position && target.CharacterPosition < line.End.Position)
                            AddHat(target, args.NewSnapshot, line, light);
                    }
                }
            }
            var old = args.OldViewState;
            var current = args.NewViewState;
            // Re-colouring alone changes neither the text nor which text is visible.
            var viewportChanged = old.ViewportTop != current.ViewportTop || old.ViewportLeft != current.ViewportLeft
                || old.ViewportWidth != current.ViewportWidth || old.ViewportHeight != current.ViewportHeight;
            if (map == null || args.NewSnapshot != mapSnapshot || viewportChanged)
                QueueRefreshAfterLayout();
        }

        /// <summary>
        /// Coalesces viewport refreshes and runs them only after Visual Studio has completed
        /// the current (possibly nested) layout. This is important for large jumps to the
        /// beginning or end of a document, where several layout events can be raised.
        /// </summary>
        private void QueueRefreshAfterLayout()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || postLayoutRefreshQueued) return;
            postLayoutRefreshQueued = true;
            view.QueuePostLayoutAction(() =>
            {
                postLayoutRefreshQueued = false;
                if (!disposed && !view.IsClosed && settings.Enabled)
                    Schedule();
            });
        }

        /// <summary>The current hats, moved through any edits made since they were computed.</summary>
        private IReadOnlyList<HatTarget> TargetsFor(ITextSnapshot snapshot)
        {
            if (map == null || mapSnapshot == null) return Array.Empty<HatTarget>();
            if (snapshot == mapSnapshot) return map.Targets;
            if (snapshot != translatedSnapshot)
            {
                translatedTargets = TranslatePreviousTargets(snapshot);
                translatedSnapshot = snapshot;
            }
            return translatedTargets;
        }
        private void OnBufferChanged(object sender, TextContentChangedEventArgs args) => QueueRefresh();
        private void OnContentTypeChanged(object sender, ContentTypeChangedEventArgs args) => QueueRefresh();
        private void OnThemeChanged(ThemeChangedEventArgs args) => QueueRefresh();
        private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => QueueRefresh();
        private void OnFocus(object sender, EventArgs args)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ReportStatus();
        }
        private void OnClosed(object sender, EventArgs args)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Dispose();
        }

        private void OnSettingsChanged(object sender, EventArgs args)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Schedule();
            if (!view.IsClosed && !view.InLayout && view.TextViewLines.Count > 0)
            {
                var first = view.TextViewLines.FirstVisibleLine;
                view.DisplayTextLineContainingBufferPosition(first.Start, first.Top - view.ViewportTop, ViewRelativePosition.Top);
            }
        }

        private void QueueRefresh()
        {
            taskFactory.RunAsync(ScheduleAsync).FileAndForget("CursorlessVisualStudio/Schedule");
        }

        private async Task ScheduleAsync()
        {
            await taskFactory.SwitchToMainThreadAsync();
            Schedule();
        }

        private void Schedule()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed) return;
            CapturePrePhraseMap();
            revision++;
            refreshRequestedAt = Stopwatch.GetTimestamp();
            pending?.Cancel();
            timer.Stop();
            // The hats on screen stay until the refresh replaces them in a single step. Commands
            // keep using them (translated through edits), since they are what the user can see.
            if (settings.Enabled) timer.Start();
            else
            {
                map = null;
                layer.RemoveAllAdornments();
                Status = "Cursorless hats are disabled.";
                ReportStatus();
            }
        }

        private void OnTick(object? sender, EventArgs args)
        {
            timer.Stop();
            taskFactory.RunAsync(RefreshAsync).FileAndForget("CursorlessVisualStudio/Refresh");
        }

        private async Task RefreshAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (disposed || !settings.Enabled || !view.VisualElement.IsVisible) return;
            if (view.InLayout)
            {
                // Wait for the current layout to finish instead of repeatedly sampling
                // transient TextViewLines during a large scroll.
                QueueRefreshAfterLayout();
                return;
            }
            var currentRevision = revision;
            var requestedAt = refreshRequestedAt;
            var snapshot = view.TextSnapshot;
            var viewportTop = view.ViewportTop;
            var viewportBottom = view.ViewportBottom;
            var viewportLeft = view.ViewportLeft;
            var viewportRight = view.ViewportRight;
            var isCSharp = snapshot.ContentType.IsOfType("CSharp");
            var visible = GetVisibleSpans(snapshot);
            var retained = TranslatePreviousTargets(snapshot);
            var oldTree = syntaxTree;
            var oldSource = sourceText;
            var oldSnapshot = syntaxSnapshot;
            using (var cancellation = new CancellationTokenSource())
            {
                pending = cancellation;
                try
                {
                    var result = await Task.Run(() =>
                    {
                        var source = snapshot == oldSnapshot && oldSource != null ? oldSource : SourceText.From(snapshot.GetText());
                        if (!isCSharp)
                        {
                            var textHats = TokenHatMap.CreateText(source, visible, retained, cancellation.Token);
                            return (Tree: (SyntaxTree?)null, Source: source, Hats: textHats);
                        }
                        var tree = oldTree;
                        if (tree == null || snapshot != oldSnapshot)
                        {
                            tree = tree == null
                                ? CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: cancellation.Token)
                                : tree.WithChangedText(source);
                        }
                        var hats = TokenHatMap.Create(tree, visible, retained, cancellation.Token);
                        return (Tree: (SyntaxTree?)tree, Source: source, Hats: hats);
                    }, cancellation.Token);
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellation.Token);
                    if (disposed || revision != currentRevision || snapshot != view.TextSnapshot) return;

                    // A large scroll can raise several layout events while Visual Studio is
                    // rebuilding TextViewLines. Do not publish a map calculated from an
                    // intermediate viewport: it could replace the last good hats with an
                    // incomplete (or empty) set. Recheck the visible spans after computation
                    // and retry once the viewport has settled.
                    if (!ViewportIsStable(snapshot, viewportTop, viewportBottom, viewportLeft, viewportRight)
                        || (visible.Count == 0 && snapshot.Length > 0))
                    {
                        QueueRefreshAfterLayout();
                        return;
                    }

                    syntaxTree = result.Tree;
                    sourceText = result.Source;
                    syntaxSnapshot = snapshot;
                    map = result.Hats;
                    mapSnapshot = snapshot;
                    previousSnapshot = snapshot;
                    previousTargets = map.Targets;
                    translatedSnapshot = null;
                    translatedTargets = Array.Empty<HatTarget>();
                    DrawHats();
                    var elapsed = (Stopwatch.GetTimestamp() - requestedAt) * 1000 / Stopwatch.Frequency;
                    Status = $"Cursorless: {map.Targets.Count} visible hats ({elapsed} ms including debounce).";
                    if (map.OmittedTokenCount > 0)
                    {
                        Status += $" WARNING: {map.OmittedTokenCount} targets have no available visible mark; longer targets take priority.";
                        if (Status.Substring(Status.IndexOf("WARNING", StringComparison.Ordinal)) != lastWarning)
                        {
                            lastWarning = Status.Substring(Status.IndexOf("WARNING", StringComparison.Ordinal));
                            ActivityLog.LogWarning(nameof(CursorlessVisualStudio), lastWarning);
                        }
                    }
                    else lastWarning = null;
                    ReportStatus();
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    // A newer layout or edit superseded this snapshot.
                }
                catch (ArgumentException exception)
                {
                    if (!disposed && revision == currentRevision) ReportFailure(exception);
                }
                catch (InvalidOperationException exception)
                {
                    if (!disposed && revision == currentRevision) ReportFailure(exception);
                }
                finally
                {
                    if (ReferenceEquals(pending, cancellation)) pending = null;
                }
            }
        }

        private bool ViewportIsStable(
            ITextSnapshot snapshot,
            double viewportTop,
            double viewportBottom,
            double viewportLeft,
            double viewportRight)
        {
            if (view.IsClosed || view.InLayout || snapshot != view.TextSnapshot || view.TextViewLines.Count == 0)
                return false;

            // TextViewLines can report slightly different character spans at the top and
            // bottom edges while Visual Studio settles its layout. The viewport bounds are
            // the reliable signal that the user has stopped scrolling.
            return Math.Abs(view.ViewportTop - viewportTop) < 0.5
                && Math.Abs(view.ViewportBottom - viewportBottom) < 0.5
                && Math.Abs(view.ViewportLeft - viewportLeft) < 0.5
                && Math.Abs(view.ViewportRight - viewportRight) < 0.5;
        }

        private List<TextSpan> GetVisibleSpans(ITextSnapshot snapshot)
        {
            var spans = new List<TextSpan>();
            foreach (var line in view.TextViewLines)
            {
                // Use the full line bounds rather than TextTop. TextTop is the glyph baseline
                // and can sit just outside the viewport for a partially visible first/last line.
                // The old TextTop +/- 6 filter could therefore discard the only usable lines
                // during a jump to the document boundaries, especially at the final viewport.
                if (line.Bottom <= view.ViewportTop || line.Top >= view.ViewportBottom) continue;

                // Include the complete visible line. Visual Studio clips adornments to the
                // viewport, while using the whole line avoids fragile X-coordinate-to-buffer
                // conversions at the left/right edges and in projection buffers (Razor/HTML).
                var start = line.Start.Position;
                var end = line.End.Position;
                if (end <= start) continue;

                var span = new TextSpan(start, end - start);
                if (spans.Count > 0 && spans[spans.Count - 1].End == span.Start)
                    spans[spans.Count - 1] = TextSpan.FromBounds(spans[spans.Count - 1].Start, span.End);
                else
                    spans.Add(span);
            }
            return spans;
        }

        private IReadOnlyList<HatTarget> TranslatePreviousTargets(ITextSnapshot snapshot)
        {
            if (previousSnapshot == null) return Array.Empty<HatTarget>();
            var retained = new List<HatTarget>();
            foreach (var target in previousTargets)
            {
                var oldSpan = new SnapshotSpan(previousSnapshot, target.TokenSpan.Start, target.TokenSpan.Length);
                var newSpan = oldSpan.TranslateTo(snapshot, SpanTrackingMode.EdgeExclusive);
                if (newSpan.Length == oldSpan.Length && newSpan.GetText() == oldSpan.GetText())
                    retained.Add(new HatTarget(target.Mark, new TextSpan(newSpan.Start.Position, newSpan.Length),
                        newSpan.Start.Position + target.CharacterPosition - target.TokenSpan.Start));
            }
            return retained;
        }

        /// <summary>Replaces all hats. Removing and adding in one UI step means no blank frame is shown.</summary>
        private void DrawHats()
        {
            if (map == null || mapSnapshot == null) return;
            layer.RemoveAllAdornments();
            var light = IsLightBackground();
            foreach (var target in map.Targets)
            {
                var point = new SnapshotPoint(mapSnapshot, target.CharacterPosition);
                var line = view.TextViewLines.GetTextViewLineContainingBufferPosition(point);
                if (line != null) AddHat(target, mapSnapshot, line, light);
            }
        }

        private void AddHat(HatTarget target, ITextSnapshot snapshot, Microsoft.VisualStudio.Text.Formatting.ITextViewLine line, bool light)
        {
            var point = new SnapshotPoint(snapshot, target.CharacterPosition);
            var bounds = line.GetCharacterBounds(point);
            var visual = HatVisual.Create(target.Mark, light);
            Canvas.SetLeft(visual, bounds.Left + (bounds.Width - visual.Width) / 2);
            Canvas.SetTop(visual, line.TextTop - 6);
            var span = new SnapshotSpan(point, target.Mark.Symbol.Length);
            layer.AddAdornment(AdornmentPositioningBehavior.TextRelative, span, target, visual, null);
        }

        private bool IsLightBackground()
        {
            var background = view.Background as SolidColorBrush;
            return background != null && background.Color.R * 0.299 + background.Color.G * 0.587 + background.Color.B * 0.114 > 140;
        }

        private void ReportFailure(Exception exception)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            map = null;
            layer.RemoveAllAdornments();
            Status = "Cursorless could not update hats: " + exception.Message;
            ActivityLog.LogError(nameof(CursorlessVisualStudio), exception.ToString());
            ReportStatus();
        }

        private void ReportStatus()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (view.HasAggregateFocus && ServiceProvider.GlobalProvider.GetService(typeof(SVsStatusbar)) is IVsStatusbar statusBar)
                statusBar.SetText(Status);
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed) return;
            disposed = true;
            pending?.Cancel();
            timer.Stop();
            timer.Tick -= OnTick;
            view.LayoutChanged -= OnLayoutChanged;
            view.TextBuffer.Changed -= OnBufferChanged;
            view.TextBuffer.ContentTypeChanged -= OnContentTypeChanged;
            view.Closed -= OnClosed;
            view.GotAggregateFocus -= OnFocus;
            view.VisualElement.IsVisibleChanged -= OnVisibilityChanged;
            settings.Changed -= OnSettingsChanged;
            VSColorTheme.ThemeChanged -= OnThemeChanged;
            ThreadHelper.JoinableTaskFactory.Run(tasks.JoinTillEmptyAsync);
            layer.RemoveAllAdornments();
            map = null;
            mapSnapshot = null;
            phraseMap = null;
            phraseSnapshot = null;
            translatedSnapshot = null;
            translatedTargets = Array.Empty<HatTarget>();
            previousSnapshot = null;
            previousTargets = Array.Empty<HatTarget>();
            syntaxTree = null;
            sourceText = null;
            syntaxSnapshot = null;
        }
    }

    internal static class HatVisual
    {
        private static readonly Brush[] Dark = MakeBrushes("#BBBBC5", "#29A8DC", "#91CE3F", "#F02466", "#EC63C1", "#F9ED42", "#1FE8D5", "#FFA33C");
        private static readonly Brush[] Light = MakeBrushes("#595963", "#00699E", "#3C6F13", "#C31A43", "#A62888", "#7B6900", "#006D65", "#995100");

        public static FrameworkElement Create(HatMark mark, bool light)
        {
            var brush = (light ? Light : Dark)[(int)mark.Color];
            Shape visual;
            switch (mark.Shape)
            {
                case HatShape.Default:
                    visual = new Ellipse { Fill = brush };
                    break;
                case HatShape.Wing:
                    visual = new Polyline { Points = new PointCollection { new Point(0, 4), new Point(3, 0), new Point(6, 4) }, Stroke = brush, StrokeThickness = 1.4 };
                    break;
                case HatShape.Curve:
                    visual = new Path { Data = Geometry.Parse("M0,4 C0,0 6,0 6,4"), Stroke = brush, StrokeThickness = 1.4 };
                    break;
                case HatShape.Bolt:
                    visual = new Polyline { Points = new PointCollection { new Point(0, 4), new Point(2, 0), new Point(4, 4), new Point(6, 0) }, Stroke = brush, StrokeThickness = 1.4 };
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mark));
            }
            visual.Width = 6;
            visual.Height = 4;
            visual.IsHitTestVisible = false;
            visual.Focusable = false;
            AutomationProperties.SetName(visual, "Cursorless hat " + mark);
            return visual;
        }

        private static Brush[] MakeBrushes(params string[] colors) => colors.Select(color =>
        {
            var brush = (Brush)new BrushConverter().ConvertFromInvariantString(color);
            brush.Freeze();
            return brush;
        }).ToArray();
    }
}

# Cursorless Visual Studio 

Issue [#71](https://github.com/Mark-Phillipson/VoiceLauncherBlazor/issues/71). An independent, in-process VSIX for **Visual Studio on Windows**, tested with Visual Studio 2026. It draws hats, runs a supported subset of Cursorless voice commands through Talon—including selection, editing, formatting, number, and breakpoint commands—and also provides a keyboard-accessible selection dialog.

## Development update — 10 December 2026

The Issue #71 implementation has been merged into `main` (PR [#108](https://github.com/Mark-Phillipson/VoiceLauncherBlazor/pull/108)). This section describes the current implementation and distinguishes features that have been manually exercised from those still awaiting acceptance testing.

- **HTML and Razor captures:** Visual Studio's `HTML`, `HTMLX`, `HTMLProjection`, and Razor content types are recognised. The markup scanner provides element, start/end tag, both-tags, interior, name, attribute, key/value, comment, and text-fragment captures. The `HTMLProjection` recognition fixes the Visual Studio 2026 content-type issue that previously caused HTML files to be treated as plaintext.
- **JavaScript and TypeScript captures:** JavaScript, TypeScript, JSX, and TSX content types are recognised. The lightweight lexical scanner provides captures for strings, comments, delimiter interiors, object maps, arrays, collection keys/items, calls, functions, arrow functions, and classes. Language IDs are retained so snippet selection can distinguish the languages.
- **Editing actions:** `drink` / `pour` create a line before/after a target; `clone` duplicates a target; paired-delimiter `wrap` is supported; `indent` / `dedent` use Visual Studio's indentation settings; `comment` and `block comment` invoke Visual Studio's native language-aware commands; and `join` joins target lines.
- **Scrolling:** `scrollToTop`, `scrollToCenter`, and `scrollToBottom` are implemented without moving the caret or changing the selection. The centre-scrolling behaviour has been manually confirmed. Hat refresh at the very top and bottom of large documents remains intermittent and is a known limitation.
- **Community snippets:** The extension consumes the language-specific snippet body resolved by Talon from the community `.snippet` definitions; it does not maintain a second snippet catalogue. Simple numbered/named placeholders and the final cursor stop are translated into native Visual Studio snippet fields, with Tab/Shift+Tab navigation. Choice lists, transforms, nested placeholder expressions, insertion before/after another target, and snippet wrappers are not supported. The snippet implementation and its new tests still need a fresh Debug build and manual acceptance testing.
- **Manual verification:** HTML/Razor captures, JavaScript captures, centre scrolling, indent/dedent, line comments, block comments, and line joining have been confirmed in the Visual Studio experimental instance. The top/bottom hat-refresh issue remains open.

The implementation uses a lightweight HTML markup scanner and JavaScript lexical scanner because these Visual Studio editors do not expose Roslyn syntax trees. These scanners are deliberately not full HTML5 or ECMAScript parsers.

## Demo video

- [Demo video](https://youtu.be/f2gqan0o7HE)

## Acknowledgements

- AI-assisted development tools were used to help design and implement parts of this extension.
- This work was inspired by the Cursorless extension for Visual Studio Code, which provided the conceptual foundation for this Visual Studio prototype.
- Kudos and thanks to the original Cursorless authors and maintainers for their work.

## Current behavior

- Hats cover **visible text in all text-document editors**, including CSS, XML/project files, Markdown, and plain text. Horizontal scrolling, wrapping, and outlining determine which characters can receive hats. Designer/binary views are not text editors.
- C# code uses **Roslyn lexical token spans**, without surrounding trivia. HTML/Razor and JavaScript/TypeScript use the targeted captures described above. Other file types use language-neutral words and individual punctuation characters rather than full language parsers. Letters, digits, underscores, and Unicode combining marks stay together; hyphens and dots are separate targets.
- **C# strings have individual word hats and an opening-quote hat for the whole string.** Ordinary, verbatim, raw, UTF-8, and interpolated strings are supported. Interpolation expressions retain their C# token targets. Word hats select source spans, not decoded runtime values; escape sequences are not separate words and remain available through the whole-string target. Empty strings still have a quote hat. If the opening quote is offscreen, only visible word hats appear. Whole-string quote targeting is C#-specific; other file types use the generic word/punctuation behavior.
- Character keys are **case-sensitive**: a hat on `A` is distinct from one on `a`. The selection dialog accepts the actual character, and the Talon bridge uses the character exactly as your alphabet sends it (`Alpha -> A`, `Act -> a`); the extension does not alter the user's alphabet.
- Longer tokens receive priority when marks are scarce. Single-character tokens normally receive hats, but are omitted first when marks run out. A warning reports the omitted count; no duplicate/ambiguous mark is displayed.
- The prototype palette is gray (Default), blue, green, red, pink, yellow, cyan (UserColor1), and orange (UserColor2). Shapes are dot (Default), wing, curve, and bolt. Light/dark backgrounds use different contrast palettes. This is not yet a synchronized copy of VS Code settings.
- Hats do not edit the buffer or intercept mouse clicks. A small amount of space above each line keeps hats clear of the code. Assignments are retained for unchanged tokens where possible; scrolling/editing can change the map.
- **Known scrolling limitation:** after scrolling to the very bottom of a large document, hats may fail to reappear. The top and bottom refreshes are not yet fully reliable, so this is a known limitation rather than a fixed behavior. Workaround: say `select hats second` to use the voice-driven hat-selection command. This provides a way to target text without relying on the missing on-screen hats.

C# comments, including `///` documentation comments, get the same word and punctuation hats as plain text. Whitespace, preprocessor directives, disabled preprocessor text, and parser-generated missing tokens do not receive hats. C# parsing uses a full-document standalone Roslyn syntax tree, not project-specific preprocessor symbols.

## Build

Prerequisites: the stable **.NET 11 SDK** pinned by the repository, Visual Studio 2026 with the **Visual Studio SDK**, and .NET Framework 4.8 targeting support. A .NET 10 RC alone does not satisfy the repository SDK pin.

Run from the repository root.

> Note: `stop-processes-on-port-5008.ps1` is for the VoiceAdmin web app workflow and is not required for this VSIX project.

```powershell
dotnet build .\CursorlessVisualStudio\CursorlessVisualStudio.slnx --configuration Debug
```

Output: [bin/Debug/net48/CursorlessVisualStudio.vsix](bin/Debug/net48/CursorlessVisualStudio.vsix).

For a Marketplace package, build **Release** instead:

```powershell
dotnet build .\CursorlessVisualStudio\CursorlessVisualStudio.slnx --configuration Release
```

The package is written to `CursorlessVisualStudio\bin\Release\net48\CursorlessVisualStudio.vsix`. The manifest version is in [source.extension.vsixmanifest](source.extension.vsixmanifest); increment it before each Marketplace update. Update [RELEASE_NOTES.md](RELEASE_NOTES.md), then upload the Release VSIX to the existing [Visual Studio Marketplace publisher listing](https://marketplace.visualstudio.com/manage). The listing metadata and images are in the manifest and `Assets/`; use the release notes and license when completing the Marketplace version details.

To run the complete isolated test suite:

```powershell
dotnet test .\CursorlessVisualStudio\CursorlessVisualStudio.slnx --configuration Debug
```

The host targets .NET Framework 4.8, with portable token logic in [CursorlessVisualStudio.Core](../CursorlessVisualStudio.Core). The VSIX and its portable engine are deliberately excluded from `VoiceLauncherBlazor.sln`. The dedicated `CursorlessVisualStudio.slnx` contains the VSIX, portable engine, and the isolated `CursorlessVisualStudio.Tests` project. This keeps Cursorless builds and tests independent of the VoiceLauncherBlazor application solution.

The project follows the installed SDK-style VSIX template, using explicit VSSDK targets and pinned 17.14 SDK/build tools for compatibility with the available public NuGet packages in this repository setup.

Marketplace package metadata files:

- [source.extension.vsixmanifest](source.extension.vsixmanifest)
- [Assets/cursorless-icon.png](Assets/cursorless-icon.png)
- [Assets/cursorless-preview.png](Assets/cursorless-preview.png)
- [LICENSE.txt](LICENSE.txt)
- [RELEASE_NOTES.md](RELEASE_NOTES.md)

The current VSIX manifest schema used by this project does not support embedding license/release-notes file references directly, so use these files when filling the Marketplace listing fields.

## Run safely

Close any previous **CursorlessDemo** experimental instance, then run:

```powershell
powershell -ExecutionPolicy Bypass -File .\CursorlessVisualStudio\Start-Demo.ps1
```

[Start-Demo.ps1](Start-Demo.ps1) installs the existing Debug artifact into a separate `CursorlessDemo` profile, refreshes its registration, and opens [Demo.cs](Demo.cs). It does not build, reset existing profiles, or install into the normal IDE profile. On first launch, Visual Studio may ask for sign-in or initial setup; complete that yourself or skip if offered.

Tools commands (also available for assignment in **Tools > Options > Environment > Keyboard**):

- **Cursorless Hats** (`Tools.CursorlessHats`): toggle adornments.
- **Cursorless Select Hat...** (`Tools.CursorlessSelectHat`): enter the exact character, color, and shape; press **Select**. Access keys are provided for every field and button. Default means gray/dot; UserColor1/2 are cyan/orange.
- **Cursorless Hat Diagnostics...** (`Tools.CursorlessHatDiagnostics`): show the current visible-hat count, refresh time, and capacity warning. Warnings/errors also go to Visual Studio's activity log.
- **Cursorless Run Talon Command** (`Tools.CursorlessRunTalonCommand`, Ctrl+Shift+F17): runs the request Talon has just written. Talon presses this for you; it is not meant to be used by hand.

The selection dialog captures the current map revision. If the document or viewport changes while it is open, selection is refused rather than targeting stale text. Close and reopen the dialog to use the new hats.

## Talon voice commands

With Talon, the [community](https://github.com/talonhub/community) repository, and [cursorless-talon](https://github.com/cursorless-dev/cursorless) installed, the normal Cursorless grammar drives the hats:

- `take act`, `take blue act`, `take blue wing act`, `take wing act`
- `take alpha` (uppercase `A`) versus `take act` (lowercase `a`), using whatever alphabet you have configured
- `chuck act` (delete, tidying the whitespace around it), `change act` (delete and leave the cursor there), `pre act` / `post act` (cursor before / after), `drink act` / `pour act` (start editing on a new line before / after the target), `clone act` (duplicate the target's line or explicitly named scope), and `round wrap act` (wrap the target in parentheses)
- Lists and ranges: `take air and bat`, `chuck air past bat`, `take air until bat`, `change air between bat`
- `this`, for example `chuck this`; with nothing selected it means the token at the cursor
- Text scopes, on a hat or on `this`: `token`, `line`, `sub` (word within an identifier, split on `_` and camelCase), `char`, `block` (paragraph), `file`, `identifier`, and `paint` (non-whitespace run). For example `chuck line air`, `take block`, `change sub`. These are Cursorless's default spoken forms; yours come from `cursorless-settings` (for example, if `modifier_scope_types.csv` has `word, word`, say `word` instead of `sub`).
- Pairs: `round`, `curly`, `box`, `diamond`, `quad`, `twin`, `skis`, `string`, and `pair` (any of them), plus `inside` and `bounds`. For example `take round`, `change inside`, `chuck bounds curly air`, `take every pair`. In C#, brackets and quotes inside strings and comments only pair with each other, comparison and shift operators and `=>` are not angle brackets, and `@"..."` strings count as quotes, following Cursorless's C# rules.
- `every` and ordinals: `take every line`, `chuck every token air`, `take first sub air`, `chuck last char`, `take second past fourth sub air`
- Relative scopes: `chuck next line`, `take previous token`, `take next two tokens`, `take two lines` (this line and the next), `take next round`. From inside a pair, `next pair` skips the pairs nested inside it. A number needs a scope after it: `take line air and next two` is not Cursorless grammar, and Talon rejects it.
- C# code scopes, from Roslyn: `funk`, `state`, `arg`, `arg list`, `call`, `callee`, `class`, `name`, `type`, `value`, `item`, `key`, `map`, `list`, `branch`, `condition`, `if state`, `lambda`, `attribute`, `comment`, and `string`. They work with every action, modifier, and ordinal above: `chuck funk`, `change arg`, `take state`, `take every arg`, `bring name air`, `take inside funk`, `chuck next state`, `take condition`. `item` also finds comma-separated items in any brackets or on a line with commas, in every file type.
- `bring`, `move`, and `swap`: `bring air` (to the cursor), `bring air to bat`, `bring line air after bat` (bat is inferred to be a line too), `bring air and bat to cap`, `move air before bat`, `swap air with bat`. Inserted lines take the target's indentation and the file's line endings.
- Selection actions: `take [target]` replaces the current selection set; `append [target]` adds the target selection while retaining existing selections; `append pre [target]` and `append post [target]` add carets immediately before and after the target; `give [target]` removes intersecting targets from the current selection set without editing the document; `break [target]` splits the line at the start of the target and carries the existing indentation onto the new line.
- Debugging: `break point [target]` toggles a native Visual Studio line breakpoint on each target's containing line (for example, `break point air`). The existing editor selection is preserved. `break point token` is not implemented.
- Numbers: `increment [target]` and `decrement [target]` change every number in the target by one; decimal values between -1 and 1 change by 0.1. Leading zeroes, decimal places, and numeric underscores are preserved where possible. For example, `increment five` changes `5` to `6`.
- Editing actions: `drink` / `pour` create an editable line before / after a target; `drop` / `float` insert an empty line before / after a target without moving the current selection; `clone` duplicates a target; `round wrap`, `curly wrap`, and other paired-delimiter forms wrap a target; `indent` / `dedent` add or remove one indentation level on each target line, using the Visual Studio tab/space and indentation-size settings; `comment` toggles line comments and `block comment` toggles block comments using Visual Studio's native language-aware commands; `join` joins the target line to the following line, or joins every line in a multi-line target.
- Reformatting: Cursorless `executeCommand` supports the VS Code casing commands used by the existing Talon definitions: `proper [target]` (title case), `mountain [target]` (uppercase), and `valley [target]` (lowercase). Other `executeCommand` IDs and command arguments are refused. The Cursorless `replace` action is also supported for formatter customizations that produce replacement text.
- Snippets: `snip if`, `snip class`, and other community snippet phrases insert the language-specific `.snippet` definition already resolved by Talon. The Visual Studio Talon context supplies `code.language` from the active file extension (C#, Razor/HTML, JavaScript, TypeScript, CSS/SCSS, SQL, JSON, Python, and Markdown), allowing the community snippet list to offer the matching definitions. Visual Studio's native snippet fields provide editable placeholders and the final cursor stop; Tab and Shift+Tab navigate the fields; Tab commits the session after the final placeholder. The Visual Studio Talon integration maps the community `snip next` command to Tab. No separate Visual Studio snippet catalogue is maintained.
- Inheritance as in Cursorless: `chuck line air and bat` removes both lines
- `toggle hats`

Every edit made by one command is a single undo step.

### Setup

1. Install this extension and open a document, so that the extension creates `%TEMP%\visual-studio-command-server`.
2. Copy [visual_studio_cursorless.py](Talon/visual_studio_cursorless.py) and [visual_studio_cursorless.talon](Talon/visual_studio_cursorless.talon) into your Talon user folder. Nothing else in your Talon setup changes; VS Code is unaffected.
3. Remove any older keyboard-driven `take` commands for Visual Studio (see the fallback below), otherwise both sets answer to `take`.

If `take` does nothing, check **Tools > Options > Environment > Keyboard** and assign Ctrl+Shift+F17 (Global) to `Tools.CursorlessRunTalonCommand`; a customised keyboard scheme can hide the default.

### How it works

The extension implements the Visual Studio side of the file-based RPC used by the community command client, the same mechanism Cursorless uses in VS Code. Talon writes `request.json` into the directory above, presses Ctrl+Shift+F17, and waits for `response.json`. Only the foreground IDE receives the key press, so only that instance answers. There is no network listener, and the clipboard is not used.

Talon also touches a signal file when a phrase starts. The extension keeps the hats that were on screen at that moment, so if the view scrolls or is edited while the phrase is being recognised, the target is the one you saw when you spoke. If that target's text was edited in the meantime, the command is refused.

### Limits

- Only the commands above are implemented. Everything else is refused with an error: Talon logs it, the status bar shows it, and nothing is selected or edited. Snippet insertion currently supports a single caret/selection destination and simple numbered/named placeholders. TextMate choice lists, placeholder transforms and nested placeholder expressions are not implemented yet. Insertion before or after another target and snippet wrappers (`wrapWithSnippet`) remain unsupported. Clipboard operations and other editing actions are also unsupported. Code scopes outside C# are limited to the HTML and JavaScript captures described above (other non-C# files still have `item` and text scopes only); `void` (whitespace pairs), `sentence`, `url`, `every line air past bat`, and vertical ranges also remain unsupported. Because the whole Cursorless grammar becomes active in Visual Studio, expect those errors for anything not listed above.
- In CSS, SCSS, and LESS files `-` joins identifiers (as in Cursorless), so `margin-top` is one token with two `sub`s; elsewhere only `_` does.
- Outside C#, pairs are matched as plain text. Cursorless's own rules for CSS, XML, and Markdown (for example, ignoring brackets inside comments) are not applied.
- Only Cursorless command version 7 is accepted (cursorless-talon as of September 2026). A cursorless-talon that sends a different version is refused until it has been checked.
- Shapes are limited to the default dot, `wing`, `curve`, and `bolt`. Colours are the default, blue, green, red, pink, yellow, userColor1, and userColor2. The spoken names available come from your VS Code Cursorless settings, so naming a shape this extension does not draw (for example `fox`) gives an error.
- Visual Studio running in a Remote Desktop session is not supported, because the request directory is on the machine where Talon runs.

### Keyboard-dialog fallback (no cursorless-talon)

[Talon/keyboard-dialog-fallback](Talon/keyboard-dialog-fallback) holds the earlier sample, which drives the **Cursorless Select Hat...** dialog with key presses and its own word lists. Use it only if you do not have cursorless-talon; do not install both.

## The Cursorless test suite as the specification

Cursorless keeps its tests as language-neutral recorded fixtures: each YAML file gives a document, selections, hat positions, a command, and the expected final state. The engine in [CursorlessVisualStudio.Core/Engine](../CursorlessVisualStudio.Core/Engine) has no Visual Studio dependency, so the fixtures run directly against it, and the extension runs the same engine on the editor's text.

```powershell
.\CursorlessVisualStudio\Get-CursorlessFixtures.ps1   # once: pinned upstream fixtures into a git-ignored folder
dotnet test .\CursorlessVisualStudio.Tests\CursorlessVisualStudio.Tests.csproj --configuration Debug --filter FullyQualifiedName~CursorlessFixtureConformance --logger "console;verbosity=detailed"
```

Every fixture gets one of four outcomes:

- **Passed:** the document, selections, and `thatMark` match upstream exactly.
- **Failed:** the engine produced a different result. The test fails.
- **NotSupported:** the engine refused a feature it does not implement yet. The summary ranks these reasons, which makes it the to-do list.
- **OutOfScope:** the fixture checks something this engine deliberately does not model, such as upstream's hat allocation, flash decorations, or the clipboard.

A second test runs upstream's **scope fixtures** for C# and plain text: each `.scope` file is a small snippet with every scope of one type written out, including its content, removal, domain, delimiters, and insertion delimiter. The engine's output is serialized in the same format and compared as text. The C# code scopes come from [CSharpCodeScopes.cs](../CursorlessVisualStudio.Core/CSharpCodeScopes.cs), a Roslyn port of upstream's tree-sitter query `queries/csharp.scm`, with each section naming the query pattern it reproduces.

[CursorlessFixtureBaseline.txt](../CursorlessVisualStudio.Tests/Cursorless/CursorlessFixtureBaseline.txt) and [CursorlessScopeFixtureBaseline.txt](../CursorlessVisualStudio.Tests/Cursorless/CursorlessScopeFixtureBaseline.txt) list the fixtures that pass; the test fails if any of them stops passing. To extend the engine, pick the top NotSupported reason, implement it from the upstream source, run the test until nothing fails, then record the new passes with `$env:UPDATE_CURSORLESS_BASELINE='1'`. To move to newer fixtures, change the pinned commit in `Get-CursorlessFixtures.ps1`. Without the fixtures the test passes with a message, unless `CURSORLESS_FIXTURES_REQUIRED=1` is set.

The engine ports behaviour from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule); the ported files say which upstream code they follow. The fixtures are fetched, not copied into this repository.

## Focused tests

```powershell
dotnet test .\CursorlessVisualStudio.Tests\CursorlessVisualStudio.Tests.csproj --configuration Debug --filter FullyQualifiedName~Cursorless
```

`CursorlessEngineTests` cover what the fixtures do not: CRLF documents, case-sensitive hats, edits expressed against the original document, and refusal of unimplemented features.

`CursorlessTalonCommandTests` cover the Talon request/response format: colour/shape style names, the command version, and malformed requests.

`CursorlessHatTests` cover uppercase/lowercase separation, lexical spans/trivia, CSS/XML/plain-text fallback, string words and opening quotes (including escaped, raw, UTF-8, nested, and interpolated strings), clipped words, multiline/disjoint visibility, assignment stability, priority on exhaustion, empty/incomplete code, Unicode, and invalid/canceled requests. Native rendering and commands must also be checked in the experimental IDE, not a browser.

Manual checks: select `A` versus `a`, scroll vertically/horizontally, toggle wrapping/outlining, edit/undo, switch documents, change zoom/theme, toggle hats, and close/reopen views. Check that document contents and dirty state are unchanged by hats/selection. A 100 ms p95 refresh target is a goal, not a measured guarantee from a single status-bar timing.

### Version 0.10.0 (2026-12-25)

- Implemented the additional selection, line-editing, breakpoint, numeric, and casing actions documented above.
- Corrected numeric formatting, including decimal values, underscores, leading zeroes, and dotted version strings.
- The user confirmed all **162 Cursorless tests passed** and the implemented commands worked in Visual Studio.
- This version is packaged as VSIX manifest version **0.10.0**.

### Version 0.8.0 (2026-12-01)

- Debug VSIX build: zero warnings/errors; all **93** focused xUnit tests passed.
- Conformance at Cursorless commit `3c77c478`: **508** of 3,016 fixtures pass (up from 446), **0** fail. 62 of the 153 bring/move/swap fixtures pass; the others use code scopes or pairs in other languages.
- Relative scopes verified by voice by the user.
- **Not yet verified in a running IDE:** `bring`, `move`, and `swap` by voice, including undo as one step and line endings in a CRLF file.

### Version 0.7.0 (2026-12-01)

- Debug VSIX build: zero warnings/errors; all **90** focused xUnit tests passed.
- Conformance at Cursorless commit `3c77c478`: **446** of 3,016 fixtures pass (up from 332), **0** fail. Almost all of the remaining gap is code scopes (`item`, `value`, `name`, `type`, `arg`, `state`, `funk`, `call`, ...), pairs in languages that need a syntax tree, and further actions (`bring`, `pour`, `drink`, snippets).
- Pairs, `inside`, and `bounds` verified by voice by the user.
- **Not yet verified in a running IDE:** relative scopes by voice.

### Version 0.6.0 (2026-12-01)

- Debug VSIX build: zero warnings/errors; all **87** focused xUnit tests passed, including the conformance test and C#-specific pair tests.
- Conformance at Cursorless commit `3c77c478`: **332** of 3,016 fixtures pass (up from 209), **0** fail. Pair fixtures in languages with tree-sitter queries (typescript, python, ...) are reported as needing a syntax tree; upstream has no C# pair fixtures, so C# pair rules are covered by `CSharpPairTests`.
- Hats no longer flicker while the editor re-colours code (verified by the user).
- **Not yet verified in a running IDE:** pairs, `inside`, and `bounds` by voice.

### Version 0.5.0 (2026-12-01)

- Debug VSIX build: zero warnings/errors; all **81** focused xUnit tests passed, including the conformance test.
- Conformance at Cursorless commit `3c77c478`: **209** of 3,016 fixtures pass (up from 33), **0** fail, 2,519 need unimplemented features, and 288 are out of scope. The largest remaining groups are surrounding pairs (338), relative scopes (171), and code scopes that need a C# syntax tree.
- C# comments now receive hats.
- **Not yet verified in a running IDE:** scope commands by voice, `this` with an empty selection, and comment hats in the editor.

### Version 0.4.0 (2026-12-01)

- Debug VSIX build: zero warnings/errors; all **71** focused xUnit tests passed, including the conformance test.
- Conformance at Cursorless commit `3c77c478`: **33** of 3,016 fixtures pass, **0** fail, 2,695 need unimplemented features (2,262 of them modifiers or scopes), and 288 are out of scope.
- **Not yet verified in a running IDE:** `chuck`, `change`, `pre`, `post`, lists, ranges, and the single undo step. Check these by voice, including on a file with CRLF line endings.

### Version 0.3.0 (2026-12-01)

- Debug VSIX build: zero warnings/errors; all **64** focused xUnit tests passed (28 hat tests, 36 Talon command tests).
- First live run confirmed the Ctrl+Shift+F17 binding and the request/response exchange with Talon, and exposed that cursorless-talon sends `[command, null]` as the arguments; trailing nulls are now accepted. The user then confirmed `take` by voice.

### Version 0.2.0 verified on 2026-11-12

- Debug VSIX build: zero warnings/errors; all **28** focused xUnit tests passed.
- Native VS 2026 verification selected words in a CSS stylesheet and a project XML file, selected `Uppercase` independently inside a C# string, and selected the entire string using its opening quote. File contents and dirty state stayed unchanged.
- The visual hat design is unchanged. Talon dispatch remains pending.

### Initial prototype verification (2026-11-12)

- Debug VSIX build: zero warnings/errors; all 10 focused xUnit tests passed.
- VS 2026 Community 18.12, isolated `CursorlessDemo` profile: hats rendered, all three Tools commands registered, and blue `A` / blue `a` selected different tokens without changing document contents or dirty state.
- Native checks exercised toggling, zoom, wrapping, folded method bodies, viewport scrolling in a larger C# file, document close/reopen, and clean IDE shutdown. The demo launcher was also exercised end to end.
- Talon dispatch, light-theme visual inspection, multiple IDE instances, and the full p95 performance benchmark remain unverified/not implemented as applicable. The experimental IDE was closed after validation; the launcher reopens it.

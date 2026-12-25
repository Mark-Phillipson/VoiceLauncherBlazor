# Cursorless Visual Studio 0.10.0

Publisher: Mark Phillipson

## Highlights

- Adds selection actions: `append`, `append pre`, `append post`, and `give`.
- Adds line editing actions: `break`, `drop`, and `float`.
- Adds native Visual Studio line breakpoints with `break point`.
- Adds `increment` and `decrement`, preserving numeric formatting where possible, including dotted version components.
- Adds `proper`, `mountain`, and `valley` casing commands and supports Cursorless `replace` for formatter customizations.
- Includes regression coverage for the new command behavior and numeric formatting.

## Verification

- The user confirmed all 162 Cursorless tests passed and the implemented commands worked in Visual Studio.

---
# Cursorless Visual Studio 0.9.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds C# code scopes from Roslyn: `funk`, `state`, `arg`, `call`, `class`, `name`, `type`, `value`, `item`, `branch`, `condition`, `lambda`, `comment`, `string`, and more, with every action and modifier (`chuck funk`, `change arg`, `take inside funk`, `take every arg`).
- `item` finds comma-separated items in brackets and on lines in every file type.

## Notes

- All 269 of the Cursorless project's C# scope tests pass against the engine, and 544 of its recorded command tests, with none failing.

# Cursorless Visual Studio 0.8.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds `bring`, `move`, and `swap`, with `to`, `before`, and `after` destinations, bringing to the cursor, and lists of sources.
- Inserted text uses the file's line endings and the target's indentation.

## Notes

- 508 of the Cursorless project's recorded test fixtures now pass against the engine, with none failing.

# Cursorless Visual Studio 0.7.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds relative scopes: `next line`, `previous token`, `next two tokens`, `next round`, and the like, for every supported scope.

## Notes

- 446 of the Cursorless project's recorded test fixtures now pass against the engine, with none failing.

# Cursorless Visual Studio 0.6.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds surrounding pairs: `round`, `curly`, `box`, `diamond`, `quad`, `twin`, `skis`, `string`, and `pair`, with `inside` and `bounds`.
- In C#, pairs follow Cursorless's C# rules: strings and comments pair separately, and comparison operators and `=>` are not angle brackets.
- Hats stay on screen while Visual Studio re-colours code after an edit, instead of flickering.

## Notes

- 332 of the Cursorless project's recorded test fixtures now pass against the engine, with none failing.
- Outside C#, pairs are matched as plain text.

# Cursorless Visual Studio 0.5.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- C# comments, including `///` documentation comments, now receive hats.
- Adds text scopes to every supported action: `token`, `line`, `sub`, `char`, `block`, `file`, `identifier`, and `paint`, with `every` and ordinals (`first`, `last`, `second past fourth`).
- `this` with nothing selected now means the token at the cursor.
- Modifiers carry over as in Cursorless: `chuck line air and bat` removes both lines.

## Notes

- 209 of the Cursorless project's recorded test fixtures now pass against the engine, with none failing.
- Code scopes (`funk`, `arg`, ...), surrounding pairs, and relative scopes (`next line`) are refused with an error and change nothing.

# Cursorless Visual Studio 0.4.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds `chuck`, `change`, `pre`, and `post`, alongside `take`, on hats, `this`, lists (`air and bat`), and ranges (`air past bat`, `until`, `between`).
- Commands run on a new IDE-independent engine whose behaviour is checked against the Cursorless project's own recorded test fixtures.
- Each command's edits are a single undo step.

## Notes

- Scopes and modifiers (`line`, `funk`, `every`, ...) and other actions are refused with an error and change nothing.
- Built and tested against the fixtures; the new actions have not yet been exercised by voice in a running IDE.

# Cursorless Visual Studio 0.3.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds Talon voice selection: the existing Cursorless `take <hat>` command now selects the hatted target in Visual Studio, using your own alphabet and hat colour/shape names.
- Adds the `Tools.CursorlessRunTalonCommand` command (default shortcut Ctrl+Shift+F17), which Talon presses to deliver a command to the foreground IDE.
- Targets are resolved against the hats that were visible when the phrase started.

## Notes

- Requires the Talon community repository and cursorless-talon (command version 7), plus the two files in `Talon/`.
- Only `take` on a single hat is supported. Every other Cursorless action, range, scope, or modifier is refused with an error and changes nothing.
- Built and unit tested; the voice path has not yet been exercised in a running IDE.

# Cursorless Visual Studio 0.2.0

Publisher: MSP Systems  
Author: Mark Phillipson

## Highlights

- Adds case-sensitive hat overlays for visible text in text-document editors.
- Adds C# lexical token targeting and C# string support (word hats plus opening-quote whole-string target).
- Adds keyboard-accessible commands:
  - `Tools.CursorlessHats`
  - `Tools.CursorlessSelectHat`
  - `Tools.CursorlessHatDiagnostics`
- Improves selection safety by rejecting stale selections if viewport/document changes while the dialog is open.

## Notes

- This release is a rendering and selection milestone.
- Talon voice dispatch is not built into this extension yet.
- Demo video: https://youtu.be/f2gqan0o7HE
- AI-assisted development tools were used during implementation.
- This extension was inspired by the Cursorless Visual Studio Code extension; thanks to the original Cursorless authors and maintainers.

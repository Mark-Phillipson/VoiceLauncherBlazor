"""Connects cursorless-talon to the Cursorless Visual Studio extension.

Requires the community repository (command client) and cursorless-talon. Spoken forms, the
alphabet, and hat colour/shape names all come from your existing Cursorless setup.
"""

from talon import Context, Module, actions, cron, registry, ui

mod = Module()
ctx = Context()

# Matched on the executable so that every Visual Studio version is covered.
mod.apps.visual_studio_cursorless = r"""
os: windows
and app.exe: devenv.exe
"""

ctx.matches = r"""
app: visual_studio_cursorless
"""

VISUAL_STUDIO_TAGS = ["user.cursorless", "user.command_client"]
ctx.tags = VISUAL_STUDIO_TAGS


@ctx.action_class("code")
class CodeActions:
    def language():
        # The community snippet list is filtered by code.language. Visual Studio does
        # not expose that Talon context automatically, so derive it from the active file.
        extension = actions.win.file_ext().lower()
        return {
            ".cs": "csharp",
            ".cshtml": "html",
            ".razor": "html",
            ".html": "html",
            ".xml": "xml",
            ".js": "javascript",
            ".jsx": "javascriptreact",
            ".ts": "typescript",
            ".tsx": "typescriptreact",
            ".css": "css",
            ".scss": "scss",
            ".sql": "sql",
            ".json": "json",
            ".py": "python",
            ".md": "markdown",
        }.get(extension, "")


def log_visual_studio_snippet_diagnostics(stage):
    try:
        app = ui.active_app()
        extension = actions.win.file_ext()
        language = actions.code.language()

        print(
            "[VS Cursorless snippets] "
            f"{stage}: app={getattr(app, 'exe', None)!r}, "
            f"extension={extension!r}, code.language={language!r}, "
            f"context_tags={ctx.tags!r}"
        )

        # Community's get_snippet_names() returns internal snippet names, not spoken
        # phrases. Log both the names and the active registry list for comparison.
        try:
            names = actions.user.get_snippet_names()
            print(
                "[VS Cursorless snippets] "
                f"loaded_snippet_names={len(names)}, "
                f"internal_name_if_present={'if' in names}"
            )
        except Exception as error:
            print(f"[VS Cursorless snippets] get_snippet_names failed: {error!r}")

        try:
            snippet_lists = registry.lists.get("user.snippet", [])
            active_snippet_list = snippet_lists[-1] if snippet_lists else None
            print(
                "[VS Cursorless snippets] "
                f"registered user.snippet contexts={len(snippet_lists)}, "
                f"active user.snippet={active_snippet_list!r}"
            )
        except Exception as error:
            print(f"[VS Cursorless snippets] registry list inspection failed: {error!r}")

        try:
            snippets_named_if = actions.user.get_snippets("if")
            print(
                "[VS Cursorless snippets] "
                f"get_snippets('if') returned {len(snippets_named_if)} item(s)"
            )
        except Exception as error:
            print(f"[VS Cursorless snippets] get_snippets('if') failed: {error!r}")

    except Exception as error:
        print(f"[VS Cursorless snippets] diagnostic failed: {error!r}")


def refresh_visual_studio_language_context():
    # Only refresh while Visual Studio is still the focused application.
    app = ui.active_app()
    if not app or not app.exe or not app.exe.lower().endswith("devenv.exe"):
        print("[VS Cursorless snippets] delayed refresh skipped: Visual Studio is not active")
        return

    # Re-evaluate the language-dependent community snippet contexts after the
    # active document and its file extension have had time to settle.
    ctx.tags = []
    ctx.tags = VISUAL_STUDIO_TAGS
    log_visual_studio_snippet_diagnostics("after delayed context refresh")


def on_window_focus(*_):
    print("[VS Cursorless snippets] Visual Studio/window focus event received; waiting 500ms")
    # Visual Studio can report focus before its active document is ready.
    cron.after("500ms", refresh_visual_studio_language_context)


ui.register("win_focus", on_window_focus)


@ctx.action_class("user")
class UserActions:
    def command_server_directory() -> str:
        # Must match the directory created by the Visual Studio extension.
        return "visual-studio-command-server"

    def move_cursor_to_next_snippet_stop():
        # Let Visual Studio's active native snippet session move to the next placeholder.
        actions.key("tab")
